using OnlineStore.Localization;
using Microsoft.Extensions.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Controllers;

[Authorize(Roles = Roles.Buyer)]
public class CartController(ICartService cart, UserManager<ApplicationUser> userManager, IStringLocalizer<SharedResource> L) : Controller
{
    private string UserId => userManager.GetUserId(User)!;

    public async Task<IActionResult> Index() => View(await cart.GetAsync(UserId));

    [HttpPost]
    public async Task<IActionResult> Add(int productId, int quantity = 1, int? variantId = null, string? returnUrl = null)
    {
        var result = await cart.AddAsync(UserId, productId, quantity, variantId);
        if (Request.Headers.Accept.ToString().Contains("application/json"))
            return Json(new { ok = result.Succeeded, message = result.Error ?? L["Added to cart."], count = await cart.CountAsync(UserId) });

        TempData[result.Succeeded ? "Success" : "Error"] = result.Succeeded ? L["Added to your cart."].Value : result.Error ?? "";
        return !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> AddBundle(int bundleId, string? returnUrl = null)
    {
        var result = await cart.AddBundleAsync(UserId, bundleId);
        TempData[result.Succeeded ? "Success" : "Error"] = result.Succeeded ? L["The bundle was added to your cart."].Value : result.Error ?? "";
        return !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Update(int id, int quantity)
    {
        var result = await cart.UpdateAsync(UserId, id, quantity);
        if (!result.Succeeded) TempData["Error"] = result.Error;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(OnlineStore.Services.RequestLimits.Coupons)]
    public async Task<IActionResult> ApplyCoupon(string? code, string? returnUrl)
    {
        var result = await cart.ApplyCouponAsync(UserId, code);
        TempData[result.Succeeded ? "Success" : "Error"] = result.Succeeded
            ? (result.Value!.Seller is { } store ? L["Coupon {0} applied to your {1} items.", result.Value.Code, store.StoreName ?? ""] : L["Coupon {0} applied.", result.Value.Code]).Value
            : result.Error ?? "";
        return !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> RemoveCoupon(string? sellerId, string? returnUrl)
    {
        await cart.RemoveCouponAsync(UserId, string.IsNullOrEmpty(sellerId) ? null : sellerId);
        TempData["Success"] = L["Coupon removed."].Value;
        return !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Remove(int id)
    {
        var result = await cart.RemoveAsync(UserId, id);
        TempData[result.Succeeded ? "Success" : "Error"] = result.Succeeded ? L["Item removed."].Value : result.Error ?? "";
        return RedirectToAction(nameof(Index));
    }
}
