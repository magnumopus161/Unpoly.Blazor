using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Unpoly.Blazor;

/// <summary>
/// Keeps X-Up-* response headers across a redirect.
///
/// XMLHttpRequest follows a 3xx by itself and shows the script only the final response, so an
/// event, a layer acceptance or a cache eviction set before a redirect is never seen. They ride
/// to the redirect target in a short-lived cookie, scoped to its path, and are put back on that
/// response. The cookie is protected: a client must not be able to write its own headers.
/// </summary>
internal static class RedirectCarry
{
    const string Cookie = "_up_carry";

    static readonly string[] Carried =
    [
        "X-Up-Events", "X-Up-Accept-Layer", "X-Up-Dismiss-Layer", "X-Up-Evict-Cache",
        "X-Up-Expire-Cache", "X-Up-Target", "X-Up-Title", "X-Up-Open-Layer", "X-Up-Context",
    ];

    static IDataProtector? Protector(HttpContext c) =>
        c.RequestServices?.GetService<IDataProtectionProvider>()?.CreateProtector("Unpoly.Blazor.RedirectCarry");

    public static void Save(HttpContext c)
    {
        if (!c.IsUnpoly() || c.Response.StatusCode is not (301 or 302 or 303 or 307 or 308)) return;

        var headers = Carried
            .Where(name => c.Response.Headers.ContainsKey(name))
            .ToDictionary(name => name, name => c.Response.Headers[name].ToString());
        if (headers.Count == 0 || Protector(c) is not { } protector) return;

        // Only a redirect within this site comes back here with the cookie.
        var location = c.Response.Headers.Location.ToString();
        var origin = new Uri($"{c.Request.Scheme}://{c.Request.Host}{c.Request.PathBase}{c.Request.Path}");
        if (!Uri.TryCreate(origin, location, out var target) || target.Authority != origin.Authority) return;

        c.Response.Cookies.Append(Cookie, protector.Protect(JsonSerializer.Serialize(headers)), new CookieOptions
        {
            Path = target.AbsolutePath,
            HttpOnly = true,
            IsEssential = true,
            SameSite = SameSiteMode.Lax,
            Secure = c.Request.IsHttps,
            MaxAge = TimeSpan.FromSeconds(30),
        });
    }

    public static void Restore(HttpContext c)
    {
        if (!c.IsUnpoly() || !c.Request.Cookies.TryGetValue(Cookie, out var raw) || Protector(c) is not { } protector)
            return;

        c.Response.Cookies.Delete(Cookie, new CookieOptions { Path = c.Request.PathBase + c.Request.Path });

        Dictionary<string, string>? headers;
        try
        {
            headers = JsonSerializer.Deserialize<Dictionary<string, string>>(protector.Unprotect(raw));
        }
        catch (Exception e) when (e is System.Security.Cryptography.CryptographicException or JsonException)
        {
            return;
        }

        foreach (var (name, value) in headers ?? [])
        {
            // Through UpRetarget, so the page renders for the target it is about to be given.
            if (name == "X-Up-Target") c.UpRetarget(value);
            else c.Response.Headers[name] = value;
        }
    }
}
