using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using OnlineStore.Data;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Models.ViewModels;

namespace OnlineStore.Controllers;

/// <summary>
/// Coupon management shared by admins (marketplace coupons, SellerId = null) and sellers (their own coupons only).
/// Dates are entered as days in the store's time zone; a coupon is valid until the end of its last day.
/// </summary>
public abstract class CouponsControllerBase(ApplicationDbContext db, IStringLocalizer<SharedResource> L) : Controller
{
    /// <summary>null for the admin (marketplace coupons), the seller's id for sellers.</summary>
    protected abstract string? Owner { get; }

    private IQueryable<Coupon> Mine => Owner is null ? db.Coupons.Where(c => c.SellerId == null) : db.Coupons.Where(c => c.SellerId == Owner);

    public async Task<IActionResult> Index()
    {
        var rows = await Mine.AsNoTracking().OrderByDescending(c => c.CreatedAtUtc)
            .Select(c => new CouponRow(c, db.OrderCoupons.Count(oc => oc.CouponId == c.CouponId && oc.Order!.Status != OrderStatus.Cancelled)))
            .ToListAsync();
        ViewData["IsSeller"] = Owner is not null;
        return View("~/Views/Shared/Coupons/Index.cshtml", rows);
    }

    public IActionResult Create() => Form(new CouponFormViewModel());

    [HttpPost]
    public async Task<IActionResult> Create(CouponFormViewModel input)
    {
        Validate(input);
        var code = input.Code.Trim().ToUpperInvariant();
        if (await db.Coupons.AnyAsync(c => c.Code == code)) ModelState.AddModelError(nameof(input.Code), L["The code {0} is already used.", code]);
        if (!ModelState.IsValid) return Form(input);
        var c = new Coupon { SellerId = Owner };
        Map(input, c);
        db.Coupons.Add(c);
        await db.SaveChangesAsync();
        TempData["Success"] = L["Coupon {0} was created.", c.Code].Value;
        return RedirectToAction(nameof(Index));
    }

    public async Task<IActionResult> Edit(int id)
    {
        var c = await Mine.AsNoTracking().FirstOrDefaultAsync(x => x.CouponId == id);
        if (c is null) return NotFound();
        return Form(new CouponFormViewModel
        {
            CouponId = c.CouponId, Code = c.Code, Description = c.Description, Type = c.Type, Value = c.Value, MinSubtotal = c.MinSubtotal,
            MaxDiscount = c.MaxDiscount, UsageLimit = c.UsageLimit, PerBuyerLimit = c.PerBuyerLimit, IsActive = c.IsActive,
            StartDate = c.StartsAtUtc is { } s ? DateOnly.FromDateTime(s.ToLocalTime()) : null,
            EndDate = c.EndsAtUtc is { } e ? DateOnly.FromDateTime(e.ToLocalTime().AddDays(-1)) : null
        });
    }

    [HttpPost]
    public async Task<IActionResult> Edit(int id, CouponFormViewModel input)
    {
        var c = await Mine.FirstOrDefaultAsync(x => x.CouponId == id);
        if (c is null) return NotFound();
        input.CouponId = id;
        Validate(input);
        var code = input.Code.Trim().ToUpperInvariant();
        if (await db.Coupons.AnyAsync(x => x.Code == code && x.CouponId != id)) ModelState.AddModelError(nameof(input.Code), L["The code {0} is already used.", code]);
        if (!ModelState.IsValid) return Form(input);
        Map(input, c);
        await db.SaveChangesAsync();
        TempData["Success"] = L["Coupon {0} was saved.", c.Code].Value;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Delete(int id)
    {
        var c = await Mine.FirstOrDefaultAsync(x => x.CouponId == id);
        if (c is null) return NotFound();
        if (await db.OrderCoupons.AnyAsync(oc => oc.CouponId == id))
        {
            c.IsActive = false; // keep history on old orders
            TempData["Warning"] = L["Coupon {0} was used on orders, so it was switched off instead of deleted.", c.Code].Value;
        }
        else
        {
            db.Coupons.Remove(c);
            TempData["Success"] = L["Coupon {0} was deleted.", c.Code].Value;
        }
        await db.SaveChangesAsync();
        return RedirectToAction(nameof(Index));
    }

    private IActionResult Form(CouponFormViewModel model)
    {
        ViewData["IsSeller"] = Owner is not null;
        return View("~/Views/Shared/Coupons/Form.cshtml", model);
    }

    private void Validate(CouponFormViewModel m)
    {
        if (m.Type == CouponType.Percent && m.Value > 100) ModelState.AddModelError(nameof(m.Value), L["A percentage can be at most 100."]);
        if (m.StartDate is { } s && m.EndDate is { } e && e < s) ModelState.AddModelError(nameof(m.EndDate), L["The end date must be on or after the start date."]);
    }

    private static void Map(CouponFormViewModel m, Coupon c)
    {
        c.Code = m.Code.Trim().ToUpperInvariant();
        c.Description = m.Description?.Trim();
        c.Type = m.Type;
        c.Value = Math.Round(m.Value, 2);
        c.MinSubtotal = Math.Round(m.MinSubtotal, 2);
        c.MaxDiscount = m.Type == CouponType.Percent ? m.MaxDiscount : null;
        c.UsageLimit = m.UsageLimit;
        c.PerBuyerLimit = m.PerBuyerLimit;
        c.IsActive = m.IsActive;
        c.StartsAtUtc = m.StartDate?.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local).ToUniversalTime();
        c.EndsAtUtc = m.EndDate?.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Local).ToUniversalTime();
    }
}
