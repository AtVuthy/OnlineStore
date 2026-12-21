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

public record DriverRow(ApplicationUser Driver, int Delivered, decimal CashHeld, double? Rating, int Ratings);

/// <summary>Approve or suspend delivery drivers, check their ID, and record cash they hand in.</summary>
[Area("Admin"), Authorize(Roles = Roles.Admin)]
[Authorize(Policy = StaffPolicies.People)]
public class DriversController(ApplicationDbContext db, IJobService jobs, IDriverDocuments documents, INotifier notifier, IGuideService guides, IStringLocalizer<SharedResource> L) : Controller
{
    public async Task<IActionResult> Index(DriverStatus? status)
    {
        var q = db.Users.AsNoTracking().Where(u => u.DriverStatus != DriverStatus.None && u.DeletedAtUtc == null);
        if (status.HasValue) q = q.Where(u => u.DriverStatus == status);
        var rows = await q.OrderBy(u => u.DriverStatus == DriverStatus.Pending ? 0 : 1).ThenBy(u => u.FullName)
            .Select(u => new DriverRow(u,
                db.DeliveryJobs.Count(j => j.DriverId == u.Id && j.Status == JobStatus.Delivered),
                db.DeliveryJobs.Where(j => j.DriverId == u.Id && j.Status == JobStatus.Delivered && j.CashSettledAtUtc == null).Sum(j => (decimal?)j.CashCollected) ?? 0,
                db.DeliveryJobs.Where(j => j.DriverId == u.Id && j.DriverRating != null).Average(j => (double?)j.DriverRating),
                db.DeliveryJobs.Count(j => j.DriverId == u.Id && j.DriverRating != null)))
            .ToListAsync();
        ViewData["Status"] = status;
        return View(rows);
    }

    public async Task<IActionResult> Details(string id)
    {
        var d = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id && u.DriverStatus != DriverStatus.None && u.DeletedAtUtc == null);
        if (d is null) return NotFound();
        ViewData["Jobs"] = await db.DeliveryJobs.AsNoTracking().Include(j => j.Order).Include(j => j.Seller)
            .Where(j => j.DriverId == id).OrderByDescending(j => j.CreatedAtUtc).Take(50).ToListAsync();
        ViewData["CashHeld"] = await jobs.CashHeldAsync(id);
        ViewData["Guide"] = await guides.StatusForAsync(d, Roles.Driver);
        ViewData["Rating"] = await jobs.RatingOfAsync(id);
        return View(d);
    }

    /// <summary>The ID card / licence photo (never public).</summary>
    public async Task<IActionResult> Document(string id)
    {
        var name = await db.Users.Where(u => u.Id == id).Select(u => u.DriverDocument).FirstOrDefaultAsync();
        var file = documents.Open(name);
        if (file is null) return NotFound();
        Response.Headers.CacheControl = "no-store";
        return File(file.Value.Stream, file.Value.ContentType);
    }

    [HttpPost, Authorize(Policy = StaffPolicies.Support)]
    public async Task<IActionResult> SetStatus(string id, DriverStatus status)
    {
        var d = await db.Users.FirstOrDefaultAsync(u => u.Id == id && u.DriverStatus != DriverStatus.None);
        if (d is null || status == DriverStatus.None) return NotFound();
        var changed = d.DriverStatus != status;
        d.DriverStatus = status;
        if (status != DriverStatus.Approved) d.DriverOnline = false;
        await db.SaveChangesAsync();
        if (changed) await notifier.DriverStatusChangedAsync(id);
        TempData["Success"] = (status == DriverStatus.Approved ? L["{0} is approved and can take deliveries.", d.FullName] : L["{0} is set to {1}.", d.FullName, status.Localized(L)]).Value;
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, Authorize(Policy = StaffPolicies.Finance)]
    public async Task<IActionResult> CashReceived(string id)
    {
        var held = await jobs.CashHeldAsync(id);
        var n = await jobs.SettleCashAsync(id, User.Identity?.Name ?? "admin");
        TempData[n > 0 ? "Success" : "Warning"] = n > 0 ? L["Cash of {0} received from the driver.", held.Money()].Value : L["This driver holds no cash."].Value;
        return RedirectToAction(nameof(Details), new { id });
    }
}
