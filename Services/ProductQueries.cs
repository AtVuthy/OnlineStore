using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Data;
using OnlineStore.Models;

namespace OnlineStore.Services;

public static class ProductQueries
{
    /// <summary>A product is shown to buyers when it is listed and its seller is approved.</summary>
    public static readonly Expression<Func<Product, bool>> IsVisible =
        p => p.IsActive && p.Approval == ProductApproval.Approved && p.Seller!.SellerStatus == SellerStatus.Approved;

    public static IQueryable<Product> Visible(this IQueryable<Product> query) => query.Where(IsVisible);

    /// <summary>
    /// "Popular right now" on the home page: the products an admin picked come first (latest pick first), then the best sellers
    /// (most units sold, cancelled lines not counted) fill the rest. Only listed, in-stock products of approved stores are used,
    /// and a product with no sales is never shown as a best seller.
    /// </summary>
    public static async Task<List<Product>> PopularAsync(this ApplicationDbContext db, int count)
    {
        var picked = await db.Products.AsNoTracking().Visible().Include(p => p.Seller).Include(p => p.Category)
            .Where(p => p.Stock > 0 && p.FeaturedAtUtc != null)
            .OrderByDescending(p => p.FeaturedAtUtc).ThenByDescending(p => p.ProductId).Take(count).ToListAsync();
        var missing = count - picked.Count;
        if (missing <= 0) return picked;

        var best = await db.Products.AsNoTracking().Visible().Include(p => p.Seller).Include(p => p.Category)
            .Where(p => p.Stock > 0 && p.FeaturedAtUtc == null
                && db.OrderItems.Any(i => i.ProductId == p.ProductId && i.FulfilmentStatus != FulfilmentStatus.Cancelled))
            .OrderByDescending(p => db.OrderItems.Where(i => i.ProductId == p.ProductId && i.FulfilmentStatus != FulfilmentStatus.Cancelled).Sum(i => (int?)i.Quantity) ?? 0)
            .ThenByDescending(p => p.RatingCount).ThenBy(p => p.ProductId)
            .Take(missing).ToListAsync();
        picked.AddRange(best);
        return picked;
    }
}
