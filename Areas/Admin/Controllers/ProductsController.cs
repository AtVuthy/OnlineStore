using OnlineStore.Localization;
using Microsoft.Extensions.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Data;
using OnlineStore.Helpers;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Areas.Admin.Controllers;

/// <summary>Moderation of every listing in the marketplace.</summary>
[Area("Admin"), Authorize(Roles = Roles.Admin)]
[Authorize(Policy = StaffPolicies.Catalogue)]
public class ProductsController(ApplicationDbContext db, INotifier notifier, IStringLocalizer<SharedResource> L) : Controller
{
    public async Task<IActionResult> Index(string? q, int? categoryId, string? sellerId, bool? listed, int page = 1)
    {
        var query = db.Products.AsNoTracking().Include(p => p.Category).Include(p => p.Seller).AsQueryable();
        if (!string.IsNullOrWhiteSpace(q))
            query = query.Where(p => p.ProductName.Contains(q.Trim()) || (p.Seller!.StoreName != null && p.Seller.StoreName.Contains(q.Trim())));
        if (categoryId.HasValue) query = query.Where(p => p.CategoryId == categoryId);
        if (!string.IsNullOrEmpty(sellerId)) query = query.Where(p => p.SellerId == sellerId);
        if (listed.HasValue) query = query.Where(p => p.IsActive == listed);

        ViewData["Q"] = q; ViewData["Listed"] = listed;
        ViewData["Categories"] = (await db.Categories.AsNoTracking().OrderBy(c => c.CategoryName).ToListAsync())
            .Select(c => new SelectListItem(L[c.CategoryName], c.CategoryId.ToString(), c.CategoryId == categoryId)).ToList();
        ViewData["Sellers"] = await db.Users.AsNoTracking().Where(u => u.SellerStatus != SellerStatus.None).OrderBy(u => u.StoreName)
            .Select(u => new SelectListItem(u.StoreName ?? u.FullName, u.Id, u.Id == sellerId)).ToListAsync();
        return View(await PaginatedList<Product>.CreateAsync(query.OrderByDescending(p => p.CreatedAtUtc), page, 20));
    }

    [HttpPost]
    public async Task<IActionResult> ToggleListed(int id, string? returnUrl)
    {
        var p = await db.Products.FindAsync(id);
        if (p is null) return NotFound();
        p.IsActive = !p.IsActive;
        p.HiddenByAdmin = !p.IsActive;      // the seller can't list it again by themselves
        p.HiddenReason = p.IsActive ? null : L["Unlisted by the marketplace."].Value;
        await db.SaveChangesAsync();
        TempData["Success"] = (string)(p.IsActive ? L["\"{0}\" is listed again.", p.ProductName] : L["\"{0}\" was unlisted.", p.ProductName]);
        return !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction(nameof(Index));
    }

    /// <summary>Pick a product for "Popular right now" on the home page, or take it off again. Picked products come before the best sellers.</summary>
    [HttpPost]
    public async Task<IActionResult> ToggleFeatured(int id, string? returnUrl)
    {
        var p = await db.Products.FindAsync(id);
        if (p is null) return NotFound();
        if (p.FeaturedAtUtc is null && (!p.IsActive || p.Approval != ProductApproval.Approved))
            TempData["Error"] = (string)L["\"{0}\" is not on sale, so it can't be shown on the home page.", p.ProductName];
        else
        {
            p.FeaturedAtUtc = p.FeaturedAtUtc is null ? DateTime.UtcNow : null;
            await db.SaveChangesAsync();
            TempData["Success"] = (string)(p.FeaturedAtUtc is null ? L["\"{0}\" was taken off the home page.", p.ProductName]
                                                                 : L["\"{0}\" now shows first in Popular on the home page.", p.ProductName]);
        }
        return !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction(nameof(Index));
    }

    /// <summary>New products from sellers that wait for the marketplace (Admin → Settings → New products need approval).</summary>
    public async Task<IActionResult> Approvals() =>
        View(await db.Products.AsNoTracking().Include(p => p.Seller).Include(p => p.Category).Include(p => p.Images).Include(p => p.Variants)
            .Where(p => p.Approval == ProductApproval.Pending).OrderBy(p => p.CreatedAtUtc).Take(100).ToListAsync());

    [HttpPost]
    public async Task<IActionResult> Approve(int id) => await CheckAsync(id, true, null);

    [HttpPost]
    public async Task<IActionResult> Reject(int id, string? note) => await CheckAsync(id, false, note);

    private async Task<IActionResult> CheckAsync(int id, bool approve, string? note)
    {
        var p = await db.Products.FindAsync(id);
        if (p is null) return NotFound();
        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim()[..Math.Min(500, note.Trim().Length)];
        if (p.Approval != ProductApproval.Pending) TempData["Error"] = L["This product is not waiting for approval."].Value;
        else if (!approve && note is null) TempData["Error"] = L["Please write why, so the store can fix it."].Value;
        else
        {
            p.Approval = approve ? ProductApproval.Approved : ProductApproval.Rejected;
            p.ApprovalNote = note;
            p.ApprovalCheckedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync();
            await notifier.ProductCheckedAsync(p.ProductId);
            TempData["Success"] = approve ? L["\"{0}\" is approved and now on sale.", p.ProductName].Value
                                          : L["\"{0}\" was not approved. The store was told why.", p.ProductName].Value;
        }
        return RedirectToAction(nameof(Approvals));
    }
}
