using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using OnlineStore.Data;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Areas.Admin.Controllers;

/// <summary>Admin → Store games: approve, reject or stop sellers' lucky draws and prize wheels.</summary>
[Area("Admin"), Authorize(Roles = Roles.Admin)]
[Authorize(Policy = StaffPolicies.Catalogue)]
public class GiveawaysController(ApplicationDbContext db, IGiveawayService games, IStringLocalizer<SharedResource> L) : Controller
{
    public async Task<IActionResult> Index(string tab = "pending")
    {
        var q = db.Giveaways.AsNoTracking().Include(g => g.Seller).AsQueryable();
        var now = DateTime.UtcNow;
        q = tab switch
        {
            "live" => q.Where(g => g.Status == GiveawayStatus.Approved),
            "all" => q,
            _ => q.Where(g => g.Status == GiveawayStatus.Pending && g.EndsAtUtc > now)
        };
        ViewData["Tab"] = tab is "live" or "all" ? tab : "pending";
        ViewData["PendingCount"] = await db.Giveaways.CountAsync(g => g.Status == GiveawayStatus.Pending && g.EndsAtUtc > now);
        var list = await q.OrderByDescending(g => g.GiveawayId).Take(200)
            .Select(g => new { Game = g, Entries = g.Entries.Count(), Winners = g.Entries.Count(e => e.PrizeId != null) }).ToListAsync();
        return View(list.Select(x => (x.Game, x.Entries, x.Winners)).ToList());
    }

    public async Task<IActionResult> Details(int id)
    {
        var g = await db.Giveaways.AsNoTracking().Include(x => x.Seller).Include(x => x.Prizes).ThenInclude(p => p.Product)
            .Include(x => x.Entries).ThenInclude(e => e.Buyer).FirstOrDefaultAsync(x => x.GiveawayId == id);
        return g is null ? NotFound() : View(g);
    }

    [HttpPost]
    public async Task<IActionResult> Approve(int id) =>
        Done(id, await games.ReviewAsync(id, true, null, User.Identity?.Name ?? "admin"), L["The game was approved. The store was told by e-mail."]);

    [HttpPost]
    public async Task<IActionResult> Reject(int id, string? note) =>
        Done(id, await games.ReviewAsync(id, false, note, User.Identity?.Name ?? "admin"), L["The game was rejected. The store was told why."]);

    [HttpPost]
    public async Task<IActionResult> Stop(int id, string? note) =>
        Done(id, await games.StopAsync(id, note, User.Identity?.Name ?? "admin"), L["The game was stopped. Prizes already won stay valid."]);

    private IActionResult Done(int id, ServiceResult r, string ok)
    {
        if (r.Succeeded) TempData["Success"] = ok; else TempData["Error"] = r.Error;
        return RedirectToAction(nameof(Details), new { id });
    }
}
