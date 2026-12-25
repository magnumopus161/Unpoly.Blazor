using Microsoft.AspNetCore.Http;

namespace Unpoly.Blazor;

/// <summary>
/// Reads Unpoly's request headers.
/// Spec: https://unpoly.com/up.protocol (12 request headers)
///
/// In Blazor static SSR, obtain the HttpContext with:
///     [CascadingParameter] public HttpContext Ctx { get; set; } = default!;
/// </summary>
public static class UpRequest
{
    // ─────────────────────────────────────────────────────────────
    // PHASE A · Fragments and targeting        📖 /targeting-fragments
    // ─────────────────────────────────────────────────────────────

    /// <summary>X-Up-Version — its presence means the request came from Unpoly.</summary>
    public static bool IsUnpoly(this HttpContext c) => c.Request.Headers.ContainsKey("X-Up-Version");

    /// <summary>X-Up-Version — the client's Unpoly version, e.g. "3.10.2".</summary>
    public static string? UpVersion(this HttpContext c) => c.Request.Headers["X-Up-Version"];

    /// <summary>
    /// X-Up-Target — the selector the client will swap on a SUCCESSFUL response.
    /// May be a list (".content, .flash") or a pseudo-target (:main, :layer, :none).
    /// </summary>
    public static string? UpTarget(this HttpContext c) => c.Request.Headers["X-Up-Target"];

    /// <summary>X-Up-Fail-Target — the selector used when the response is 4xx/5xx. 📖 /failed-responses</summary>
    public static string? UpFailTarget(this HttpContext c) => c.Request.Headers["X-Up-Fail-Target"];

    /// <summary>Splits X-Up-Target into trimmed selectors. Empty when the header is absent.</summary>
    public static string[] UpTargets(this HttpContext c) => SplitTargets(c.UpTarget());

    // A comma inside brackets or quotes belongs to the selector: "div:has(.a, .b)" is one target.
    static string[] SplitTargets(string? list)
    {
        if (string.IsNullOrEmpty(list)) return [];

        var parts = new List<string>();
        int depth = 0, start = 0;
        var quote = '\0';
        for (var i = 0; i < list.Length; i++)
        {
            var ch = list[i];
            if (ch == '\\') i++;
            else if (quote != '\0') { if (ch == quote) quote = '\0'; }
            else if (ch is '"' or '\'') quote = ch;
            else if (ch is '(' or '[') depth++;
            else if (ch is ')' or ']') depth--;
            else if (ch == ',' && depth == 0)
            {
                parts.Add(list[start..i]);
                start = i + 1;
            }
        }
        parts.Add(list[start..]);
        return [.. parts.Select(p => p.Trim()).Where(p => p.Length > 0)];
    }

    /// <summary>
    /// True when the client asked for specific fragments rather than the whole page.
    /// Use it to skip rendering chrome (nav/footer) — see <see cref="UpChrome"/>.
    /// 📖 /optimizing-responses
    /// </summary>
    public static bool IsUpFragment(this HttpContext c)
    {
        if (!c.IsUnpoly()) return false;

        // The server may already have overridden the target (UpRetarget). A retarget to the whole
        // page means everything after this point must render as a full page — including chrome
        // that the client's own target would have let us skip.
        if (UpResponse.RetargetedTo(c) is { } retarget && IsWholePage(retarget)) return false;

        var targets = c.UpTargets();
        if (targets.Length == 0) return false;

        // Both branches must be considered. Unpoly treats any status outside 2xx and 304 as
        // a failure and swaps X-Up-Fail-Target instead, but the chrome is rendered by the
        // layout before the page has decided on a status — so a form declaring
        // [up-fail-target=body] would otherwise get a body swap with no nav in it.
        // Rendering chrome that turns out unnecessary costs bytes; omitting it breaks a page.
        // 📖 https://unpoly.com/failed-responses
        foreach (var t in targets.Concat(c.UpFailTargets()))
            if (IsWholePage(t))
                return false;

        return true;
    }

    /// <summary>True for a target that means "the whole page": body, html, :main or :layer.</summary>
    internal static bool IsWholePage(string target) =>
        BaseTarget(target) is "body" or "html" or ":main" or ":layer";

    /// <summary>
    /// True when either branch asks for one of <paramref name="selectors"/>.
    ///
    /// Selectors are compared as strings, modifiers stripped — there is no DOM on the server
    /// to match against. So this answers "did the client name this exact selector", not
    /// "would this selector match some element".
    /// </summary>
    public static bool UpWantsAny(this HttpContext c, string selectors)
    {
        if (!c.IsUnpoly()) return false;

        var mine = selectors.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (var asked in c.UpTargets().Concat(c.UpFailTargets()))
        {
            var bare = BaseTarget(asked);
            foreach (var m in mine)
                if (bare == m)
                    return true;
        }
        return false;
    }

    /// <summary>X-Up-Fail-Target, split and trimmed. Empty when the header is absent.</summary>
    public static string[] UpFailTargets(this HttpContext c) => SplitTargets(c.UpFailTarget());

    /// <summary>True when the client wants no content at all (:none). Safe to answer 204.</summary>
    public static bool WantsNothing(this HttpContext c) => c.UpTargets() is [":none"];

    /// <summary>
    /// Modifiers Unpoly appends to a target. They change how the match is applied, never
    /// what is matched, so they must be stripped before a selector is classified.
    /// 📖 https://unpoly.com/targeting-fragments
    /// </summary>
    private static readonly string[] TargetModifiers = ["::before", "::after", ":before", ":after", ":maybe", ":content"];

