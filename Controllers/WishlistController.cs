using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Controllers;

[Authorize(Roles = Roles.Buyer)]
public class WishlistController(IWishlistService wishlist, UserManager<ApplicationUser> users, IStringLocalizer<SharedResource> L) : Controller
{
    private string UserId => users.GetUserId(User)!;

    public async Task<IActionResult> Index([FromServices] IStockAlertService alerts)
    {
        ViewData["StockAlerts"] = await alerts.WaitingAsync(UserId);
        return View(await wishlist.ListAsync(UserId));
    }

    /// <summary>Product ids on the wishlist, so pages can fill in the hearts.</summary>
    [HttpGet]
    public async Task<IActionResult> Ids() => Json(await wishlist.ProductIdsAsync(UserId));

    [HttpPost]
    public async Task<IActionResult> Toggle(int productId, string? returnUrl = null)
    {
        var (saved, count) = await wishlist.ToggleAsync(UserId, productId);
        if (Request.Headers.Accept.ToString().Contains("application/json"))
            return Json(new { saved, count, message = saved ? L["Saved to your wishlist"].Value : L["Removed from your wishlist"].Value });
        TempData["Success"] = (string)(saved ? L["Saved to your wishlist"] : L["Removed from your wishlist"]);
        return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl! : Url.Action(nameof(Index))!);
    }

    [HttpPost]
    public async Task<IActionResult> Remove(int productId)
    {
        await wishlist.RemoveAsync(UserId, productId);
        TempData["Success"] = (string)L["Removed from your wishlist"];
        return RedirectToAction(nameof(Index));
    }
}
