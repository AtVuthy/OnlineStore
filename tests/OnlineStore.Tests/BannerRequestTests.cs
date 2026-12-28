using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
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

    private BannerRequestService Service => new(shop.Db, images, shop.Notifier, shop.Marketplace, shop.L);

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

    private static List<BannerRequestProduct> One(int id, IFormFile? pic = null) => [new(id, pic)];
    private PayoutService Payouts => new(shop.Db, Options.Create(shop.Settings), shop.Notifier, shop.L, NullLogger<PayoutService>.Instance);

    private async Task<int> ProductAsync(string name, string? photo = "/uploads/products/e.png")
    {
        var p = new Product { ProductName = name, Price = 1m, Stock = 1, CategoryId = (await shop.Db.Categories.FirstAsync()).CategoryId, SellerId = Shop.TechHub, ImageUrl = photo };
        shop.Db.Products.Add(p); await shop.Db.SaveChangesAsync(); return p.ProductId;
    }

    [Fact]
    public async Task An_approved_store_can_ask_for_several_products_in_one_request_and_the_admin_is_told()
    {
        var r = await Service.SubmitAsync(Shop.TechHub, [new(shop.Charger, null), new(shop.Backpack, Upload())], "  Free delivery  ");
        Assert.True(r.Succeeded, r.Error);
        Assert.Equal(BannerRequestStatus.Pending, r.Value!.Status);
        Assert.Equal("Free delivery", r.Value.Note);
        Assert.Equal(2, r.Value.Items.Count);
        await shop.Notifier.Received(1).BannerRequestSubmittedAsync(r.Value.BannerRequestId);
    }

    [Fact]
    public async Task One_request_holds_between_one_and_four_products()
    {
        Assert.False((await Service.SubmitAsync(Shop.TechHub, [], null)).Succeeded);
        var ids = new List<BannerRequestProduct> { new(shop.Charger, null), new(shop.Backpack, Upload()) };
        for (var i = 0; i < 3; i++) ids.Add(new(await ProductAsync("Extra" + i), null));
        Assert.False((await Service.SubmitAsync(Shop.TechHub, ids, null)).Succeeded);               // five
        Assert.True((await Service.SubmitAsync(Shop.TechHub, ids.Take(4).ToList(), null)).Succeeded); // four
    }

    [Fact]
    public async Task A_store_cannot_ask_for_a_product_of_another_store_or_one_buyers_cannot_see()
    {
        Assert.False((await Service.SubmitAsync(Shop.Green, One(shop.Charger, Upload()), null)).Succeeded);      // not Green's product
        Assert.False((await Service.SubmitAsync(Shop.TechHub, [new(shop.Charger, null), new(shop.Rice, Upload())], null)).Succeeded); // one of them is not theirs
        var backpack = await shop.Db.Products.FindAsync(shop.Backpack); backpack!.IsActive = false;
        await shop.Db.SaveChangesAsync();
        Assert.False((await Service.SubmitAsync(Shop.TechHub, One(shop.Backpack, Upload()), null)).Succeeded);   // unlisted
        Assert.Empty(shop.Db.BannerRequests);
    }

    [Fact]
    public async Task A_product_can_wait_in_only_one_request_and_a_store_has_three_waiting_at_most()
    {
        Assert.True((await Service.SubmitAsync(Shop.TechHub, One(shop.Charger), null)).Succeeded);
        Assert.False((await Service.SubmitAsync(Shop.TechHub, [new(shop.Charger, null), new(shop.Backpack, Upload())], null)).Succeeded); // Charger again
        Assert.True((await Service.SubmitAsync(Shop.TechHub, One(shop.Backpack, Upload()), null)).Succeeded);
        Assert.True((await Service.SubmitAsync(Shop.TechHub, One(await ProductAsync("A")), null)).Succeeded);      // third waiting
        Assert.False((await Service.SubmitAsync(Shop.TechHub, One(await ProductAsync("B")), null)).Succeeded);     // a fourth is refused
    }

    [Fact]
    public async Task A_product_without_a_photo_needs_an_uploaded_picture_and_nothing_is_kept_when_refused()
    {
        Assert.False((await Service.SubmitAsync(Shop.Green, One(shop.Rice), null)).Succeeded);                 // Rice has no photo
        Assert.True((await Service.SubmitAsync(Shop.Green, One(shop.Rice, Upload()), null)).Succeeded);
        var noPhoto = await ProductAsync("Bare", null);
        Assert.False((await Service.SubmitAsync(Shop.TechHub, [new(shop.Charger, Upload()), new(noPhoto, null)], null)).Succeeded);
        images.Received().Delete("/uploads/products/own.png");       // the picture saved for the first product is removed again
        Assert.Single(shop.Db.BannerRequests);
    }

    [Fact]
    public async Task Approving_adds_every_product_as_a_new_picture_at_the_end_of_the_banner()
    {
        var banner = await BannerAsync(pictures: 2);
        var r = (await Service.SubmitAsync(Shop.TechHub, [new(shop.Charger, null), new(shop.Backpack, Upload())], null)).Value!;
        var ok = await Service.ApproveAsync(r.BannerRequestId, banner.BannerId, "admin");
        Assert.True(ok.Succeeded, ok.Error);

        shop.Db.ChangeTracker.Clear();
        var saved = await shop.Db.BannerRequests.Include(x => x.Items).AsNoTracking().FirstAsync();
        Assert.Equal(BannerRequestStatus.Approved, saved.Status);
        Assert.Equal(banner.BannerId, saved.BannerId);
        var pics = await shop.Db.BannerImages.AsNoTracking().Where(i => i.ProductId != null).OrderBy(i => i.SortOrder).ToListAsync();
        Assert.Equal([shop.Charger, shop.Backpack], pics.Select(p => p.ProductId!.Value));
        Assert.Equal([2, 3], pics.Select(p => p.SortOrder));
        Assert.Equal("/uploads/products/copy.png", pics[0].ImageUrl);   // a separate copy of the product photo
        Assert.Equal("/uploads/products/own.png", pics[1].ImageUrl);    // the seller's own picture
        Assert.All(saved.Items, i => Assert.Contains(pics, p => p.BannerImageId == i.BannerImageId));
        await shop.Notifier.Received(1).BannerRequestReviewedAsync(r.BannerRequestId);
        Assert.False((await Service.ApproveAsync(r.BannerRequestId, banner.BannerId, "admin")).Succeeded);  // not twice
    }

    [Fact]
    public async Task A_banner_needs_room_for_all_the_products_of_the_request()
    {
        var classic = await BannerAsync(BannerStyle.Classic, 0);
        var almostFull = await BannerAsync(BannerStyle.RoundRow, Banner.MaxImages - 1);
        var r = (await Service.SubmitAsync(Shop.TechHub, [new(shop.Charger, null), new(shop.Backpack, Upload())], null)).Value!;
        Assert.False((await Service.ApproveAsync(r.BannerRequestId, classic.BannerId, "admin")).Succeeded);
        Assert.False((await Service.ApproveAsync(r.BannerRequestId, almostFull.BannerId, "admin")).Succeeded);   // room for 1, needs 2
        Assert.False((await Service.ApproveAsync(r.BannerRequestId, 99999, "admin")).Succeeded);
        shop.Db.ChangeTracker.Clear();
        Assert.Equal(BannerRequestStatus.Pending, (await shop.Db.BannerRequests.AsNoTracking().FirstAsync()).Status);
        Assert.Empty(shop.Db.BannerImages.Where(i => i.ProductId != null));
    }

    [Fact]
    public async Task Rejecting_needs_a_reason_and_removes_the_uploaded_pictures()
    {
        var r = (await Service.SubmitAsync(Shop.TechHub, One(shop.Charger, Upload()), null)).Value!;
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
        var r = (await Service.SubmitAsync(Shop.TechHub, One(shop.Charger), null)).Value!;
        Assert.False((await Service.CancelAsync(Shop.Green, r.BannerRequestId)).Succeeded);
        Assert.True((await Service.CancelAsync(Shop.TechHub, r.BannerRequestId)).Succeeded);
        Assert.False((await Service.CancelAsync(Shop.TechHub, r.BannerRequestId)).Succeeded);
        Assert.True((await Service.SubmitAsync(Shop.TechHub, One(shop.Charger), null)).Succeeded);         // can ask again after cancelling
    }

    // ------------------------------------------------------------------ fee

    [Fact]
    public async Task The_fee_is_the_price_per_product_when_sent_and_stays_even_if_the_price_changes()
    {
        await shop.Marketplace.SaveAsync(s => s.BannerFeePerProduct = 2m);
        var r = (await Service.SubmitAsync(Shop.TechHub, [new(shop.Charger, null), new(shop.Backpack, Upload())], null)).Value!;
        Assert.Equal(2m, r.FeePerProduct);
        Assert.Equal(4m, r.FeeQuote);
        await shop.Marketplace.SaveAsync(s => s.BannerFeePerProduct = 9m);
        var banner = await BannerAsync();
        Assert.True((await Service.ApproveAsync(r.BannerRequestId, banner.BannerId, "admin")).Succeeded);
        shop.Db.ChangeTracker.Clear();
        Assert.Equal(4m, (await shop.Db.BannerRequests.AsNoTracking().FirstAsync()).FeeCharged);
    }

    [Fact]
    public async Task The_admin_can_lower_or_waive_the_fee_but_not_make_it_negative()
    {
        await shop.Marketplace.SaveAsync(s => s.BannerFeePerProduct = 2m);
        var banner = await BannerAsync();
        var r = (await Service.SubmitAsync(Shop.TechHub, One(shop.Charger), null)).Value!;
        Assert.False((await Service.ApproveAsync(r.BannerRequestId, banner.BannerId, "admin", -1m)).Succeeded);
        Assert.True((await Service.ApproveAsync(r.BannerRequestId, banner.BannerId, "admin", 0m)).Succeeded);
        shop.Db.ChangeTracker.Clear();
        Assert.Equal(0m, (await shop.Db.BannerRequests.AsNoTracking().FirstAsync()).FeeCharged);
    }

    private async Task SellDeliveredAsync()
    {
        shop.Settings.MinimumPayout = 1;
        var seller = await shop.Db.Users.FirstAsync(u => u.Id == Shop.TechHub);
        (seller.PayoutBankName, seller.PayoutAccountName, seller.PayoutAccountNumber) = ("ABA", "TechHub", "999");
        await shop.AddToCartAsync((shop.Charger, 2));
        var order = await shop.PlaceOrderAsync();
        foreach (var i in await shop.Db.OrderItems.Where(i => i.OrderId == order.OrderId).ToListAsync()) { i.FulfilmentStatus = FulfilmentStatus.Delivered; i.DeliveredAtUtc = DateTime.UtcNow.AddDays(-30); }
        (await shop.Db.Payments.FirstAsync(p => p.OrderId == order.OrderId)).Status = PaymentStatus.Paid;
        await shop.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task The_fee_is_taken_off_the_next_payout_and_comes_back_if_the_payout_is_rejected()
    {
        await SellDeliveredAsync();
        var gross = (await Payouts.SummaryAsync(Shop.TechHub)).Available;
        Assert.True(gross > 5m);
        await shop.Marketplace.SaveAsync(s => s.BannerFeePerProduct = 2m);
        var banner = await BannerAsync();
        var r = (await Service.SubmitAsync(Shop.TechHub, [new(shop.Backpack, Upload()), new(shop.Charger, null)], null)).Value!;
        Assert.Equal(gross, (await Payouts.SummaryAsync(Shop.TechHub)).Available);         // waiting request: nothing is taken yet
        Assert.True((await Service.ApproveAsync(r.BannerRequestId, banner.BannerId, "admin")).Succeeded);

        var summary = await Payouts.SummaryAsync(Shop.TechHub);
        Assert.Equal(4m, summary.BannerFees);
        Assert.Equal(gross - 4m, summary.Available);

        var payout = await Payouts.RequestAsync(Shop.TechHub);
        Assert.True(payout.Succeeded, payout.Error);
        Assert.Equal(gross - 4m, payout.Value!.Amount);
        shop.Db.ChangeTracker.Clear();
        Assert.Equal(payout.Value.PayoutId, (await shop.Db.BannerRequests.AsNoTracking().FirstAsync()).FeePayoutId);
        Assert.Equal(0m, (await Payouts.SummaryAsync(Shop.TechHub)).BannerFees);           // taken off once only

        Assert.True((await Payouts.RejectAsync(payout.Value.PayoutId, "admin", "Wrong account")).Succeeded);
        shop.Db.ChangeTracker.Clear();
        Assert.Null((await shop.Db.BannerRequests.AsNoTracking().FirstAsync()).FeePayoutId);
        Assert.Equal(gross - 4m, (await Payouts.SummaryAsync(Shop.TechHub)).Available);     // waits for the next payout
    }

    [Fact]
    public async Task A_fee_bigger_than_the_earnings_never_makes_a_negative_payout_and_waits()
    {
        await SellDeliveredAsync();
        var gross = (await Payouts.SummaryAsync(Shop.TechHub)).Available;
        var banner = await BannerAsync();
        var r = (await Service.SubmitAsync(Shop.TechHub, One(shop.Charger), null)).Value!;
        Assert.True((await Service.ApproveAsync(r.BannerRequestId, banner.BannerId, "admin", gross + 10m)).Succeeded);
        Assert.Equal(0m, (await Payouts.SummaryAsync(Shop.TechHub)).Available);
        Assert.False((await Payouts.RequestAsync(Shop.TechHub)).Succeeded);
    }
}