    /// <summary>
    /// Strips trailing modifiers so ".tasks:after" compares as ".tasks" and "body:after"
    /// still compares as "body". Loops because more than one may be appended.
    /// </summary>
    internal static string BaseTarget(string target)
    {
        bool stripped;
        do
        {
            stripped = false;
            foreach (var modifier in TargetModifiers)
            {
                if (!target.EndsWith(modifier, StringComparison.Ordinal)) continue;

                target = target[..^modifier.Length];
                stripped = true;
                break;
            }
        }
        while (stripped);

        return target;
    }

    // ─────────────────────────────────────────────────────────────
    // PHASE C · Forms                          📖 /validation
    // ─────────────────────────────────────────────────────────────

    /// <summary>
    /// X-Up-Validate — the client wants validation feedback only and the handler
    /// MUST NOT persist anything.
    /// 📖 https://unpoly.com/validation
    /// </summary>
    public static bool IsUpValidating(this HttpContext c) => c.Request.Headers.ContainsKey("X-Up-Validate");

    /// <summary>
    /// X-Up-Validate — the fields being validated, **space** separated (not comma):
    /// Unpoly batches several fields into one request, e.g. "email password".
    /// Empty when the client could not name them — see <see cref="IsUpValidatingUnknown"/>.
    /// 📖 https://unpoly.com/X-Up-Validate
    /// </summary>
    public static string[] UpValidatingFields(this HttpContext c) =>
        c.Request.Headers["X-Up-Validate"].ToString() is { Length: > 0 } v && v != ":unknown"
            ? v.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : [];

    /// <summary>
    /// X-Up-Validate: :unknown — the client is validating but cannot say which fields.
    /// Two causes: the origin was not a field, or the list exceeded
    /// up.protocol.config.maxHeaderSize and was collapsed to avoid a 413 from
    /// intermediary infrastructure. Either way, validate the whole form.
    /// </summary>
    public static bool IsUpValidatingUnknown(this HttpContext c) =>
        c.Request.Headers["X-Up-Validate"].ToString() == ":unknown";

    // ─────────────────────────────────────────────────────────────
    // PHASE D · Layers                         📖 /layer-terminology
    // ─────────────────────────────────────────────────────────────

    /// <summary>
    /// X-Up-Mode — mode of the layer this response will render into:
    /// "root", "modal", "drawer", "popup" or "cover".
    /// 📖 https://unpoly.com/layer-terminology
    /// </summary>
    public static string? UpMode(this HttpContext c) => c.Request.Headers["X-Up-Mode"];

    /// <summary>X-Up-Fail-Mode — the layer mode used when the response fails.</summary>
    public static string? UpFailMode(this HttpContext c) => c.Request.Headers["X-Up-Fail-Mode"];

    /// <summary>
    /// X-Up-Origin-Mode — mode of the layer that ISSUED the request.
    ///
    /// It differs from <see cref="UpMode"/> exactly when a new overlay is being opened: the
    /// link lives on the root layer, the response renders into a modal. Use it to tell
    /// "I am being opened as an overlay" from "I am already inside one".
    /// </summary>
    public static string? UpOriginMode(this HttpContext c) => c.Request.Headers["X-Up-Origin-Mode"];

    /// <summary>
    /// True when this response renders into an overlay rather than the root layer.
    /// An overlay is any layer that is not the root. 📖 https://unpoly.com/layer-terminology
    /// </summary>
    public static bool IsUpOverlay(this HttpContext c) =>
        c.UpMode() is { Length: > 0 } m && m != "root";

    /// <summary>
    /// X-Up-Context — the layer's own state object, as JSON. It travels BOTH ways: the client
    /// sends the current context and the server may return a changed one with
    /// <see cref="UpResponse.UpSetContext"/>.
    ///
    /// Returns default when the header is absent or is the empty object.
    /// 📖 https://unpoly.com/context
    /// </summary>
    public static T? UpContext<T>(this HttpContext c) => ReadContext<T>(c, "X-Up-Context");

    /// <summary>X-Up-Fail-Context — the layer context to use when the response fails.</summary>
    public static T? UpFailContext<T>(this HttpContext c) => ReadContext<T>(c, "X-Up-Fail-Context");

    static readonly System.Text.Json.JsonSerializerOptions ContextJson = new(System.Text.Json.JsonSerializerDefaults.Web);

    private static T? ReadContext<T>(HttpContext c, string header)
    {
        var raw = c.Request.Headers[header].ToString();
        if (string.IsNullOrWhiteSpace(raw) || raw == "{}") return default;

        try
        {
            // The client writes JavaScript names; a record declares .NET ones.
            return System.Text.Json.JsonSerializer.Deserialize<T>(raw, ContextJson);
        }
        catch (System.Text.Json.JsonException)
        {
            // The context is client-controlled data. A malformed value is a bad request,
            // not a reason to 500 the page that merely wanted to read it.
            return default;
        }
    }

    // X-Up-Reload-From-Time is deliberately absent. Unpoly deprecated it in favour of the
    // standard Last-Modified header, and supporting it would require the client to load
    // unpoly-migrate.js. See UpResponse.UpNotModified for the supported path.
    // 📖 https://unpoly.com/X-Up-Reload-From-Time
    //
    // X-Up-Clear-Cache is absent for the same kind of reason: it appears in no current guide.
    // Use UpExpireCache or UpEvictCache.
}
