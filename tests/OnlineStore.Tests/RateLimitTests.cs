using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Localization;
using OnlineStore.Localization;
using OnlineStore.Services;
using OnlineStore.Tests.Support;

namespace OnlineStore.Tests;

/// <summary>The request limits from <see cref="RequestLimits"/>, on a tiny site with one page per limit.</summary>
public class RateLimitTests
{
    private static async Task<(IHost Host, HttpClient Client)> StartAsync(Dictionary<string, string?> settings)
    {
        var host = await new HostBuilder().ConfigureWebHost(web => web
            .UseTestServer()
            .ConfigureAppConfiguration(c => c.AddInMemoryCollection(settings))
            .ConfigureServices((ctx, s) =>
            {
                s.AddRouting();
                s.AddLogging();
                s.AddSingleton<IStringLocalizer<SharedResource>, EnglishLocalizer>();
                s.AddRequestLimits(ctx.Configuration);
            })
            .Configure(app =>
            {
                app.UseRouting();
                // Tests say who is signed in with an "X-User" header.
                app.Use((ctx, next) =>
                {
                    if (ctx.Request.Headers.TryGetValue("X-User", out var u))
                        ctx.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, u.ToString())], "test"));
                    return next(ctx);
                });
                app.UseRateLimiter();
                app.UseEndpoints(e =>
                {
                    foreach (var policy in new[] { RequestLimits.Login, RequestLimits.Register, RequestLimits.Forms, RequestLimits.Sms })
                        e.MapPost("/" + policy, () => "ok").RequireRateLimiting(policy);
                    e.MapGet("/free", () => "ok");
                });
            })).StartAsync();
        return (host, host.GetTestClient());
    }

    private static readonly Dictionary<string, string?> Small = new()
    {
        ["RateLimits:Login:PermitLimit"] = "3", ["RateLimits:Login:WindowSeconds"] = "300",
        ["RateLimits:Forms:PermitLimit"] = "2", ["RateLimits:Forms:WindowSeconds"] = "60",
    };

    [Fact]
    public async Task Too_many_log_in_tries_get_a_please_wait_page()
    {
        var (host, client) = await StartAsync(Small);
        using var _ = host;
        for (var i = 0; i < 3; i++)
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/login", null)).StatusCode);

        var blocked = await client.PostAsync("/login", null);
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        Assert.True(blocked.Headers.RetryAfter?.Delta > TimeSpan.Zero);
        var html = await blocked.Content.ReadAsStringAsync();
        Assert.Contains("Too many tries. Please wait 5 minute(s) and try again.", html);
        Assert.Contains("js-too-many", html);
    }

    [Fact]
    public async Task Each_limit_counts_separately_and_normal_pages_are_not_limited()
    {
        var (host, client) = await StartAsync(Small);
        using var _ = host;
        for (var i = 0; i < 4; i++) await client.PostAsync("/login", null);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/register", null)).StatusCode);
        for (var i = 0; i < 50; i++)
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/free")).StatusCode);
    }

    [Fact]
    public async Task Signed_in_users_each_have_their_own_form_limit()
    {
        var (host, client) = await StartAsync(Small);
        using var _ = host;
        HttpRequestMessage As(string user) => new(HttpMethod.Post, "/forms") { Headers = { { "X-User", user } } };

        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(As("dara"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(As("dara"))).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.SendAsync(As("dara"))).StatusCode);
        // Someone else on the same mobile network (same IP address) can still post.
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(As("sophea"))).StatusCode);
    }

    [Fact]
    public async Task Ajax_requests_get_a_json_answer()
    {
        var (host, client) = await StartAsync(Small);
        using var _ = host;
        for (var i = 0; i < 2; i++) await client.PostAsync("/forms", null);
        var req = new HttpRequestMessage(HttpMethod.Post, "/forms") { Headers = { { "X-Requested-With", "XMLHttpRequest" } } };
        var res = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.TooManyRequests, res.StatusCode);
        Assert.Contains("\"ok\":false", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Limits_can_be_switched_off()
    {
        var (host, client) = await StartAsync(new(Small) { ["RateLimits:Enabled"] = "false" });
        using var _ = host;
        for (var i = 0; i < 10; i++)
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/login", null)).StatusCode);
    }

    [Fact]
    public async Task The_defaults_allow_20_log_in_tries_in_5_minutes()
    {
        var (host, client) = await StartAsync([]);
        using var _ = host;
        for (var i = 0; i < 20; i++)
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/login", null)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostAsync("/login", null)).StatusCode);
    }

    [Fact]
    public async Task Sms_codes_are_limited_to_5_per_15_minutes_by_default()
    {
        var (host, client) = await StartAsync([]);
        using var _ = host;
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/sms", null)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostAsync("/sms", null)).StatusCode);
    }
}
