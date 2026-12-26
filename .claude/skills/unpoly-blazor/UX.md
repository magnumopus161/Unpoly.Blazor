# Making it feel like an app

Static SSR plus Unpoly can feel like an SPA. None of it is automatic. Each section is something
users notice within a minute.

## Contents
Instant response · Waiting states · Scroll and focus · History and URL · Forms · Stale layout ·
Overlays · Toasts · Scripts

## Instant response

| Want | Do | Cost |
|---|---|---|
| Nav reacts on press | `up-instant` on nav links | none; not on links with `up-confirm` or draggable ones |
| Page is ready on click | `up-preload` on nav links | one full render per hover; needs a cacheable URL |
| Current item highlighted | nothing: a `<nav>` gets `.up-current` on its matching link | style it |
| Whole card clickable | `up-expand` on the card | none |
| Soft page change | `up-transition="cross-fade" up-duration="150"` on nav links | none; off under `prefers-reduced-motion` |

`InstantAllLinks` and `PreloadAllLinks` exist. Do not turn preload on globally: sweeping the mouse
over a product grid then renders every product.

Put transitions on navigation links, not in global config: a page that cross-fades on every "+1
quantity" looks broken.

## Waiting states

Choose by how long it takes and where the result lands.

| Situation | Use |
|---|---|
| any request | `.up-active` / `.up-loading` CSS (`SKILL.md`, App defaults) |
| a submit | `up-disable` on the form: blocks the double write and shows state |
| navigation that is often slow | `up-placeholder="#page-skeleton"` |
| one slow region (report, recommendations) | render the page without it, load it with `up-defer` |
| the result is predictable (like, toggle, delete) | `up-preview`: optimistic, undone automatically |

```razor
@* A skeleton rendered by the server is never seen. Keep it in a <template> in the layout. *@
<template id="page-skeleton"><div class="skeleton" aria-busy="true">Loading…</div></template>
<a href="/reports" up-placeholder="#page-skeleton">Reports</a>

@* Deferred region: the slow query runs in its own request. The route is a normal page whose
   response contains #recommendations. Give the placeholder the final size, or the page jumps. *@
<a id="recommendations" up-defer="reveal" up-href="/products/@Id/recommendations">Loading…</a>

<form id="like" method="post" @formname="like" @onsubmit="Like"
      up-submit up-target="#like" up-scroll="false" up-preview="liked">
    <AntiforgeryToken />
    <button type="submit">♡ @Likes</button>
</form>
```

```js
up.preview('liked', (preview) => preview.addClass(preview.fragment, 'is-liked'))
```

## Scroll and focus

| Interaction | Default | Right setting |
|---|---|---|
| link to another page (main swapped) | top | keep the default |
| Back | previous scroll restored | keep the default |
| save that redirects to the **same** page | **jumps to top** | `up-scroll="false" up-focus="keep"` |
| save that redirects to **another** page | top | keep the default |
| swap of a smaller region | does not move | keep the default |
| next page of a long list | does not move | `up-scroll="target"` on the pagination links |

Do **not** fix the jump with `up.fragment.config.navigateOptions.scroll = false`: navigation then
lands in the middle of the next page. Set it on the form.

A search box that reloads a region must sit **outside** that region. Inside it, the element is
replaced while the user types.

## History and URL

The URL changes by itself only when the swapped HTML contains the main element. Every view the user
might share, reload or leave with Back needs a GET URL **and** `up-history="true"`.

```razor
<form id="filters" method="get" action="/shop" up-target=".listing" up-history="true"
      up-autosubmit up-watch-event="input" up-watch-delay="300">
    <input type="search" name="q" value="@Q" />
</form>
<div class="listing">
    @* rows, then pagination links with up-target=".listing" up-history="true" *@
</div>

@code { [SupplyParameterFromQuery] public string? Q { get; set; } }
```

Tabs that load content are links with their own URL (`/orders?tab=paid`), not client state.

## Forms

- `up-disable` on every form that writes.
- On 422 you re-render the model. A hand-written `<input>` needs `value="@Model.X"`, or the error
  response wipes what was typed.
- `up-validate` belongs on fields whose check needs the server (email already taken). `required`,
  `type="email"` and `pattern` already run in the browser.
- A wrapping `div` is not a form group: add `up-form-group`, or validating one field re-renders the
  whole form.
- Destructive actions get `up-confirm`.

## Stale layout

The layout is outside the target, so it is exactly as it was before the click.

| Stale thing | Fix |
|---|---|
| badge, unread count, avatar | `id` + `up-hungry`, outside `<UpChrome>`; or name it in `up-target` + `Provides` |
| open dropdown, mobile drawer | close on `up:location:changed` (`SKILL.md`, App defaults) |
| everything, after sign in, sign out or account switch | `up-target="body"` and `up-evict-cache="*"` on that form, so Back cannot show the old user's pages |
| data another tab or user changed | `up-poll` + ETag |

The layout renders **before** the page's `@onsubmit` handler. To show what the handler just changed,
redirect (POST-redirect-GET).

## Overlays

Use one when the user must come back to exactly where they were: quick view, pick a value, edit one
row, create a related record. `up-layer="new modal"` on a link to a real page:

```razor
<a href="/categories/new" up-layer="new modal" up-accept-location="/categories/$id"
   up-on-accepted="up.reload('#category-picker')">New category</a>
```

Inside the overlay route, drop the page heading when `Ctx.IsUpOverlay()`. A dialog whose content is
already on the page is a native `<dialog>`, not a layer.

## Toasts

Put `<div up-flashes></div>` in the layout and render messages into one on the next GET. From a
response without a redirect, use `Ctx.UpEmit`. A click that changes nothing visible and says nothing
gets clicked again. Report failures too: a 500 or 429 must not look like success.

## Scripts

A swap never re-runs `DOMContentLoaded` and does not load a script the first page lacked.

- All page scripts and styles load in `<head>` on every page.
- Behaviour attaches with `up.compiler(selector, fn)` and **returns a destructor** that clears
  timers, observers and any listener on `window` or `document`.
- Delegated `document` listeners are registered once, at script load, never inside a compiler.
