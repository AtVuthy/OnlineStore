using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Data;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Services;
using OnlineStore.Services.Payments;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");
builder.Services.AddDbContext<ApplicationDbContext>(options => options.UseSqlServer(connectionString));
builder.Services.AddDatabaseDeveloperPageExceptionFilter();

// Keep the login/anti-forgery encryption keys on disk so users stay signed in
// when IIS recycles the app pool or the server restarts.
var keysPath = builder.Configuration["DataProtection:KeysPath"]
    ?? Path.Combine(builder.Environment.ContentRootPath, "App_Data", "keys");
Directory.CreateDirectory(keysPath);
builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(keysPath))
    .SetApplicationName("OnlineStore");

// Password-reset links work for 2 hours; the in-memory cache limits reset e-mails per address.
builder.Services.Configure<DataProtectionTokenProviderOptions>(o => o.TokenLifespan = TimeSpan.FromHours(2));
// Locked or removed accounts (and team changes) are signed out within a few minutes instead of 30.
builder.Services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.FromMinutes(5));
builder.Services.AddMemoryCache();
builder.Services.AddScoped<OnlineStore.Services.IVoiceStorage, OnlineStore.Services.VoiceStorage>();
// E-mail confirmation, two-step login and Google / Facebook login (the "Account" section).
var accountSettings = builder.Configuration.GetSection("Account").Get<AccountSettings>() ?? new AccountSettings();
var emailSettings = builder.Configuration.GetSection("Email").Get<EmailSettings>() ?? new EmailSettings();
builder.Services.Configure<AccountSettings>(builder.Configuration.GetSection("Account"));
builder.Services.AddSingleton<OAuthSimulator>();
builder.Services.AddIdentity<ApplicationUser, IdentityRole>(options =>
    {
        options.SignIn.RequireConfirmedEmail = AccountSecurity.ConfirmationActive(accountSettings, emailSettings);
        options.Tokens.EmailConfirmationTokenProvider = "ConfirmEmail";
        options.Password.RequiredLength = 8;
        options.Password.RequireDigit = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireNonAlphanumeric = false;
        // Accounts made with a phone number have no e-mail: EmailOrPhoneValidator keeps e-mails unique instead.
        options.User.RequireUniqueEmail = false;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    })
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddErrorDescriber<LocalizedIdentityErrorDescriber>()
    .AddDefaultTokenProviders()
    .AddTokenProvider<ConfirmEmailTokenProvider<ApplicationUser>>("ConfirmEmail")
    .AddClaimsPrincipalFactory<AppClaimsPrincipalFactory>()
    .AddUserValidator<EmailOrPhoneValidator>();

// Google / Facebook buttons appear only when their keys are set. "Simulator" works in Development only.
var authBuilder = builder.Services.AddAuthentication();
bool UseProvider(ExternalProvider p, string name)
{
    if (string.IsNullOrWhiteSpace(p.ClientId)) return false;
    if (p.IsSimulator && !builder.Environment.IsDevelopment())
    {
        Console.WriteLine($"warn: Account:{name}:ClientId is \"Simulator\", which only works in Development. {name} login is off.");
        return false;
    }
    return p.IsSimulator || !string.IsNullOrWhiteSpace(p.ClientSecret);
}
if (UseProvider(accountSettings.Google, AccountSecurity.Google))
    authBuilder.AddGoogle(o =>
    {
        o.ClientId = accountSettings.Google.ClientId;
        o.ClientSecret = accountSettings.Google.IsSimulator ? "simulator" : accountSettings.Google.ClientSecret;
        o.SignInScheme = IdentityConstants.ExternalScheme;
        ExternalFailure(o.Events);
        if (accountSettings.Google.IsSimulator)
        {
            o.AuthorizationEndpoint = OAuthSimulator.Host + "/google/authorize";
            o.Events.OnRedirectToAuthorizationEndpoint = ctx =>
            {
                ctx.Response.Redirect(ctx.RedirectUri.Replace(OAuthSimulator.Host + "/google/authorize", "/dev/oauth/authorize/Google"));
                return Task.CompletedTask;
            };
            o.TokenEndpoint = OAuthSimulator.Host + "/google/token";
            o.UserInformationEndpoint = OAuthSimulator.Host + "/google/userinfo";
        }
    });
