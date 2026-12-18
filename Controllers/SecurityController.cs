using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using OnlineStore.Services;

namespace OnlineStore.Controllers;

/// <summary>Where browsers send "this page would have been blocked" reports (Content-Security-Policy, report-only mode). They go to the log.</summary>
[AllowAnonymous, IgnoreAntiforgeryToken]
public class SecurityController(ILogger<SecurityController> logger) : Controller
{
    public const int MaxBytes = 8 * 1024;

    [HttpPost(SecurityHeaders.ReportPath), EnableRateLimiting(RequestLimits.Forms), RequestSizeLimit(MaxBytes)]
    public async Task<IActionResult> CspReport()
    {
        try
        {
            using var reader = new StreamReader(Request.Body);
            var text = await reader.ReadToEndAsync();
            logger.LogWarning("CSP report: {Report}", Clean(text));
        }
        catch (Exception ex) when (ex is IOException or BadHttpRequestException or InvalidOperationException) { /* too big or cut off: not worth a log line */ }
        return NoContent();
    }

    /// <summary>One short line: a visitor chooses this text, so no line breaks (log forging) and no long text.</summary>
    public static string Clean(string? text)
    {
        var line = new string((text ?? "").Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
        return line.Length > 1000 ? line[..1000] + "…" : line;
    }
}
