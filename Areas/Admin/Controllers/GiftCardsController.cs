using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using OnlineStore.Data;
using OnlineStore.Helpers;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Areas.Admin.Controllers;

/// <summary>Gift cards: issue and void them, see their history, and confirm the bank transfers of buyers who bought one.</summary>
[Area("Admin"), Authorize(Roles = Roles.Admin)]
[Authorize(Policy = StaffPolicies.Finance)]
public class GiftCardsController(ApplicationDbContext db, IGiftCardService cards, UserManager<ApplicationUser> userManager, IStringLocalizer<SharedResource> L) : Controller
{
    private string Admin => userManager.GetUserName(User) ?? "admin";

    public async Task<IActionResult> Index(string? q, string? state, int page = 1)
    {
        var query = db.GiftCards.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var t = q.Trim();
            var code = GiftCardCodes.Normalize(t);
            query = query.Where(c => (code != null && c.Code == code) || (c.RecipientEmail != null && c.RecipientEmail.Contains(t)) || (c.RecipientName != null && c.RecipientName.Contains(t)));
        }
        var now = DateTime.UtcNow;
        query = state switch
        {
            "active" => query.Where(c => c.Status == GiftCardStatus.Active && c.ExpiresAtUtc > now && c.Balance > 0),
            "empty" => query.Where(c => c.Status == GiftCardStatus.Active && c.Balance == 0),
            "expired" => query.Where(c => c.Status == GiftCardStatus.Active && c.ExpiresAtUtc <= now),
            "voided" => query.Where(c => c.Status == GiftCardStatus.Voided),
            _ => query
        };
        ViewData["Q"] = q; ViewData["State"] = state;
        // What the marketplace still owes in value: active, not expired.
        ViewData["Outstanding"] = await db.GiftCards.Where(c => c.Status == GiftCardStatus.Active && c.ExpiresAtUtc > now).SumAsync(c => (decimal?)c.Balance) ?? 0;
        ViewData["PendingPurchases"] = await db.GiftCardPurchases.CountAsync(p => p.Status == GiftCardPurchaseStatus.Pending);
        return View(await PaginatedList<GiftCard>.CreateAsync(query.OrderByDescending(c => c.CreatedAtUtc), page, 20));
    }

    [HttpPost]
    public async Task<IActionResult> Issue(decimal amount, int months, string? recipientName, string? recipientEmail, string? message)
    {
        var r = await cards.IssueAsync(amount, months <= 0 ? GiftCard.DefaultMonths : months, Admin, recipientName, recipientEmail, message);
        TempData[r.Succeeded ? "Success" : "Error"] = r.Succeeded ? L["Gift card {0} was made.", r.Value!.Code].Value : r.Error ?? "";
        return r.Succeeded ? RedirectToAction(nameof(Details), new { id = r.Value!.GiftCardId }) : RedirectToAction(nameof(Index));
    }

    public async Task<IActionResult> Details(int id)
    {
        var card = await db.GiftCards.AsNoTracking().Include(c => c.Entries.OrderByDescending(e => e.CreatedAtUtc)).ThenInclude(e => e.Order).FirstOrDefaultAsync(c => c.GiftCardId == id);
        if (card is null) return NotFound();
        ViewData["Buyer"] = card.BuyerId is null ? null : await db.Users.AsNoTracking().Where(u => u.Id == card.BuyerId).Select(u => u.FullName).FirstOrDefaultAsync();
        return View(card);
    }

    [HttpPost]
    public async Task<IActionResult> Void(int id, string? reason)
    {
        var r = await cards.VoidAsync(id, Admin, reason);
        TempData[r.Succeeded ? "Success" : "Error"] = r.Succeeded ? L["The gift card was voided."].Value : r.Error ?? "";
        return RedirectToAction(nameof(Details), new { id });
    }

    public async Task<IActionResult> Purchases(GiftCardPurchaseStatus? status, int page = 1)
    {
        var q = db.GiftCardPurchases.AsNoTracking().Include(p => p.Buyer).Include(p => p.GiftCard).AsQueryable();
        q = q.Where(p => p.Status == (status ?? GiftCardPurchaseStatus.Pending));
        ViewData["Status"] = status ?? GiftCardPurchaseStatus.Pending;
        return View(await PaginatedList<GiftCardPurchase>.CreateAsync(q.OrderBy(p => p.CreatedAtUtc), page, 20));
    }

    [HttpPost]
    public async Task<IActionResult> Confirm(int id)
    {
        var r = await cards.ConfirmPurchaseAsync(id, Admin);
        TempData[r.Succeeded ? "Success" : "Error"] = r.Succeeded ? L["The transfer is confirmed and the gift card was sent."].Value : r.Error ?? "";
        return RedirectToAction(nameof(Purchases));
    }

    [HttpPost]
    public async Task<IActionResult> Decline(int id, string? note)
    {
        var r = await cards.DeclinePurchaseAsync(id, Admin, note);
        TempData[r.Succeeded ? "Success" : "Error"] = r.Succeeded ? L["The buyer was told."].Value : r.Error ?? "";
        return RedirectToAction(nameof(Purchases));
    }
}
