using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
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

namespace OnlineStore.Areas.Seller.Controllers;

/// <summary>Return requests for the seller's items: approve (send back / keep it), refuse, and confirm the item came back.</summary>
[Area("Seller"), Authorize(Roles = Roles.Seller)]
public class ReturnsController(ApplicationDbContext db, IReturnService returns, IReturnPhotos photos, UserManager<ApplicationUser> userManager,
    IOptions<StoreSettings> store, IStringLocalizer<SharedResource> L) : Controller
{
    private string SellerId => userManager.GetUserId(User)!;

    public async Task<IActionResult> Index(ReturnStatus? status, int page = 1)
    {
        var q = db.ReturnRequests.AsNoTracking().Include(r => r.Buyer).Include(r => r.OrderItem).ThenInclude(i => i!.Order).Where(r => r.SellerId == SellerId);
        if (status.HasValue) q = q.Where(r => r.Status == status);
        ViewData["Status"] = status;
        ViewData["Settings"] = store.Value;
        return View(await PaginatedList<ReturnRequest>.CreateAsync(
            q.OrderBy(r => r.Status == ReturnStatus.Requested ? 0 : r.Status == ReturnStatus.Approved ? 1 : r.Status == ReturnStatus.Disputed ? 2 : 3).ThenByDescending(r => r.CreatedAtUtc), page, 20));
    }

    public async Task<IActionResult> Details(int id)
    {
        var r = await ReturnQueries.Full(db).FirstOrDefaultAsync(x => x.ReturnRequestId == id && x.SellerId == SellerId);
        if (r is null) return NotFound();
        ViewData["Settings"] = store.Value;
        return View(r);
    }

    [HttpPost]
    public async Task<IActionResult> Approve(int id, bool keepItem, [StringLength(1000)] string? note)
    {
        var r = await returns.ApproveAsync(id, SellerId, note, keepItem);
        TempData[r.Succeeded ? "Success" : "Error"] = r.Succeeded
            ? (keepItem ? L["Refund approved. The marketplace will send the money to the buyer."] : L["Approved. The buyer was told how to send the item back."]).Value
            : r.Error;
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> Reject(int id, [StringLength(1000)] string? note)
    {
        var r = await returns.RejectAsync(id, SellerId, note ?? "");
        TempData[r.Succeeded ? "Success" : "Error"] = r.Succeeded ? L["The return was refused. The buyer can ask the marketplace to decide."].Value : r.Error;
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> Received(int id, bool restock)
    {
        var r = await returns.ReceivedAsync(id, SellerId, restock);
        TempData[r.Succeeded ? "Success" : "Error"] = r.Succeeded ? L["Item received. The marketplace will refund the buyer."].Value : r.Error;
        return RedirectToAction(nameof(Details), new { id });
    }

    public async Task<IActionResult> Photo(int id, int n)
    {
        var r = await db.ReturnRequests.AsNoTracking().FirstOrDefaultAsync(x => x.ReturnRequestId == id && x.SellerId == SellerId);
        return ReturnQueries.PhotoResult(this, photos, r, n);
    }
}
