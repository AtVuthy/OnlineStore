using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Controllers;

/// <summary>Buyers ask to be told when a sold-out product is back (the list is shown on the wishlist page).</summary>
[Authorize(Roles = Roles.Buyer)]
public class StockAlertsController(IStockAlertService alerts, UserManager<ApplicationUser> userManager, IStringLocalizer<SharedResource> L) : Controller
{
    [HttpPost, Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(OnlineStore.Services.RequestLimits.Forms)]
    public async Task<IActionResult> Toggle(int productId, string? returnUrl)
    {
        var r = await alerts.ToggleAsync(userManager.GetUserId(User)!, productId);
        if (Request.Headers.Accept.ToString().Contains("application/json"))
            return Json(new { ok = r.Succeeded, waiting = r.Value, error = r.Error });
        if (!r.Succeeded) TempData["Error"] = r.Error;
        else TempData["Success"] = r.Value ? L["We will tell you when it is back in stock."].Value : L["You will not be told about this product."].Value;
        return returnUrl is not null && Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction("Details", "Products", new { id = productId });
    }
}
