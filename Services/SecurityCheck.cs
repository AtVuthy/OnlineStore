using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using OnlineStore.Data;
using OnlineStore.Localization;
using OnlineStore.Models;

namespace OnlineStore.Services;

public enum CheckLevel { Good, Warn, Bad, Info }

/// <summary>One line of Admin → Security check. <see cref="Fix"/> says what to do (empty when all is well).</summary>
public record SecurityItem(string Group, string Key, CheckLevel Level, string Title, string Detail, string? Fix = null);

public interface ISecurityCheck
{
    /// <summary><paramref name="isHttps"/>: is the admin looking at the site over HTTPS right now.</summary>
    Task<List<SecurityItem>> RunAsync(bool isHttps);
}

/// <summary>
/// Reads the settings and data of the running site and says what is safe, what should improve and what must be fixed before going live.
/// It changes nothing and never shows a secret value (only "set" or "not set").
/// </summary>
public class SecurityCheck(
    ApplicationDbContext db, IHostEnvironment env, IConfiguration config, IPasswordHasher<ApplicationUser> hasher, IBackupStatus backups,
    IOptions<SecuritySettings> security, IOptions<PaymentSettings> payments, IOptions<EmailSettings> email, IOptions<CaptchaSettings> captcha,
    IOptions<AccountSettings> account, IOptions<StoreSettings> store, IOptions<SmsSettings> sms, IStringLocalizer<SharedResource> L) : ISecurityCheck
{
    private const string Connection = "Connection", Accounts = "Accounts", Payment = "Payments", Services = "Services", Mode = "Mode";
    private readonly List<SecurityItem> items = [];
    private bool Live => !env.IsDevelopment();

    private void Add(string group, string key, CheckLevel level, string title, string detail, string? fix = null) =>
        items.Add(new SecurityItem(group, key, level, title, detail, fix));

    /// <summary>Red on a live server, yellow on a developer PC (where it is expected).</summary>
    private CheckLevel Strict => Live ? CheckLevel.Bad : CheckLevel.Warn;

    public async Task<List<SecurityItem>> RunAsync(bool isHttps)
    {
        items.Clear();
        EnvironmentChecks();
        ConnectionChecks(isHttps);
        await AccountChecksAsync();
        PaymentChecks();
        await ServiceChecksAsync();
        return [.. items];
    }

    // ------------------------------------------------------------------ mode

    private void EnvironmentChecks()
    {
        if (env.IsDevelopment())
            Add(Mode, "env", CheckLevel.Bad, L["Running in Development mode"], L["Detailed error pages and demo settings are on. This is fine on your own PC but never on a live site."],
                L["Set ASPNETCORE_ENVIRONMENT to Production on the server."]);
        else Add(Mode, "env", CheckLevel.Good, L["Running in Production mode"], L["Visitors see a plain error page, not technical details."]);

        var seed = config.GetSection("Seed");
        if (Live && SeedPolicy.SampleData(false, seed))
            Add(Mode, "sample", CheckLevel.Warn, L["Demo shops and products are switched on"], L["Seed:SampleData is true, so sample sellers, products and a demo buyer exist."],
                L["Set \"Seed\": { \"SampleData\": false } and remove the demo accounts and products."]);
        else if (!Live) Add(Mode, "sample", CheckLevel.Info, L["Demo shops and products are switched on (development)"], L["Normal on a developer PC. On a live server they are off unless Seed:SampleData is true."]);
        else Add(Mode, "sample", CheckLevel.Good, L["No demo shops are created"], L["Sample data is off on this server."]);
    }

    // ------------------------------------------------------------------ connection

    private void ConnectionChecks(bool isHttps)
    {
        Add(Connection, "https", isHttps ? CheckLevel.Good : Strict, isHttps ? L["This page was opened over HTTPS"] : L["This page was opened without HTTPS"],
            isHttps ? L["Passwords and orders travel encrypted."] : L["Anything typed on the site, including passwords, can be read on the way."],
            isHttps ? null : L["Install a certificate and open the site with https:// (the guide in deploy/ explains how)."]);

        var s = security.Value;
        if (s.HstsDays > 0 && Live) Add(Connection, "hsts", CheckLevel.Good, L["Browsers remember to use HTTPS (HSTS)"], L["Switched on for {0} days.", s.HstsDays]);
        else Add(Connection, "hsts", Live ? CheckLevel.Warn : CheckLevel.Info, L["HSTS is not sent"], Live ? L["HSTS is off (Security:HstsDays is 0)."] : L["HSTS is only sent in Production."],
            Live ? L["Set Security:HstsDays to 365 once HTTPS works everywhere."] : null);

        switch (s.ContentSecurityPolicy?.Trim().ToLowerInvariant())
        {
            case "enforce": Add(Connection, "csp", CheckLevel.Good, L["Content Security Policy is enforced"], L["Browsers block scripts and frames from places that are not ours."]); break;
            case "off": Add(Connection, "csp", CheckLevel.Warn, L["Content Security Policy is off"], L["Only the small always-on policy is used."], L["Set Security:ContentSecurityPolicy to ReportOnly, then Enforce."]); break;
            default: Add(Connection, "csp", CheckLevel.Warn, L["Content Security Policy only reports"], L["Browsers report what it would block but block nothing yet."], L["After a week with no unexpected reports in the log, set Security:ContentSecurityPolicy to Enforce."]); break;
        }

        var hosts = config["AllowedHosts"];
        if (string.IsNullOrWhiteSpace(hosts) || hosts.Trim() == "*")
            Add(Connection, "hosts", Live ? CheckLevel.Warn : CheckLevel.Info, L["The site answers to any web address"], L["AllowedHosts is \"*\"."], Live ? L["Set AllowedHosts to your own address, e.g. shop.example.com."] : null);
        else Add(Connection, "hosts", CheckLevel.Good, L["The site answers only to its own addresses"], L["AllowedHosts is set."]);

        var url = store.Value.PublicBaseUrl?.Trim();
        if (string.IsNullOrEmpty(url)) Add(Connection, "baseurl", Live ? CheckLevel.Warn : CheckLevel.Info, L["The public web address is not set"], L["Links in e-mails and the sitemap use whatever address the visitor typed."], Live ? L["Set Store:PublicBaseUrl to https://your-site."] : null);
        else if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) Add(Connection, "baseurl", Live ? CheckLevel.Warn : CheckLevel.Info, L["The public web address is not HTTPS"], L["Store:PublicBaseUrl starts with http://."], Live ? L["Use an https:// address."] : null);
        else Add(Connection, "baseurl", CheckLevel.Good, L["The public web address is set (HTTPS)"], L["E-mail links point to the right place."]);

        var rate = config.GetSection("RateLimits").Get<RateLimitSettings>() ?? new RateLimitSettings();
        Add(Connection, "ratelimit", rate.Enabled ? CheckLevel.Good : CheckLevel.Bad, rate.Enabled ? L["Rate limits are on"] : L["Rate limits are off"],
            rate.Enabled ? L["Password guessing, sign-up bots and form spam are slowed down."] : L["Nothing stops someone from trying thousands of passwords or coupon codes."],
            rate.Enabled ? null : L["Set RateLimits:Enabled to true."]);
    }

    // ------------------------------------------------------------------ accounts

    private async Task AccountChecksAsync()
    {
        // Accounts that are checked against the well-known development passwords: every administrator and the demo accounts.
        var seed = config.GetSection("Seed");
        var demoEmails = new[] { seed["AdminEmail"] ?? "admin@onlinestore.local", seed["SellerEmail"] ?? "seller@onlinestore.local", seed["BuyerEmail"] ?? "buyer@onlinestore.local" }
            .Select(e => e.ToUpperInvariant()).ToList();
        var adminRoleId = await db.Roles.Where(r => r.Name == Roles.Admin).Select(r => r.Id).FirstOrDefaultAsync();
        var admins = adminRoleId is null ? [] : await db.Users.AsNoTracking().Where(u => db.UserRoles.Any(ur => ur.UserId == u.Id && ur.RoleId == adminRoleId)).ToListAsync();
        var demo = await db.Users.AsNoTracking().Where(u => u.NormalizedEmail != null && demoEmails.Contains(u.NormalizedEmail)).ToListAsync();
        var weak = new List<string>();
        foreach (var u in admins.Concat(demo).DistinctBy(u => u.Id))
        {
            if (string.IsNullOrEmpty(u.PasswordHash)) continue;
            foreach (var pw in SeedPolicy.KnownPasswords)
                if (hasher.VerifyHashedPassword(u, u.PasswordHash, pw) != PasswordVerificationResult.Failed) { weak.Add(u.Email ?? u.UserName ?? u.Id); break; }
        }
        if (weak.Count == 0) Add(Accounts, "weakpw", CheckLevel.Good, L["No account uses a well-known password"], L["Administrators and demo accounts were checked against the passwords from the setup files."]);
        else Add(Accounts, "weakpw", Strict, L["{0} account(s) still use a well-known password", weak.Count], string.Join(", ", weak),
            L["Change these passwords now (or delete the demo accounts). Anyone who has read the setup files can sign in."]);

        var tfRoles = account.Value.TwoFactorRoles;
        if (tfRoles.Contains(Roles.Admin, StringComparer.OrdinalIgnoreCase)) Add(Accounts, "tfrequired", CheckLevel.Good, L["Two-step login is required for administrators"], L["Account:RequireTwoFactorFor includes Admin."]);
        else Add(Accounts, "tfrequired", CheckLevel.Warn, L["Two-step login is not required for administrators"], L["Account:RequireTwoFactorFor does not include Admin."], L["Set Account:RequireTwoFactorFor to \"Admin,Seller\"."]);

        var withTf = admins.Count(a => a.TwoFactorEnabled);
        if (admins.Count == 0) Add(Accounts, "admintf", CheckLevel.Info, L["No administrator found"], L["No user has the Admin role."]);
        else if (withTf == admins.Count) Add(Accounts, "admintf", CheckLevel.Good, L["All administrators use two-step login"], L["{0} of {0} administrators.", admins.Count]);
        else Add(Accounts, "admintf", Live ? CheckLevel.Warn : CheckLevel.Info, L["Not every administrator uses two-step login"], L["{0} of {1} administrators have it on.", withTf, admins.Count],
            L["Open Account → Two-step login for each administrator."]);

        if (captcha.Value.Enabled) Add(Accounts, "captcha", CheckLevel.Good, L["The captcha is on"], L["The sign-in form asks for it after repeated wrong passwords."]);
        else Add(Accounts, "captcha", Live ? CheckLevel.Warn : CheckLevel.Info, L["The captcha is off"], L["Captcha:SiteKey and SecretKey are empty."], Live ? L["Create free Cloudflare Turnstile keys and set Captcha:SiteKey and Captcha:SecretKey."] : null);

        if (Live && (account.Value.Google.IsSimulator || account.Value.Facebook.IsSimulator))
            Add(Accounts, "social", CheckLevel.Bad, L["Google/Facebook sign-in is the test simulator"], L["Anyone can sign in through the test page."], L["Put your real ClientId and ClientSecret, or leave them empty."]);

        var now = DateTimeOffset.UtcNow;
        var locked = (await db.Users.AsNoTracking().Where(u => u.LockoutEnd != null).Select(u => u.LockoutEnd).ToListAsync()).Count(e => e > now);   // compared here: SQLite (tests) cannot compare dates with offsets
        var failing = await db.Users.CountAsync(u => u.AccessFailedCount > 0);
        Add(Accounts, "lockouts", locked > 0 ? CheckLevel.Warn : CheckLevel.Good, locked > 0 ? L["{0} account(s) are locked after wrong passwords", locked] : L["No account is locked out"],
            L["{0} account(s) have recent wrong-password attempts.", failing], locked > 0 ? L["Look at the Activity log: someone may be guessing passwords."] : null);
    }

    // ------------------------------------------------------------------ payments

    private void PaymentChecks()
    {
        var p = payments.Value;
        var gateways = new[] { p.Card, p.Khqr }.Where(g => !string.IsNullOrWhiteSpace(g)).Select(g => g.Trim()).ToList();
        bool Uses(string g) => gateways.Contains(g, StringComparer.OrdinalIgnoreCase);

        if (gateways.Count == 0) Add(Payment, "gateway", CheckLevel.Info, L["Online payments are off"], L["Card and KHQR are not offered (Payments:Card and Payments:Khqr are empty)."]);
        else if (Uses("Simulator")) Add(Payment, "gateway", Strict, L["Payments use the test simulator"], L["The simulator approves payments without money."], L["Set Payments:Khqr and Payments:Card to PayWay or Bakong."]);
        else Add(Payment, "gateway", CheckLevel.Good, L["Payments use a real gateway"], string.Join(", ", gateways.Distinct(StringComparer.OrdinalIgnoreCase)));

        if (p.AllowSimulatorOutsideDevelopment && Live)
            Add(Payment, "simoutside", CheckLevel.Bad, L["The simulator is allowed on a live server"], L["Payments:AllowSimulatorOutsideDevelopment is true."], L["Set it to false."]);
        if (Uses("Simulator") && p.SimulatorSecret == "change-me-simulator-secret" && Live)
            Add(Payment, "simsecret", CheckLevel.Warn, L["The simulator uses its default secret"], L["Payments:SimulatorSecret was not changed."], L["Change it, or stop using the simulator."]);

        if (Uses("PayWay"))
        {
            var ok = !string.IsNullOrWhiteSpace(p.PayWay.MerchantId) && !string.IsNullOrWhiteSpace(p.PayWay.ApiKey);
            Add(Payment, "payway", ok ? CheckLevel.Good : CheckLevel.Bad, ok ? L["ABA PayWay keys are set"] : L["ABA PayWay keys are missing"], ok ? L["MerchantId and ApiKey are set."] : L["Buyers cannot pay until MerchantId and ApiKey are set."],
                ok ? null : L["Fill Payments:PayWay:MerchantId and ApiKey."]);
            if (ok && Live && p.PayWay.BaseUrl.Contains("sandbox", StringComparison.OrdinalIgnoreCase))
                Add(Payment, "paywaysandbox", CheckLevel.Bad, L["PayWay points to the sandbox"], L["Test payments, no real money."], L["Set Payments:PayWay:BaseUrl to https://checkout.payway.com.kh."]);
        }
        if (Uses("Bakong"))
        {
            var ok = !string.IsNullOrWhiteSpace(p.Bakong.AccountId) && !string.IsNullOrWhiteSpace(p.Bakong.Token);
            Add(Payment, "bakong", ok ? CheckLevel.Good : CheckLevel.Bad, ok ? L["Bakong KHQR account and token are set"] : L["Bakong KHQR account or token is missing"], ok ? L["AccountId and Token are set."] : L["Payments cannot be confirmed."],
                ok ? null : L["Fill Payments:Bakong:AccountId and Token."]);
        }
    }

    // ------------------------------------------------------------------ services

    private async Task ServiceChecksAsync()
    {
        var e = email.Value;
        if (!string.IsNullOrWhiteSpace(e.Host)) Add(Services, "email", CheckLevel.Good, L["E-mail sending is set up"], L["Password resets and order e-mails can be sent."]);
        else if (!string.IsNullOrWhiteSpace(e.PickupDirectory)) Add(Services, "email", Live ? CheckLevel.Warn : CheckLevel.Info, L["E-mails are written to a folder, not sent"], L["Email:PickupDirectory is set."], Live ? L["Set Email:Host, Port, UserName and Password."] : null);
        else Add(Services, "email", Live ? CheckLevel.Warn : CheckLevel.Info, L["E-mail sending is not set up"], L["Nobody can reset a password or confirm an address."], Live ? L["Set Email:Host, Port, UserName and Password."] : null);

        var provider = sms.Value.Provider?.Trim() ?? "";
        if (provider.Equals("Simulator", StringComparison.OrdinalIgnoreCase) && Live)
            Add(Services, "sms", CheckLevel.Warn, L["SMS codes are written to a folder, not sent"], L["Sms:Provider is Simulator."], L["Choose a real SMS provider or leave Sms:Provider empty."]);

        var cs = config.GetConnectionString("DefaultConnection") ?? "";
        if (cs.Contains("(localdb)", StringComparison.OrdinalIgnoreCase) && Live)
            Add(Services, "db", CheckLevel.Warn, L["The database is LocalDB"], L["LocalDB is meant for development PCs."], L["Use a full SQL Server and its own login."]);
        else if (System.Text.RegularExpressions.Regex.IsMatch(cs, @"(user id|uid)\s*=\s*sa\s*(;|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            Add(Services, "db", CheckLevel.Warn, L["The site connects to the database as \"sa\""], L["The all-powerful SQL account is used by the website."], L["Create a SQL login that can use only this database."]);
        else Add(Services, "db", CheckLevel.Good, L["The database login is not \"sa\""], L["Nothing to change."]);

        var b = await backups.GetAsync();
        var (lvl, title) = b.Level switch
        {
            BackupLevel.Good => (CheckLevel.Good, L["Backups are running"]),
            BackupLevel.NotSetUp => (Live ? CheckLevel.Warn : CheckLevel.Info, L["Backups are not set up"]),
            BackupLevel.Overdue => (CheckLevel.Warn, L["The latest backup is too old"]),
            _ => (CheckLevel.Bad, L["Backups are failing or unreadable"])
        };
        Add(Services, "backup", lvl, title, b.Summary, lvl is CheckLevel.Good or CheckLevel.Info ? null : L["See deploy/backup: run the backup script and check the scheduled task."]);
    }
}
