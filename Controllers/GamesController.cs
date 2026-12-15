using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Data;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Controllers;

public class MyGamesViewModel
{
    /// <summary>Unused spins, one per delivered order, with the wheel they belong to.</summary>
    public List<GiveawayEntry> Spins { get; set; } = [];
    /// <summary>Lucky draws the buyer is in that have not been drawn yet, with the number of entries.</summary>
    public List<(Giveaway Game, int MyEntries, int AllEntries)> Draws { get; set; } = [];
    public List<GiveawayEntry> Prizes { get; set; } = [];
}

/// <summary>Buyer side of store games: "My games" (spin the wheel, lucky draw entries, prizes won) and the public game page.</summary>
[Authorize(Roles = Roles.Buyer)]
public class GamesController(ApplicationDbContext db, IGiveawayService games, UserManager<ApplicationUser> users) : Controller
{
    public async Task<IActionResult> Index()
    {
        var me = users.GetUserId(User)!;
        var cutoff = DateTime.UtcNow.AddDays(-Giveaway.SpinDaysAfterEnd);
        var vm = new MyGamesViewModel
        {
            Spins = await db.GiveawayEntries.AsNoTracking().Include(e => e.Giveaway).ThenInclude(g => g!.Prizes).ThenInclude(p => p.Product)
                .Include(e => e.Giveaway).ThenInclude(g => g!.Seller).Include(e => e.Order)
                .Where(e => e.BuyerId == me && e.UsedAtUtc == null && e.Giveaway!.Kind == GiveawayKind.SpinWheel
                            && e.Giveaway!.Status == GiveawayStatus.Approved && e.Giveaway!.EndsAtUtc > cutoff)
                .OrderBy(e => e.GiveawayEntryId).ToListAsync(),
            Prizes = await db.GiveawayEntries.AsNoTracking().Include(e => e.Giveaway).ThenInclude(g => g!.Seller).Include(e => e.Prize).ThenInclude(p => p!.Product)
                .Where(e => e.BuyerId == me && e.PrizeId != null && e.Prize!.Type != PrizeType.Nothing)
                .OrderByDescending(e => e.UsedAtUtc).Take(50).ToListAsync()
        };
        var draws = await db.Giveaways.AsNoTracking().Include(g => g.Seller)
            .Where(g => g.Kind == GiveawayKind.LuckyDraw && g.Status == GiveawayStatus.Approved && g.Entries.Any(e => e.BuyerId == me))
            .Select(g => new { Game = g, Mine = g.Entries.Count(e => e.BuyerId == me), All = g.Entries.Count() }).ToListAsync();
        vm.Draws = draws.Select(d => (d.Game, d.Mine, d.All)).ToList();
        return View(vm);
    }

    [HttpPost]
    public async Task<IActionResult> Spin(long id)
    {
        var r = await games.SpinAsync(id, users.GetUserId(User)!);
        if (!r.Succeeded) return BadRequest(new { error = r.Error });
        var s = r.Value!;
        return Json(new { index = s.Index, slots = s.Slots, label = s.Label, won = s.Won, couponCode = s.CouponCode, prizeOrderId = s.PrizeOrderId });
    }

    /// <summary>Public page of an approved game: rules, prizes, countdown and winners (names masked).</summary>
    [AllowAnonymous]
    public async Task<IActionResult> Details(int id)
    {
        var g = await db.Giveaways.AsNoTracking().Include(x => x.Seller).Include(x => x.Prizes).ThenInclude(p => p.Product)
            .FirstOrDefaultAsync(x => x.GiveawayId == id && (x.Status == GiveawayStatus.Approved || x.Status == GiveawayStatus.Drawn));
        if (g is null) return NotFound();
        ViewData["Winners"] = await db.GiveawayEntries.AsNoTracking().Include(e => e.Buyer).Include(e => e.Prize).ThenInclude(p => p!.Product)
            .Where(e => e.GiveawayId == id && e.PrizeId != null && e.Prize!.Type != PrizeType.Nothing)
            .OrderByDescending(e => e.UsedAtUtc).Take(50).ToListAsync();
        ViewData["Entries"] = await db.GiveawayEntries.CountAsync(e => e.GiveawayId == id);
        var me = users.GetUserId(User);
        ViewData["MyEntries"] = me is null ? 0 : await db.GiveawayEntries.CountAsync(e => e.GiveawayId == id && e.BuyerId == me);
        return View(g);
    }
}
