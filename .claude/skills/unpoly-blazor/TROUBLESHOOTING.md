# Troubleshooting

Find the symptom. Each entry is a mistake that fails quietly or misleadingly.

## Contents
1-2 server errors · 3-9 swaps and forms · 10-12 layers, hungry, scripts · 13-22 caching, layouts, submit, forms · 23-29 scroll, URL, stale layout

1. **The server log says `Writing to the response body is invalid for responses with status
   code 204` (or 304).** The page set a bodyless status and then rendered anyway — via
   `UpNotModified()` returning true, or by answering a `:none` target with 204. In Blazor
   static SSR a component cannot decline to render after the fact, so the guard has to be in
   the markup: `@if (!NotModified)`, or return before the markup runs.

   `UseUnpoly()` drops the bytes so this cannot crash, but still guard where the render is
   expensive — it saves the work, not just the bytes.

   **This one is invisible from the client.** A 204 has no body to truncate and a 304 is
   empty by definition, so the browser receives a clean, correctly-statused, empty response
   while the server is throwing. Curl reports `status=204 size=0`, exit 0. The server log is
   the only witness — which is why the test for it watches the log, not the response.

2. **`blazor.web.js` is still in `App.razor`.** With `interactivity=None` it only adds
   enhanced navigation and enhanced forms — exactly Unpoly's job. Both present means they
   fight over clicks and submits. Remove the script tag.

3. **A swap did nothing.** The selector must exist in **both** the response and the current
   page. Unpoly resolves it on both sides; that is by design, not a bug.

4. **A swap targeting the nav, a cart badge, or anything else inside the chrome does
   nothing.** `UpChrome` stripped it from the response. Declare it:
   `<UpChrome Provides=".site-nav, .cart-badge">`.

5. **Nav or footer vanished from a normal page load.** Something treated the request as a
   fragment. `X-Up-Target` is a *list*: `"body, .flash"` is still a whole-page request.

6. **An interactive component went silent after a swap.** A region rendered with
   `@rendermode InteractiveServer` or `WebAssembly` must never be inside a swapped fragment.
   Its Blazor markers only activate through Blazor's own updater, so Unpoly swapping it
   produces dead DOM with no error and no console message. Keep it outside the target, or
   mark it `[up-keep]`.

7. **`<PageTitle>` stopped updating.** `<HeadOutlet />` was moved inside `<UpChrome>`.

8. **The `.content` element is missing from a fragment response.** The target itself was
   wrapped in `<UpChrome>`. Wrap the chrome around it, never the target.

9. **An invalid form submission looks like a success.** The handler answered 200. Answer
   **422**. And guard the handler with `IsUpValidating()` before any write.

10. **An `[up-on-accepted]` callback runs but nothing changes.** These attributes are
    evaluated as **one expression**. A multi-line body of statements silently does nothing:
    the overlay closes, the value arrives, no DOM changes, no console error. Put the body in
    a named function and keep the attribute to one call.

11. **An `[up-hungry]` region never updates, or shows a stale value.** Three silent causes:
    it sits inside `<UpChrome>` (`Provides` does not help: hungry selectors are not in
    `X-Up-Target`), so move it outside or name it in `up-target`; Unpoly cannot derive a selector
    for it, so give it an `id`; or it lives in the layout and reflects something a page handler
    just did — in Blazor SSR **the layout renders before the page's handler**, so it swaps
    correctly and shows the previous value. Markup position does not help; that one needs
    POST-redirect-GET.

12. **A third-party widget dies after a swap, or the page slows down over time.** Use
    `up.compiler` and return a destructor. Application scripts belong in `<head defer>`:
    a `<script>` in the body re-executes every time that region is swapped.

13. **A handler appears to run twice.** A cached GET response older than 15 seconds is rendered,
    then refetched and rendered again. Keep GET handlers free of side effects.

