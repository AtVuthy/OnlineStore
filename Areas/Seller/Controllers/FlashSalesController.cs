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

public class SellerFlashSaleRow
{
    public FlashSale Sale { get; set; } = null!;
    public List<Product> Joined { get; set; } = [];
    public List<Product> CanJoin { get; set; } = [];
}

/// <summary>Seller Center → Flash sales: choose which products join the marketplace's flash sales.</summary>
[Area("Seller"), Authorize(Roles = Roles.Seller)]
public class FlashSalesController(ApplicationDbContext db, IFlashSaleService sales, UserManager<ApplicationUser> users, IStringLocalizer<SharedResource> L) : Controller
{
    private string SellerId => users.GetUserId(User)!;

    public async Task<IActionResult> Index()
    {
        var now = DateTime.UtcNow;
        var campaigns = await db.FlashSales.AsNoTracking().Where(f => f.EndsAtUtc > now).OrderBy(f => f.StartsAtUtc).ToListAsync();
        var mine = await db.Products.AsNoTracking().Include(p => p.FlashSale)
            .Where(p => p.SellerId == SellerId && p.IsActive && !p.HiddenByAdmin && p.Approval == ProductApproval.Approved).OrderBy(p => p.ProductName).ToListAsync();
        var rows = campaigns.Select(f => new SellerFlashSaleRow
        {
            Sale = f,
            Joined = mine.Where(p => p.FlashSaleId == f.FlashSaleId).ToList(),
            CanJoin = mine.Where(p => p.FlashSale is null || p.FlashSale.EndsAtUtc <= now).ToList()
        }).ToList();
        return View(rows);
    }

    [HttpPost]
    public async Task<IActionResult> Join(int id, int[] productIds)
    {
        var r = await sales.JoinAsync(id, SellerId, productIds);
        if (r.Succeeded) TempData["Success"] = L["{0} product(s) joined the flash sale.", r.Value].Value;
        else TempData["Error"] = r.Error;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Leave(int productId)
    {
        var r = await sales.LeaveAsync(productId, SellerId);
        if (r.Succeeded) TempData["Success"] = L["The product left the flash sale."].Value;
        else TempData["Error"] = r.Error;
        return RedirectToAction(nameof(Index));
    }
}
