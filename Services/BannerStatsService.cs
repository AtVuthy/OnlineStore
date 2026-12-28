using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Data;
using OnlineStore.Models;

namespace OnlineStore.Services;

public interface IBannerStatsService
{
    /// <summary>A visitor saw this banner (once per visit): counts for the banner and each of its pictures.</summary>
    Task RecordViewAsync(int bannerId);
    /// <summary>A visitor clicked a picture (or the banner's button when <paramref name="imageId"/> is 0).
    /// Returns where to send them, or null when the banner is not showing any more.</summary>
    Task<string?> ClickAsync(int bannerId, int imageId);
    /// <summary>Where a click would go, without counting it (search engines and link checkers).</summary>
    Task<string?> TargetAsync(int bannerId, int imageId);
}

public partial class BannerStatsService(ApplicationDbContext db, ILogger<BannerStatsService> logger) : IBannerStatsService
{
    /// <summary>Search engines and link checkers are not visitors.</summary>
    [GeneratedRegex("bot|crawl|spider|slurp|preview|monitor|curl|wget", RegexOptions.IgnoreCase)]
    private static partial Regex Bots();

    public static bool IsBot(string? userAgent) => string.IsNullOrWhiteSpace(userAgent) || Bots().IsMatch(userAgent);

    private async Task<Banner?> LiveBannerAsync(int bannerId)
    {
        var now = DateTime.UtcNow;
        var b = await db.Banners.AsNoTracking().Include(x => x.Images).ThenInclude(i => i.Product)
            .FirstOrDefaultAsync(x => x.BannerId == bannerId && x.IsActive && (x.StartsAtUtc == null || x.StartsAtUtc <= now) && (x.EndsAtUtc == null || x.EndsAtUtc > now));
        return b;
    }

    public async Task RecordViewAsync(int bannerId)
    {
        var b = await LiveBannerAsync(bannerId);
        if (b is null) return;
        await BumpAsync(b.BannerId, 0, null, null, views: 1, clicks: 0);
        if (b.Style == BannerStyle.Classic) return;
        foreach (var i in b.Images.OrderBy(i => i.SortOrder).Take(Banner.MaxImages))
            await BumpAsync(b.BannerId, i.BannerImageId, i.ProductId, i.Product?.SellerId, views: 1, clicks: 0);
    }

    private static string? Resolve(Banner b, int imageId, out BannerImage? picture)
    {
        picture = null;
        if (imageId == 0) return string.IsNullOrWhiteSpace(b.LinkUrl) ? "/" : b.LinkUrl;
        picture = b.Images.FirstOrDefault(x => x.BannerImageId == imageId);
        if (picture is null) return null;
        var target = picture.ProductId is { } pid && picture.Product is not null ? $"/Products/Details/{pid}" : picture.LinkUrl;
        return string.IsNullOrWhiteSpace(target) ? "/" : target;
    }

    public async Task<string?> TargetAsync(int bannerId, int imageId)
    {
        var b = await LiveBannerAsync(bannerId);
        return b is null ? null : Resolve(b, imageId, out _);
    }

    public async Task<string?> ClickAsync(int bannerId, int imageId)
    {
        var b = await LiveBannerAsync(bannerId);
        if (b is null) return null;
        var target = Resolve(b, imageId, out var i);
        if (target is null) return null;
        if (i is not null) await BumpAsync(b.BannerId, i.BannerImageId, i.ProductId, i.Product?.SellerId, views: 0, clicks: 1);
        await BumpAsync(b.BannerId, 0, null, null, views: 0, clicks: 1);
        return target;
    }

    /// <summary>Adds to today's row, creating it the first time. Two visitors creating it at once: the second one just adds.</summary>
    private async Task BumpAsync(int bannerId, int imageId, int? productId, string? sellerId, int views, int clicks)
    {
        var day = DateTime.UtcNow.Date;
        try
        {
            if (await AddToAsync(bannerId, imageId, day, views, clicks) > 0) return;
            var row = new BannerStat { BannerId = bannerId, BannerImageId = imageId, ProductId = productId, SellerId = sellerId, Day = day, Views = views, Clicks = clicks };
            db.BannerStats.Add(row);
            try { await db.SaveChangesAsync(); }
            catch (DbUpdateException)
            {
                db.Entry(row).State = EntityState.Detached;     // somebody else made the row a moment ago
                await AddToAsync(bannerId, imageId, day, views, clicks);
            }
        }
        catch (Exception ex) { logger.LogWarning(ex, "Banner count not saved"); }    // counting must never break the page
    }

    private Task<int> AddToAsync(int bannerId, int imageId, DateTime day, int views, int clicks) =>
        db.BannerStats.Where(s => s.BannerId == bannerId && s.BannerImageId == imageId && s.Day == day)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Views, x => x.Views + views).SetProperty(x => x.Clicks, x => x.Clicks + clicks));
}
