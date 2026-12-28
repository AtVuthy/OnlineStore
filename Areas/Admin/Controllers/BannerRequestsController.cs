using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using OnlineStore.Data;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Areas.Admin.Controllers;

/// <summary>Admin → Banner requests: sellers ask for a product to be shown in a home page banner; the admin picks the banner or says no.</summary>
[Area("Admin"), Authorize(Roles = Roles.Admin)]
[Authorize(Policy = StaffPolicies.Catalogue)]
public class BannerRequestsController(ApplicationDbContext db, IBannerRequestService requests, IStringLocalizer<SharedResource> L) : Controller
{
    public async Task<IActionResult> Index(string tab = "pending")
    {
        var q = db.BannerRequests.AsNoTracking().Include(r => r.Seller).Include(r => r.Items).ThenInclude(i => i.Product).Include(r => r.Banner).AsQueryable();
        tab = tab is "answered" or "all" ? tab : "pending";
        q = tab switch
        {
            "answered" => q.Where(r => r.Status != BannerRequestStatus.Pending),
            "all" => q,
            _ => q.Where(r => r.Status == BannerRequestStatus.Pending)
        };
        ViewData["Tab"] = tab;
        ViewData["PendingCount"] = await db.BannerRequests.CountAsync(r => r.Status == BannerRequestStatus.Pending);
        // Banners that can take one more picture.
        ViewData["Banners"] = await db.Banners.AsNoTracking().Where(b => b.Style != BannerStyle.Classic && b.Images.Count < Banner.MaxImages)
            .OrderBy(b => b.SortOrder).ThenBy(b => b.BannerId).Select(b => new BannerChoice(b.BannerId, b.Title, b.Style, b.Images.Count)).ToListAsync();
        return View(await q.OrderByDescending(r => r.BannerRequestId).Take(200).ToListAsync());
    }

    [HttpPost]
    public async Task<IActionResult> Approve(int id, int bannerId, decimal? fee)
    {
        var r = await requests.ApproveAsync(id, bannerId, User.Identity?.Name ?? "admin", fee);
        if (r.Succeeded) TempData["Success"] = L["Approved. The product is now a picture in the banner."].Value;
        else TempData["Error"] = r.Error;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Reject(int id, string? note)
    {
        var r = await requests.RejectAsync(id, note, User.Identity?.Name ?? "admin");
        if (r.Succeeded) TempData["Success"] = L["The request was rejected."].Value;
        else TempData["Error"] = r.Error;
        return RedirectToAction(nameof(Index));
    }
}

public record BannerChoice(int BannerId, string Title, BannerStyle Style, int Pictures);
