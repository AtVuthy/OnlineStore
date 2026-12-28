using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using OnlineStore.Models;
using OnlineStore.Services;
using OnlineStore.Tests.Support;

namespace OnlineStore.Tests;

/// <summary>Sellers asking for a banner place, and the admin's answer.</summary>
public class BannerRequestTests : IDisposable
{
    private readonly Shop shop = new();
    private readonly IImageStorage images = Substitute.For<IImageStorage>();
    public void Dispose() => shop.Dispose();

    private BannerRequestService Service => new(shop.Db, images, shop.Notifier, shop.L);

    public BannerRequestTests()
    {
        images.SaveProductImageAsync(Arg.Any<IFormFile>()).Returns(("/uploads/products/own.png", (string?)null));
        images.Copy(Arg.Any<string?>()).Returns(ci => ci.Arg<string?>() is null ? null : "/uploads/products/copy.png");
        var charger = shop.Db.Products.Find(shop.Charger)!; charger.ImageUrl = "/uploads/products/charger.png";
        shop.Db.SaveChanges();
    }

    private static IFormFile Upload() { var f = Substitute.For<IFormFile>(); f.Length.Returns(10); return f; }

    private async Task<Banner> BannerAsync(BannerStyle style = BannerStyle.Scrapbook, int pictures = 2)
    {
        var b = new Banner { Title = "Street Food", Style = style };
        for (var i = 0; i < pictures; i++) b.Images.Add(new BannerImage { ImageUrl = $"/uploads/products/x{i}.png", SortOrder = i });
        shop.Db.Banners.Add(b);
        await shop.Db.SaveChangesAsync();
        return b;
    }

    [Fact]
    public async Task An_approved_store_can_ask_for_its_own_product_and_the_admin_is_told()
    {
        var r = await Service.SubmitAsync(Shop.TechHub, shop.Charger, "  Free delivery  ", null);
        Assert.True(r.Succeeded, r.Error);
        Assert.Equal(BannerRequestStatus.Pending, r.Value!.Status);
        Assert.Equal("Free delivery", r.Value.Note);
        await shop.Notifier.Received(1).BannerRequestSubmittedAsync(r.Value.BannerRequestId);
    }

    [Fact]
    public async Task A_store_cannot_ask_for_a_product_of_another_store_or_one_buyers_cannot_see()
    {
        Assert.False((await Service.SubmitAsync(Shop.Green, shop.Charger, null, Upload())).Succeeded);      // not Green's product
        var backpack = await shop.Db.Products.FindAsync(shop.Backpack); backpack!.IsActive = false;
        await shop.Db.SaveChangesAsync();
        Assert.False((await Service.SubmitAsync(Shop.TechHub, shop.Backpack, null, Upload())).Succeeded);   // unlisted
    }

    [Fact]
    public async Task One_waiting_request_per_product_and_three_at_a_time()
    {
        Assert.True((await Service.SubmitAsync(Shop.TechHub, shop.Charger, null, null)).Succeeded);
        Assert.False((await Service.SubmitAsync(Shop.TechHub, shop.Charger, null, null)).Succeeded);       // the same product again
        Assert.True((await Service.SubmitAsync(Shop.TechHub, shop.Backpack, null, Upload())).Succeeded);
        var extra = new List<int>();
        for (var i = 0; i < 2; i++)
        {
            var p = new Product { ProductName = "Extra" + i, Price = 1m, Stock = 1, CategoryId = (await shop.Db.Categories.FirstAsync()).CategoryId, SellerId = Shop.TechHub, ImageUrl = "/uploads/products/e.png" };
            shop.Db.Products.Add(p); await shop.Db.SaveChangesAsync(); extra.Add(p.ProductId);
        }
        Assert.True((await Service.SubmitAsync(Shop.TechHub, extra[0], null, null)).Succeeded);            // third waiting
        Assert.False((await Service.SubmitAsync(Shop.TechHub, extra[1], null, null)).Succeeded);           // a fourth is refused
    }

    [Fact]
    public async Task A_product_without_a_photo_needs_an_uploaded_picture()
    {
        Assert.False((await Service.SubmitAsync(Shop.Green, shop.Rice, null, null)).Succeeded);            // Rice has no photo
        Assert.True((await Service.SubmitAsync(Shop.Green, shop.Rice, null, Upload())).Succeeded);
    }

