using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;
using OnlineStore.Models;
using OnlineStore.Services;
using OnlineStore.Tests.Support;

namespace OnlineStore.Tests;

/// <summary>Admin → Security check.</summary>
public class SecurityCheckTests : IDisposable
{
    private readonly Shop shop = new();
    private readonly PasswordHasher<ApplicationUser> hasher = new();
    public void Dispose() => shop.Dispose();

    private SecurityCheck Check(string environment = "Production", Dictionary<string, string?>? config = null,
        SecuritySettings? security = null, PaymentSettings? payments = null, EmailSettings? email = null, CaptchaSettings? captcha = null,
        AccountSettings? account = null, StoreSettings? store = null, BackupLevel backup = BackupLevel.Good)
    {
        var env = Substitute.For<IHostEnvironment>(); env.EnvironmentName.Returns(environment);
        var backups = Substitute.For<IBackupStatus>();
        backups.GetAsync().Returns(new BackupReport(backup, null, null, "summary"));
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(config ?? new() { ["AllowedHosts"] = "shop.example.com" }).Build();
        return new SecurityCheck(shop.Db, env, cfg, hasher, backups, Options.Create(security ?? new SecuritySettings { ContentSecurityPolicy = "Enforce" }),
            Options.Create(payments ?? new PaymentSettings()), Options.Create(email ?? new EmailSettings { Host = "smtp.example.com" }),
            Options.Create(captcha ?? new CaptchaSettings { SiteKey = "k", SecretKey = "s" }), Options.Create(account ?? new AccountSettings()),
            Options.Create(store ?? new StoreSettings { PublicBaseUrl = "https://shop.example.com" }), Options.Create(new SmsSettings()), shop.L);
    }

    private async Task<ApplicationUser> AdminAsync(string email, string password, bool twoFactor = false)
    {
        var role = await shop.Db.Roles.FirstOrDefaultAsync(r => r.Name == Roles.Admin);
        if (role is null) { role = new IdentityRole { Name = Roles.Admin, NormalizedName = "ADMIN" }; shop.Db.Roles.Add(role); await shop.Db.SaveChangesAsync(); }
        var u = new ApplicationUser { UserName = email, Email = email, NormalizedEmail = email.ToUpperInvariant(), NormalizedUserName = email.ToUpperInvariant(), FullName = "Boss", TwoFactorEnabled = twoFactor };
        u.PasswordHash = hasher.HashPassword(u, password);
        shop.Db.Users.Add(u); await shop.Db.SaveChangesAsync();
        shop.Db.UserRoles.Add(new IdentityUserRole<string> { UserId = u.Id, RoleId = role.Id }); await shop.Db.SaveChangesAsync();
        return u;
    }

    private static SecurityItem Item(List<SecurityItem> items, string key) => items.Single(i => i.Key == key);

    [Fact]
    public async Task A_well_set_up_live_site_has_nothing_to_fix()
    {
        await AdminAsync("boss@example.com", "A-very-Long&Unique-Passw0rd", twoFactor: true);
        var items = await Check().RunAsync(isHttps: true);
        Assert.DoesNotContain(items, i => i.Level == CheckLevel.Bad);
        Assert.DoesNotContain(items, i => i.Level == CheckLevel.Warn);
        Assert.Equal(CheckLevel.Good, Item(items, "weakpw").Level);
    }

    [Fact]
    public async Task An_administrator_with_a_well_known_setup_password_is_red_on_a_live_site_and_yellow_on_a_developer_pc()
    {
        await AdminAsync("admin@x.com", "Admin@12345");
        var live = Item(await Check().RunAsync(true), "weakpw");
        Assert.Equal(CheckLevel.Bad, live.Level);
        Assert.Contains("admin@x.com", live.Detail);
        Assert.Equal(CheckLevel.Warn, Item(await Check("Development").RunAsync(true), "weakpw").Level);
    }

    [Fact]
    public async Task A_demo_account_with_a_setup_password_is_found_even_if_it_is_not_an_administrator()
    {
        var buyer = new ApplicationUser { UserName = "buyer@onlinestore.local", Email = "buyer@onlinestore.local", NormalizedEmail = "BUYER@ONLINESTORE.LOCAL", FullName = "Demo" };
        buyer.PasswordHash = hasher.HashPassword(buyer, "Buyer@12345");
        shop.Db.Users.Add(buyer); await shop.Db.SaveChangesAsync();
        Assert.Equal(CheckLevel.Bad, Item(await Check().RunAsync(true), "weakpw").Level);
    }

