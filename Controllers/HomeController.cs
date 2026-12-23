using System.Diagnostics;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Data;
using OnlineStore.Services;

namespace OnlineStore.Controllers;

public class HomeController(ApplicationDbContext db, IFlashSaleService flashSales) : Controller
{
    public async Task<IActionResult> Index()
    {
        var counts = await db.Products.Visible().GroupBy(p => p.CategoryId)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);
        var categories = await db.Categories.AsNoTracking().OrderBy(c => c.CategoryName).ToListAsync();
        ViewData["Categories"] = categories.Select(c => (c, counts.GetValueOrDefault(c.CategoryId))).ToList();
        var newest = await db.Products.AsNoTracking().Visible()
            .Include(p => p.Seller).Include(p => p.Category)
            .Where(p => p.Stock > 0)
            .OrderByDescending(p => p.CreatedAtUtc).Take(8).ToListAsync();
        // Popular right now: the admin's picks first, then the best sellers.
        ViewData["Popular"] = await db.PopularAsync(8);
        // Deals: running sales, ending soonest first.
        var now = DateTime.UtcNow;
        ViewData["Deals"] = await db.Products.AsNoTracking().Visible()
            .Include(p => p.Seller).Include(p => p.Category)
            .Where(p => p.Stock > 0 && p.SalePrice != null && p.SalePrice > 0 && p.SalePrice < p.Price && p.SaleEndsAtUtc > now && (p.SaleStartsAtUtc == null || p.SaleStartsAtUtc <= now))
            .OrderBy(p => p.SaleEndsAtUtc).Take(8).ToListAsync();
        // Banners the admin is showing now, and the flash sale running now (or starting soon) with a countdown.
        ViewData["Banners"] = await db.Banners.AsNoTracking()
            .Where(b => b.IsActive && (b.StartsAtUtc == null || b.StartsAtUtc <= now) && (b.EndsAtUtc == null || b.EndsAtUtc > now))
            .OrderBy(b => b.SortOrder).ThenBy(b => b.BannerId).ToListAsync();
        if (await flashSales.FeaturedAsync() is { } flash)
        {
            ViewData["FlashSale"] = flash;
            ViewData["FlashProducts"] = await db.Products.AsNoTracking().Visible().Include(p => p.Seller).Include(p => p.Category)
                .Where(p => p.FlashSaleId == flash.FlashSaleId && p.Stock > 0)
                .OrderByDescending(p => p.RatingCount).Take(8).ToListAsync();
        }
        return View(newest);
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    /// <summary>The page shown for an address that does not exist (the status stays 404).</summary>
    [HttpGet("/not-found"), AllowAnonymous]
    public IActionResult NotFoundPage()
    {
        Response.StatusCode = StatusCodes.Status404NotFound;
        return View("NotFound");
    }

    public IActionResult Error() => View(model: Activity.Current?.Id ?? HttpContext.TraceIdentifier);
}