    [Fact]
    public async Task Approving_adds_the_product_as_a_new_picture_at_the_end_of_the_banner()
    {
        var banner = await BannerAsync(pictures: 2);
        var r = (await Service.SubmitAsync(Shop.TechHub, shop.Charger, null, null)).Value!;
        var ok = await Service.ApproveAsync(r.BannerRequestId, banner.BannerId, "admin");
        Assert.True(ok.Succeeded, ok.Error);

        shop.Db.ChangeTracker.Clear();
        var saved = await shop.Db.BannerRequests.AsNoTracking().FirstAsync();
        Assert.Equal(BannerRequestStatus.Approved, saved.Status);
        Assert.Equal(banner.BannerId, saved.BannerId);
        var pic = await shop.Db.BannerImages.AsNoTracking().FirstAsync(i => i.ProductId == shop.Charger);
        Assert.Equal(saved.BannerImageId, pic.BannerImageId);
        Assert.Equal("/uploads/products/copy.png", pic.ImageUrl);     // a separate copy of the product photo
        Assert.Equal(2, pic.SortOrder);
        Assert.Equal("Charger", pic.Title);
        await shop.Notifier.Received(1).BannerRequestReviewedAsync(r.BannerRequestId);

        Assert.False((await Service.ApproveAsync(r.BannerRequestId, banner.BannerId, "admin")).Succeeded);  // not twice
    }

    [Fact]
    public async Task Approving_into_a_classic_or_a_full_banner_is_refused()
    {
        var classic = await BannerAsync(BannerStyle.Classic, 0);
        var full = await BannerAsync(BannerStyle.RoundRow, Banner.MaxImages);
        var r = (await Service.SubmitAsync(Shop.TechHub, shop.Charger, null, null)).Value!;
        Assert.False((await Service.ApproveAsync(r.BannerRequestId, classic.BannerId, "admin")).Succeeded);
        Assert.False((await Service.ApproveAsync(r.BannerRequestId, full.BannerId, "admin")).Succeeded);
        Assert.False((await Service.ApproveAsync(r.BannerRequestId, 99999, "admin")).Succeeded);
        shop.Db.ChangeTracker.Clear();
        Assert.Equal(BannerRequestStatus.Pending, (await shop.Db.BannerRequests.AsNoTracking().FirstAsync()).Status);
    }

    [Fact]
    public async Task The_sellers_own_uploaded_picture_is_used_instead_of_the_product_photo()
    {
        var banner = await BannerAsync();
        var r = (await Service.SubmitAsync(Shop.TechHub, shop.Charger, null, Upload())).Value!;
        Assert.True((await Service.ApproveAsync(r.BannerRequestId, banner.BannerId, "admin")).Succeeded);
        shop.Db.ChangeTracker.Clear();
        Assert.Equal("/uploads/products/own.png", (await shop.Db.BannerImages.AsNoTracking().FirstAsync(i => i.ProductId == shop.Charger)).ImageUrl);
        images.DidNotReceive().Delete("/uploads/products/own.png");
    }

    [Fact]
    public async Task Rejecting_needs_a_reason_and_removes_the_uploaded_picture()
    {
        var r = (await Service.SubmitAsync(Shop.TechHub, shop.Charger, null, Upload())).Value!;
        Assert.False((await Service.RejectAsync(r.BannerRequestId, "  ", "admin")).Succeeded);
        Assert.True((await Service.RejectAsync(r.BannerRequestId, "Picture is blurry", "admin")).Succeeded);
        images.Received().Delete("/uploads/products/own.png");
        shop.Db.ChangeTracker.Clear();
        var saved = await shop.Db.BannerRequests.AsNoTracking().FirstAsync();
        Assert.Equal(BannerRequestStatus.Rejected, saved.Status);
        Assert.Equal("Picture is blurry", saved.AdminNote);
        await shop.Notifier.Received(1).BannerRequestReviewedAsync(r.BannerRequestId);
    }

    [Fact]
    public async Task A_seller_can_cancel_only_their_own_waiting_request()
    {
        var r = (await Service.SubmitAsync(Shop.TechHub, shop.Charger, null, null)).Value!;
        Assert.False((await Service.CancelAsync(Shop.Green, r.BannerRequestId)).Succeeded);
        Assert.True((await Service.CancelAsync(Shop.TechHub, r.BannerRequestId)).Succeeded);
        Assert.False((await Service.CancelAsync(Shop.TechHub, r.BannerRequestId)).Succeeded);
        Assert.True((await Service.SubmitAsync(Shop.TechHub, shop.Charger, null, null)).Succeeded);         // can ask again after cancelling
    }
}
