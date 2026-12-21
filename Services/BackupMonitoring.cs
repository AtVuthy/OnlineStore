using System.Text.Json;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace OnlineStore.Services;

/// <summary>
/// The "Backup" section. The backups themselves are made by deploy\backup\Backup-OnlineStore.ps1 (a scheduled task); it writes a small report
/// (App_Data\backup-status.json) that the site reads here, to show it on the admin dashboard, in /health and to e-mail the admins when no good backup was made for too long.
/// </summary>
public class BackupSettings
{
    /// <summary>The report written by the backup script. Relative paths start at the site folder. The default is where the installer puts it.</summary>
    public string StatusFile { get; set; } = "App_Data/backup-status.json";

    /// <summary>The newest good backup may be this old (hours). Daily backups: 36 leaves room for one late run.</summary>
    public int MaxAgeHours { get; set; } = 36;

    /// <summary>After this many hours without a good backup it is "critical": /health says Unhealthy.</summary>
    public int CriticalAgeHours { get; set; } = 72;

    /// <summary>E-mail / Telegram the admins when a backup is overdue (at most once a day).</summary>
    public bool AlertAdmins { get; set; } = true;
}

public enum BackupLevel
{
    /// <summary>No report yet: backups are not set up (or the site was just installed).</summary>
    NotSetUp,
    Good,
    /// <summary>The newest good backup is older than MaxAgeHours, or the last run failed.</summary>
    Overdue,
    /// <summary>Older than CriticalAgeHours, or there never was a good backup although the script ran.</summary>
    Critical,
    /// <summary>The report exists but cannot be read.</summary>
    Unreadable
}

/// <summary>What the backup script wrote (see Write-BackupStatus in deploy\backup\BackupLib.ps1).</summary>
public class BackupStatusFile
{
    public DateTimeOffset? LastRunUtc { get; set; }
    public bool Ok { get; set; }
    public string? Message { get; set; }
    public DateTimeOffset? LastSuccessUtc { get; set; }
    public string? Set { get; set; }
    public long DatabaseBytes { get; set; }
    public long FilesBytes { get; set; }
    public bool Verified { get; set; }
    public bool OffsiteConfigured { get; set; }
    public bool OffsiteOk { get; set; }
    public int DurationSeconds { get; set; }
    public int Sets { get; set; }
    public int KeepDays { get; set; }
}

public record BackupReport(BackupLevel Level, BackupStatusFile? Status, TimeSpan? Age, string Summary)
{
    /// <summary>Hours since the newest good backup, rounded down.</summary>
    public int? AgeHours => Age is { } a ? (int)a.TotalHours : null;
}

public interface IBackupStatus
{
    Task<BackupReport> GetAsync();
}

public class BackupStatusReader(IOptions<BackupSettings> options, IWebHostEnvironment env, TimeProvider clock) : IBackupStatus
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    public async Task<BackupReport> GetAsync()
    {
        var s = options.Value;
        var path = Path.IsPathRooted(s.StatusFile) ? s.StatusFile : Path.Combine(env.ContentRootPath, s.StatusFile);
        if (!File.Exists(path)) return Evaluate(null, false, clock.GetUtcNow(), s);
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Evaluate(await JsonSerializer.DeserializeAsync<BackupStatusFile>(stream, Json), true, clock.GetUtcNow(), s);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { return Evaluate(null, true, clock.GetUtcNow(), s); }
    }

    /// <summary>The rules, kept apart from the file reading so they can be tested on their own.</summary>
    public static BackupReport Evaluate(BackupStatusFile? status, bool fileExists, DateTimeOffset now, BackupSettings s)
    {
        if (!fileExists) return new BackupReport(BackupLevel.NotSetUp, null, null, "No backup report found. Backups are not set up yet.");
        if (status is null) return new BackupReport(BackupLevel.Unreadable, null, null, "The backup report cannot be read.");

        var age = status.LastSuccessUtc is { } ok ? now - ok : (TimeSpan?)null;
        // A nonsense setting (0, negative, or "critical" lower than "late") falls back to a sensible value instead of raising false alarms.
        var maxHours = s.MaxAgeHours > 0 ? s.MaxAgeHours : 36;
        var criticalHours = s.CriticalAgeHours > maxHours ? s.CriticalAgeHours : maxHours * 2;
        var maxAge = TimeSpan.FromHours(maxHours);
        var critical = TimeSpan.FromHours(criticalHours);
        var why = string.IsNullOrWhiteSpace(status.Message) ? "" : " " + status.Message!.Trim();

        if (age is null)
            return new BackupReport(BackupLevel.Critical, status, null, "The backup script ran, but there has never been a good backup." + (status.Ok ? "" : why));
        if (age > critical)
            return new BackupReport(BackupLevel.Critical, status, age, $"The newest good backup is {(int)age.Value.TotalHours} hours old.{(status.Ok ? "" : " The last run failed:" + why)}");
        if (age > maxAge || !status.Ok)
            return new BackupReport(BackupLevel.Overdue, status, age, status.Ok
                ? $"The newest good backup is {(int)age.Value.TotalHours} hours old."
                : $"The last backup failed:{why}");
        return new BackupReport(BackupLevel.Good, status, age, status.Message ?? "OK");
    }
}

/// <summary>/health: Healthy when the newest good backup is recent. No report yet counts as healthy (the dashboard tells the admin to set backups up).</summary>
public class BackupHealthCheck(IBackupStatus backups) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        var r = await backups.GetAsync();
        return r.Level switch
        {
            BackupLevel.Critical => HealthCheckResult.Unhealthy("backup critical"),
            BackupLevel.Overdue or BackupLevel.Unreadable => HealthCheckResult.Degraded("backup overdue"),
            _ => HealthCheckResult.Healthy()
        };
    }
}

/// <summary>Every few hours: if the backups are overdue, tells the admins (once a day). It never speaks about backups that are not set up at all.</summary>
public class BackupWatchService(IBackupStatus backups, IErrorAlerts alerts, IOptions<BackupSettings> options, ILogger<BackupWatchService> logger) : BackgroundService
{
    public static readonly TimeSpan CheckEvery = TimeSpan.FromHours(3);
    public static readonly TimeSpan AlertEvery = TimeSpan.FromHours(24);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(TimeSpan.FromMinutes(3), stoppingToken); } catch (OperationCanceledException) { return; }
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await CheckOnceAsync(); }
            catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogWarning(ex, "The backup check failed"); }
            try { await Task.Delay(CheckEvery, stoppingToken); } catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>One check. True when an alert was sent.</summary>
    public async Task<bool> CheckOnceAsync()
    {
        if (!options.Value.AlertAdmins) return false;
        var report = await backups.GetAsync();
        if (report.Level is BackupLevel.Good or BackupLevel.NotSetUp) return false;
        logger.LogWarning("Backup problem: {Summary}", report.Summary);
        return await alerts.NotifyAsync("backup-overdue", "Backup problem: no recent good backup",
            [report.Summary, "Look at backup.log in the backup folder, and run Backup-OnlineStore.ps1 by hand. See the Backups section of the deploy guide."], AlertEvery);
    }
}
