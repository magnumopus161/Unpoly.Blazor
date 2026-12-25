# Server API (C#)

## Contents
Reading the request · Writing the response · Components · Config (`ExtraScript`, options) · The `fail` prefix · CSRF

Every API here has an example. Copy it rather than inferring from the signature: several carry a
contract the signature cannot express. All methods are extensions on `HttpContext`:

```razor
@code { [CascadingParameter] public HttpContext Ctx { get; set; } = default!; }
```

## Reading the request

### `IsUnpoly()` — did this come from Unpoly at all

```razor
@code {
    protected override void OnParametersSet()
    {
        // False for a bookmark, a bot, or a browser with JS off. Never let a route REQUIRE
        // this to be true -- that is exactly how a page stops working without JavaScript.
        if (Ctx.IsUnpoly()) Ctx.UpEmit("page:viewed", new { path = Ctx.Request.Path.Value });
    }
}
```

### `UpTarget()` / `UpTargets()` — what the client asked for

```csharp
Ctx.UpTarget();    // ".content, .flash"  -- RAW, and often a LIST
Ctx.UpTargets();   // [".content", ".flash"]
```

Comparing the raw string is the classic bug: `UpTarget() == ".content"` is false when the
client sent `".content, .flash"`. Use `UpTargets()` or `UpWantsAny()`.

### `UpWantsAny(selectors)` — did either branch ask for one of these

```razor
@* Build the expensive sidebar only when someone actually wants it. *@
@if (!Ctx.IsUpFragment() || Ctx.UpWantsAny(".sidebar, .filters"))
{
    <Sidebar Facets="Search.Facets()" />
}
```

### `IsUpFragment()` — is this a partial request

True only when a *specific* fragment was asked for. A target of `body`, `html`, `:main` or
`:layer` is a whole-page request and returns false. `UpChrome` uses it; you rarely call it.

### `WantsNothing()` — target is `:none`

```razor
@code {
    async Task Ping()
    {
        await Analytics.RecordAsync();

        // The client wants no content back. Answer 204 and render nothing.
        if (Ctx.WantsNothing()) Ctx.Response.StatusCode = StatusCodes.Status204NoContent;
    }
}
```

### `UpFailTarget()` / `UpFailTargets()` — where a failure will land

Failure is any status **outside 2xx and 304**. Read it when you need to know where an error
will be rendered; usually you just answer 422 and let Unpoly do the routing.

### `IsUpValidating()` / `UpValidatingFields()` / `IsUpValidatingUnknown()`

**The contract: a validating request must not persist anything.** It asks "what would this
form look like if I submitted it", nothing more.

```razor
@code {
    async Task Submit()
    {
        Errors = Validate(Model);

        // MUST come before any write. Unpoly fires this on blur and while typing; without
        // the guard, every keystroke would create an order.
        if (Ctx.IsUpValidating())
        {
            // SPACE separated, and batched: one request may carry several fields.
            // [":unknown"] means "validate the whole form".
            var fields = Ctx.UpValidatingFields();
            if (!Ctx.IsUpValidatingUnknown())
                Errors = Errors.Where(e => fields.Contains(e.Field)).ToList();
            return;
        }

        if (Errors.Count > 0)
        {
            // 422, not 200. A 200 makes Unpoly treat the invalid form as a success and swap
            // the ordinary target.
            Ctx.Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
            return;
        }

        await Orders.PlaceAsync(Model);
    }
}
```

### `UpMode()` / `UpFailMode()` / `UpOriginMode()` / `IsUpOverlay()`

```razor
@* One route, two presentations. Bookmarking /size-guide still gives a full page. *@
@if (!Ctx.IsUpOverlay())
{
    <h1>Size guide</h1>
    <BackLink />
}
<table class="size-table">...</table>

@code {
    // UpMode()       -> "modal" | "drawer" | "popup" | "cover" | "root"
    // UpOriginMode() -> the layer that ASKED, which may differ from the one being rendered
}
```

### `UpContext<T>()` / `UpFailContext<T>()` — the layer's own JSON state

```razor
@code {
    // Deserialization is case-SENSITIVE, so name the JSON keys.
    record LayerCtx(
        [property: JsonPropertyName("from")] string? From,
        [property: JsonPropertyName("productId")] int? ProductId);

    protected override void OnParametersSet()
    {
        // Malformed JSON returns null instead of throwing -- the context is client-supplied.
        var layer = Ctx.UpContext<LayerCtx>();
        ShowBuyButton = layer?.From != "admin";
    }
}
```

Set it from HTML with `up-context='{ "from": "product" }'`, change it from the server with
`UpSetContext`. **If a response depends on context it must be in `Vary`** — `UseUnpoly()`
already lists `X-Up-Context`.

## Writing the response

### `UpRetarget(selector)` — swap something other than what was asked for

