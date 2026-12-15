using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using OnlineStore.Data;
using OnlineStore.Helpers;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Areas.Seller.Controllers;

/// <summary>Store settings the seller changes: which of the payment methods allowed by the marketplace their store takes.</summary>
[Area("Seller"), Authorize(Roles = Roles.Seller)]
public class SettingsController(ApplicationDbContext db, UserManager<ApplicationUser> userManager, IMarketplaceSettings settings, IStringLocalizer<SharedResource> L) : Controller
{
    public async Task<IActionResult> Payments()
    {
        var me = await userManager.GetUserAsync(User);
        if (me is null) return Challenge();
        ViewData["Allowed"] = StorePayments.Allowed(me);
        ViewData["Enabled"] = StorePayments.Enabled(me);
        ViewData["PhotoLimit"] = await settings.PhotoLimitAsync(me.Id);
        return View();
    }

    [HttpPost]
    public async Task<IActionResult> Payments(List<PaymentMethod>? enabled)
    {
        var me = await db.Users.FindAsync(userManager.GetUserId(User));
        if (me is null) return Challenge();
        var allowed = StorePayments.Allowed(me);
        var on = (enabled ?? []).Where(allowed.Contains).ToHashSet();
        if (on.Count == 0)
        {
            TempData["Error"] = L["Keep at least one payment method on, or buyers cannot order from your store."].Value;
            return RedirectToAction(nameof(Payments));
        }
        // Store what the seller switched off: methods the admin allows later are then on by default.
        me.DisabledPaymentMethods = StorePayments.Join(allowed.Where(m => !on.Contains(m)));
        if (me.DisabledPaymentMethods == "") me.DisabledPaymentMethods = null;
        await db.SaveChangesAsync();
        TempData["Success"] = L["Payment methods saved."].Value;
        return RedirectToAction(nameof(Payments));
    }

    /// <summary>Store location pin: drivers get directions to the pickup.</summary>
    public async Task<IActionResult> Location()
    {
        var me = await userManager.GetUserAsync(User);
        return me is null ? Challenge() : View(me);
    }

    [HttpPost]
    public async Task<IActionResult> Location(decimal? latitude, decimal? longitude)
    {
        var me = await db.Users.FindAsync(userManager.GetUserId(User));
        if (me is null) return Challenge();
        if ((latitude is not null || longitude is not null) && !OnlineStore.Helpers.Geo.InCambodia(latitude, longitude))
        {
            TempData["Error"] = L["Please put the pin inside Cambodia."].Value;
            return RedirectToAction(nameof(Location));
        }
        (me.StoreLatitude, me.StoreLongitude) = OnlineStore.Helpers.Geo.Clean(latitude, longitude);
        await db.SaveChangesAsync();
        TempData["Success"] = (me.StoreLatitude is null ? L["Store pin removed."] : L["Store location saved. Drivers now get directions to your store."]).Value;
        return RedirectToAction(nameof(Location));
    }

    /// <summary>Optional coupon in "you left items in your cart" e-mails for this store's items.</summary>
    public async Task<IActionResult> CartReminder()
    {
        var me = await userManager.GetUserAsync(User);
        if (me is null) return Challenge();
        var s = await settings.GetAsync();
        ViewData["Enabled"] = s.CartRemindersEnabled;
        ViewData["Hours"] = s.CartReminderHours;
        var since = DateTime.UtcNow.AddDays(-30);
        ViewData["Given"] = await db.Coupons.CountAsync(c => c.SellerId == me.Id && c.Code.StartsWith("BACK") && c.CreatedAtUtc > since);
        ViewData["Used"] = await db.OrderCoupons.CountAsync(oc => oc.Coupon!.SellerId == me.Id && oc.Coupon.Code.StartsWith("BACK") && oc.Coupon.CreatedAtUtc > since && oc.Order!.Status != OrderStatus.Cancelled);
        return View(me);
    }

    [HttpPost]
    public async Task<IActionResult> CartReminder(int couponPercent)
    {
        var me = await db.Users.FindAsync(userManager.GetUserId(User));
        if (me is null) return Challenge();
        if (couponPercent is < 0 or > 30)
        {
            TempData["Error"] = L["The coupon must be from 0% to 30%."].Value;
            return RedirectToAction(nameof(CartReminder));
        }
        me.CartReminderCouponPercent = couponPercent;
        await db.SaveChangesAsync();
        TempData["Success"] = (couponPercent == 0 ? L["Saved. Cart reminders for your items are sent without a coupon."] : L["Saved. Buyers who leave your items in their cart get {0}% off (one use, 3 days).", couponPercent]).Value;
        return RedirectToAction(nameof(CartReminder));
    }

    /// <summary>Store holiday: the seller closes the store for some days; it opens again by itself the day after.</summary>
    public async Task<IActionResult> Holiday()
    {
        var me = await userManager.GetUserAsync(User);
        if (me is null) return Challenge();
        ViewData["Today"] = DateOnly.FromDateTime(DateTime.Now);
        return View(me);
    }

    public const int HolidayMaxDays = 60;

    [HttpPost]
    public async Task<IActionResult> Holiday(DateOnly? from, DateOnly? until, string? message)
    {
        var me = await db.Users.FindAsync(userManager.GetUserId(User));
        if (me is null) return Challenge();
        var today = DateOnly.FromDateTime(DateTime.Now);
        message = string.IsNullOrWhiteSpace(message) ? null : message.Trim();
        string? error = null;
        if (from is null || until is null) error = L["Please choose the first and the last day the store is closed."];
        else if (from < today) error = L["The first day can't be in the past."];
        else if (until < from) error = L["The last day must be on or after the first day."];
        else if (until.Value.DayNumber - from.Value.DayNumber + 1 > HolidayMaxDays) error = L["A holiday can be at most {0} days.", HolidayMaxDays];
        else if (from > today.AddYears(1)) error = L["The holiday must start within a year."];
        else if (message?.Length > 200) error = L["The note can be at most 200 characters."];
        if (error is not null)
        {
            TempData["Error"] = error;
            return RedirectToAction(nameof(Holiday));
        }
        me.HolidayFrom = from; me.HolidayUntil = until; me.HolidayMessage = message;
        await db.SaveChangesAsync();
        TempData["Success"] = L["Holiday saved. From {0} to {1} buyers can't order from your store; it opens again by itself on {2}.",
            from!.Value.ToDate(), until!.Value.ToDate(), until.Value.AddDays(1).ToDate()].Value;
        return RedirectToAction(nameof(Holiday));
    }

    /// <summary>Ends or cancels the holiday: the store is open again straight away.</summary>
    [HttpPost]
    public async Task<IActionResult> EndHoliday()
    {
        var me = await db.Users.FindAsync(userManager.GetUserId(User));
        if (me is null) return Challenge();
        me.HolidayFrom = null; me.HolidayUntil = null; me.HolidayMessage = null;
        await db.SaveChangesAsync();
        TempData["Success"] = L["Your store is open. Buyers can order again."].Value;
        return RedirectToAction(nameof(Holiday));
    }
}
