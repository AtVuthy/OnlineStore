using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using OnlineStore.Models;
using OnlineStore.Services;
using OnlineStore.Tests.Support;

namespace OnlineStore.Tests;

/// <summary>Banner views and clicks.</summary>
public class BannerStatsTests : IDisposable
{
    private readonly Shop shop = new();
    public void Dispose() => shop.Dispose();
    private BannerStatsService Stats => new(shop.Db, NullLogger<BannerStatsService>.Instance);

    private async Task<Banner> BannerAsync(bool active = true, BannerStyle style = BannerStyle.RoundRow)
    {
        var b = new Banner { Title = "Food", Style = style, IsActive = active, LinkUrl = "/Products" };
        b.Images.Add(new BannerImage { ImageUrl = "/x1.png", ProductId = shop.Charger, SortOrder = 0 });
        b.Images.Add(new BannerImage { ImageUrl = "/x2.png", LinkUrl = "/Products?sort=new", SortOrder = 1 });
        shop.Db.Banners.Add(b); await shop.Db.SaveChangesAsync(); return b;
    }

    [Fact]
    public async Task A_view_counts_for_the_banner_and_each_picture_and_adds_up_during_the_day()
    {
        var b = await BannerAsync();
        await Stats.RecordViewAsync(b.BannerId);
        await Stats.RecordViewAsync(b.BannerId);
        shop.Db.ChangeTracker.Clear();
        var rows = await shop.Db.BannerStats.AsNoTracking().ToListAsync();
        Assert.Equal(3, rows.Count);                                                        // banner + 2 pictures, one row each per day
        Assert.All(rows, r => Assert.Equal(2, r.Views));
        var charger = rows.Single(r => r.ProductId == shop.Charger);
        Assert.Equal(Shop.TechHub, charger.SellerId);                                       // the store is remembered for the seller's own numbers
    }

    [Fact]
    public async Task A_click_counts_for_the_picture_and_the_banner_and_goes_to_the_product_or_link()
    {
        var b = await BannerAsync();
        var product = b.Images.First(i => i.ProductId != null);
        var link = b.Images.First(i => i.ProductId == null);
        Assert.Equal($"/Products/Details/{shop.Charger}", await Stats.ClickAsync(b.BannerId, product.BannerImageId));
        Assert.Equal("/Products?sort=new", await Stats.ClickAsync(b.BannerId, link.BannerImageId));
        Assert.Equal("/Products", await Stats.ClickAsync(b.BannerId, 0));                   // the button
        shop.Db.ChangeTracker.Clear();
        Assert.Equal(3, (await shop.Db.BannerStats.SingleAsync(s => s.BannerImageId == 0)).Clicks);
        Assert.Equal(1, (await shop.Db.BannerStats.SingleAsync(s => s.BannerImageId == product.BannerImageId)).Clicks);
        Assert.Equal(0, await shop.Db.BannerStats.Where(s => s.BannerImageId > 0).SumAsync(s => s.Views));
    }

    [Fact]
    public async Task Banners_that_are_not_showing_and_unknown_pictures_count_nothing()
    {
        var off = await BannerAsync(active: false);
        var on = await BannerAsync();
        await Stats.RecordViewAsync(off.BannerId);
        Assert.Null(await Stats.ClickAsync(off.BannerId, 0));
        Assert.Null(await Stats.ClickAsync(on.BannerId, 99999));                            // not a picture of this banner
        Assert.Null(await Stats.ClickAsync(99999, 0));
        Assert.Empty(shop.Db.BannerStats);
    }

    [Fact]
    public async Task Search_engines_and_link_checkers_are_not_counted_and_the_numbers_survive_a_removed_picture()
    {
        Assert.True(BannerStatsService.IsBot("Mozilla/5.0 (compatible; Googlebot/2.1)"));
        Assert.True(BannerStatsService.IsBot(""));
        Assert.False(BannerStatsService.IsBot("Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) AppleWebKit/605.1.15 Mobile Safari/604.1"));
        var b = await BannerAsync();
        await Stats.RecordViewAsync(b.BannerId);
        shop.Db.BannerImages.Remove(b.Images.First(i => i.ProductId != null)); await shop.Db.SaveChangesAsync();
        shop.Db.ChangeTracker.Clear();
        var seller = await BannerReports.PicturesAsync(shop.Db, 30, Shop.TechHub);
        Assert.Single(seller);
        Assert.Equal(1, seller[0].Views);                                                   // still there after the picture is gone
        Assert.Equal("Charger", seller[0].Name);
        Assert.Empty(await BannerReports.PicturesAsync(shop.Db, 30, Shop.Green));           // another store sees none of it
    }

    [Fact]
    public async Task The_report_totals_per_banner_and_only_for_the_chosen_days()
    {
        var b = await BannerAsync();
        await Stats.RecordViewAsync(b.BannerId); await Stats.RecordViewAsync(b.BannerId);
        await Stats.ClickAsync(b.BannerId, b.Images.First(i => i.ProductId != null).BannerImageId);
        shop.Db.BannerStats.Add(new BannerStat { BannerId = b.BannerId, BannerImageId = 0, Day = DateTime.UtcNow.Date.AddDays(-20), Views = 100, Clicks = 10 });
        await shop.Db.SaveChangesAsync();
        var week = (await BannerReports.BannersAsync(shop.Db, 7)).Single();
        Assert.Equal((2, 1), (week.Views, week.Clicks));
        Assert.Equal(50.0, week.Ctr);
        var month = (await BannerReports.BannersAsync(shop.Db, 30)).Single();
        Assert.Equal((102, 11), (month.Views, month.Clicks));
        Assert.Equal(2, week.Pictures.Count);
    }
}
