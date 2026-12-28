using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using OnlineStore.Data;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Areas.Seller.Controllers;

/// <summary>Seller Center → Promote my products: ask the marketplace to show a product in a home page banner.</summary>
[Area("Seller"), Authorize(Roles = Roles.Seller)]
public class PromotionsController(ApplicationDbContext db, IBannerRequestService requests, IMarketplaceSettings marketplace, UserManager<ApplicationUser> users, IStringLocalizer<SharedResource> L) : Controller
{
    private string SellerId => users.GetUserId(User)!;

    public async Task<IActionResult> Index()
    {
        ViewData["Products"] = await db.Products.AsNoTracking().Where(p => p.SellerId == SellerId && p.IsActive && p.Approval == ProductApproval.Approved)
            .OrderBy(p => p.ProductName).Select(p => new { p.ProductId, p.ProductName, HasPhoto = p.ImageUrl != null }).ToListAsync();
        ViewData["Results"] = await BannerReports.PicturesAsync(db, 30, SellerId);
        ViewData["Fee"] = Math.Round((await marketplace.GetAsync()).BannerFeePerProduct, 2);
        var list = await db.BannerRequests.AsNoTracking().Include(r => r.Items).ThenInclude(i => i.Product).Include(r => r.Banner)
            .Where(r => r.SellerId == SellerId).OrderByDescending(r => r.BannerRequestId).Take(100).ToListAsync();
        return View(list);
    }

    [HttpPost]
    public async Task<IActionResult> Submit(int[] productIds, string? note)
    {
        // A picture per product is optional: the file input of a product is named picture_<product number>.
        var chosen = productIds.Distinct().Select(id => new BannerRequestProduct(id, Request.Form.Files.GetFile("picture_" + id))).ToList();
        var r = await requests.SubmitAsync(SellerId, chosen, note);
        if (r.Succeeded) TempData["Success"] = L["Your request was sent. The marketplace will answer soon."].Value;
        else TempData["Error"] = r.Error;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Cancel(int id)
    {
        var r = await requests.CancelAsync(SellerId, id);
        if (r.Succeeded) TempData["Success"] = L["The request was cancelled."].Value;
        else TempData["Error"] = r.Error;
        return RedirectToAction(nameof(Index));
    }
}
