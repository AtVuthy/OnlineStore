using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using OnlineStore.Controllers;
using OnlineStore.Data;
using OnlineStore.Helpers;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Areas.Admin.Controllers;

/// <summary>All returns; the admin decides the disputed ones (refund, refund and keep, or close).</summary>
[Area("Admin"), Authorize(Roles = Roles.Admin)]
[Authorize(Policy = StaffPolicies.Support)]
public class ReturnsController(ApplicationDbContext db, IReturnService returns, IReturnPhotos photos, IExportService export,
    IOptions<StoreSettings> store, IStringLocalizer<SharedResource> L) : Controller
{
    public async Task<IActionResult> Index(ReturnStatus? status, int page = 1)
    {
        var q = db.ReturnRequests.AsNoTracking().Include(r => r.Buyer).Include(r => r.Seller).Include(r => r.OrderItem).ThenInclude(i => i!.Order).AsQueryable();
        if (status.HasValue) q = q.Where(r => r.Status == status);
        ViewData["Status"] = status;
        ViewData["Disputed"] = await db.ReturnRequests.CountAsync(r => r.Status == ReturnStatus.Disputed);
        return View(await PaginatedList<ReturnRequest>.CreateAsync(
            q.OrderBy(r => r.Status == ReturnStatus.Disputed ? 0 : 1).ThenByDescending(r => r.CreatedAtUtc), page, 20));
    }

    public async Task<IActionResult> Export(ReturnStatus? status, DateOnly? from, DateOnly? to, string? format)
    {
        var (start, end) = ExportRange.Of(from, to);
        var q = db.ReturnRequests.Where(r => r.CreatedAtUtc >= start && r.CreatedAtUtc < end);
        if (status.HasValue) q = q.Where(r => r.Status == status);
        var file = export.Build([await export.ReturnsAsync(q)], format, "returns");
        return File(file.Content, file.ContentType, file.FileName);
    }

    public async Task<IActionResult> Details(int id)
    {
        var r = await ReturnQueries.Full(db).FirstOrDefaultAsync(x => x.ReturnRequestId == id);
        if (r is null) return NotFound();
        ViewData["Settings"] = store.Value;
        return View(r);
    }

    [HttpPost]
    public async Task<IActionResult> Decide(int id, string? decision, [StringLength(1000)] string? note)
    {
        var (refund, keep) = decision switch { "keep" => (true, true), "return" => (true, false), _ => (false, false) };
        var r = await returns.AdminDecideAsync(id, refund, keep, note ?? "", User.Identity?.Name ?? "admin");
        TempData[r.Succeeded ? "Success" : "Error"] = r.Succeeded ? L["Decision saved. The buyer and the store were told."].Value : r.Error;
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> Received(int id, bool restock)
    {
        var r = await returns.ReceivedAsync(id, null, restock);
        TempData[r.Succeeded ? "Success" : "Error"] = r.Succeeded ? L["Item received. The buyer's refund is now due."].Value : r.Error;
        return RedirectToAction(nameof(Details), new { id });
    }

    public async Task<IActionResult> Photo(int id, int n) =>
        ReturnQueries.PhotoResult(this, photos, await db.ReturnRequests.AsNoTracking().FirstOrDefaultAsync(x => x.ReturnRequestId == id), n);
}