if (UseProvider(accountSettings.Facebook, AccountSecurity.Facebook))
    authBuilder.AddFacebook(o =>
    {
        o.AppId = accountSettings.Facebook.ClientId;
        o.AppSecret = accountSettings.Facebook.IsSimulator ? "simulator" : accountSettings.Facebook.ClientSecret;
        o.SignInScheme = IdentityConstants.ExternalScheme;
        ExternalFailure(o.Events);
        if (accountSettings.Facebook.IsSimulator)
        {
            o.AuthorizationEndpoint = OAuthSimulator.Host + "/facebook/authorize";
            o.Events.OnRedirectToAuthorizationEndpoint = ctx =>
            {
                ctx.Response.Redirect(ctx.RedirectUri.Replace(OAuthSimulator.Host + "/facebook/authorize", "/dev/oauth/authorize/Facebook"));
                return Task.CompletedTask;
            };
            o.TokenEndpoint = OAuthSimulator.Host + "/facebook/token";
            o.UserInformationEndpoint = OAuthSimulator.Host + "/facebook/me";
        }
    });
// "Cancel" on Google/Facebook, or any error there: back to the log-in page with a message instead of an error page.
static void ExternalFailure(Microsoft.AspNetCore.Authentication.OAuth.OAuthEvents events)
{
    events.OnAccessDenied = ctx => { ctx.Response.Redirect("/Account/ExternalLoginCallback?remoteError=denied"); ctx.HandleResponse(); return Task.CompletedTask; };
    events.OnRemoteFailure = ctx => { ctx.Response.Redirect("/Account/ExternalLoginCallback?remoteError=failed"); ctx.HandleResponse(); return Task.CompletedTask; };
}
// The simulator answers the server-to-server calls in-process (no network).
builder.Services.AddOptions<Microsoft.AspNetCore.Authentication.Google.GoogleOptions>(Microsoft.AspNetCore.Authentication.Google.GoogleDefaults.AuthenticationScheme)
    .PostConfigure<OAuthSimulator>((o, sim) => { if (accountSettings.Google.IsSimulator) o.Backchannel = new HttpClient(sim.Handler(AccountSecurity.Google)); });
builder.Services.AddOptions<Microsoft.AspNetCore.Authentication.Facebook.FacebookOptions>(Microsoft.AspNetCore.Authentication.Facebook.FacebookDefaults.AuthenticationScheme)
    .PostConfigure<OAuthSimulator>((o, sim) => { if (accountSettings.Facebook.IsSimulator) o.Backchannel = new HttpClient(sim.Handler(AccountSecurity.Facebook)); });

builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Account/Login";
    options.LogoutPath = "/Account/Logout";
    options.AccessDeniedPath = "/Account/AccessDenied";
    options.SlidingExpiration = true;
});

// Write Khmer and Chinese characters as-is instead of &#x...; entities.
builder.Services.Configure<Microsoft.Extensions.WebEncoders.WebEncoderOptions>(o =>
    o.TextEncoderSettings = new System.Text.Encodings.Web.TextEncoderSettings(System.Text.Unicode.UnicodeRanges.All));
builder.Services.Configure<StoreSettings>(builder.Configuration.GetSection("Store"));
// The anti-forgery cookie follows the connection: marked Secure when the visitor is on HTTPS (also behind a proxy, see Proxy settings).
builder.Services.AddAntiforgery(o => o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest);
// Behind Cloudflare or another reverse proxy: read the visitor's real address and HTTPS from the proxy's headers (Proxy section; off by default).
var proxySettings = builder.Configuration.GetSection("Proxy").Get<ProxySettings>() ?? new ProxySettings();
if (proxySettings.Enabled)
    builder.Services.Configure<Microsoft.AspNetCore.Builder.ForwardedHeadersOptions>(o =>
        ForwardedHeadersSetup.Configure(o, proxySettings, msg => Console.WriteLine("warn: " + msg)));
