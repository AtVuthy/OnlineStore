using System.Text;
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

/// <summary>A store's VAT: say whether it is VAT-registered (and its number), and see its own monthly VAT report.</summary>
[Area("Seller"), Authorize(Roles = Roles.Seller)]
public class VatController(ApplicationDbContext db, UserManager<ApplicationUser> userManager, IStringLocalizer<SharedResource> L) : Controller
{
    private string SellerId => userManager.GetUserId(User)!;

    public async Task<IActionResult> Index(string? month)
    {
        var m = VatReport.ParseMonth(month);
        var me = await db.Users.AsNoTracking().FirstAsync(u => u.Id == SellerId);
        ViewData["Month"] = m; ViewData["Registered"] = me.VatRegistered; ViewData["VatNumber"] = me.VatNumber;
        ViewData["Setting"] = await db.MarketplaceSettings.AsNoTracking().FirstOrDefaultAsync() ?? new MarketplaceSetting();
        return View(await VatReport.BuildAsync(db, m, SellerId));
    }

    [HttpPost]
    public async Task<IActionResult> Save(bool registered, string? vatNumber)
    {
        var me = await db.Users.FirstAsync(u => u.Id == SellerId);
        var number = string.IsNullOrWhiteSpace(vatNumber) ? null : vatNumber.Trim();
        if (number is { Length: > 40 }) { TempData["Error"] = (string)L["The VAT number is too long."]; return RedirectToAction(nameof(Index)); }
        if (registered && number is null) { TempData["Error"] = (string)L["Please enter your VAT number."]; return RedirectToAction(nameof(Index)); }
        me.VatRegistered = registered;
        me.VatNumber = registered ? number : null;
        await db.SaveChangesAsync();
        TempData["Success"] = (string)(registered ? L["Saved. VAT is worked out on new orders of your store (when the marketplace has VAT on)."] : L["Saved. No VAT is worked out for your store."]);
        return RedirectToAction(nameof(Index));
    }

    public async Task<IActionResult> Export(string? month)
    {
        var m = VatReport.ParseMonth(month);
        var csv = VatReport.Csv(await VatReport.BuildAsync(db, m, SellerId), m);
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray(), "text/csv; charset=utf-8", $"vat-{m:yyyy-MM}.csv");
    }
}
