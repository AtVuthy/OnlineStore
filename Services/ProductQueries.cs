using Microsoft.Extensions.Caching.Memory;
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

    // ---- The shop window (product list). Same rule as Visible(), written so SQL Server can read the newest products straight from the index.
    // "The seller is approved" is a join to the users table; the optimizer then starts from the 500 approved stores and reads ALL their
    // products before sorting (800 ms at 50,000 products). The few stores that are NOT approved (and have products) are known, so the list says
    // "not these stores" instead. The list of them is kept for a short time; the product page itself and the cart still use the exact rule.

    private const string HiddenSellersKey = "hidden-seller-ids";
    public static readonly TimeSpan HiddenSellersLifetime = TimeSpan.FromSeconds(30);

    /// <summary>Stores that have products but are not approved (pending, suspended ...): their products are not in the shop window.</summary>
    public static async Task<List<string>> HiddenSellerIdsAsync(this ApplicationDbContext db, Microsoft.Extensions.Caching.Memory.IMemoryCache cache)
    {
        if (cache.TryGetValue(HiddenSellersKey, out List<string>? ids) && ids is not null) return ids;
        ids = await (from sellerId in db.Products.Select(p => p.SellerId).Distinct()
                     join u in db.Users on sellerId equals u.Id
                     where u.SellerStatus != SellerStatus.Approved
                     select u.Id).ToListAsync();
        cache.Set(HiddenSellersKey, ids, HiddenSellersLifetime);
        return ids;
    }

    public static IQueryable<Product> VisibleInList(this IQueryable<Product> query, List<string> hiddenSellerIds) =>
        query.Where(p => p.IsActive && p.Approval == ProductApproval.Approved && !hiddenSellerIds.Contains(p.SellerId));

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

        // Units sold per product are added up ONCE (one pass over the order lines, using the ProductId/status index); the old form
        // added them up again for every product and took seconds on a shop with hundreds of thousands of order lines.
        var sold = db.OrderItems.Where(i => i.FulfilmentStatus != FulfilmentStatus.Cancelled)
            .GroupBy(i => i.ProductId).Select(g => new { ProductId = g.Key, Units = g.Sum(i => i.Quantity) });
        var bestIds = await (from s in sold
                             join p in db.Products.Visible().Where(p => p.Stock > 0 && p.FeaturedAtUtc == null) on s.ProductId equals p.ProductId
                             orderby s.Units descending, p.RatingCount descending, p.ProductId
                             select p.ProductId).Take(missing).ToListAsync();
        if (bestIds.Count == 0) return picked;
        var best = await db.Products.AsNoTracking().Include(p => p.Seller).Include(p => p.Category).Where(p => bestIds.Contains(p.ProductId)).ToListAsync();
        picked.AddRange(bestIds.Select(id => best.First(p => p.ProductId == id)));
        return picked;
    }
}
