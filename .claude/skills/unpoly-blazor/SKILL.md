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

| File | Open it when |
|---|---|
| `SERVER.md` | writing C#: request and response methods, `UpChrome`, `UpLayout`, options |
| `ATTRIBUTES.md` | writing markup: which `up-*` attribute, snippet, pitfall |
| `TROUBLESHOOTING.md` | anything does nothing, errors, or looks half-rendered |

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

## Forms: the contract

```razor
<form id="login" method="post" @formname="login" @onsubmit="Submit"
      up-submit up-target="#login" up-fail-target="#login" up-disable>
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

| ❌ | ✅ |
|---|---|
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

## Looking things up

Unpoly's own docs are the reference for client behaviour: <https://unpoly.com>. This library covers
the server half. `CONCEPTS.md` in the library's repository maps each guide to the sample that
exercises it.
