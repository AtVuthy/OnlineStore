using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using OnlineStore.Data;
using OnlineStore.Helpers;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Controllers;

public class GiftCardsPageModel
{
    public List<GiftCardPurchase> Purchases { get; set; } = [];
    public List<GiftCard> MyCards { get; set; } = [];
    public StoreSettings Store { get; set; } = new();
}

/// <summary>Gift cards for buyers: buy one by bank transfer, see the ones you bought, check a card's balance.</summary>
[Authorize(Roles = Roles.Buyer)]
public class GiftCardsController(ApplicationDbContext db, IGiftCardService cards, UserManager<ApplicationUser> userManager, IOptions<StoreSettings> store, IStringLocalizer<SharedResource> L) : Controller
{
    private string UserId => userManager.GetUserId(User)!;

    public async Task<IActionResult> Index() => View(new GiftCardsPageModel
    {
        Purchases = await db.GiftCardPurchases.AsNoTracking().Where(p => p.BuyerId == UserId).OrderByDescending(p => p.CreatedAtUtc).Take(20).ToListAsync(),
        MyCards = await db.GiftCards.AsNoTracking().Where(c => c.BuyerId == UserId).OrderByDescending(c => c.CreatedAtUtc).Take(50).ToListAsync(),
        Store = store.Value
    });

    [HttpPost]
    public async Task<IActionResult> Buy(decimal amount, string? recipientName, string? recipientEmail, string? message, string? transferReference)
    {
        var r = await cards.RequestPurchaseAsync(UserId, amount, recipientName, recipientEmail, message, transferReference);
        TempData[r.Succeeded ? "Success" : "Error"] = r.Succeeded
            ? L["Thank you! We will check your transfer and send the gift card as soon as we have it."].Value
            : r.Error ?? "";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Is this code good, and how much is on it? (Used by the checkout and by this page.)</summary>
    [HttpPost, EnableRateLimiting(RequestLimits.Coupons)]
    public async Task<IActionResult> Check(string? code)
    {
        var r = await cards.CheckAsync(code);
        Response.Headers.CacheControl = "no-store";
        return Json(new
        {
            ok = r.Ok,
            message = r.Error,
            balance = r.Ok ? r.Card!.Balance.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) : null,
            balanceText = r.Ok ? r.Card!.Balance.Money() : null,
            expires = r.Ok ? r.Card!.ExpiresAtUtc.ToLocalTime().ToDate() : null
        });
    }
}
