using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using OnlineStore.Data;
using OnlineStore.Models;

namespace OnlineStore.Services;

/// <summary>The "Monitoring" section: health checks for uptime monitors, and alerts to the admins when the site crashes on a page.</summary>
public class MonitoringSettings
{
    /// <summary>Tell the admins (e-mail and Telegram) when a page fails with an unexpected error.</summary>
    public bool ErrorAlerts { get; set; } = true;

    /// <summary>Extra e-mail addresses for these alerts, for example the developer's.</summary>
    public string[] AlertEmails { get; set; } = [];

    /// <summary>The same error (same kind, same place in the code) is reported at most once in this many minutes.</summary>
    public int MinutesBetweenSameAlert { get; set; } = 15;

    /// <summary>Never more than this many alerts in one hour, whatever the errors are.</summary>
    public int MaxAlertsPerHour { get; set; } = 6;

    /// <summary>Free disk space (MB) on the site's drive: below this the health check says "Degraded", below a third of it "Unhealthy".</summary>
    public long MinFreeDiskMb { get; set; } = 1024;
}

// ---------------------------------------------------------------------------------------------- health checks

/// <summary>Can the site reach its database?</summary>
public class DatabaseHealthCheck(IServiceScopeFactory scopes) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            return await db.Database.CanConnectAsync(timeout.Token) ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy("cannot connect");
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("database error", ex);
        }
    }
}

/// <summary>Is there enough free disk space for uploads, logs and the database files on the same drive?</summary>
public class DiskSpaceHealthCheck(IWebHostEnvironment env, IOptions<MonitoringSettings> options) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        try
        {
            var freeMb = new DriveInfo(Path.GetPathRoot(env.ContentRootPath) ?? env.ContentRootPath).AvailableFreeSpace / (1024 * 1024);
            return Task.FromResult(Evaluate(freeMb, options.Value.MinFreeDiskMb));
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return Task.FromResult(HealthCheckResult.Degraded("disk size unknown", ex));
        }
    }

    public static HealthCheckResult Evaluate(long freeMb, long minFreeMb) =>
        freeMb < Math.Max(1, minFreeMb / 3) ? HealthCheckResult.Unhealthy("disk almost full")
        : freeMb < minFreeMb ? HealthCheckResult.Degraded("disk space is low")
        : HealthCheckResult.Healthy();
}

public static class HealthEndpoints
{
    /// <summary>
    /// JSON for uptime monitors: the overall status and each check's status. No messages, numbers or exception text are
    /// shown (the page is public). The HTTP status is 503 only when something is Unhealthy.
    /// </summary>
    public static Task Write(HttpContext context, HealthReport report)
    {
        context.Response.ContentType = "application/json; charset=utf-8";
        context.Response.Headers.CacheControl = "no-store";
        return context.Response.WriteAsync(JsonSerializer.Serialize(new
        {
            status = report.Status.ToString(),
            checks = report.Entries.ToDictionary(e => e.Key, e => e.Value.Status.ToString())
        }));
    }
}

// ---------------------------------------------------------------------------------------------- error alerts

public interface IErrorAlerts
{
    /// <summary>Tells the admins about an unexpected error. False when it was not sent (alerts off, same error just reported, too many alerts).</summary>
    Task<bool> ReportAsync(Exception error, string path);
    /// <summary>
    /// Tells the admins about something that is not a crash (for example "no backup for 2 days"). The same <paramref name="key"/> is sent at most once per
    /// <paramref name="every"/>. <paramref name="lines"/>: the first is the headline, the rest are details. Never put personal data in them.
    /// </summary>
    Task<bool> NotifyAsync(string key, string title, IReadOnlyList<string> lines, TimeSpan every);
}

