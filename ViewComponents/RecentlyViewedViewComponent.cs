using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Data;
using OnlineStore.Helpers;
using OnlineStore.Services;

namespace OnlineStore.ViewComponents;

/// <summary>"You looked at these" row on the home page and the product page (skips the product being shown).</summary>
public class RecentlyViewedViewComponent(ApplicationDbContext db) : ViewComponent
{
    public const int Show = 8;

    public async Task<IViewComponentResult> InvokeAsync(int? except = null)
    {
        var ids = RecentlyViewed.Read(HttpContext.Request).Where(id => id != except).ToList();
        if (ids.Count == 0) return Content("");
        var found = await db.Products.AsNoTracking().Visible().Include(p => p.Seller).Include(p => p.Category)
            .Where(p => ids.Contains(p.ProductId)).ToListAsync();
        // Keep the visitor's order (newest first); products no longer on sale are left out.
        var products = ids.Select(id => found.FirstOrDefault(p => p.ProductId == id)).Where(p => p is not null).Take(Show).ToList();
        return products.Count == 0 ? Content("") : View(products!);
    }
}