```razor
@code {
    async Task AddToCart()
    {
        if (!await Stock.ReserveAsync(Id))
        {
            // The link wanted .cart-badge; it gets the error banner instead.
            Ctx.UpRetarget(".flash");
            Flash = "Hết hàng";
        }
    }
}
```

`Ctx.UpRetarget(":none")` swaps nothing at all.

### `UpNotModified(etag, lastModified)` — conditional requests

**The contract, and the one that bites hardest:** it returns true when the client is already
current, sets the status to 304, and a 304 **must carry no body**.

```razor
@* Guard the whole markup. Not for the bytes -- UseUnpoly() drops those for you -- but to
   skip the render and the queries behind it. *@
@if (!NotModified)
{
    <ul class="listing">
        @foreach (var p in Items) { <ProductCard Item="p" /> }
    </ul>
}

@code {
    bool NotModified;

    protected override void OnParametersSet()
    {
        // Publishes the ETag, and reports whether the client already has it.
        // Pass the ETag ONLY. With lastModified too, a matching date answers 304
        // even when the ETag changed.
        NotModified = Ctx.UpNotModified(Catalog.ETag);
        if (NotModified) return;      // <- skip the expensive part

        Items = Catalog.Query(Category);
    }
}
```

Pair it with `[up-etag]` on the fragment so a poll costs an empty 304 instead of a render:

```razor
<p class="stock" up-poll up-interval="4000" up-etag="@Cart.ETag">@Cart.Count món</p>
```

Only GET and HEAD are ever answered 304. On a POST, `If-None-Match` means optimistic
concurrency rather than caching, so the method returns false and leaves the status alone —
otherwise the form submission would silently do nothing.

### `UpExpireCache` / `UpEvictCache` — the client-side cache

```csharp
// EXPIRE: cached copies are still shown, then refetched behind the user's back.
Ctx.UpExpireCache("/shop/*");

// EVICT: dropped outright. Stale content is never shown again -- for when showing the old
// value would be wrong, not merely old (a price, a permission, a balance).
Ctx.UpEvictCache("/cart");
```

`UpKeepCache()` exists but has **no effect**: Unpoly expires the cache before it sends the
non-GET request. Put `up-expire-cache="false"` on the link or form instead.