    [Fact]
    public async Task No_https_and_development_mode_are_flagged()
    {
        Assert.Equal(CheckLevel.Bad, Item(await Check().RunAsync(false), "https").Level);
        Assert.Equal(CheckLevel.Warn, Item(await Check("Development").RunAsync(false), "https").Level);
        Assert.Equal(CheckLevel.Bad, Item(await Check("Development").RunAsync(true), "env").Level);
        Assert.Equal(CheckLevel.Good, Item(await Check().RunAsync(true), "env").Level);
    }

    [Fact]
    public async Task Content_security_policy_and_allowed_hosts_are_judged()
    {
        Assert.Equal(CheckLevel.Warn, Item(await Check(security: new SecuritySettings { ContentSecurityPolicy = "ReportOnly" }).RunAsync(true), "csp").Level);
        Assert.Equal(CheckLevel.Warn, Item(await Check(security: new SecuritySettings { ContentSecurityPolicy = "Off" }).RunAsync(true), "csp").Level);
        Assert.Equal(CheckLevel.Warn, Item(await Check(config: new() { ["AllowedHosts"] = "*" }).RunAsync(true), "hosts").Level);
        Assert.Equal(CheckLevel.Warn, Item(await Check(store: new StoreSettings()).RunAsync(true), "baseurl").Level);
    }

    [Fact]
    public async Task Payments_with_the_simulator_or_missing_keys_or_the_sandbox_are_red_on_a_live_site()
    {
        var sim = await Check(payments: new PaymentSettings { Khqr = "Simulator" }).RunAsync(true);
        Assert.Equal(CheckLevel.Bad, Item(sim, "gateway").Level);

        var noKeys = await Check(payments: new PaymentSettings { Khqr = "PayWay", Card = "PayWay" }).RunAsync(true);
        Assert.Equal(CheckLevel.Bad, Item(noKeys, "payway").Level);

        var good = new PaymentSettings { Khqr = "PayWay", PayWay = { MerchantId = "m", ApiKey = "super-secret-key", BaseUrl = "https://checkout-sandbox.payway.com.kh" } };
        var sandbox = await Check(payments: good).RunAsync(true);
        Assert.Equal(CheckLevel.Good, Item(sandbox, "payway").Level);
        Assert.Equal(CheckLevel.Bad, Item(sandbox, "paywaysandbox").Level);

        Assert.Equal(CheckLevel.Info, Item(await Check(payments: new PaymentSettings()).RunAsync(true), "gateway").Level);
    }

    [Fact]
    public async Task Two_step_login_and_backups_are_checked()
    {
        await AdminAsync("a@x.com", "Long&Unique-Passw0rd-1", twoFactor: true);
        await AdminAsync("b@x.com", "Long&Unique-Passw0rd-2");
        var items = await Check(backup: BackupLevel.Critical).RunAsync(true);
        Assert.Equal(CheckLevel.Warn, Item(items, "admintf").Level);
        Assert.Contains("1 of 2", Item(items, "admintf").Detail);
        Assert.Equal(CheckLevel.Bad, Item(items, "backup").Level);
        Assert.Equal(CheckLevel.Warn, Item(await Check(backup: BackupLevel.NotSetUp).RunAsync(true), "backup").Level);
        Assert.Equal(CheckLevel.Warn, Item(await Check(account: new AccountSettings { RequireTwoFactorFor = "Seller" }).RunAsync(true), "tfrequired").Level);
    }

    [Fact]
    public async Task The_page_never_shows_a_secret_value()
    {
        var pay = new PaymentSettings { Khqr = "PayWay", PayWay = { MerchantId = "MERCHANT-ID-123", ApiKey = "API-KEY-SECRET-456" } };
        var email = new EmailSettings { Host = "smtp.example.com", UserName = "mailuser", Password = "MAIL-PASSWORD-789" };
        var cfg = new Dictionary<string, string?> { ["AllowedHosts"] = "shop.example.com", ["ConnectionStrings:DefaultConnection"] = "Server=db;Database=x;User Id=sa;Password=SQL-PASSWORD-000;" };
        var items = await Check(payments: pay, email: email, config: cfg).RunAsync(true);
        var all = string.Join("\n", items.Select(i => i.Title + i.Detail + i.Fix));
        foreach (var secret in new[] { "API-KEY-SECRET-456", "MAIL-PASSWORD-789", "SQL-PASSWORD-000", "MERCHANT-ID-123" }) Assert.DoesNotContain(secret, all);
        Assert.Equal(CheckLevel.Warn, Item(items, "db").Level);       // the "sa" login is still noticed
    }
}
