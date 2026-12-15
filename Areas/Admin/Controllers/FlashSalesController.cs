using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using OnlineStore.Data;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Areas.Admin.Controllers;

/// <summary>Admin → Flash sales: marketplace-wide sales with a countdown that stores join with their products.</summary>
[Area("Admin"), Authorize(Roles = Roles.Admin)]
[Authorize(Policy = StaffPolicies.Catalogue)]
public class FlashSalesController(ApplicationDbContext db, IFlashSaleService sales, IStringLocalizer<SharedResource> L) : Controller
{
    public async Task<IActionResult> Index()
    {
        var list = await db.FlashSales.AsNoTracking().OrderByDescending(f => f.StartsAtUtc)
            .Select(f => new { Sale = f, Count = f.Products.Count() }).Take(100).ToListAsync();
        return View(list.Select(x => (x.Sale, x.Count)).ToList());
    }

    public IActionResult Create()
    {
        var start = DateTime.Now.Date.AddDays(1);
        return View("Form", new FlashSale { StartsAtUtc = start.ToUniversalTime(), EndsAtUtc = start.AddDays(3).ToUniversalTime() });
    }

    public async Task<IActionResult> Edit(int id)
    {
        var f = await db.FlashSales.Include(x => x.Products).ThenInclude(p => p.Seller).AsNoTracking().FirstOrDefaultAsync(x => x.FlashSaleId == id);
        return f is null ? NotFound() : View("Form", f);
    }

    [HttpPost]
    public async Task<IActionResult> Save(int? id, string name, string? description, int discountPercent, DateTime startsAt, DateTime endsAt)
    {
        var r = await sales.SaveAsync(id, name, description, discountPercent,
            DateTime.SpecifyKind(startsAt, DateTimeKind.Local).ToUniversalTime(), DateTime.SpecifyKind(endsAt, DateTimeKind.Local).ToUniversalTime());
        if (!r.Succeeded)
        {
            TempData["Error"] = r.Error;
            return id is null ? RedirectToAction(nameof(Create)) : RedirectToAction(nameof(Edit), new { id });
        }
        TempData["Success"] = (id is null ? L["Flash sale \"{0}\" was created. Stores were told about it.", r.Value!.Name] : L["Flash sale \"{0}\" was saved.", r.Value!.Name]).Value;
        return RedirectToAction(nameof(Edit), new { id = r.Value.FlashSaleId });
    }

    [HttpPost]
    public async Task<IActionResult> Delete(int id)
    {
        var r = await sales.DeleteAsync(id);
        if (r.Succeeded) TempData["Success"] = L["The flash sale was deleted and its products went back to their normal price."].Value;
        else TempData["Error"] = r.Error;
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Takes one product out of the campaign (e.g. it doesn't fit the theme).</summary>
    [HttpPost]
    public async Task<IActionResult> RemoveProduct(int id, int productId)
    {
        var r = await sales.LeaveAsync(productId, sellerId: null);
        if (r.Succeeded) TempData["Success"] = L["The product was taken out of the flash sale."].Value;
        else TempData["Error"] = r.Error;
        return RedirectToAction(nameof(Edit), new { id });
    }
}