public class ErrorAlertService(IServiceScopeFactory scopes, EmailQueue email, TelegramQueue telegram, IOptions<MonitoringSettings> options,
    IOptions<StoreSettings> store, TimeProvider clock, ILogger<ErrorAlertService> logger) : IErrorAlerts
{
    private readonly object gate = new();
    private readonly Dictionary<string, DateTimeOffset> lastSent = [];
    private readonly Queue<DateTimeOffset> sentThisHour = new();

    /// <summary>Errors that are not the site's fault: the visitor closed the page or sent a broken request.</summary>
    public static bool IsNoise(Exception e) =>
        e is OperationCanceledException or BadHttpRequestException || (e is IOException && e is not FileNotFoundException and not DirectoryNotFoundException);

    /// <summary>Kind of error and the first place in our own code where it happened. No message text: it can hold personal data.</summary>
    public static (string Kind, string Place) Describe(Exception error)
    {
        var e = error.GetBaseException();
        var frame = new StackTrace(e, false).GetFrames()
            .Select(f => f.GetMethod()).FirstOrDefault(m => m?.DeclaringType?.FullName?.StartsWith("OnlineStore", StringComparison.Ordinal) == true);
        var place = frame is null ? "(not in the site's own code)" : $"{frame.DeclaringType!.Name}.{frame.Name}";
        return (e.GetType().Name, place);
    }

    public async Task<bool> ReportAsync(Exception error, string path)
    {
        var s = options.Value;
        if (!s.ErrorAlerts || IsNoise(error)) return false;
        var (kind, place) = Describe(error);
        var key = kind + "|" + place;
        var now = clock.GetUtcNow();
        lock (gate)
        {
            while (sentThisHour.Count > 0 && sentThisHour.Peek() <= now.AddHours(-1)) sentThisHour.Dequeue();
            if (lastSent.TryGetValue(key, out var last) && now - last < TimeSpan.FromMinutes(Math.Max(1, s.MinutesBetweenSameAlert))) return false;
            if (sentThisHour.Count >= Math.Max(1, s.MaxAlertsPerHour)) return false;
            lastSent[key] = now;
            sentThisHour.Enqueue(now);
            if (lastSent.Count > 200)   // keep the list small
                foreach (var old in lastSent.Where(kv => now - kv.Value > TimeSpan.FromHours(1)).Select(kv => kv.Key).ToList()) lastSent.Remove(old);
        }

        var shownPath = new string(path.TakeWhile(c => c != '?').Take(120).Where(c => !char.IsControl(c)).ToArray());   // never the query string
        var lines = new[] { $"A page failed with an unexpected error.", $"Error: {kind}", $"Where: {place}", $"Page: {shownPath}", $"Time (UTC): {now:yyyy-MM-dd HH:mm}",
            "Details are in the site's log." };
        return await SendToAdminsAsync($"Error on the site: {kind}", lines);
    }

    public async Task<bool> NotifyAsync(string key, string title, IReadOnlyList<string> lines, TimeSpan every)
    {
        if (!options.Value.ErrorAlerts) return false;
        var now = clock.GetUtcNow();
        lock (gate)
        {
            if (lastSent.TryGetValue("notify:" + key, out var last) && now - last < every) return false;
            lastSent["notify:" + key] = now;
        }
        return await SendToAdminsAsync(title, [.. lines, $"Time (UTC): {now:yyyy-MM-dd HH:mm}"]);
    }

    /// <summary>E-mail (and Telegram) to the full admins and Monitoring:AlertEmails. A failure here is logged, never thrown: an alert must not cause a second problem.</summary>
    private async Task<bool> SendToAdminsAsync(string title, IReadOnlyList<string> lines)
    {
        var s = options.Value;
        var name = string.IsNullOrWhiteSpace(store.Value.StoreName) ? "OnlineStore" : store.Value.StoreName;
        var subject = $"[{name}] {title}";
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var admins = await db.Users.AsNoTracking().Where(u => db.UserRoles.Any(ur => ur.UserId == u.Id && db.Roles.Any(r => r.Id == ur.RoleId && r.Name == Roles.Admin))
                    && u.StaffAreas == null)           // full admins only: staff with one area do not run the server
                .Select(u => new { u.Email, u.FullName, u.TelegramChatId }).ToListAsync();

            var html = string.Join("<br>", lines.Select(WebUtility.HtmlEncode));
            var sentTo = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in admins.Where(a => !string.IsNullOrWhiteSpace(a.Email)))
                if (sentTo.Add(a.Email!)) email.Enqueue(new EmailMessage(a.Email!, a.FullName ?? "", subject, html));
            foreach (var extra in s.AlertEmails.Where(x => !string.IsNullOrWhiteSpace(x)))
                if (sentTo.Add(extra.Trim())) email.Enqueue(new EmailMessage(extra.Trim(), "", subject, html));
            foreach (var chat in admins.Where(a => a.TelegramChatId is not null).Select(a => a.TelegramChatId!.Value).Distinct())
                telegram.Enqueue(new TelegramMessage(chat, "<b>" + WebUtility.HtmlEncode(subject) + "</b>\n" + string.Join("\n", lines.Skip(1).Take(4).Select(WebUtility.HtmlEncode))));
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not send the alert");
            return false;
        }
    }
}

/// <summary>Runs when a page crashes (the framework logs it as well). Only notices it; the visitor still sees the normal error page.</summary>
public class ErrorAlertHandler(IErrorAlerts alerts) : IExceptionHandler
{
    public ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        // By now the framework has pointed the request at the error page, so the page that crashed comes from this feature.
        var path = context.Features.Get<IExceptionHandlerPathFeature>()?.Path ?? context.Request.Path.Value ?? "";
        _ = Task.Run(() => alerts.ReportAsync(exception, path));   // do not make the visitor wait
        return ValueTask.FromResult(false);
    }
}
