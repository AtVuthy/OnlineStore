using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using OnlineStore.Data;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Areas.Seller.Controllers;

/// <summary>Seller Center → Games: lucky draws and prize wheels for the store's buyers (approved by the marketplace).</summary>
[Area("Seller"), Authorize(Roles = Roles.Seller)]
public class GiveawaysController(ApplicationDbContext db, IGiveawayService games, UserManager<ApplicationUser> users, IStringLocalizer<SharedResource> L) : Controller
{
    private string SellerId => users.GetUserId(User)!;

    public async Task<IActionResult> Index()
    {
        var list = await db.Giveaways.AsNoTracking().Where(g => g.SellerId == SellerId).OrderByDescending(g => g.GiveawayId)
            .Select(g => new { Game = g, Entries = g.Entries.Count(), Winners = g.Entries.Count(e => e.PrizeId != null) }).ToListAsync();
        return View(list.Select(x => (x.Game, x.Entries, x.Winners)).ToList());
    }

    public async Task<IActionResult> Create(GiveawayKind kind = GiveawayKind.LuckyDraw)
    {
        var form = new GiveawayForm { Kind = kind };
        form.Prizes = kind == GiveawayKind.SpinWheel
            ? [new() { Type = PrizeType.CouponPercent, Value = 10, Quantity = 50, Weight = 20 }, new() { Type = PrizeType.FreeDelivery, Value = 2, Quantity = 50, Weight = 20 },
               new() { Type = PrizeType.Points, Value = 50, Quantity = 100, Weight = 20 }, new() { Type = PrizeType.Nothing, Weight = 40 }]
            : [new() { Type = PrizeType.CouponAmount, Value = 10, Quantity = 1 }];
        return await FormView(form);
    }

    public async Task<IActionResult> Edit(int id)
    {
        var g = await db.Giveaways.AsNoTracking().Include(x => x.Prizes).FirstOrDefaultAsync(x => x.GiveawayId == id && x.SellerId == SellerId);
        if (g is null) return NotFound();
        if (!g.CanEdit) return RedirectToAction(nameof(Details), new { id });
        return await FormView(new GiveawayForm
        {
            GiveawayId = g.GiveawayId, Kind = g.Kind, Title = g.Title, Description = g.Description, MinOrder = g.MinOrder,
            StartsOn = DateOnly.FromDateTime(g.StartsAtUtc.ToLocalTime()), EndsOn = DateOnly.FromDateTime(g.EndsAtUtc.ToLocalTime().AddDays(-1)),
            Prizes = g.Prizes.OrderBy(p => p.SortOrder).Select(p => new PrizeInput { Type = p.Type, Value = p.Value, ProductId = p.ProductId, Quantity = p.Quantity, Weight = p.Weight }).ToList()
        });
    }

    [HttpPost]
    public async Task<IActionResult> Save(GiveawayForm form)
    {
        var r = await games.SaveAsync(SellerId, form);
        if (!r.Succeeded)
        {
            ModelState.AddModelError(string.Empty, r.Error!);
            return await FormView(form);
        }
        TempData["Success"] = L["\"{0}\" was sent to the marketplace for approval.", r.Value!.Title].Value;
        return RedirectToAction(nameof(Details), new { id = r.Value.GiveawayId });
    }

    public async Task<IActionResult> Details(int id)
    {
        var g = await db.Giveaways.AsNoTracking().Include(x => x.Prizes).ThenInclude(p => p.Product)
            .Include(x => x.Entries).ThenInclude(e => e.Buyer)
            .FirstOrDefaultAsync(x => x.GiveawayId == id && x.SellerId == SellerId);
        return g is null ? NotFound() : View(g);
    }

    [HttpPost]
    public async Task<IActionResult> Cancel(int id)
    {
        var r = await games.CancelAsync(SellerId, id);
        if (r.Succeeded) TempData["Success"] = L["The game was cancelled."].Value;
        else TempData["Error"] = r.Error;
        return RedirectToAction(nameof(Details), new { id });
    }

    private async Task<IActionResult> FormView(GiveawayForm form)
    {
        while (form.Prizes.Count < Giveaway.MaxPrizes) form.Prizes.Add(new PrizeInput());
        ViewData["Products"] = await db.Products.AsNoTracking().Where(p => p.SellerId == SellerId && p.IsActive && !p.HiddenByAdmin && p.Approval == ProductApproval.Approved && !p.Variants.Any())
            .OrderBy(p => p.ProductName).Select(p => new SelectListItem(p.ProductName + " (" + p.Stock + ")", p.ProductId.ToString())).ToListAsync();
        return View("Form", form);
    }
}
