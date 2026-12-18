using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using OnlineStore.Data;
using OnlineStore.Models;
using OnlineStore.Services;
using OnlineStore.Tests.Support;

namespace OnlineStore.Tests;

/// <summary>Health checks for uptime monitors and error alerts to the admins.</summary>
public class MonitoringTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 12, 18, 3, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public void Pass(TimeSpan t) => Now += t;
    }

    private sealed class Rig : IDisposable
    {
        public readonly TestDb Database = new();
        public readonly EmailQueue Email = new();
        public readonly TelegramQueue Telegram = new();
        public readonly Clock Clock = new();
        public readonly MonitoringSettings Settings = new();
        public readonly ErrorAlertService Alerts;

        public Rig()
        {
            using (var db = Database.NewContext())
            {
                db.Roles.AddRange(new IdentityRole { Id = "r-admin", Name = Roles.Admin, NormalizedName = Roles.Admin.ToUpperInvariant() },
                                  new IdentityRole { Id = "r-seller", Name = Roles.Seller, NormalizedName = Roles.Seller.ToUpperInvariant() });
                db.Users.AddRange(
                    new ApplicationUser { Id = "boss", UserName = "boss", Email = "boss@test", FullName = "Boss", TelegramChatId = 777 },
                    new ApplicationUser { Id = "support", UserName = "support", Email = "support@test", FullName = "Support", StaffAreas = StaffArea.Support },
                    new ApplicationUser { Id = "seller", UserName = "seller", Email = "seller@test", FullName = "Seller", TelegramChatId = 888 });
                db.UserRoles.AddRange(new IdentityUserRole<string> { UserId = "boss", RoleId = "r-admin" },
                                      new IdentityUserRole<string> { UserId = "support", RoleId = "r-admin" },
                                      new IdentityUserRole<string> { UserId = "seller", RoleId = "r-seller" });
                db.SaveChanges();
            }
            var services = new ServiceCollection().AddScoped<ApplicationDbContext>(_ => Database.NewContext()).BuildServiceProvider();
            Alerts = new ErrorAlertService(services.GetRequiredService<IServiceScopeFactory>(), Email, Telegram, Options.Create(Settings),
                Options.Create(new StoreSettings { StoreName = "My Shop" }), Clock, NullLogger<ErrorAlertService>.Instance);
        }

        public List<EmailMessage> Mails() => Drain(Email.ReadAllAsync);
        public List<TelegramMessage> Chats() => Drain(Telegram.ReadAllAsync);

        private static List<T> Drain<T>(Func<CancellationToken, IAsyncEnumerable<T>> read)
        {
            var list = new List<T>();
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
            try { foreach (var x in read(cts.Token).ToBlockingEnumerable(cts.Token)) list.Add(x); } catch (OperationCanceledException) { }
            return list;
        }
        public void Dispose() => Database.Dispose();
    }

    /// <summary>A real exception that was thrown (so it has a stack trace), as the crash handler would see it.</summary>
    private static Exception Boom(string message = "secret@customer.com is already used")
    {
        try { throw new InvalidOperationException(message); }
        catch (InvalidOperationException e) { return e; }
    }

    // ------------------------------------------------------------------ alerts

    [Fact]
    public async Task A_crash_is_sent_to_full_admins_only_without_the_error_message_or_query_string()
    {
        using var rig = new Rig();
        Assert.True(await rig.Alerts.ReportAsync(Boom(), "/Checkout/Place?email=a@b.c&token=abc"));

        var mails = rig.Mails();
        Assert.Equal(["boss@test"], mails.Select(m => m.To));                    // not the Support-only admin, not the seller
        Assert.Contains("[My Shop] Error on the site: InvalidOperationException", mails[0].Subject);
        Assert.Contains("/Checkout/Place", mails[0].HtmlBody);
        Assert.DoesNotContain("secret@customer.com", mails[0].HtmlBody);        // messages can hold personal data
        Assert.DoesNotContain("token=abc", mails[0].HtmlBody);
        Assert.DoesNotContain("a@b.c", mails[0].HtmlBody);

        var chats = rig.Chats();
        Assert.Equal([777L], chats.Select(c => c.ChatId));
        Assert.DoesNotContain("secret@customer.com", chats[0].Html);
    }

    [Fact]
    public async Task Extra_alert_addresses_get_it_too_and_nobody_gets_it_twice()
    {
        using var rig = new Rig();
        rig.Settings.AlertEmails = ["dev@test", "BOSS@test", " ", "dev@test"];
        await rig.Alerts.ReportAsync(Boom(), "/x");
        Assert.Equal(["boss@test", "dev@test"], rig.Mails().Select(m => m.To).Order());
    }

    [Fact]
    public async Task The_same_error_is_reported_once_until_the_wait_is_over()
    {
        using var rig = new Rig();
        Assert.True(await rig.Alerts.ReportAsync(Boom(), "/a"));
        Assert.False(await rig.Alerts.ReportAsync(Boom(), "/b"));                // same kind, same place
        rig.Clock.Pass(TimeSpan.FromMinutes(rig.Settings.MinutesBetweenSameAlert + 1));
        Assert.True(await rig.Alerts.ReportAsync(Boom(), "/a"));
    }

    [Fact]
    public async Task At_most_so_many_alerts_per_hour_whatever_the_errors()
    {
        using var rig = new Rig();
        rig.Settings.MaxAlertsPerHour = 2;
        Assert.True(await rig.Alerts.ReportAsync(new ArgumentException("1"), "/1"));
        Assert.True(await rig.Alerts.ReportAsync(new FormatException("2"), "/2"));
        Assert.False(await rig.Alerts.ReportAsync(new KeyNotFoundException("3"), "/3"));
        rig.Clock.Pass(TimeSpan.FromMinutes(61));
        Assert.True(await rig.Alerts.ReportAsync(new KeyNotFoundException("3"), "/3"));
    }

    [Fact]
    public async Task Alerts_can_be_switched_off_and_visitors_closing_the_page_is_not_an_error()
    {
        using var rig = new Rig();
        Assert.False(await rig.Alerts.ReportAsync(new OperationCanceledException(), "/a"));
        Assert.False(await rig.Alerts.ReportAsync(new BadHttpRequestException("bad"), "/a"));
        Assert.False(await rig.Alerts.ReportAsync(new IOException("connection reset"), "/a"));
        Assert.True(await rig.Alerts.ReportAsync(new FileNotFoundException("missing"), "/a"));   // a missing file is our problem
        rig.Settings.ErrorAlerts = false;
        Assert.False(await rig.Alerts.ReportAsync(new ArgumentException("x"), "/b"));
    }

    [Fact]
    public void The_alert_names_the_first_place_in_the_sites_own_code()
    {
        var (kind, place) = ErrorAlertService.Describe(new AggregateException(Boom()));
        Assert.Equal("InvalidOperationException", kind);                         // the real cause, not the wrapper
        Assert.Contains("MonitoringTests", place);
    }

    // ------------------------------------------------------------------ health checks

    [Theory]
    [InlineData(5000, 1024, HealthStatus.Healthy)]
    [InlineData(1024, 1024, HealthStatus.Healthy)]
    [InlineData(800, 1024, HealthStatus.Degraded)]
    [InlineData(341, 1024, HealthStatus.Degraded)]
    [InlineData(300, 1024, HealthStatus.Unhealthy)]
    public void Free_disk_space_decides_the_status(long freeMb, long minMb, HealthStatus expected) =>
        Assert.Equal(expected, DiskSpaceHealthCheck.Evaluate(freeMb, minMb).Status);

    [Fact]
    public async Task The_database_check_is_healthy_when_the_database_answers()
    {
        using var db = new TestDb();
        var services = new ServiceCollection().AddScoped<ApplicationDbContext>(_ => db.NewContext()).BuildServiceProvider();
        var result = await new DatabaseHealthCheck(services.GetRequiredService<IServiceScopeFactory>()).CheckHealthAsync(new HealthCheckContext());
        Assert.Equal(HealthStatus.Healthy, result.Status);
    }

    private sealed class FailingCheck : IHealthCheck
    {
        public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default) =>
            Task.FromResult(HealthCheckResult.Unhealthy("Server=db01;Password=hunter2 refused"));
    }

    [Fact]
    public async Task Health_page_is_503_when_something_is_down_and_never_shows_details()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddHealthChecks().AddCheck<FailingCheck>("database").AddCheck("disk", () => HealthCheckResult.Healthy());
        await using var app = builder.Build();
        app.MapHealthChecks("/health", new HealthCheckOptions { ResponseWriter = HealthEndpoints.Write });
        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false, ResponseWriter = HealthEndpoints.Write });
        await app.StartAsync();
        var client = app.GetTestClient();

        var down = await client.GetAsync("/health");
        Assert.Equal(System.Net.HttpStatusCode.ServiceUnavailable, down.StatusCode);
        var body = await down.Content.ReadAsStringAsync();
        Assert.Contains("\"status\":\"Unhealthy\"", body);
        Assert.Contains("\"database\":\"Unhealthy\"", body);
        Assert.Contains("\"disk\":\"Healthy\"", body);
        Assert.DoesNotContain("hunter2", body);
        Assert.DoesNotContain("db01", body);

        var live = await client.GetAsync("/health/live");                         // answers even though the database check fails
        Assert.Equal(System.Net.HttpStatusCode.OK, live.StatusCode);
    }

    [Fact]
    public async Task A_low_disk_is_reported_but_still_answers_200_so_monitors_do_not_page_at_night()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddHealthChecks().AddCheck("disk", () => HealthCheckResult.Degraded("low"));
        await using var app = builder.Build();
        app.MapHealthChecks("/health", new HealthCheckOptions { ResponseWriter = HealthEndpoints.Write });
        await app.StartAsync();
        var res = await app.GetTestClient().GetAsync("/health");
        Assert.Equal(System.Net.HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("\"status\":\"Degraded\"", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_crashing_page_still_shows_the_normal_error_page_and_the_admins_are_told()
    {
        var alerts = NSubstitute.Substitute.For<IErrorAlerts>();
        var told = new TaskCompletionSource<string>();
        alerts.ReportAsync(Arg.Any<Exception>(), Arg.Any<string>()).Returns(ci => { told.TrySetResult(ci.ArgAt<string>(1)); return Task.FromResult(true); });
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(alerts);
        builder.Services.AddExceptionHandler<ErrorAlertHandler>();
        await using var app = builder.Build();
        app.UseExceptionHandler("/error");                                      // as in Program.cs
        app.MapGet("/boom", (HttpContext _) => { throw new InvalidOperationException("db is down"); });
        app.MapGet("/error", () => Results.Text("Sorry, something went wrong", "text/plain"));
        await app.StartAsync();

        var res = await app.GetTestClient().GetAsync("/boom");
        Assert.Contains("Sorry, something went wrong", await res.Content.ReadAsStringAsync());
        Assert.Equal("/boom", await told.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }
}
