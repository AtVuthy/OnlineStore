using System.Collections.Concurrent;
using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;
using OnlineStore.Models;

namespace OnlineStore.Services;

/// <summary>Bound from the "Account" section: e-mail confirmation, two-step login and Google / Facebook login.</summary>
public class AccountSettings
{
    /// <summary>New accounts must click a link in an e-mail before they can log in. Only applied when e-mail sending is set up.</summary>
    public bool RequireConfirmedEmail { get; set; } = true;

    /// <summary>Comma-separated roles that must use two-step login, e.g. "Admin,Seller". Empty = optional for everybody.</summary>
    public string RequireTwoFactorFor { get; set; } = "Admin,Seller";

    public ExternalProvider Google { get; set; } = new();
    public ExternalProvider Facebook { get; set; } = new();

    public IReadOnlyList<string> TwoFactorRoles =>
        RequireTwoFactorFor.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public bool TwoFactorRequiredFor(ClaimsPrincipal user) => TwoFactorRoles.Any(user.IsInRole);
}

/// <summary>Google: ClientId / ClientSecret. Facebook: the App ID goes in ClientId and the App Secret in ClientSecret.
/// "Simulator" (Development only) logs in through a test page instead of Google or Facebook.</summary>
public class ExternalProvider
{
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";
    public bool IsSimulator => ClientId == "Simulator";
}

public static class AccountSecurity
{
    /// <summary>Claim set at sign-in that says whether the user has two-step login turned on.</summary>
    public const string TwoFactorClaim = "onlinestore:2fa";

    public const string Google = "Google", Facebook = "Facebook";

    /// <summary>True when e-mails really leave the server (SMTP host or, for testing, a pickup folder).</summary>
    public static bool EmailWorks(EmailSettings e) => !string.IsNullOrWhiteSpace(e.Host) || !string.IsNullOrWhiteSpace(e.PickupDirectory);

    public static bool ConfirmationActive(AccountSettings a, EmailSettings e) => a.RequireConfirmedEmail && EmailWorks(e);

    public static string Encode(string token) => Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));

    public static string? Decode(string? token)
    {
        if (string.IsNullOrEmpty(token)) return null;
        try { return Encoding.UTF8.GetString(Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlDecode(token)); }
        catch (FormatException) { return null; }
    }

    /// <summary>"abcd efgh ijkl …" so the key is easy to type into an authenticator app.</summary>
    public static string FormatKey(string key)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < key.Length; i += 4) sb.Append(key.AsSpan(i, Math.Min(4, key.Length - i))).Append(' ');
        return sb.ToString().TrimEnd().ToLowerInvariant();
    }

    public static string AuthenticatorUri(string issuer, string email, string key) =>
        $"otpauth://totp/{Uri.EscapeDataString(issuer)}:{Uri.EscapeDataString(email)}?secret={key}&issuer={Uri.EscapeDataString(issuer)}&digits=6";
}

/// <summary>Adds the two-step claim so pages can check it without a database call.</summary>
public class AppClaimsPrincipalFactory(UserManager<ApplicationUser> users, RoleManager<IdentityRole> roles, IOptions<IdentityOptions> options)
    : UserClaimsPrincipalFactory<ApplicationUser, IdentityRole>(users, roles, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(ApplicationUser user)
    {
        var id = await base.GenerateClaimsAsync(user);
        if (user.TwoFactorEnabled) id.AddClaim(new Claim(AccountSecurity.TwoFactorClaim, "1"));
        return id;
    }
}

/// <summary>
/// Admin and Seller pages (or whichever roles are listed in Account:RequireTwoFactorFor) open only after the
/// user has turned on two-step login; until then they are sent to the set-up page.
/// </summary>
public class RequireTwoFactorFilter(IOptions<AccountSettings> settings) : IAsyncActionFilter
{
    public Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var user = context.HttpContext.User;
        var area = context.RouteData.Values["area"] as string;
        if (area is not null && user.Identity?.IsAuthenticated == true
            && settings.Value.TwoFactorRoles.Contains(area, StringComparer.OrdinalIgnoreCase) && user.IsInRole(area)
            && !user.HasClaim(AccountSecurity.TwoFactorClaim, "1"))
        {
            var req = context.HttpContext.Request;
            if (req.Headers.Accept.ToString().Contains("application/json") || req.Headers.XRequestedWith == "XMLHttpRequest")
            {
                context.Result = new StatusCodeResult(StatusCodes.Status403Forbidden);
                return Task.CompletedTask;
            }
            context.Result = new RedirectToActionResult("Setup", "TwoFactor", new { area = "", required = true, returnUrl = req.Path + req.QueryString });
            return Task.CompletedTask;
        }
        return next();
    }
}

/// <summary>E-mail confirmation links work for 3 days (password-reset links only for 2 hours).</summary>
public class ConfirmEmailTokenProviderOptions : DataProtectionTokenProviderOptions
{
    public ConfirmEmailTokenProviderOptions() { Name = "ConfirmEmail"; TokenLifespan = TimeSpan.FromDays(3); }
}

public class ConfirmEmailTokenProvider<TUser>(IDataProtectionProvider dataProtectionProvider, IOptions<ConfirmEmailTokenProviderOptions> options, ILogger<DataProtectorTokenProvider<TUser>> logger)
    : DataProtectorTokenProvider<TUser>(dataProtectionProvider, options, logger) where TUser : class;

/// <summary>
/// Development only: stands in for Google and Facebook so the whole login flow can be tried without real apps.
/// The browser goes to /dev/oauth/authorize (a page where you type any e-mail); the server-to-server calls
/// (code → token → profile) are answered here, in-process, without any network.
/// </summary>
public class OAuthSimulator
{
    public const string Host = "https://oauth-simulator.invalid";
    private readonly ConcurrentDictionary<string, (string Provider, string Id, string Email, string Name, DateTime Expires)> codes = new();
    private readonly ConcurrentDictionary<string, (string Provider, string Id, string Email, string Name)> tokens = new();

    public string IssueCode(string provider, string email, string name)
    {
        var code = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        var id = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(provider + ":" + email.ToLowerInvariant())))[..20];
        codes[code] = (provider, id, email, name, DateTime.UtcNow.AddMinutes(5));
        return code;
    }

    public HttpMessageHandler Handler(string provider) => new SimHandler(this, provider);

    private sealed class SimHandler(OAuthSimulator sim, string provider) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/token"))
            {
                var form = await request.Content!.ReadAsStringAsync(cancellationToken);
                var code = System.Web.HttpUtility.ParseQueryString(form)["code"] ?? System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query)["code"];
                if (code is null || !sim.codes.TryRemove(code, out var c) || c.Expires < DateTime.UtcNow || c.Provider != provider)
                    return Json(HttpStatusCode.BadRequest, new { error = "invalid_grant" });
                var token = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
                sim.tokens[token] = (c.Provider, c.Id, c.Email, c.Name);
                return Json(HttpStatusCode.OK, new { access_token = token, token_type = "Bearer", expires_in = 3600 });
            }
            var bearer = request.Headers.Authorization?.Parameter ?? System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query)["access_token"];
            if (bearer is null || !sim.tokens.TryGetValue(bearer, out var u)) return Json(HttpStatusCode.Unauthorized, new { error = "invalid_token" });
            var first = u.Name.Split(' ')[0];
            return Json(HttpStatusCode.OK, new { id = u.Id, sub = u.Id, email = u.Email, verified_email = true, email_verified = true, name = u.Name, given_name = first, first_name = first });
        }

        private static HttpResponseMessage Json(HttpStatusCode code, object body) =>
            new(code) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
    }
}
