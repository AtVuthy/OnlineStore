using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using OnlineStore.Data;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Controllers;

public record CharityCard(CharityCampaign Campaign, CharityTotals Totals);

public class CharityDetailsModel
{
    public CharityCampaign Campaign { get; set; } = null!;
    public CharityTotals Totals { get; set; } = new(0, 0, 0);
    public List<CharityThanks> Thanks { get; set; } = [];
    public StoreSettings Store { get; set; } = new();
    public List<CharityDonation> Mine { get; set; } = [];
    public string? Phone { get; set; }
}

/// <summary>Charity campaigns: everyone can read them, signed-in people give money (bank transfer) or supplies.</summary>
[EnableRateLimiting(RequestLimits.Forms)]
public class CharityController(ApplicationDbContext db, ICharityService charity, UserManager<ApplicationUser> userManager, IOptions<StoreSettings> store, IStringLocalizer<SharedResource> L) : Controller
{
    private string UserId => userManager.GetUserId(User)!;

    [AllowAnonymous]
    public async Task<IActionResult> Index()
    {
        var all = await db.CharityCampaigns.AsNoTracking().Where(c => c.IsActive).OrderByDescending(c => c.CreatedAtUtc).Take(60).ToListAsync();
        var cards = new List<CharityCard>();
        foreach (var c in all.OrderByDescending(c => c.IsOpen).ThenByDescending(c => c.CreatedAtUtc))
            cards.Add(new CharityCard(c, await charity.TotalsAsync(c.CharityCampaignId)));
        return View(cards);
    }

    [AllowAnonymous]
    public async Task<IActionResult> Details(int id)
    {
        var c = await db.CharityCampaigns.AsNoTracking().Include(x => x.Updates.OrderByDescending(u => u.CreatedAtUtc)).FirstOrDefaultAsync(x => x.CharityCampaignId == id && x.IsActive);
        if (c is null) return NotFound();
        var model = new CharityDetailsModel { Campaign = c, Totals = await charity.TotalsAsync(id), Thanks = await charity.ThanksAsync(id), Store = store.Value };
        if (User.Identity?.IsAuthenticated == true)
        {
            model.Mine = await db.CharityDonations.AsNoTracking().Where(d => d.CharityCampaignId == id && d.DonorId == UserId).OrderByDescending(d => d.CreatedAtUtc).Take(20).ToListAsync();
            model.Phone = await db.Users.Where(u => u.Id == UserId).Select(u => u.PhoneNumber).FirstOrDefaultAsync();
        }
        return View(model);
    }

    /// <summary>The one form on the campaign page: money, supplies or both.</summary>
    [HttpPost, Authorize]
    public async Task<IActionResult> Give(int id, decimal? amount, string? transferReference, string? supplies, HandOver? handOver, string? address, string? phone, string? message, bool anonymous)
    {
        var r = await charity.GiveAsync(UserId, id, amount, transferReference, supplies, handOver, address, phone, message, anonymous);
        TempData[r.Succeeded ? "Success" : "Error"] = r.Succeeded
            ? (r.Value!.Count > 1 ? L["Thank you! We will check your transfer and contact you about the supplies. You get a receipt for each when it has arrived."]
                : r.Value[0].Kind == DonationKind.Money ? L["Thank you! We will check your transfer and send you a receipt as soon as we have it."]
                : L["Thank you! Our team will contact you about the supplies."]).Value
            : r.Error ?? "";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, Authorize]
    public async Task<IActionResult> GiveMoney(int id, decimal amount, string? transferReference, string? message, bool anonymous)
    {
        var r = await charity.GiveMoneyAsync(UserId, id, amount, transferReference, message, anonymous);
        TempData[r.Succeeded ? "Success" : "Error"] = r.Succeeded
            ? L["Thank you! We will check your transfer and send you a receipt as soon as we have it."].Value : r.Error ?? "";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, Authorize]
    public async Task<IActionResult> GiveSupplies(int id, string? supplies, HandOver? handOver, string? address, string? phone, string? message, bool anonymous)
    {
        var r = await charity.GiveSuppliesAsync(UserId, id, supplies, handOver, address, phone, message, anonymous);
        TempData[r.Succeeded ? "Success" : "Error"] = r.Succeeded
            ? L["Thank you! Our team will contact you about the supplies."].Value : r.Error ?? "";
        return RedirectToAction(nameof(Details), new { id });
    }

    [Authorize]
    public async Task<IActionResult> Mine() =>
        View(await db.CharityDonations.AsNoTracking().Include(d => d.Campaign).Where(d => d.DonorId == UserId).OrderByDescending(d => d.CreatedAtUtc).Take(100).ToListAsync());
}
