using System.Diagnostics;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Data;
using OnlineStore.Models;
using Microsoft.Extensions.Caching.Memory;
using OnlineStore.Services;

namespace OnlineStore.Controllers;

public class HomeController(ApplicationDbContext db, IFlashSaleService flashSales, Microsoft.Extensions.Caching.Memory.IMemoryCache cache) : Controller
{
    /// <summary>What every visitor sees on the home page (the same for everybody), worked out once and shared for a short time.</summary>
    private sealed record Blocks(List<(Category, int)> Categories, List<Product> Newest, List<Product> Popular, List<Product> Deals);
    public static readonly TimeSpan BlocksLifetime = TimeSpan.FromSeconds(45);
    private const string BlocksKey = "home-blocks";
    private static readonly SemaphoreSlim BlocksGate = new(1, 1);   // when the shared blocks run out, ONE request builds them, the others wait for it

    private async Task<Blocks> BlocksAsync()
    {
        if (cache.TryGetValue(BlocksKey, out Blocks? ready) && ready is not null) return ready;
        await BlocksGate.WaitAsync();
        try
        {
            if (cache.TryGetValue(BlocksKey, out ready) && ready is not null) return ready;
            var counts = await db.Products.Visible().GroupBy(p => p.CategoryId)
                .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);
            var categories = await db.Categories.AsNoTracking().OrderBy(c => c.CategoryName).ToListAsync();
            var newest = await db.Products.AsNoTracking().Visible()
                .Include(p => p.Seller).Include(p => p.Category)
                .Where(p => p.Stock > 0)
                .OrderByDescending(p => p.CreatedAtUtc).Take(8).ToListAsync();
            // Popular right now: the admin's picks first, then the best sellers.
            var popular = await db.PopularAsync(8);
            // Deals: running sales, ending soonest first.
            var now = DateTime.UtcNow;
            var deals = await db.Products.AsNoTracking().Visible()
                .Include(p => p.Seller).Include(p => p.Category)
                .Where(p => p.Stock > 0 && p.SalePrice != null && p.SalePrice > 0 && p.SalePrice < p.Price && p.SaleEndsAtUtc > now && (p.SaleStartsAtUtc == null || p.SaleStartsAtUtc <= now))
                .OrderBy(p => p.SaleEndsAtUtc).Take(8).ToListAsync();
            var built = new Blocks(categories.Select(c => (c, counts.GetValueOrDefault(c.CategoryId))).ToList(), newest, popular, deals);
            cache.Set(BlocksKey, built, BlocksLifetime);
            return built;
        }
        finally { BlocksGate.Release(); }
    }

    public async Task<IActionResult> Index()
    {
        var blocks = await BlocksAsync();
        ViewData["Categories"] = blocks.Categories;
        ViewData["Popular"] = blocks.Popular;
        ViewData["Deals"] = blocks.Deals;
        var newest = blocks.Newest;
        var now = DateTime.UtcNow;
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
