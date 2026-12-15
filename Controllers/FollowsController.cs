using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using OnlineStore.Data;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Controllers;

/// <summary>Buyers follow stores to get an e-mail when they add products or start sales.</summary>
[Authorize(Roles = Roles.Buyer)]
public class FollowsController(ApplicationDbContext db, UserManager<ApplicationUser> users, IStringLocalizer<SharedResource> L) : Controller
{
    private string UserId => users.GetUserId(User)!;

    /// <summary>"Stores I follow".</summary>
    public async Task<IActionResult> Index()
    {
        var follows = await db.StoreFollows.AsNoTracking().Where(f => f.BuyerId == UserId && f.Seller!.SellerStatus == SellerStatus.Approved)
            .Include(f => f.Seller).OrderBy(f => f.Seller!.StoreName).ToListAsync();
        var ids = follows.Select(f => f.SellerId).ToList();
        ViewData["Counts"] = await db.Products.Visible().Where(p => ids.Contains(p.SellerId)).GroupBy(p => p.SellerId)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);
        return View(follows);
    }

    /// <summary>Follow or stop following a store.</summary>
    [HttpPost]
    public async Task<IActionResult> Toggle(string sellerId, string? returnUrl)
    {
        var back = Url.IsLocalUrl(returnUrl) ? returnUrl! : Url.Action(nameof(Index))!;
        var store = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == sellerId && u.SellerStatus == SellerStatus.Approved);
        if (store is null) { TempData["Error"] = L["Store not found."].Value; return LocalRedirect(back); }
        if (store.Id == UserId) { TempData["Error"] = L["You can't follow your own store."].Value; return LocalRedirect(back); }
        var existing = await db.StoreFollows.FirstOrDefaultAsync(f => f.BuyerId == UserId && f.SellerId == sellerId);
        if (existing is null)
        {
            db.StoreFollows.Add(new StoreFollow { BuyerId = UserId, SellerId = sellerId });
            TempData["Success"] = L["You follow {0} now. We e-mail you when it adds products or starts a sale (at most once a day).", store.StoreName ?? ""].Value;
        }
        else
        {
            db.StoreFollows.Remove(existing);
            TempData["Success"] = L["You don't follow {0} any more.", store.StoreName ?? ""].Value;
        }
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException) { /* double click: the follow already exists */ }
        return LocalRedirect(back);
    }
}
