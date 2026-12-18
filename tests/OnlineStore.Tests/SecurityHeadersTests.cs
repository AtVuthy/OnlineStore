using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OnlineStore.Controllers;
using OnlineStore.Services;

namespace OnlineStore.Tests;

/// <summary>Protective browser headers and the content-policy report endpoint.</summary>
public class SecurityHeadersTests
{
    private static HttpContext Page(string mode, string contentType = "text/html; charset=utf-8", string host = "shop.test")
    {
        var http = new DefaultHttpContext();
        http.Request.Host = new HostString(host);
        http.Response.ContentType = contentType;
        SecurityHeaders.Apply(http, new SecuritySettings { ContentSecurityPolicy = mode });
        return http;
    }

    [Theory]
    [InlineData("ReportOnly")]
    [InlineData("Enforce")]
    [InlineData("Off")]
    public void Every_response_gets_the_basic_headers(string mode)
    {
        var h = Page(mode, "application/json").Response.Headers;
        Assert.Equal("nosniff", h["X-Content-Type-Options"]);
        Assert.Equal("SAMEORIGIN", h["X-Frame-Options"]);
        Assert.Equal("strict-origin-when-cross-origin", h["Referrer-Policy"]);
        Assert.Contains("geolocation=(self)", h["Permissions-Policy"].ToString());
        Assert.Contains("microphone=(self)", h["Permissions-Policy"].ToString());   // voice messages in chat
        Assert.False(h.ContainsKey("Content-Security-Policy"));                      // not for JSON, images, scripts …
    }

    [Fact]
    public void Report_only_is_the_default_and_enforces_just_the_safe_baseline()
    {
        var h = Page("ReportOnly").Response.Headers;
        Assert.Equal(SecurityHeaders.Baseline, h["Content-Security-Policy"]);
        var full = h["Content-Security-Policy-Report-Only"].ToString();
        Assert.Contains("script-src 'self'", full);
        Assert.EndsWith("report-uri /csp-report", full);
    }

    [Fact]
    public void Anything_unrecognised_counts_as_report_only_so_a_typo_cannot_break_the_site()
    {
        var h = Page("Enforse").Response.Headers;
        Assert.Equal(SecurityHeaders.Baseline, h["Content-Security-Policy"]);
        Assert.True(h.ContainsKey("Content-Security-Policy-Report-Only"));
        Assert.Equal(SecurityHeaders.Baseline, Page("").Response.Headers["Content-Security-Policy"]);
    }

    [Fact]
    public void Enforce_blocks_with_the_full_policy_and_has_no_report_only_copy()
    {
        var h = Page("enforce").Response.Headers;
        Assert.Equal(SecurityHeaders.Full(new HostString("shop.test")), h["Content-Security-Policy"]);
        Assert.False(h.ContainsKey("Content-Security-Policy-Report-Only"));
    }

    [Fact]
    public void Off_keeps_only_the_baseline()
    {
        var h = Page("Off").Response.Headers;
        Assert.Equal(SecurityHeaders.Baseline, h["Content-Security-Policy"]);
        Assert.False(h.ContainsKey("Content-Security-Policy-Report-Only"));
    }

    [Fact]
    public void The_full_policy_allows_what_the_site_needs_and_nothing_wide_open()
    {
        var p = SecurityHeaders.Full(new HostString("shop.test"));
        Assert.Contains("default-src 'self'", p);
        Assert.Contains("https://challenges.cloudflare.com", p);          // captcha
        Assert.Contains("https://fonts.googleapis.com", p);               // fonts
        Assert.Contains("https://fonts.gstatic.com", p);
        Assert.Contains("wss://shop.test", p);                            // live updates
        Assert.Contains("frame-ancestors 'self'", p);
        Assert.Contains("object-src 'none'", p);
        Assert.DoesNotContain("script-src *", p);
        Assert.DoesNotContain("'unsafe-eval'", p);
    }

    [Fact]
    public void A_made_up_host_header_cannot_add_policy_text()
    {
        var p = SecurityHeaders.Full(new HostString("evil.test; script-src *"));
        Assert.DoesNotContain("script-src *", p);
        Assert.DoesNotContain(";script", p);
    }

    [Fact]
    public void Report_text_is_cleaned_before_it_is_logged()
    {
        var line = SecurityController.Clean("{\"a\":\"x\"}\r\nFAKE LOG LINE\t!");
        Assert.DoesNotContain('\n', line);
        Assert.DoesNotContain('\r', line);
        Assert.DoesNotContain('\t', line);
        Assert.Equal(1001, SecurityController.Clean(new string('a', 5000)).Length);
        Assert.Equal("", SecurityController.Clean(null));
    }

    [Fact]
    public async Task In_a_real_pipeline_pages_get_the_content_policy_and_other_files_do_not()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.Configure<SecuritySettings>(o => o.ContentSecurityPolicy = "Enforce");
        await using var app = builder.Build();
        app.UseSecurityHeaders();
        app.MapGet("/page", (HttpContext c) => { c.Response.ContentType = "text/html"; return c.Response.WriteAsync("<p>hi</p>"); });
        app.MapGet("/data", () => Results.Json(new { ok = true }));
        await app.StartAsync();
        var client = app.GetTestClient();

        var page = await client.GetAsync("/page");
        Assert.Equal("nosniff", page.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Contains("script-src 'self'", page.Headers.GetValues("Content-Security-Policy").Single());

        var data = await client.GetAsync("/data");
        Assert.Equal("nosniff", data.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.False(data.Headers.Contains("Content-Security-Policy"));
    }
}
