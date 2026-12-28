using System.Globalization;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Localization;
using OnlineStore.Localization;

namespace OnlineStore.Services;

/// <summary>
/// How many times one visitor may try something in a time window (the "RateLimits" section).
/// Stops password guessing, sign-up bots, coupon-code guessing and form spam. Visitors are told to wait and try again.
/// </summary>
public class RateLimitSettings
{
    public bool Enabled { get; set; } = true;

    /// <summary>Log-in, two-step code and recovery code attempts per IP address.</summary>
    public RateLimitRule Login { get; set; } = new() { PermitLimit = 20, WindowSeconds = 300 };

    /// <summary>New accounts per IP address.</summary>
    public RateLimitRule Register { get; set; } = new() { PermitLimit = 10, WindowSeconds = 3600 };

    /// <summary>"Forgot password" and "send the confirmation link again" per IP address.</summary>
    public RateLimitRule Password { get; set; } = new() { PermitLimit = 10, WindowSeconds = 900 };

    /// <summary>SMS codes asked for per IP address (each SMS costs money).</summary>
    public RateLimitRule Sms { get; set; } = new() { PermitLimit = 5, WindowSeconds = 900 };

    /// <summary>Coupon codes tried per buyer (or IP address).</summary>
    public RateLimitRule Coupons { get; set; } = new() { PermitLimit = 20, WindowSeconds = 600 };

    /// <summary>Questions, reports, reviews, chat messages and back-in-stock alerts per user (or IP address).</summary>
    public RateLimitRule Forms { get; set; } = new() { PermitLimit = 30, WindowSeconds = 60 };

    /// <summary>"A visitor saw a banner" notes per IP address.</summary>
    public RateLimitRule Banners { get; set; } = new() { PermitLimit = 60, WindowSeconds = 60 };
}

public class RateLimitRule
{
    public int PermitLimit { get; set; }
    public int WindowSeconds { get; set; }
}

public static class RequestLimits
{
    public const string Login = "login";
    public const string Register = "register";
    public const string Password = "password";
    public const string Coupons = "coupons";
    public const string Sms = "sms";
    public const string Forms = "forms";
    public const string Banners = "banners";

    public static IServiceCollection AddRequestLimits(this IServiceCollection services, IConfiguration config)
    {
        var s = config.GetSection("RateLimits").Get<RateLimitSettings>() ?? new RateLimitSettings();
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            Add(o, Login, s.Enabled, s.Login, ByIp);
            Add(o, Register, s.Enabled, s.Register, ByIp);
            Add(o, Password, s.Enabled, s.Password, ByIp);
            Add(o, Coupons, s.Enabled, s.Coupons, ByUserOrIp);
            Add(o, Sms, s.Enabled, s.Sms, ByIp);
            Add(o, Forms, s.Enabled, s.Forms, ByUserOrIp);
            Add(o, Banners, s.Enabled, s.Banners, ByIp);
            o.OnRejected = OnRejectedAsync;
        });
        return services;
    }

    private static void Add(RateLimiterOptions o, string name, bool enabled, RateLimitRule rule, Func<HttpContext, string> key) =>
        o.AddPolicy(name, ctx => !enabled || rule.PermitLimit <= 0 || rule.WindowSeconds <= 0
            ? RateLimitPartition.GetNoLimiter(name)
            : RateLimitPartition.GetFixedWindowLimiter(name + ":" + key(ctx), _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = rule.PermitLimit,
                Window = TimeSpan.FromSeconds(rule.WindowSeconds),
                QueueLimit = 0
            }));

    /// <summary>The visitor's IP address. Behind IIS this is the real address; behind another proxy, set up forwarded headers first.</summary>
    internal static string ByIp(HttpContext ctx) => ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    /// <summary>Signed-in users get their own limit (many phones can share one mobile IP address); guests are counted by IP.</summary>
    internal static string ByUserOrIp(HttpContext ctx) =>
        ctx.User.FindFirstValue(ClaimTypes.NameIdentifier) is { } id ? "u:" + id : "ip:" + ByIp(ctx);

    private static async ValueTask OnRejectedAsync(OnRejectedContext context, CancellationToken ct)
    {
        var http = context.HttpContext;
        var wait = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retry) ? retry : TimeSpan.FromMinutes(1);
        var minutes = Math.Max(1, (int)Math.Ceiling(wait.TotalMinutes));
        http.Response.Headers.RetryAfter = ((int)Math.Ceiling(wait.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("OnlineStore.RateLimits")
            .LogWarning("Too many requests from {Ip} to {Path}", ByIp(http), http.Request.Path.Value);

        var L = http.RequestServices.GetRequiredService<IStringLocalizer<SharedResource>>();
        string message = L["Too many tries. Please wait {0} minute(s) and try again.", minutes];
        var ajax = http.Request.Headers.XRequestedWith == "XMLHttpRequest"
                   || http.Request.Headers.Accept.Any(a => a?.Contains("application/json", StringComparison.OrdinalIgnoreCase) == true);
        if (ajax)
        {
            await http.Response.WriteAsJsonAsync(new { ok = false, error = message }, ct);
            return;
        }
        http.Response.ContentType = "text/html; charset=utf-8";
        var title = System.Net.WebUtility.HtmlEncode(L["Please wait"]);
        var back = System.Net.WebUtility.HtmlEncode(L["Back to the shop"]);
        await http.Response.WriteAsync($"""
            <!DOCTYPE html><html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
            <title>{title}</title><link rel="stylesheet" href="{http.Request.PathBase}/lib/bootstrap/dist/css/bootstrap.min.css"></head>
            <body class="bg-light"><div class="container py-5" style="max-width:32rem"><div class="card shadow-sm"><div class="card-body p-4 text-center">
            <h1 class="h4 js-too-many">{title}</h1><p class="mb-4">{System.Net.WebUtility.HtmlEncode(message)}</p>
            <a class="btn btn-primary" href="{http.Request.PathBase}/">{back}</a></div></div></div></body></html>
            """, ct);
    }
}
