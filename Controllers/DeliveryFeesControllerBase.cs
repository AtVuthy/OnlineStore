using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using OnlineStore.Data;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Models.ViewModels;
using OnlineStore.Services;

namespace OnlineStore.Controllers;

/// <summary>
/// Delivery price per province. Sellers set their own (they ship and receive the fee); the admin sets the
/// marketplace defaults, which apply to sellers who have not set prices yet.
/// </summary>
public abstract class DeliveryFeesControllerBase(ApplicationDbContext db, IDeliveryService delivery, IStringLocalizer<SharedResource> L) : Controller
{
    /// <summary>null = the marketplace defaults (admin); otherwise the seller's id.</summary>
    protected abstract string? Owner { get; }

    public async Task<IActionResult> Index()
    {
        var own = Owner is null ? await delivery.MarketplaceAsync() : await delivery.SellerProfileAsync(Owner);
        var source = own ?? await delivery.MarketplaceAsync();   // a seller without prices starts from the marketplace's
        var model = new DeliveryFeesViewModel
        {
            DefaultFee = source.DefaultFee, FreeOver = source.FreeOver, IsSeller = Owner is not null, UsingMarketplace = Owner is not null && own is null,
            Rows = Provinces.All.Select(p =>
            {
                var r = source.Rates.FirstOrDefault(x => x.Province == p);
                return new DeliveryRowInput { Province = p, Fee = r?.Fee, NoDelivery = r?.NoDelivery ?? false };
            }).ToList()
        };
        await CourierViewData();
        return View("~/Views/Shared/DeliveryFees/Index.cshtml", model);
    }

    private async Task CourierViewData()
    {
        if (Owner is null) return;
        ViewData["AllCouriers"] = await db.Couriers.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ToListAsync();
        ViewData["MyCouriers"] = await db.SellerCouriers.AsNoTracking().Where(c => c.SellerId == Owner).ToListAsync();
    }

    /// <summary>Seller only: the couriers they use (their short list when shipping) and the default one.</summary>
    [HttpPost]
    public async Task<IActionResult> Couriers(List<int>? courierIds, int? defaultCourierId)
    {
        if (Owner is null) return NotFound();
        var valid = await db.Couriers.Where(c => c.IsActive).Select(c => c.CourierId).ToListAsync();
        var chosen = (courierIds ?? []).Where(valid.Contains).Distinct().ToList();
        if (defaultCourierId is { } d && valid.Contains(d) && !chosen.Contains(d)) chosen.Add(d);
        await db.SellerCouriers.Where(c => c.SellerId == Owner).ExecuteDeleteAsync();
        db.SellerCouriers.AddRange(chosen.Select(id => new SellerCourier { SellerId = Owner, CourierId = id, IsDefault = id == defaultCourierId }));
        await db.SaveChangesAsync();
        TempData["Success"] = L["Your delivery companies were saved."].Value;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Index(DeliveryFeesViewModel input)
    {
        // Only the 25 known provinces, each once.
        input.Rows = input.Rows.Where(r => Provinces.IsValid(r.Province)).DistinctBy(r => r.Province).ToList();
        if (input.Rows.Count > 0 && input.Rows.All(r => r.NoDelivery))
            ModelState.AddModelError(string.Empty, L["Please keep at least one province where you deliver."]);
        if (!ModelState.IsValid)
        {
            input.IsSeller = Owner is not null;
            foreach (var p in Provinces.All.Where(p => input.Rows.All(r => r.Province != p))) input.Rows.Add(new DeliveryRowInput { Province = p });
            input.Rows = input.Rows.OrderBy(r => Array.IndexOf(Provinces.All, r.Province)).ToList();
            await CourierViewData();
            return View("~/Views/Shared/DeliveryFees/Index.cshtml", input);
        }

        var profile = Owner is null ? await delivery.MarketplaceAsync() : await delivery.SellerProfileAsync(Owner);
        if (profile is null)
        {
            profile = new DeliveryProfile { SellerId = Owner };
            db.DeliveryProfiles.Add(profile);
        }
        profile.DefaultFee = Math.Round(input.DefaultFee, 2);
        profile.FreeOver = input.FreeOver is { } f ? Math.Round(f, 2) : null;
        profile.UpdatedAtUtc = DateTime.UtcNow;
        db.DeliveryRates.RemoveRange(profile.Rates);
        profile.Rates = input.Rows.Where(r => r.Fee.HasValue || r.NoDelivery)
            .Select(r => new DeliveryRate { Province = r.Province, Fee = r.NoDelivery ? null : Math.Round(r.Fee!.Value, 2), NoDelivery = r.NoDelivery }).ToList();
        await db.SaveChangesAsync();
        TempData["Success"] = L["Delivery fees saved. New orders use them right away."].Value;
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Seller only: drop their own prices and use the marketplace's again.</summary>
    [HttpPost]
    public async Task<IActionResult> UseMarketplace()
    {
        if (Owner is null) return NotFound();
        await db.DeliveryProfiles.Where(p => p.SellerId == Owner).ExecuteDeleteAsync();
        TempData["Success"] = L["You now use the marketplace delivery fees."].Value;
        return RedirectToAction(nameof(Index));
    }
}