builder.Services.Configure<SecuritySettings>(builder.Configuration.GetSection("Security"));
builder.Services.AddHsts(o => o.MaxAge = TimeSpan.FromDays(Math.Clamp(builder.Configuration.GetValue("Security:HstsDays", 365), 1, 730)));
// Monitoring: /health for uptime monitors, and an e-mail / Telegram alert to the admins when a page crashes.
builder.Services.Configure<MonitoringSettings>(builder.Configuration.GetSection("Monitoring"));
builder.Services.Configure<BackupSettings>(builder.Configuration.GetSection("Backup"));
builder.Services.AddSingleton<IBackupStatus, BackupStatusReader>();
builder.Services.AddHostedService<BackupWatchService>();
builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database").AddCheck<DiskSpaceHealthCheck>("disk").AddCheck<BackupHealthCheck>("backup");
builder.Services.AddSingleton<IErrorAlerts, ErrorAlertService>();
builder.Services.AddExceptionHandler<ErrorAlertHandler>();
builder.Services.AddScoped<ICartService, CartService>();
builder.Services.AddScoped<IOrderService, OrderService>();
builder.Services.AddScoped<IImageStorage, LocalImageStorage>();
// Marketplace features: coupons, reviews, payouts, e-mail notifications and online payments.
builder.Services.Configure<EmailSettings>(builder.Configuration.GetSection("Email"));
builder.Services.Configure<PaymentSettings>(builder.Configuration.GetSection("Payments"));
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<EmailQueue>();
builder.Services.AddHostedService<EmailSenderService>();
// Telegram notifications (off until a bot token is set; see DEPLOY-WINDOWS.md).
builder.Services.Configure<TelegramSettings>(builder.Configuration.GetSection("Telegram"));
builder.Services.AddHttpClient("telegram", c => c.Timeout = TimeSpan.FromSeconds(70));   // long polling waits up to 50 s
builder.Services.AddSingleton<TelegramQueue>();
builder.Services.AddSingleton<TelegramClient>();
builder.Services.AddScoped<TelegramLinkService>();
builder.Services.AddHostedService<TelegramSenderService>();
builder.Services.AddHostedService<TelegramReceiverService>();
builder.Services.AddScoped<Notifier>();
builder.Services.AddScoped<OnlineStore.Hubs.ILiveEvents, OnlineStore.Hubs.LiveEvents>();
builder.Services.AddScoped<INotifier, OnlineStore.Hubs.LiveNotifier>();   // e-mail + live dashboard updates
builder.Services.AddScoped<IChatService, ChatService>();
builder.Services.AddScoped<IMarketplaceSettings, MarketplaceSettings>();
builder.Services.AddScoped<IGuideService, GuideService>();
builder.Services.AddScoped<IDeliveryService, DeliveryService>();
builder.Services.AddScoped<IDriverDocuments, DriverDocuments>();
builder.Services.AddScoped<IJobService, JobService>();
builder.Services.AddScoped<IUnsubscribeService, UnsubscribeService>();
builder.Services.AddScoped<IPersonalDataService, PersonalDataService>();
// Push notifications (phones and browsers, even when the shop is closed)
builder.Services.Configure<PushSettings>(builder.Configuration.GetSection("Push"));
builder.Services.AddHttpClient("push", c => c.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddSingleton<PushQueue>();
builder.Services.AddSingleton<IPushNotifier, PushNotifier>();
builder.Services.AddSingleton<IVapidKeys, VapidKeys>();
builder.Services.AddSingleton<IPushTransport, WebPushTransport>();
builder.Services.AddScoped<PushDeviceService>();
builder.Services.AddHostedService<PushSenderService>();
builder.Services.AddSingleton<IDriverTracking, DriverTracking>();
builder.Services.AddScoped<IDriverLocationService, DriverLocationService>();
builder.Services.AddScoped<IReturnService, ReturnService>();
builder.Services.AddScoped<IGiftCardService, GiftCardService>();
builder.Services.AddScoped<ICharityService, CharityService>();
builder.Services.AddScoped<IReturnPhotos, ReturnPhotos>();
builder.Services.AddScoped<IWishlistService, WishlistService>();
builder.Services.AddScoped<IExportService, ExportService>();
builder.Services.AddSignalR();
builder.Services.AddScoped<ICouponService, CouponService>();
builder.Services.AddScoped<IReviewService, ReviewService>();
builder.Services.AddScoped<IPayoutService, PayoutService>();
builder.Services.AddHttpClient("payments", c => c.Timeout = TimeSpan.FromSeconds(20));
builder.Services.AddScoped<IPaymentGateway, OnlineStore.Services.Payments.SimulatorGateway>();
builder.Services.AddScoped<IPaymentGateway, OnlineStore.Services.Payments.PayWayGateway>();
builder.Services.AddScoped<IPaymentGateway, OnlineStore.Services.Payments.BakongGateway>();
builder.Services.AddScoped<IPaymentService, OnlineStore.Services.Payments.PaymentService>();
builder.Services.AddScoped<IRefundService, OnlineStore.Services.Payments.RefundService>();   // card / KHQR refunds through the gateway
builder.Services.AddHostedService<OnlineStore.Services.Payments.PaymentSweepService>();
// SMS: phone log-in codes and order updates for accounts without e-mail (the "Sms" section).
builder.Services.Configure<SmsSettings>(builder.Configuration.GetSection("Sms"));
builder.Services.AddHttpClient("sms", c => c.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddSingleton<ISmsSender, SmsSender>();
builder.Services.AddSingleton<SmsQueue>();
builder.Services.AddHostedService<SmsSenderService>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IPhoneCodeService, PhoneCodeService>();
// Request limits (password guessing, sign-up bots, coupon guessing, form spam) and the optional captcha.
builder.Services.AddRequestLimits(builder.Configuration);
builder.Services.Configure<CaptchaSettings>(builder.Configuration.GetSection("Captcha"));
builder.Services.AddHttpClient("captcha", c => c.Timeout = TimeSpan.FromSeconds(10));
builder.Services.AddSingleton<ICaptcha, TurnstileCaptcha>();
builder.Services.AddScoped<IStockAlertService, StockAlertService>();
builder.Services.AddScoped<IAddressService, AddressService>();
builder.Services.AddScoped<ITeamService, TeamService>();
// Staff areas for admins (Support / Finance / Catalogue); full admins can use everything.
builder.Services.AddAuthorization(o => o.AddStaffPolicies());
builder.Services.AddScoped<Microsoft.AspNetCore.Authorization.IAuthorizationHandler, StaffAuthorizationHandler>();
builder.Services.AddScoped<IProductReportService, ProductReportService>();
builder.Services.AddScoped<IFlashSaleService, FlashSaleService>();
builder.Services.AddScoped<ILoyaltyService, LoyaltyService>();
builder.Services.AddHostedService<LoyaltySweepService>();
builder.Services.AddScoped<IReferralRewardService, ReferralRewardService>();
builder.Services.AddScoped<ISearchService, SearchService>();
// Store games: lucky draws and prize wheels (approved by the marketplace).
builder.Services.AddScoped<IGiveawayService, GiveawayService>();
builder.Services.AddScoped<IBannerRequestService, BannerRequestService>();
builder.Services.AddScoped<IBannerStatsService, BannerStatsService>();
builder.Services.AddScoped<ISecurityCheck, SecurityCheck>();
builder.Services.AddHostedService<GiveawaySweepService>();
builder.Services.AddScoped<IQuestionService, QuestionService>();
builder.Services.AddScoped<ICartReminderService, CartReminderService>();
builder.Services.AddHostedService<CartReminderSweepService>();
builder.Services.AddScoped<IShopperAlertService, ShopperAlertService>();
builder.Services.AddHostedService<ShopperAlertSweepService>();
builder.Services.AddHostedService<StockAlertSweepService>();
// Localization: English (default), Khmer, Simplified Chinese. Translations in Resources/{culture}.json.
builder.Services.AddSingleton<IStringLocalizerFactory, JsonStringLocalizerFactory>();
builder.Services.AddSingleton(typeof(IStringLocalizer<>), typeof(StringLocalizer<>));
builder.Services.Configure<RequestLocalizationOptions>(options =>
{
    options.DefaultRequestCulture = new RequestCulture(Languages.Default);
    options.SupportedCultures = Languages.Cultures;
    options.SupportedUICultures = Languages.Cultures;
    options.FallBackToParentCultures = true;
    options.FallBackToParentUICultures = true;
});

builder.Services.AddControllersWithViews(options =>
    {
        options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
        options.Filters.Add<RequireTwoFactorFilter>();
        options.Filters.Add<GuideGateFilter>();
        options.Filters.Add<ActivityLogFilter>();   // Admin → Activity log: who changed what, and when
        options.ModelMetadataDetailsProviders.Add(new LocalizedValidationMetadataProvider());
    })
    .AddDataAnnotationsLocalization(o => o.DataAnnotationLocalizerProvider = (_, factory) => factory.Create(typeof(SharedResource)));
builder.Services.AddOptions<Microsoft.AspNetCore.Mvc.MvcOptions>().Configure<IStringLocalizerFactory>((options, factory) =>
{
    var L = factory.Create(typeof(SharedResource));
    options.ModelMetadataDetailsProviders.Add(new LocalizedDisplayMetadataProvider(L));
    var m = options.ModelBindingMessageProvider;
    m.SetValueMustNotBeNullAccessor(x => L["The {0} field is required.", x]);
    m.SetAttemptedValueIsInvalidAccessor((v, f) => L["The value '{0}' is not valid for {1}.", v, f]);
    m.SetValueIsInvalidAccessor(v => L["The value '{0}' is not valid.", v]);
    m.SetValueMustBeANumberAccessor(f => L["The field {0} must be a number.", f]);
    m.SetMissingBindRequiredValueAccessor(f => L["The {0} field is required.", f]);
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
    try
    {
        await DbSeeder.SeedAsync(scope.ServiceProvider, app.Configuration, logger);
        if (accountSettings.RequireConfirmedEmail && !AccountSecurity.EmailWorks(emailSettings))
            logger.LogWarning("E-mail sending is not set up, so new accounts are not asked to confirm their e-mail address. Fill in the Email section to turn it on.");
    }
    catch (Exception ex)
    {
        logger.LogCritical(ex, "Database migration/seeding failed. Check the SQL Server connection string.");
        throw;
    }
}

// First of all: HSTS, the HTTPS redirect, request limits and logs must all see the real visitor and the real scheme.
if (proxySettings.Enabled) app.UseForwardedHeaders();

if (app.Environment.IsDevelopment())
{
    app.UseMigrationsEndPoint();
}
else
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseSecurityHeaders();
// Pages for signed-in people only: search engines must not index them (also listed in /robots.txt).
app.Use(async (ctx, next) =>
{
    if (OnlineStore.Helpers.StructuredData.IsPrivatePath(ctx.Request.Path)) ctx.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
    await next();
});
app.UseStaticFiles(new StaticFileOptions { OnPrepareResponse = OnlineStore.Helpers.StaticFileCache.Apply });
// A page that does not exist shows the shop's own "page not found" page (still with status 404) instead of a blank page.
// Only for people browsing (GET asking for HTML): scripts and downloads keep the plain 404.
app.UseWhen(ctx => HttpMethods.IsGet(ctx.Request.Method) && ctx.Request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase),
    branch => branch.UseStatusCodePagesWithReExecute("/not-found", "?code={0}"));
app.UseRequestLocalization();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapHub<OnlineStore.Hubs.LiveHub>("/hubs/live");
// /health: database and disk (503 only when something is Unhealthy). /health/live: the site is running (no checks).
app.MapHealthChecks("/health", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions { ResponseWriter = HealthEndpoints.Write }).AllowAnonymous();
app.MapHealthChecks("/health/live", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions { Predicate = _ => false, ResponseWriter = HealthEndpoints.Write }).AllowAnonymous();

// The driver area opens on its jobs list (/Driver); other areas open on their dashboard.
app.MapAreaControllerRoute(
    name: "driver",
    areaName: "Driver",
    pattern: "Driver/{controller=Jobs}/{action=Index}/{id?}");

app.MapControllerRoute(
    name: "areas",
    pattern: "{area:exists}/{controller=Dashboard}/{action=Index}/{id?}");

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();
