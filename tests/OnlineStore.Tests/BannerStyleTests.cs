using Microsoft.EntityFrameworkCore;
using OnlineStore.Models;
using OnlineStore.Services;
using OnlineStore.Tests.Support;

namespace OnlineStore.Tests;

/// <summary>Which home page banners are shown: the classic one as before, the picture styles only when they have enough pictures to show.</summary>
public class BannerStyleTests : IDisposable
{
    private readonly Shop shop = new();
    public void Dispose() => shop.Dispose();

    private static BannerImage Pic(string name, int order, int? productId = null) => new() { ImageUrl = $"/uploads/products/{name}.png", Title = name, SortOrder = order, ProductId = productId };

    private async Task<List<string>> LiveTitlesAsync()
    {
        shop.Db.ChangeTracker.Clear();
        return (await BannerQueries.LiveAsync(shop.Db, DateTime.UtcNow)).Select(b => b.Title).ToList();
    }

    [Fact]
    public async Task An_old_classic_banner_is_still_shown_with_no_pictures_list()
    {
        shop.Db.Banners.Add(new Banner { Title = "Classic" });
        await shop.Db.SaveChangesAsync();
        Assert.Equal(["Classic"], await LiveTitlesAsync());
    }

    [Fact]
    public async Task A_picture_style_needs_at_least_two_pictures()
    {
        var b = new Banner { Title = "Street Food", Style = BannerStyle.Scrapbook, Images = { Pic("one", 0) } };
        shop.Db.Banners.Add(b);
        await shop.Db.SaveChangesAsync();
        Assert.Empty(await LiveTitlesAsync());

        var second = Pic("two", 1); second.BannerId = b.BannerId;
        shop.Db.BannerImages.Add(second);
        await shop.Db.SaveChangesAsync();
        Assert.Equal(["Street Food"], await LiveTitlesAsync());
    }

    [Fact]
    public async Task Pictures_come_out_in_the_order_the_admin_set_and_the_extra_ones_are_cut()
    {
        var b = new Banner { Title = "Many", Style = BannerStyle.RoundRow };
        for (var n = 8; n >= 1; n--) b.Images.Add(Pic("p" + n, n));
        shop.Db.Banners.Add(b);
        await shop.Db.SaveChangesAsync();
        shop.Db.ChangeTracker.Clear();
        var live = Assert.Single(await BannerQueries.LiveAsync(shop.Db, DateTime.UtcNow));
        Assert.Equal(["p1", "p2", "p3", "p4", "p5", "p6"], live.Images.Select(i => i.Title));
    }

    [Fact]
    public async Task Switched_off_and_out_of_date_banners_are_not_shown_in_any_style()
    {
        shop.Db.Banners.AddRange(
            new Banner { Title = "Off", Style = BannerStyle.BigPlate, IsActive = false, Images = { Pic("a", 0), Pic("b", 1) } },
            new Banner { Title = "Ended", Style = BannerStyle.BigPlate, EndsAtUtc = DateTime.UtcNow.AddDays(-1), Images = { Pic("a", 0), Pic("b", 1) } },
            new Banner { Title = "Soon", Style = BannerStyle.BigPlate, StartsAtUtc = DateTime.UtcNow.AddDays(1), Images = { Pic("a", 0), Pic("b", 1) } },
            new Banner { Title = "Now", Style = BannerStyle.BigPlate, Images = { Pic("a", 0), Pic("b", 1) } });
        await shop.Db.SaveChangesAsync();
        Assert.Equal(["Now"], await LiveTitlesAsync());
    }

    [Fact]
    public async Task A_picture_for_a_product_buyers_cannot_see_is_left_out_and_the_banner_can_then_drop_out()
    {
        var b = new Banner { Title = "Deals", Style = BannerStyle.PhotoStrip, Images = { Pic("charger", 0, shop.Charger), Pic("rice", 1, shop.Rice) } };
        shop.Db.Banners.Add(b);
        await shop.Db.SaveChangesAsync();
        Assert.Equal(["Deals"], await LiveTitlesAsync());

        var rice = await shop.Db.Products.FindAsync(shop.Rice);
        rice!.IsActive = false;                                   // the seller unlisted it
        await shop.Db.SaveChangesAsync();
        Assert.Empty(await LiveTitlesAsync());                    // only 1 picture left: not enough
    }

    [Fact]
    public async Task Deleting_a_product_keeps_the_picture_but_removes_its_product_link_and_deleting_a_banner_removes_its_pictures()
    {
        var charger = new Product { ProductName = "Temp", Price = 1m, Stock = 1, CategoryId = (await shop.Db.Categories.FirstAsync()).CategoryId, SellerId = Shop.TechHub };
        shop.Db.Products.Add(charger);
        await shop.Db.SaveChangesAsync();
        var b = new Banner { Title = "B", Style = BannerStyle.Panels, Images = { Pic("x", 0, charger.ProductId), Pic("y", 1) } };
        shop.Db.Banners.Add(b);
        await shop.Db.SaveChangesAsync();

        shop.Db.Products.Remove(charger);
        await shop.Db.SaveChangesAsync();
        shop.Db.ChangeTracker.Clear();
        Assert.Null((await shop.Db.BannerImages.FirstAsync(i => i.Title == "x")).ProductId);

        shop.Db.Banners.Remove(await shop.Db.Banners.FirstAsync());
        await shop.Db.SaveChangesAsync();
        Assert.Equal(0, await shop.Db.BannerImages.CountAsync());
    }
}