14. **An `[up-accept]` attribute is silently ignored.** It holds
    [relaxed JSON](https://unpoly.com/relaxed-json), and a hand-built string breaks on the
    first apostrophe in the data. Serialize it:
    `up-accept="@JsonSerializer.Serialize(new { slug, name })"`.

15. **A page on a second layout (sign-in, onboarding) renders inside the first layout's frame,
    or the link does nothing.** The link asked for the other layout's main. Wrap each layout in
    `<UpLayout Main="…">` and list every main in `MainTargets`.

16. **`up.emit()` fired but the overlay did not close.** Close conditions listen on the
    *layer*; `up.emit()` lands on `document`. Use `up.layer.emit()`.

17. **A form POST answers `400 Cannot submit the form 'x' because no form on the page currently
    has that name`, or a successful POST answers 400 with a `Location` header.** Blazor dispatches a
    POST to the `@formname` it finds in the render that follows the request. Two ways to lose it:
    the page handled the POST in `OnInitializedAsync` and then rendered a result *instead of* the
    form ("12 cards imported"), or it called `NavigationManager.NavigateTo` there, which aborts
    that render. Keep the form in the output (an empty hidden `<form @formname="x">` will do), and
    do the redirect in the form's `@onsubmit` callback — it runs after the render — rather than in
    `OnInitializedAsync`.

18. **Text typed into an editor vanishes a moment after the overlay opens.** Unpoly served the
    editor from its cache, then revalidated and swapped the fresh copy in under the cursor. Keep
    editors out of the cache once, centrally:

    ```csharp
    o.ExtraScript = """
        const cacheByDefault = up.network.config.autoCache;
        up.network.config.autoCache = (request) =>
            cacheByDefault(request) && !/\/(new|edit)(?:[?#]|$)/.test(request.url);
        """;
    ```

19. **⌘/Ctrl+Enter submits a form without the intent of the button it was meant to press.**
    `form.requestSubmit(button)` does not tell Unpoly which button submitted; `button.click()`
    does. Map a shortcut to `.click()` on the button.

20. **A toast or flash raised with `UpEmit` has the wrong kind.** `UpEmit(type, props)` writes
    `type` as the event name, so a `type` inside `props` is overwritten. Name it something else
    (`flavor`, `kind`).

21. **Validating one field re-renders the whole form.** Unpoly re-renders the closest form group:
    `[up-form-group]`, `fieldset`, `label`, else `form`. A wrapping `div` is not one; add
    `up-form-group`.

22. **Posted values are all empty after a hand-written `<input>`.** With
    `[SupplyParameterFromForm] public ProfileModel? Model`, the field is `name="Model.Email"`,
    not `name="Email"`.

23. **The page jumps to the top after saving.** The POST redirected back and the main element was
    swapped. `up-scroll="false"` on that form. Not in global config: navigation would then land in
    the middle of the next page.

24. **A filter, tab or paginator works but the URL does not change.** Its target does not contain
    the main element. Add `up-history="true"`.

25. **`up-preload` sends nothing.** `up.network.config.autoCache` excludes the URL.

26. **A menu or drawer stays open over the new page.** The layout was not swapped. Close it on
    `up:location:changed`.

27. **A widget is dead after navigating to its page, fine after reload.** Its script or style is
    loaded per page. Load it in `<head>` everywhere.

28. **Submitting to a payment or sign-in provider on another origin fails.** XHR cannot follow the
    redirect. `up-submit="false"`.

29. **`up-poll` never fires.** The console says the fragment is untargetable. Give it an `id`.

## Bugs in the `0.1.0` package

Fixed on `main`, not yet published to NuGet. With `0.1.0`, work around them:

| Symptom | Work around |
|---|---|
| POST answers 400 after signing in or out by fragment swap | make those forms full page loads (`up-submit="false"`) |
| `UpEmit`, `UpAcceptLayer`, `UpDismissLayer`, `UpEvictCache`, `UpRetarget` or `UpTitle` does nothing before a redirect | answer 200 when the header matters |
| 500 `Invalid non-ASCII` | percent-encode URLs passed to `UpLocation`, `UpExpireCache`, `UpEvictCache`; keep `UpRetarget` selectors ASCII |
| Back reloads the whole page after a POST | call `UpMethodCookie()` only on a non-Unpoly POST answering 200 |
| 304 although the ETag changed | pass only the ETag to `UpNotModified` |
| `UpContext<T>` properties are null | add `[JsonPropertyName]` |
| Empty body from an endpoint writing to `Response.BodyWriter` | `await Response.BodyWriter.FlushAsync()` |
| `IsUpFragment` wrong for `div:has(.a, .b)` or `body::after` | use simple selectors |
| `UpRetarget("body")` loses nav and footer; assets 404 without `<base href="/">` | add the base element |

In every version `UpKeepCache()` has no effect (use `up-expire-cache="false"`), and assets or
`UnpolyHead` inside `<UpChrome>` raise `up:assets:changed` on every navigation.
