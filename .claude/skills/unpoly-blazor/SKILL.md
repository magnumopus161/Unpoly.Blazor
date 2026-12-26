---
name: unpoly-blazor
description: Use when working in a Blazor static SSR app that has the Unpoly.Blazor package or project reference - wiring Unpoly into a Blazor Web App, writing forms, links, overlays or fragment updates with up-target, up-layer, up-validate or up-poll, using HttpContext extensions such as IsUpValidating, UpEmit, UpNotModified or UpAcceptLayer, UpChrome, UpLayout or UnpolyHead, reading X-Up-* headers, writing an up.compiler, or debugging a swap that does nothing, missing page chrome, a 400 on form post, a 204/304 body error, or an interactive component that went dead after a swap.
---

# Unpoly.Blazor

Server-side adapter for [Unpoly 3](https://unpoly.com) on **Blazor static SSR**.

**The one idea:** Unpoly requests **full pages** and extracts the target fragment on the client.
Every route stays a real, bookmarkable page. Do not build fragment-only endpoints (the htmx habit);
this library is a typed wrapper over the [server protocol](https://unpoly.com/up.protocol) plus
`UpChrome`.

**The second idea:** a fragment swap is not yet an app. Unpoly replaces HTML. Scroll, URL, feedback,
stale layout and server cost are decisions **you** make per interaction. Markup that only sets
`up-target` works, and still jumps, goes stale or renders far more than it sends.

| File | Open it when |
|---|---|
| `UX.md` | **before writing any page, link, form, list or overlay**: the app-like behaviour |
| `PERFORMANCE.md` | before writing a page with a query, a list, polling or preload, or when it is slow |
| `ATTRIBUTES.md` | writing markup: which `up-*` attribute, snippet, pitfall |
| `SERVER.md` | writing C#: request and response methods, `UpChrome`, `UpLayout`, options |
| `TROUBLESHOOTING.md` | anything does nothing, errors, jumps or looks half-rendered |

## Every interaction answers six questions

Answer all six for each link and form you write.

| # | Question | If you say nothing | Change it with |
|---|---|---|---|
| 1 | **What swaps?** | the main element | `up-target`, naming every region that changed (`".content, #cart-badge"`) |
| 2 | **Where does scroll go?** | main swapped: **top**, even when a POST redirects back to the same page. Smaller target: stays | same-page save: `up-scroll="false"` |
| 3 | **Does the URL change?** | only when the swapped HTML contains the main element | filter, tab, paginator into a smaller target: `up-history="true"` |
| 4 | **What shows while waiting?** | a progress bar after 400 ms; `.up-active` / `.up-loading` classes with no style | CSS, `up-disable` on forms, `up-placeholder`, `up-preview` |
| 5 | **What is now stale?** | everything outside the target, including open menus | name it, `up-hungry`, or close it on `up:location:changed` |
| 6 | **What did the server do?** | rendered the **whole page**, every query, whatever the target | `<UpChrome>`, `IsUpFragment()` + `UpWantsAny()`, ETag, parallel queries |

## Setup

Four things, all required.

```csharp
// Program.cs
builder.Services.AddUnpoly(o => o.MainTargets = [".content"]);
...
app.UseUnpoly();        // BEFORE UseAntiforgery. Sets Vary, and empties 204/304 bodies.
app.UseAntiforgery();
```

```razor
@* App.razor *@
<head>
    <meta ... /> <link rel="stylesheet" ... />
    <UnpolyHead />
    <HeadOutlet />   @* never inside UpChrome, or <PageTitle> stops working *@
</head>
<body>
    <Routes />
    @* Do NOT add blazor.web.js: it fights Unpoly over clicks and submits *@
</body>
```

Keep stylesheets, scripts and `<UnpolyHead />` **outside** `<UpChrome>`. Stripping them from
fragment responses makes Unpoly think the assets changed and fire `up:assets:changed` on ordinary
navigation.

```razor
@* MainLayout.razor *@
<UpChrome Provides=".site-nav, .cart-badge"><NavMenu /></UpChrome>
<main class="content">@Body</main>   @* the target itself is never wrapped *@
<UpChrome><Footer /></UpChrome>
```

```razor
@* any page that needs the headers *@
@code {
    [CascadingParameter] public HttpContext Ctx { get; set; } = default!;
}
```

## App defaults

Set these once. Without them everything works and nothing feels responsive.

```css
/* wwwroot/app.css */
.up-active      { opacity: .6; pointer-events: none; }        /* the clicked link or button */
.up-loading     { opacity: .6; transition: opacity .15s .15s; } /* delayed: no flash when fast */
up-progress-bar { height: 2px; background: #2563eb; }
```

```js
// wwwroot/js/app.js, <script defer> in <head>, after <UnpolyHead />
up.network.config.lateDelay = 200

// The layout is not swapped, so its menus and drawers stay open over the next page.
up.on('up:location:changed', () => {
  const inLayout = (el) => !el.closest('main')
  document.querySelectorAll('dialog[open]').forEach((el) => inLayout(el) && el.close())
  document.querySelectorAll('[popover]:popover-open').forEach((el) => inLayout(el) && el.hidePopover())
  document.querySelectorAll('nav details[open]').forEach((el) => { el.open = false })
})

// Without this, a click on a dead connection does nothing at all.
up.on('up:fragment:offline', (event) => {
  if (confirm('You seem to be offline. Retry?')) event.retry()
})
```

## Forms: the contract

```razor
<form id="login" method="post" @formname="login" @onsubmit="Submit"
      up-submit up-target="body" up-fail-target="#login" up-evict-cache="*" up-disable>
    <AntiforgeryToken />
    <label>Email <input name="Model.Email" value="@Model!.Email" type="email" up-validate /></label>
    <button type="submit">Sign in</button>
</form>

@code {
    [CascadingParameter] public HttpContext Ctx { get; set; } = default!;
    [SupplyParameterFromForm(FormName = "login")] public LoginModel? Model { get; set; }
    protected override void OnInitialized() => Model ??= new();

    void Submit()
    {
        var valid = !string.IsNullOrWhiteSpace(Model!.Email);

        if (Ctx.IsUpValidating()) return;                 // 1. before ANY write
        if (!valid)
        {
            Ctx.Response.StatusCode = StatusCodes.Status422UnprocessableEntity;  // 2. not 200
            return;
        }
        // 3. persist
    }

    public sealed class LoginModel { public string? Email { get; set; } }
}
```

## After a POST

| Want | Do |
|---|---|
| show errors | answer 422; the fail target renders |
| a failure that is not the user's input | 422 as well, with a message |
| the layout (badge, header) to show what the handler changed | POST-redirect-GET: `Nav.NavigateTo(...)` in the `@onsubmit` handler. The layout renders before the handler |
| raise an event or toast | answer 200 without redirecting: headers of a 302 are lost. With a redirect, render the message on the next GET (`up-flashes`) |

```razor
@* cart badge: the form asks for the badge too, and the handler redirects *@
<form method="post" @formname="add" @onsubmit="Add" up-submit up-target=".content, .cart-badge">
    <AntiforgeryToken />
    <button type="submit">Add</button>
</form>
@code {
    [Inject] public NavigationManager Nav { get; set; } = default!;
    void Add() { /* ... */ Nav.NavigateTo(Nav.Uri); }
}
```

with `<UpChrome Provides=".cart-badge">` around the badge in the layout.

## Rules

1. Ask first whether an attribute does it. Most of Unpoly needs no server code (table below).
2. A validating request persists nothing. An invalid submit answers 422.
3. A target must exist in the response **and** in the current page.
4. Targetable things inside `<UpChrome>` must be listed in `Provides`. Never wrap the target itself.
5. Overlay: `up-layer="new modal"` opens a real route. Accept means done, dismiss means backed out.
6. JavaScript goes in `up.compiler` in a `<head defer>` script, with a destructor.
7. Remove `blazor.web.js`; keep `<HeadOutlet />`, assets and `<UnpolyHead />` outside `<UpChrome>`.
8. `X-Up-*` request headers come from the client. Never use one to skip an authorization check, a
   rate limit or a sensitive evaluation. A header set before a redirect is lost.

## Wrong and right

These are mistakes agent-written code has shipped. Check your diff against every row.

| ❌ | ✅ |
|---|---|
| save form that returns to the same page: it jumps to the top | `up-scroll="false"` on that form (not on forms that go to another page) |
| `method="get"` filter into `.listing`, expecting a bookmarkable URL | add `up-history="true"` |
| `up-watch-event="input"` alone: one request per keystroke | add `up-watch-delay="300"` (the default is 0) |
| add to cart, the badge in the header keeps the old number | target it too, and list it in `UpChrome Provides` |
| `up-preload` on a URL that `autoCache` excludes | it silently does nothing: cache the page or drop the attribute |
| page script or CSS loaded only on the page that needs it | load it in `<head>` everywhere: a swap never loads it |
| `up-poll` on an element without an `id` or unique selector | it never polls: give it an `id` |
| `up-disable` on the button | on the `<form>`, and give the form an `id` |
| POST that redirects to a payment or sign-in provider on another origin | `up-submit="false"`: XHR cannot follow it |
| sign in or out swapping only `.content` | `up-target="body"` and `up-evict-cache="*"` |
| `await` query A, then `await` query B | parallel queries, one `DbContext` each (`PERFORMANCE.md`) |
| `UpWantsAny(".x")` alone deciding whether to query | it is false on a full page load (`PERFORMANCE.md`) |
| loading `bool`, or a skeleton rendered by the server | CSS or `up-placeholder`: the server has finished before anyone sees it |
| a `/partials/cart` endpoint | a normal page, `up-target=".cart"` |
| `if (Ctx.UpTarget() == ".content")` | `Ctx.UpTargets()` or `Ctx.UpWantsAny(".content")` (the target is a list) |
| `bool Loading` in C# | CSS on `.up-active` / `.up-loading` |
| `DOMContentLoaded` | `up.compiler` returning a destructor |
| `up-accept='{ "name": "@name" }'` | `up-accept="@JsonSerializer.Serialize(new { name })"` |
| `UpEmit("flash", new { type = "error" })` | `UpEmit("flash", new { flavor = "error" })` |

## Reach for HTML first

**Most of Unpoly needs no server code.** Before writing C#, ask whether the server has to
*decide* anything. If not, the answer is an attribute or a config line.

| Want | Use | Not |
|---|---|---|
| A fallback when the target is missing | `[up-fallback=".content"]` | any C# |
| An optional target that must not fail the swap | `.unread-count:maybe` | a null check |
| Append or prepend instead of replace | `.tasks:after` / `.tasks:before` | two endpoints |
| Target the element that was clicked | `:origin` | passing an id to the server |
| Highlight the current nav item | `[up-nav]` → `.up-current` | comparing URLs in C# |
| Loading state | `.up-active`, `.up-loading` in CSS | a busy flag |
| A progress bar | on by default; `up.network.config.lateDelay` | any C# |
| Never show a spinner for this request | `[up-background]` | any C# |
| Poll a fragment | `[up-poll]` `[up-interval]` | a timer |
| Update a region from *any* response | `[up-hungry]`, outside `<UpChrome>` | targeting it everywhere |
| Keep an element across swaps | `[up-keep]` | re-rendering it |
| Confirm before following | `[up-confirm="Sure?"]` | a server round-trip |
| Antiforgery on forms | Blazor's `<AntiforgeryToken />` | anything extra |

### Attributes with no C# side — which is exactly why an agent invents a helper for them

**Links:** `[up-instant]` follow on mousedown · `[up-preload]` prefetch on hover ·
`[up-follow=false]` opt out · `[up-confirm]` · `[up-cache=false]` skip the 15-second cache ·
`[up-background]` no progress bar.

**Forms:** `[up-validate]` revalidate on blur · `[up-watch-event="input"]`
`[up-watch-delay=400]` revalidate while typing, debounced · `[up-disable]` disable in flight ·
`[up-autosubmit]` submit on change · `[up-submit=false]` opt out · `required` and `type=email`
run *before* any request · `<button name="intent" value="x">` arrives as ordinary form data.

**Fragments:** `[up-keep]` · `[up-hungry]` · `[up-poll]` `[up-interval]` · `[up-etag]`
`[up-time]` · `[up-nav]` · `[up-source]` · `[up-flashes]`.

**CSS Unpoly sets for you:** `.up-current`, `.up-active`, `.up-loading`.

## Before you say it is done

Open the page in a browser and do each of these. Reading the markup proves none of them.

1. Scroll down, submit each form, follow each link: does the viewport end where the user expects?
2. Filter, paginate or switch tab, then reload, then press Back: same view?
3. Throttle the network to "Slow 4G": does every click react at once?
4. Double-click every submit button: one write?
5. Open a menu or drawer and navigate from it: does it close?
6. Leave a page and come back twice: do widgets still work, once each (no doubled timers)?
7. Read the server log for one click: how many queries, and any for regions that were not sent?

If you cannot open a browser, say which of these you did not check.

## Looking things up

Unpoly's own docs are the reference for client behaviour: <https://unpoly.com>. This library covers
the server half. `CONCEPTS.md` in the library's repository maps each guide to the sample that
exercises it.
