using Microsoft.EntityFrameworkCore;
using OnlineStore.Data;
using OnlineStore.Models;

namespace OnlineStore.Services;

public record PictureResult(int BannerId, string BannerTitle, int ImageId, int? ProductId, string Name, string? Store, int Views, int Clicks)
{
    public double Ctr => Views == 0 ? 0 : Math.Round(100.0 * Clicks / Views, 1);
}

public record BannerResult(int BannerId, string Title, bool Live, int Views, int Clicks, List<PictureResult> Pictures)
{
    public double Ctr => Views == 0 ? 0 : Math.Round(100.0 * Clicks / Views, 1);
}

public record StoreResult(string SellerId, string Store, int Views, int Clicks, int Products)
{
    public double Ctr => Views == 0 ? 0 : Math.Round(100.0 * Clicks / Views, 1);
}

/// <summary>Banner views and clicks over the last N days (UTC days, today included).</summary>
public static class BannerReports
{
    public static DateTime Since(int days) => DateTime.UtcNow.Date.AddDays(-(Math.Clamp(days, 1, 365) - 1));

    public static async Task<List<PictureResult>> PicturesAsync(ApplicationDbContext db, int days, string? sellerId = null)
    {
        var from = Since(days);
        var q = db.BannerStats.AsNoTracking().Where(s => s.Day >= from && s.BannerImageId > 0);
        if (sellerId is not null) q = q.Where(s => s.SellerId == sellerId);
        var rows = await q.GroupBy(s => new { s.BannerId, s.BannerImageId, s.ProductId, s.SellerId })
            .Select(g => new { g.Key.BannerId, g.Key.BannerImageId, g.Key.ProductId, g.Key.SellerId, Views = g.Sum(x => x.Views), Clicks = g.Sum(x => x.Clicks) }).ToListAsync();
        var banners = await db.Banners.AsNoTracking().Select(b => new { b.BannerId, b.Title }).ToDictionaryAsync(b => b.BannerId, b => b.Title);
        var productIds = rows.Where(r => r.ProductId != null).Select(r => r.ProductId!.Value).Distinct().ToList();
        var products = await db.Products.AsNoTracking().Where(p => productIds.Contains(p.ProductId)).ToDictionaryAsync(p => p.ProductId, p => p.ProductName);
        var imageIds = rows.Select(r => r.BannerImageId).ToList();
        var titles = await db.BannerImages.AsNoTracking().Where(i => imageIds.Contains(i.BannerImageId)).ToDictionaryAsync(i => i.BannerImageId, i => i.Title);
        var sellerIds = rows.Select(r => r.SellerId).Where(s => s != null).Distinct().ToList();
        var stores = await db.Users.AsNoTracking().Where(u => sellerIds.Contains(u.Id)).Select(u => new { u.Id, Name = u.StoreName ?? u.FullName }).ToDictionaryAsync(u => u.Id, u => u.Name);
        return rows.Select(r => new PictureResult(r.BannerId, banners.GetValueOrDefault(r.BannerId, ""), r.BannerImageId, r.ProductId,
                r.ProductId is { } pid && products.TryGetValue(pid, out var n) ? n : titles.GetValueOrDefault(r.BannerImageId) ?? "—", r.SellerId is not null ? stores.GetValueOrDefault(r.SellerId) : null, r.Views, r.Clicks))
            .OrderByDescending(p => p.Clicks).ThenByDescending(p => p.Views).ToList();
    }

    public static async Task<List<BannerResult>> BannersAsync(ApplicationDbContext db, int days)
    {
        var from = Since(days);
        var totals = await db.BannerStats.AsNoTracking().Where(s => s.Day >= from && s.BannerImageId == 0)
            .GroupBy(s => s.BannerId).Select(g => new { BannerId = g.Key, Views = g.Sum(x => x.Views), Clicks = g.Sum(x => x.Clicks) }).ToListAsync();
        var banners = await db.Banners.AsNoTracking().OrderBy(b => b.SortOrder).ThenBy(b => b.BannerId).ToListAsync();
        var pictures = await PicturesAsync(db, days);
        return banners.Select(b =>
        {
            var t = totals.FirstOrDefault(x => x.BannerId == b.BannerId);
            return new BannerResult(b.BannerId, b.Title, b.IsLive, t?.Views ?? 0, t?.Clicks ?? 0, pictures.Where(p => p.BannerId == b.BannerId).ToList());
        }).OrderByDescending(b => b.Views + b.Clicks).ThenBy(b => b.BannerId).ToList();
    }

    public static List<StoreResult> Stores(IEnumerable<PictureResult> pictures, Dictionary<string, string> names) =>
        pictures.Where(p => p.Store is not null).GroupBy(p => p.Store!)
            .Select(g => new StoreResult("", g.Key, g.Sum(x => x.Views), g.Sum(x => x.Clicks), g.Select(x => x.ProductId).Distinct().Count()))
            .OrderByDescending(s => s.Clicks).ThenByDescending(s => s.Views).ToList();
}