The argument is a [URL pattern](https://unpoly.com/url-patterns), not a glob: `"/shop/*"`
any segment, `"/orders/$id"` a capture, `"/a /b"` alternatives, `"-/admin/*"` an exclusion.
Calling `UpExpireCache()` after a POST is usually redundant — Unpoly already expired
everything. Non-ASCII URLs are percent-encoded and selectors CSS-escaped for you (on `0.1.0` they
answer 500).

### `UpTitle(title)` — the document title on a fragment response

```csharp
Ctx.UpTitle($"{product.Name} — JUBIN");   // quoting and escaping are handled for you
```

Usually unnecessary: keep `<HeadOutlet />` outside `<UpChrome>` and `<PageTitle>` keeps
working on fragment responses by itself.

### `UpLocation(url)` / `UpMethod(m)` / `UpMethodCookie()`

```razor
@code {
    void Search()
    {
        // What Unpoly should record in the address bar, when it differs from the real URL.
        Ctx.UpLocation($"/shop?q={Uri.EscapeDataString(Query)}");
    }

    async Task Checkout()
    {
        await Orders.PlaceAsync();

        // For a full page answering a non-GET. It writes nothing on an Unpoly request, on a GET
        // or on a redirect (on 0.1.0, guard those yourself).
        Ctx.UpMethodCookie();
    }
}
```

### `UpEmit(type, props)` — raise a client-side event from the server

```csharp
Ctx.UpEmit("cart:changed", new { count = Cart.Count });
// Accumulates; both fire. Nothing happens in the browser unless a script listens.
Ctx.UpEmit("flash:show",   new { text = "Đã thêm vào giỏ" });
```

```js
up.on('cart:changed', (event) => {
  document.querySelector('.cart-badge').textContent = event.count
})
```

### Layers: `UpOpenLayer` / `UpAcceptLayer` / `UpDismissLayer` / `UpSetContext`

```razor
@code {
    void Pick(string size)
    {
        // ACCEPT: the sub-task finished. The opener's [up-on-accepted] receives this as `value`.
        Ctx.UpAcceptLayer(new { size, label = $"Size {size}" });
    }

    void Cancel()
    {
        // DISMISS: the user backed out. NOT interchangeable with accept -- the opener has
        // two separate callbacks, and backing out must not look like a result.
        Ctx.UpDismissLayer("changed mind");
    }

    protected override void OnParametersSet()
    {
        // The SERVER decides this response opens in an overlay, even though the link asked
        // for an ordinary swap.
        if (Ctx.Request.Query.ContainsKey("serverOpens"))
            Ctx.UpOpenLayer(new { mode = "drawer", size = "large" });

        // Hand the layer a changed context, readable by later requests from that layer.
        Ctx.UpSetContext(new { from = "product", productId = Id });
    }
}
```

The opening side needs no C# at all:

```html
<a href="/products/5/size" up-layer="new modal" up-size="small"
   up-context='{ "from": "product" }'
   up-on-accepted="onChosen(value)"
   up-on-dismissed="console.log('backed out')">Choose size</a>
```

The point of an overlay is what stays *behind* it: the opener keeps its scroll, its state and
its unfinished input. Render a real route into it, and it stays bookmarkable when opened
directly — use `IsUpOverlay()` to drop chrome the modal frame already provides.

### `UpVary(...)` — declare what the response depends on

`UseUnpoly()` already sets `X-Up-Target, X-Up-Version, X-Up-Mode, X-Up-Context` on every
response. Call it directly only for a header of your own:

```csharp
Ctx.UpVary("X-Tenant");   // merges into Vary, never overwrites it
```

## Components

### `<UpChrome>` — content rendered only on full-page requests

```razor
<UpChrome Provides=".site-nav, .cart-badge">
    <nav class="site-nav">...<span class="cart-badge">@Cart.Count</span></nav>
</UpChrome>
```

`ChildContent` is never *invoked* on a fragment request, so queries inside it never run —
that, not the byte count, is where the saving comes from.

**`Provides` is required if anything inside can be targeted from outside.** Without it a link
that targets `.cart-badge` gets a response the chrome was stripped from, the selector is
absent, and the swap silently does nothing.

### `<UpLayout Main>` — more than one Blazor layout

Added after tag `v0.1.0` (the NuGet `0.1.0` package does not have it).

```razor
@* AuthLayout.razor — every layout that is NOT the default one wraps itself in UpLayout *@
<UpLayout Main=".auth-main">
    <main class="auth-main">@Body</main>
</UpLayout>

@* MainLayout.razor — and the default one does too, so the way back works *@
<UpLayout Main=".app-main"> ... <main class="app-main">@Body</main> ... </UpLayout>
```

```csharp
builder.Services.AddUnpoly(o => o.MainTargets = [".app-main", ".auth-main"]);   // every layout's main
```

Unpoly swaps the main element of the page the link is **on**. A link from a page with a sidebar
to a sign-in page asks for `.app-main`, and without a boundary the sign-in form is poured into
the app's frame (or the swap finds nothing). `UpLayout` sees that the client asked for a
*different* layout's main, answers with `X-Up-Target: body`, and — because `IsUpFragment()`
honours a retarget to the whole page — every `UpChrome` rendered after it renders in full.
Overlays are left alone: a modal extracts the main element of whatever it opens.

`Ctx.UpEnterLayout(main, mainTargets)` is the same check without the component.

`UpRetarget("body")` in general now makes `IsUpFragment()` false for the rest of the render,
so chrome is never missing from a response the server itself widened to the whole page.

### `<UnpolyHead />` — assets, config, CSRF

Once, inside `<head>`, **outside** `<UpChrome>`. Pass `Nonce="..."` under a strict CSP. Asset
paths include `PathBase`. (`0.1.0` has no `Nonce` and relative paths, so it needs `<base href="/">`.)

## Config, through `o.ExtraScript`

```csharp
o.ExtraScript = """
    up.fragment.config.navigateOptions.transition = 'cross-fade';

    // treat a 200 carrying a header as a failure
    let badStatus = up.network.config.fail;
    up.network.config.fail = (r) => badStatus(r) || r.header('X-Unauthorized');
    """;
```

## The `fail` prefix

Unpoly picks a different render option when a response fails, by prefixing it: `target` /
`failTarget`, `scroll` / `failScroll`, `onRendered` / `onFailRendered`. In HTML that is
`[up-fail-target]`, `[up-fail-scroll]`, `[up-on-fail-rendered]`.

Options consumed **before** the request (`url`, `method`, `confirm`) have no twin — nothing
knows yet that it will fail. Options used for both (`history`, `fallback`) take an optional
override such as `{ history: true, failHistory: false }`.

Only three reach the server: `X-Up-Fail-Target` (`UpFailTarget()`), `X-Up-Fail-Mode`
(`UpFailMode()`) and `X-Up-Fail-Context` (`UpFailContext<T>()`). Everything else is
client-only by design.

## CSRF

`UnpolyHead` puts the antiforgery token into `up.protocol.config.csrfToken` and Unpoly sends it on
unsafe requests. Put `<AntiforgeryToken />` in forms as usual.

That token is written once, at full page load, and ASP.NET prefers the header over the form field.
So `UnpolyHead` sends no header with a form that carries its own token, and gives any other unsafe
request the newest token found on the page: signing in or out by fragment swap keeps working.
(`0.1.0` does not do this; there, make sign-in and sign-out full page loads with `up-submit="false"`.)
