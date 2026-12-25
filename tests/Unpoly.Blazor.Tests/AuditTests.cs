using System.Globalization;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Unpoly.Blazor.Tests;

/// <summary>A real Kestrel behind UseUnpoly: header encoding, redirects and response start only exist there.</summary>
public sealed class ServerFixture : IAsyncLifetime
{
    WebApplication app = default!;

    public Uri Base { get; private set; } = default!;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddDataProtection();

        app = builder.Build();
        app.UseUnpoly();
        app.MapGet("/target", () => "done");
        app.MapPost("/save", (HttpContext c) =>
        {
            c.UpEmit("sonner:toast", new { text = "Saved" });
            c.UpMethodCookie();
            c.Response.Redirect("/target");
        });
        app.MapGet("/vietnamese", (HttpContext c) =>
        {
            c.UpRetarget("#giỏ-hàng");
            c.UpLocation("/tìm-kiếm");
            return "ok";
        });
        app.MapGet("/writer", async (HttpContext c) =>
        {
            var bytes = "from the writer"u8.ToArray();
            bytes.CopyTo(c.Response.BodyWriter.GetSpan(bytes.Length));
            c.Response.BodyWriter.Advance(bytes.Length);
            await Task.CompletedTask;
        });
        await app.StartAsync();

        Base = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());
    }

    public async Task DisposeAsync() => await app.DisposeAsync();

    public HttpClient Client(bool unpoly = true, bool follow = true)
    {
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = follow, CookieContainer = new CookieContainer() })
        {
            BaseAddress = Base,
        };
        if (unpoly) client.DefaultRequestHeaders.Add("X-Up-Version", "3.14.3");
        return client;
    }
}

public class ServerTests(ServerFixture server) : IClassFixture<ServerFixture>
{
    static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? string.Join(",", values) : null;

    // HttpClient follows the redirect by dropping the POST's cookies into the GET, as a browser does,
    // but only when the cookie is set on the redirect itself, so each hop is made by hand here.
    async Task<(HttpResponseMessage Redirect, HttpResponseMessage Page)> SaveThenFollowAsync()
    {
        var client = server.Client(follow: false);
        var redirect = await client.PostAsync("/save", null);
        return (redirect, await client.GetAsync(redirect.Headers.Location));
    }

    [Fact]
    public async Task An_event_emitted_before_a_redirect_reaches_the_page_redirected_to()
    {
        var (_, page) = await SaveThenFollowAsync();

        Assert.Contains("sonner:toast", Header(page, "X-Up-Events"));
    }

    [Fact]
    public async Task A_redirect_sets_no_method_cookie()
    {
        var redirect = await server.Client(unpoly: false, follow: false).PostAsync("/save", null);

        Assert.DoesNotContain("_up_method", Header(redirect, "Set-Cookie") ?? "");
    }

    [Theory]
    [InlineData("X-Up-Target", "#gi\\1ECF -h\\E0 ng")]
    [InlineData("X-Up-Location", "/t%C3%ACm-ki%E1%BA%BFm")]
    public async Task A_header_with_Vietnamese_text_is_sent_as_ASCII(string header, string expected)
    {
        var response = await server.Client().GetAsync("/vietnamese");

        Assert.Equal(expected, Header(response, header));
    }

    [Fact]
    public async Task A_body_written_through_BodyWriter_arrives()
    {
        var body = await server.Client().GetStringAsync("/writer");

        Assert.Equal("from the writer", body);
    }
}

public class ProtocolAuditTests
{
    sealed record Selected(string From, int ProductId);

    [Fact]
    public void A_changed_ETag_is_not_answered_with_304_because_the_second_is_the_same()
    {
        var time = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var c = Req.Cond(ifNoneMatch: "\"old\"", ifModifiedSince: time.ToString("R"));

        Assert.False(c.UpNotModified("\"new\"", time));
    }

    [Theory]
    [InlineData("th-TH")]
    [InlineData("ar-SA")]
    public void An_HTTP_date_is_read_the_same_under_any_culture(string culture)
    {
        var time = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var c = Req.Cond(ifModifiedSince: time.ToString("R"));
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            Assert.True(c.UpNotModified(lastModified: time));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void A_context_written_in_camel_case_fills_a_record()
    {
        var c = Req.Layer(context: """{"from":"list","productId":5}""");

        Assert.Equal(new Selected("list", 5), c.UpContext<Selected>());
    }

    [Fact]
    public void A_comma_inside_brackets_does_not_split_a_target()
    {
        var c = Req.Ctx("div:has(.a, .b), .flash");

        Assert.Equal(["div:has(.a, .b)", ".flash"], c.UpTargets());
    }

    [Fact]
    public void Appending_after_the_body_is_still_a_whole_page() => Assert.False(Req.Ctx("body::after").IsUpFragment());
}
