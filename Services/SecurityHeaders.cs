using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace OnlineStore.Services;

/// <summary>The "Security" section: protective browser headers on every response.</summary>
public class SecuritySettings
{
    /// <summary>
    /// How the full Content-Security-Policy (what scripts, styles, images and frames a page may load) is used:
    /// <c>ReportOnly</c> (default): browsers only report what it would block, to <c>/csp-report</c> (see the log). Nothing breaks.
    /// <c>Enforce</c>: browsers block it. Switch to this after a week or so with no unexpected reports.
    /// <c>Off</c>: only the small always-on policy (no framing by other sites, no plug-ins, no &lt;base&gt; tricks).
    /// </summary>
    public string ContentSecurityPolicy { get; set; } = "ReportOnly";

    /// <summary>HTTPS-only memory of browsers (HSTS) when the site runs in Production.</summary>
    public int HstsDays { get; set; } = 365;
}

public static class SecurityHeaders
{
    public const string ReportPath = "/csp-report";

    /// <summary>Always enforced: safe for every page. Other sites cannot frame ours (clickjacking), no plug-ins, no &lt;base&gt; tricks.</summary>
    public const string Baseline = "frame-ancestors 'self'; base-uri 'self'; object-src 'none'";

    private static readonly Regex SafeHost = new(@"[^A-Za-z0-9.:\-\[\]]", RegexOptions.Compiled);

    /// <summary>
    /// The full policy. The pages still have inline scripts and styles, so those are allowed; what it stops is loading scripts,
    /// frames or forms from places that are not ours: Google Fonts, Cloudflare Turnstile (captcha) and the payment gateway form are the exceptions.
    /// </summary>
    public static string Full(HostString host)
    {
        var h = SafeHost.Replace(host.Value ?? "", "");
        // wss:// to our own host: older Safari does not count 'self' for web sockets (live updates and chat use them)
        var sockets = h.Length > 0 ? $" wss://{h} ws://{h}" : "";
        return "default-src 'self'; " +
               "script-src 'self' 'unsafe-inline' https://challenges.cloudflare.com; " +
               "style-src 'self' 'unsafe-inline' https://fonts.googleapis.com; " +
               "font-src 'self' https://fonts.gstatic.com data:; " +
               "img-src 'self' data: blob: https:; " +                      // product photos, map tiles, QR codes
               "media-src 'self' blob:; " +                                  // guide videos, voice messages
               $"connect-src 'self'{sockets}; " +
               "frame-src https://challenges.cloudflare.com; " +
               "form-action 'self' https:; " +                               // the payment gateway's own page
               Baseline;
    }

    public const string PermissionsPolicy =
        "geolocation=(self), microphone=(self), camera=(self), payment=(self), usb=(), magnetometer=(), gyroscope=(), accelerometer=()";

    /// <summary>Sets the headers on a response that is about to be sent.</summary>
    public static void Apply(HttpContext context, SecuritySettings settings)
    {
        var h = context.Response.Headers;
        h["X-Content-Type-Options"] = "nosniff";
        h["X-Frame-Options"] = "SAMEORIGIN";
        h["Referrer-Policy"] = "strict-origin-when-cross-origin";
        h["Permissions-Policy"] = PermissionsPolicy;
        h["Cross-Origin-Opener-Policy"] = "same-origin-allow-popups";

        // The content policy only matters for pages (HTML).
        if (context.Response.ContentType?.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) != true) return;
        switch (settings.ContentSecurityPolicy?.Trim().ToLowerInvariant())
        {
            case "enforce":
                h["Content-Security-Policy"] = Full(context.Request.Host);
                break;
            case "off":
                h["Content-Security-Policy"] = Baseline;
                break;
            default:   // "ReportOnly" and anything unrecognised: the safe choice
                h["Content-Security-Policy"] = Baseline;
                h["Content-Security-Policy-Report-Only"] = Full(context.Request.Host) + $"; report-uri {ReportPath}";
                break;
        }
    }

    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        var settings = context.RequestServices.GetRequiredService<IOptions<SecuritySettings>>().Value;
        context.Response.OnStarting(() => { Apply(context, settings); return Task.CompletedTask; });
        await next();
    });
}
