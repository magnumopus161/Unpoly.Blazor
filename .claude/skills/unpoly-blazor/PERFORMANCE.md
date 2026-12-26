# Performance

Measure first: the server log (queries per click), the network tab (requests per interaction,
compressed size), the Performance tab (swap time).

## Contents
What a fragment request costs · Queries · Cache and preload · Fewer requests · Transfer · DOM size

## What a fragment request costs

**On the server, the same as a full page.** `up-target=".row-17"` makes the browser do less work.
The server still renders the whole page and runs every query. Three tools cut that:

1. `<UpChrome>` around navigation, footer and anything else with its own queries. Its children are
   never initialised on fragment requests.
2. Skip a section the client did not ask for. `UpWantsAny` is false on a full page load, and false
   when the client asks for an ancestor of your section, so test both:

```csharp
// Run the report unless this is a fragment request for something else.
// List every selector whose swap would include the report.
var needsReport = !Ctx.IsUpFragment() || Ctx.UpWantsAny(".content, .report");
```

3. `Ctx.UpNotModified(etag)` for polled or revalidated regions, returning before the queries. The
   ETag must come from something cheap (a version number), not from rendering the data.

## Queries

Usually a bigger cost than everything else on this page, above all with a remote database.

- Run independent queries in parallel, each on its own context (`DbContext` is not thread safe):

```csharp
// Program.cs. Scoped, because AddDbContext registers its options as scoped.
builder.Services.AddDbContextFactory<AppDbContext>(Configure, lifetime: ServiceLifetime.Scoped);

// page
var orders = Query(db => db.Orders.CountAsync());
var stock  = Query(db => db.Products.SumAsync(p => p.Stock));
await Task.WhenAll(orders, stock);

async Task<T> Query<T>(Func<AppDbContext, Task<T>> query)
{
    await using var db = await Factory.CreateDbContextAsync();
    return await query(db);
}
```

- Count and sum in the database. Never load entities to add them up.
- Paginate every list. `AsNoTracking` on read-only paths.
- `OnInitializedAsync` runs on GET **and** on POST, before the `@onsubmit` handler. A POST that
  redirects loads the page's data for nothing unless you skip it (`HttpMethods.IsPost`), keeping the
  `@formname` form in the render.

## Cache and preload

Unpoly caches GET responses in the browser:

| Age of entry | On the next visit |
|---|---|
| under 15 s | shown, **no request** |
| 15 s to 90 min | shown at once, then revalidated: your GET handler runs |
| after any non-GET request | every entry counts as expired |

- GET handlers have no side effects: preload, revalidation and polling all call them.
- Exclude private or fast-changing pages by path, not everything: with `autoCache = () => false`
  every visit waits for the network, and `up-preload` does nothing.

```js
const byDefault = up.network.config.autoCache
up.network.config.autoCache = (request) =>
  byDefault(request) && !/\/(cart|checkout|account|new|edit)(\/|\?|$)/.test(request.url)
```

- A value that would be wrong to show at all: `Ctx.UpEvictCache`, or `up-evict-cache` on the form.
- Preload is a real request with real queries. Put it on a few high-intent links.

## Fewer requests

| Habit | Fix |
|---|---|
| `up-watch-event="input"` without a delay: 5 keys, 5 requests | `up-watch-delay="300"` |
| short `up-interval` | the longest the user tolerates, plus an ETag |
| `up-preload` on grid cards or table rows | remove it |
| `up-validate` on every field | only where the server knows something the browser does not |
| `up.reload` after an action whose response already had the data | add the region to `up-target` |

## Transfer

Server-rendered HTML is very repetitive, and ASP.NET's default compression level wastes that.

```csharp
builder.Services.AddResponseCompression(o => o.EnableForHttps = true);
builder.Services.Configure<BrotliCompressionProviderOptions>(o => o.Level = CompressionLevel.Optimal);

app.UseResponseCompression();
app.MapStaticAssets();   // precompressed files; @Assets["…"] gives fingerprinted, immutable URLs
```

`EnableForHttps` carries the BREACH risk when one response holds both a secret and
attacker-controlled text. After publishing, check `Content-Encoding` and `Cache-Control` on your
scripts and on a page.

## DOM size

Swap time grows with the number of elements, and compilers run over everything inserted.

- A dropdown or dialog rendered into every row multiplies the HTML. Link to a detail page, or open
  a layer on demand.
- Target the smallest region that changed.
- Give `up.compiler` a narrow selector. No `document.querySelectorAll` inside a compiler.
