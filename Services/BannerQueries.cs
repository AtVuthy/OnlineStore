using Microsoft.EntityFrameworkCore;
using OnlineStore.Data;
using OnlineStore.Models;

namespace OnlineStore.Services;

public static class BannerQueries
{
    /// <summary>
    /// The banners to show on the home page now: switched on, inside their dates, and (for the picture styles)
    /// holding enough pictures. A picture that opens a product is hidden when buyers cannot see that product (not listed, not approved, or its seller is not approved).
    /// </summary>
    public static async Task<List<Banner>> LiveAsync(ApplicationDbContext db, DateTime now)
    {
        var banners = await db.Banners.AsNoTracking()
            .Where(b => b.IsActive && (b.StartsAtUtc == null || b.StartsAtUtc <= now) && (b.EndsAtUtc == null || b.EndsAtUtc > now))
            .Where(b => b.Style == BannerStyle.Classic || b.Images.Count >= Banner.MinImages)
            .OrderBy(b => b.SortOrder).ThenBy(b => b.BannerId)
            .Include(b => b.Images.OrderBy(i => i.SortOrder).ThenBy(i => i.BannerImageId))
                .ThenInclude(i => i.Product).ThenInclude(p => p!.Seller)
            .AsSplitQuery()
            .ToListAsync();
        foreach (var b in banners.Where(b => b.Style != BannerStyle.Classic))
        {
            b.Images.RemoveAll(i => i.Product is { } p && !Shown(p));
            b.Images = b.Images.Take(Banner.MaxImages).ToList();
        }
        // A picture style needs at least two pictures left after hiding.
        banners.RemoveAll(b => b.Style != BannerStyle.Classic && b.Images.Count < Banner.MinImages);
        return banners;
    }

    private static readonly Func<Product, bool> Shown = ProductQueries.IsVisible.Compile();
}
