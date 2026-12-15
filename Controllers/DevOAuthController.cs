using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using OnlineStore.Services;

namespace OnlineStore.Controllers;

/// <summary>
/// Development only: a stand-in for the Google / Facebook sign-in page, used when Account:Google:ClientId or
/// Account:Facebook:ClientId is "Simulator". Returns 404 everywhere else.
/// </summary>
[AllowAnonymous, Route("dev/oauth")]
public class DevOAuthController(IWebHostEnvironment env, IOptions<AccountSettings> account, OAuthSimulator simulator) : Controller
{
    private bool Enabled(string provider) => env.IsDevelopment() && provider switch
    {
        AccountSecurity.Google => account.Value.Google.IsSimulator,
        AccountSecurity.Facebook => account.Value.Facebook.IsSimulator,
        _ => false
    };

    /// <summary>Only send the code back to this site's own sign-in callback.</summary>
    private bool LocalCallback(string? redirectUri) =>
        Uri.TryCreate(redirectUri, UriKind.Absolute, out var u) && u.Authority == Request.Host.Value && u.AbsolutePath.StartsWith("/signin-");

    [HttpGet("authorize/{provider}")]
    public IActionResult Authorize(string provider, [FromQuery(Name = "redirect_uri")] string? redirectUri, string? state)
    {
        if (!Enabled(provider) || !LocalCallback(redirectUri)) return NotFound();
        ViewData["Provider"] = provider;
        ViewData["RedirectUri"] = redirectUri;
        ViewData["State"] = state;
        return View();
    }

    [HttpPost("authorize/{provider}"), ValidateAntiForgeryToken]
    public IActionResult Authorize(string provider, string redirectUri, string state, string email, string name, bool cancel = false)
    {
        if (!Enabled(provider) || !LocalCallback(redirectUri)) return NotFound();
        var sep = redirectUri.Contains('?') ? "&" : "?";
        if (cancel) return Redirect($"{redirectUri}{sep}error=access_denied&state={Uri.EscapeDataString(state)}");
        var code = simulator.IssueCode(provider, email.Trim(), string.IsNullOrWhiteSpace(name) ? email.Split('@')[0] : name.Trim());
        return Redirect($"{redirectUri}{sep}code={code}&state={Uri.EscapeDataString(state)}");
    }
}
