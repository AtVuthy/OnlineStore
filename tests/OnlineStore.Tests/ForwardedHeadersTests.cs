using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Hosting;
using OnlineStore.Services;

namespace OnlineStore.Tests;

/// <summary>Behind Cloudflare or another proxy: trust the visitor's address and HTTPS only from the proxies you named.</summary>
public class ForwardedHeadersTests
{
    /// <summary>A real request pipeline: the connection comes from <paramref name="from"/>, the proxy's headers are <paramref name="headers"/>.</summary>
    private static async Task<(string Ip, string Scheme, List<string> Warnings)> CallAsync(ProxySettings settings, string from, params (string Name, string Value)[] headers)
    {
        var warnings = new List<string>();
        var options = new ForwardedHeadersOptions();
        ForwardedHeadersSetup.Configure(options, settings, warnings.Add);

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        await using var app = builder.Build();
        app.Use((ctx, next) => { ctx.Connection.RemoteIpAddress = IPAddress.Parse(from); return next(); });   // the computer that connected
        app.UseForwardedHeaders(options);
        app.Run(ctx => ctx.Response.WriteAsync($"{ctx.Connection.RemoteIpAddress}|{ctx.Request.Scheme}"));
        await app.StartAsync();

        using var request = new HttpRequestMessage(HttpMethod.Get, "/");
        foreach (var (name, value) in headers) request.Headers.TryAddWithoutValidation(name, value);
        var text = await (await app.GetTestClient().SendAsync(request)).Content.ReadAsStringAsync();
        var parts = text.Split('|');
        return (parts[0], parts[1], warnings);
    }

    [Fact]
    public async Task A_named_proxy_is_trusted_for_the_visitors_address_and_https()
    {
        var s = new ProxySettings { Enabled = true, KnownProxies = ["10.0.0.5"] };
        var (ip, scheme, _) = await CallAsync(s, "10.0.0.5", ("X-Forwarded-For", "203.0.113.9"), ("X-Forwarded-Proto", "https"));
        Assert.Equal("203.0.113.9", ip);
        Assert.Equal("https", scheme);
    }

    [Fact]
    public async Task Anyone_else_cannot_fake_an_address_to_get_past_the_request_limits()
    {
        var s = new ProxySettings { Enabled = true, KnownProxies = ["10.0.0.5"] };
        var (ip, scheme, _) = await CallAsync(s, "198.51.100.7", ("X-Forwarded-For", "203.0.113.9"), ("X-Forwarded-Proto", "https"));
        Assert.Equal("198.51.100.7", ip);                       // the real connection stays
        Assert.Equal("http", scheme);
    }

    [Fact]
    public async Task A_network_range_can_be_trusted_too()
    {
        var s = new ProxySettings { Enabled = true, KnownNetworks = ["10.1.0.0/16"] };
        Assert.Equal("203.0.113.9", (await CallAsync(s, "10.1.44.2", ("X-Forwarded-For", "203.0.113.9"))).Ip);
        Assert.Equal("10.2.0.1", (await CallAsync(s, "10.2.0.1", ("X-Forwarded-For", "203.0.113.9"))).Ip);
    }

    [Fact]
    public async Task With_nothing_named_only_the_computer_itself_is_trusted()
    {
        var s = new ProxySettings { Enabled = true };
        Assert.Equal("203.0.113.9", (await CallAsync(s, "127.0.0.1", ("X-Forwarded-For", "203.0.113.9"))).Ip);     // e.g. a proxy on the same server
        Assert.Equal("10.0.0.5", (await CallAsync(s, "10.0.0.5", ("X-Forwarded-For", "203.0.113.9"))).Ip);
    }

    [Fact]
    public async Task Cloudflare_is_trusted_through_its_own_header_and_only_from_its_addresses()
    {
        var s = new ProxySettings { Enabled = true, Preset = "Cloudflare" };
        var viaCf = await CallAsync(s, "172.67.1.1", ("CF-Connecting-IP", "203.0.113.9"), ("X-Forwarded-Proto", "https"));
        Assert.Equal("203.0.113.9", viaCf.Ip);
        Assert.Equal("https", viaCf.Scheme);
        Assert.Equal("203.0.113.9", (await CallAsync(s, "2606:4700::1", ("CF-Connecting-IP", "203.0.113.9"))).Ip);      // IPv6 too

        // Someone who reaches the server directly cannot pose as a visitor from another address:
        Assert.Equal("198.51.100.7", (await CallAsync(s, "198.51.100.7", ("CF-Connecting-IP", "1.2.3.4"))).Ip);
        // and X-Forwarded-For is not what the preset reads:
        Assert.Equal("172.67.1.1", (await CallAsync(s, "172.67.1.1", ("X-Forwarded-For", "1.2.3.4"))).Ip);
    }

    [Fact]
    public async Task A_custom_header_name_can_be_used()
    {
        var s = new ProxySettings { Enabled = true, KnownProxies = ["10.0.0.5"], ForwardedForHeader = "X-Real-IP" };
        Assert.Equal("203.0.113.9", (await CallAsync(s, "10.0.0.5", ("X-Real-IP", "203.0.113.9"))).Ip);
    }

    [Fact]
    public async Task A_typo_is_reported_and_skipped_not_a_reason_to_stop_the_site()
    {
        var s = new ProxySettings { Enabled = true, Preset = "Cloudfare", KnownProxies = ["10.0.0.5", "ten.zero"], KnownNetworks = ["10.9.0.0/40", "nonsense", "10.8.0.0/16"] };
        var (ip, _, warnings) = await CallAsync(s, "10.0.0.5", ("X-Forwarded-For", "203.0.113.9"));
        Assert.Equal("203.0.113.9", ip);                         // the good entries still work
        Assert.Equal(4, warnings.Count);
        Assert.Contains(warnings, w => w.Contains("ten.zero"));
        Assert.Contains(warnings, w => w.Contains("10.9.0.0/40"));
        Assert.Contains(warnings, w => w.Contains("nonsense"));
        Assert.Contains(warnings, w => w.Contains("Cloudfare"));
    }

    [Fact]
    public void It_is_off_unless_switched_on_and_the_cloudflare_list_is_valid()
    {
        Assert.False(new ProxySettings().Enabled);
        var warnings = new List<string>();
        var options = new ForwardedHeadersOptions();
        ForwardedHeadersSetup.Configure(options, new ProxySettings { Enabled = true, Preset = "cloudflare" }, warnings.Add);
        Assert.Empty(warnings);                                   // every built-in range parses
        Assert.Equal(ForwardedHeadersSetup.CloudflareNetworks.Length, options.KnownIPNetworks.Count);
        Assert.Empty(options.KnownProxies);
        Assert.Equal("CF-Connecting-IP", options.ForwardedForHeaderName);
    }

    [Fact]
    public void The_limit_stays_in_a_sensible_range()
    {
        var options = new ForwardedHeadersOptions();
        ForwardedHeadersSetup.Configure(options, new ProxySettings { ForwardLimit = 0 }, _ => { });
        Assert.Equal(1, options.ForwardLimit);
        ForwardedHeadersSetup.Configure(options, new ProxySettings { ForwardLimit = 99 }, _ => { });
        Assert.Equal(5, options.ForwardLimit);
    }
}
