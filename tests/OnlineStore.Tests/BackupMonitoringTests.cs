using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using OnlineStore.Services;

namespace OnlineStore.Tests;

/// <summary>What the website does with the report the backup script writes: dashboard, /health and the overdue alert.</summary>
public class BackupMonitoringTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
    private static readonly BackupSettings Rules = new();   // 36 h late, 72 h critical

    private static BackupStatusFile Status(double hoursAgo, bool ok = true, string? message = "OK") => new()
    {
        LastRunUtc = Now.AddHours(-hoursAgo), Ok = ok, Message = message, LastSuccessUtc = Now.AddHours(-hoursAgo), Set = "2026-12-22_023000",
        DatabaseBytes = 5_000_000, FilesBytes = 2_000_000, Verified = true, OffsiteConfigured = true, OffsiteOk = true, Sets = 5
    };

    // ------------------------------------------------------------------ the rules

    [Theory]
    [InlineData(1, BackupLevel.Good)]
    [InlineData(24, BackupLevel.Good)]
    [InlineData(36, BackupLevel.Good)]             // exactly at the limit is still fine
    [InlineData(37, BackupLevel.Overdue)]
    [InlineData(72, BackupLevel.Overdue)]
    [InlineData(73, BackupLevel.Critical)]
    [InlineData(500, BackupLevel.Critical)]
    public void The_age_of_the_newest_good_backup_decides_the_level(double hours, BackupLevel expected) =>
        Assert.Equal(expected, BackupStatusReader.Evaluate(Status(hours), true, Now, Rules).Level);

    [Fact]
    public void No_report_means_backups_are_not_set_up_which_is_not_an_alarm_by_itself()
    {
        var r = BackupStatusReader.Evaluate(null, fileExists: false, Now, Rules);
        Assert.Equal(BackupLevel.NotSetUp, r.Level);
        Assert.Null(r.Age);
    }

    [Fact]
    public void A_report_that_cannot_be_read_is_reported_as_such()
        => Assert.Equal(BackupLevel.Unreadable, BackupStatusReader.Evaluate(null, fileExists: true, Now, Rules).Level);

    [Fact]
    public void A_failed_last_run_is_overdue_even_if_the_previous_backup_is_fresh_and_says_why()
    {
        var status = Status(10); status.Ok = false; status.LastRunUtc = Now.AddHours(-1); status.Message = "Access is denied.";
        var r = BackupStatusReader.Evaluate(status, true, Now, Rules);
        Assert.Equal(BackupLevel.Overdue, r.Level);
        Assert.Contains("Access is denied", r.Summary);
        Assert.Equal(10, r.AgeHours);                                   // the age is that of the last GOOD backup
    }

    [Fact]
    public void A_script_that_ran_but_never_made_a_good_backup_is_critical()
    {
        var r = BackupStatusReader.Evaluate(new BackupStatusFile { LastRunUtc = Now.AddHours(-2), Ok = false, Message = "disk full" }, true, Now, Rules);
        Assert.Equal(BackupLevel.Critical, r.Level);
        Assert.Contains("never", r.Summary);
        Assert.Contains("disk full", r.Summary);
    }

    [Fact]
    public void The_limits_can_be_changed_and_nonsense_limits_cannot_make_everything_critical()
    {
        Assert.Equal(BackupLevel.Good, BackupStatusReader.Evaluate(Status(40), true, Now, new BackupSettings { MaxAgeHours = 48 }).Level);
        // 0 or negative settings fall back to the defaults (36 and 72 hours): they cannot flag a fresh backup
        Assert.Equal(BackupLevel.Good, BackupStatusReader.Evaluate(Status(2), true, Now, new BackupSettings { MaxAgeHours = 0, CriticalAgeHours = -5 }).Level);
        Assert.Equal(BackupLevel.Overdue, BackupStatusReader.Evaluate(Status(40), true, Now, new BackupSettings { MaxAgeHours = 0, CriticalAgeHours = -5 }).Level);
        // "critical" lower than "late" would make no sense: it becomes twice the late limit
        Assert.Equal(BackupLevel.Overdue, BackupStatusReader.Evaluate(Status(60), true, Now, new BackupSettings { MaxAgeHours = 48, CriticalAgeHours = 24 }).Level);
        Assert.Equal(BackupLevel.Critical, BackupStatusReader.Evaluate(Status(100), true, Now, new BackupSettings { MaxAgeHours = 48, CriticalAgeHours = 24 }).Level);
    }

    // ------------------------------------------------------------------ reading the real file

    private static BackupStatusReader Reader(string root, string file = "App_Data/backup-status.json")
    {
        var env = Substitute.For<IWebHostEnvironment>(); env.ContentRootPath.Returns(root);
        var clock = Substitute.For<TimeProvider>(); clock.GetUtcNow().Returns(Now);
        return new BackupStatusReader(Options.Create(new BackupSettings { StatusFile = file }), env, clock);
    }

    private static string NewSite()
    {
        var root = Path.Combine(Path.GetTempPath(), "os-bk-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "App_Data"));
        return root;
    }

    [Fact]
    public async Task The_site_reads_exactly_what_the_PowerShell_script_writes()
    {
        var root = NewSite();
        try
        {
            // The exact text Write-BackupStatus (deploy/backup/BackupLib.ps1) wrote when this test was made.
            File.WriteAllText(Path.Combine(root, "App_Data", "backup-status.json"), """
            {
              "schema": 1,
              "lastRunUtc": "2026-12-22T02:30:41.0000000Z",
              "ok": true,
              "message": "OK",
              "lastSuccessUtc": "2026-12-22T02:30:41.0000000Z",
              "set": "2026-12-22_023041",
              "databaseBytes": 5242880,
              "filesBytes": 1048576,
              "verified": true,
              "offsiteConfigured": true,
              "offsiteOk": true,
              "durationSeconds": 41,
              "sets": 7,
              "keepDays": 14,
              "host": "vm"
            }
            """);
            var r = await Reader(root).GetAsync();
            Assert.Equal(BackupLevel.Good, r.Level);
            Assert.Equal(9, r.AgeHours);                                  // 02:30 -> 12:00
            Assert.Equal(5242880, r.Status!.DatabaseBytes);
            Assert.Equal("2026-12-22_023041", r.Status.Set);
            Assert.True(r.Status.OffsiteOk);
            Assert.Equal(7, r.Status.Sets);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task A_missing_or_damaged_file_does_not_crash_the_site()
    {
        var root = NewSite();
        try
        {
            Assert.Equal(BackupLevel.NotSetUp, (await Reader(root).GetAsync()).Level);
            File.WriteAllText(Path.Combine(root, "App_Data", "backup-status.json"), "{ not json");
            Assert.Equal(BackupLevel.Unreadable, (await Reader(root).GetAsync()).Level);
            File.WriteAllText(Path.Combine(root, "App_Data", "backup-status.json"), "");
            Assert.Equal(BackupLevel.Unreadable, (await Reader(root).GetAsync()).Level);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task The_file_can_be_read_while_the_script_has_it_open_and_a_full_path_works_too()
    {
        var root = NewSite(); var other = NewSite();
        try
        {
            var file = Path.Combine(other, "App_Data", "status.json");
            await File.WriteAllTextAsync(file, """{ "ok": true, "lastSuccessUtc": "2026-12-22T11:00:00Z" }""");
            using var openForWriting = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
            Assert.Equal(BackupLevel.Good, (await Reader(root, file).GetAsync()).Level);        // an absolute path is used as it is
        }
        finally { Directory.Delete(root, true); Directory.Delete(other, true); }
    }

    // ------------------------------------------------------------------ /health and the alert

    private sealed class FixedStatus(BackupReport report) : IBackupStatus { public Task<BackupReport> GetAsync() => Task.FromResult(report); }
    private static BackupReport Report(BackupLevel level) => new(level, Status(1), TimeSpan.FromHours(1), "summary");

    [Theory]
    [InlineData(BackupLevel.Good, HealthStatus.Healthy)]
    [InlineData(BackupLevel.NotSetUp, HealthStatus.Healthy)]      // no noise on a shop that has not set backups up (the dashboard nags instead)
    [InlineData(BackupLevel.Overdue, HealthStatus.Degraded)]      // still HTTP 200: an uptime service does not page at night
    [InlineData(BackupLevel.Unreadable, HealthStatus.Degraded)]
    [InlineData(BackupLevel.Critical, HealthStatus.Unhealthy)]
    public async Task Health_follows_the_backup_level(BackupLevel level, HealthStatus expected) =>
        Assert.Equal(expected, (await new BackupHealthCheck(new FixedStatus(Report(level))).CheckHealthAsync(new HealthCheckContext())).Status);

    private static BackupWatchService Watcher(BackupLevel level, IErrorAlerts alerts, bool alertAdmins = true) =>
        new(new FixedStatus(Report(level)), alerts, Options.Create(new BackupSettings { AlertAdmins = alertAdmins }), NullLogger<BackupWatchService>.Instance);

    [Theory]
    [InlineData(BackupLevel.Overdue, true)]
    [InlineData(BackupLevel.Critical, true)]
    [InlineData(BackupLevel.Unreadable, true)]
    [InlineData(BackupLevel.Good, false)]
    [InlineData(BackupLevel.NotSetUp, false)]
    public async Task Only_real_backup_problems_are_sent_to_the_admins(BackupLevel level, bool alerts)
    {
        var sender = Substitute.For<IErrorAlerts>();
        sender.NotifyAsync(default!, default!, default!, default).ReturnsForAnyArgs(true);
        Assert.Equal(alerts, await Watcher(level, sender).CheckOnceAsync());
        if (alerts) await sender.Received(1).NotifyAsync("backup-overdue", Arg.Is<string>(t => t.Contains("Backup problem")), Arg.Any<IReadOnlyList<string>>(), BackupWatchService.AlertEvery);
        else await sender.DidNotReceiveWithAnyArgs().NotifyAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task Alerts_can_be_switched_off()
    {
        var sender = Substitute.For<IErrorAlerts>();
        Assert.False(await Watcher(BackupLevel.Critical, sender, alertAdmins: false).CheckOnceAsync());
        await sender.DidNotReceiveWithAnyArgs().NotifyAsync(default!, default!, default!, default);
    }
}
