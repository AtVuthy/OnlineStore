using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using OnlineStore.Data;
using OnlineStore.Helpers;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Areas.Admin.Controllers;

/// <summary>Seller payout requests: the admin transfers the money (outside the app) and records the reference.</summary>
[Area("Admin"), Authorize(Roles = Roles.Admin)]
[Authorize(Policy = StaffPolicies.Finance)]
public class PayoutsController(ApplicationDbContext db, IPayoutService payouts, IExportService export, IStringLocalizer<SharedResource> L) : Controller
{
    public async Task<IActionResult> Index(PayoutStatus? status, int page = 1)
    {
        var q = db.SellerPayouts.AsNoTracking().Include(p => p.Seller).AsQueryable();
        if (status.HasValue) q = q.Where(p => p.Status == status);
        ViewData["Status"] = status;
        ViewData["Commission"] = await db.OrderItems.Where(i => i.FulfilmentStatus == FulfilmentStatus.Delivered).SumAsync(i => (decimal?)i.CommissionAmount) ?? 0;
        ViewData["OwedToSellers"] = await db.OrderItems.Where(i => i.PayoutId == null && i.FulfilmentStatus == FulfilmentStatus.Delivered && i.Order!.Payment!.Status == PaymentStatus.Paid)
            .SumAsync(i => (decimal?)i.SellerEarning) ?? 0;
        return View(await PaginatedList<SellerPayout>.CreateAsync(q.OrderBy(p => p.Status == PayoutStatus.Requested ? 0 : 1).ThenByDescending(p => p.RequestedAtUtc), page, 20));
    }

    public async Task<IActionResult> Export(PayoutStatus? status, DateOnly? from, DateOnly? to, string? format)
    {
        var (start, end) = ExportRange.Of(from, to);
        var q = db.SellerPayouts.Where(p => p.RequestedAtUtc >= start && p.RequestedAtUtc < end);
        if (status.HasValue) q = q.Where(p => p.Status == status);
        var file = export.Build([await export.PayoutsAsync(q)], format, "payouts");
        return File(file.Content, file.ContentType, file.FileName);
    }

    public async Task<IActionResult> Details(int id)
    {
        var p = await db.SellerPayouts.AsNoTracking().Include(x => x.Seller).Include(x => x.Items).ThenInclude(i => i.Order).Include(x => x.Jobs).ThenInclude(j => j.Order).Include(x => x.Rewards).Include(x => x.BannerFees).ThenInclude(f => f.Items).ThenInclude(i => i.Product)
            .FirstOrDefaultAsync(x => x.PayoutId == id);
        return p is null ? NotFound() : View(p);
    }

    [HttpPost]
    public async Task<IActionResult> MarkPaid(int id, string? reference)
    {
        var r = await payouts.MarkPaidAsync(id, User.Identity?.Name ?? "admin", reference);
        TempData[r.Succeeded ? "Success" : "Error"] = r.Succeeded ? L["Payout marked as paid. The seller was notified."].Value : r.Error;
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> Reject(int id, string? reason)
    {
        var r = await payouts.RejectAsync(id, User.Identity?.Name ?? "admin", reason);
        TempData[r.Succeeded ? "Success" : "Error"] = r.Succeeded ? L["Payout rejected. The amount is back in the seller's balance."].Value : r.Error;
        return RedirectToAction(nameof(Details), new { id });
    }
}
