using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Data;
using OnlineStore.Helpers;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Controllers;

public class PointsPageViewModel
{
    public int Balance { get; set; }
    public decimal Worth { get; set; }
    public MarketplaceSetting Settings { get; set; } = new();
    public string InviteUrl { get; set; } = "";
    public int FriendsJoined { get; set; }
    public int FriendsRewarded { get; set; }
    public PaginatedList<PointsTransaction> History { get; set; } = null!;
}

/// <summary>My points: balance, history, and the invite link for friends.</summary>
[Authorize(Roles = Roles.Buyer)]
public class PointsController(ApplicationDbContext db, ILoyaltyService loyalty, IMarketplaceSettings settings, UserManager<ApplicationUser> users) : Controller
{
    public async Task<IActionResult> Index(int page = 1)
    {
        var id = users.GetUserId(User)!;
        var s = await settings.GetAsync();
        var balance = await loyalty.BalanceAsync(id);
        var code = await loyalty.ReferralCodeAsync(id);
        return View(new PointsPageViewModel
        {
            Balance = balance,
            Worth = s.PointsForOneDollar > 0 ? Math.Floor(balance * 100m / s.PointsForOneDollar) / 100m : 0,
            Settings = s,
            InviteUrl = Url.Action("Register", "Account", new { @ref = code }, Request.Scheme)!,
            FriendsJoined = await db.Users.CountAsync(u => u.ReferredById == id),
            FriendsRewarded = await db.Users.CountAsync(u => u.ReferredById == id && u.ReferralRewarded),
            History = await PaginatedList<PointsTransaction>.CreateAsync(
                db.PointsTransactions.AsNoTracking().Where(t => t.UserId == id).OrderByDescending(t => t.Id), page, 20)
        });
    }
}
