using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;
using OnlineStore.Localization;
using OnlineStore.Models;

namespace OnlineStore.Controllers;

public class LanguageController(UserManager<ApplicationUser> userManager) : Controller
{
    /// <summary>Remembers the chosen language in a cookie for one year, and on the account so e-mails use it too.</summary>
    [HttpPost]
    public async Task<IActionResult> Set(string culture, string? returnUrl)
    {
        if (!Languages.All.Any(l => l.Culture == culture)) culture = Languages.Default;
        Response.Cookies.Append(
            CookieRequestCultureProvider.DefaultCookieName,
            CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(culture)),
            new CookieOptions { Expires = DateTimeOffset.UtcNow.AddYears(1), IsEssential = true, SameSite = SameSiteMode.Lax });
        if (User.Identity?.IsAuthenticated == true && await userManager.GetUserAsync(User) is { } user && user.PreferredLanguage != culture)
        {
            user.PreferredLanguage = culture;
            await userManager.UpdateAsync(user);
        }
        return !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction("Index", "Home");
    }
}
