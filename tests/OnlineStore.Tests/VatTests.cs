using Microsoft.EntityFrameworkCore;
using OnlineStore.Areas.Seller.Controllers;
using OnlineStore.Helpers;
using OnlineStore.Models;
using OnlineStore.Services;
using OnlineStore.Tests.Support;

namespace OnlineStore.Tests;

/// <summary>VAT, basic version: prices include it; only VAT-registered stores have it worked out; the rate is frozen on each order line.</summary>
public class VatTests : IDisposable
{
    private readonly Shop shop = new();
    public void Dispose() => shop.Dispose();

    private async Task SetupAsync(bool enabled = true, decimal rate = 10m, bool onDelivery = false, bool techHub = true, bool green = false)
    {
        var s = await shop.Db.MarketplaceSettings.FirstOrDefaultAsync();
        if (s is null) shop.Db.MarketplaceSettings.Add(s = new MarketplaceSetting());
        (s.VatEnabled, s.VatRatePercent, s.VatOnDelivery) = (enabled, rate, onDelivery);
        (await shop.Db.Users.FindAsync(Shop.TechHub))!.VatRegistered = techHub;
        (await shop.Db.Users.FindAsync(Shop.TechHub))!.VatNumber = techHub ? "K001-123456789" : null;
        (await shop.Db.Users.FindAsync(Shop.Green))!.VatRegistered = green;
        await shop.Db.SaveChangesAsync();
    }

    // ------------------------------------------------------------------ the maths

    [Theory]
    [InlineData(11.00, 10, 1.00)]
    [InlineData(12.00, 10, 1.09)]       // 12 × 10 / 110 = 1.0909
    [InlineData(0.05, 10, 0.00)]
    [InlineData(100, 0, 0)]             // 0% means no VAT
    [InlineData(0, 10, 0)]
    [InlineData(-5, 10, 0)]             // never negative
    [InlineData(123.45, 7.5, 8.61)]
    public void The_VAT_inside_a_price_is_price_times_rate_over_100_plus_rate(double gross, double rate, double expected) =>
        Assert.Equal((decimal)expected, Vat.Included((decimal)gross, (decimal)rate));

    // ------------------------------------------------------------------ on orders

    [Fact]
    public async Task A_registered_store_gets_VAT_worked_out_and_the_buyer_pays_the_same()
    {
        await SetupAsync();
        await shop.AddToCartAsync((shop.Charger, 1), (shop.Rice, 1));        // Charger $12 (TechHub, registered), Rice $8 (Green, not)
        var order = await shop.PlaceOrderAsync();
        var charger = order.Items.Single(i => i.ProductId == shop.Charger); var rice = order.Items.Single(i => i.ProductId == shop.Rice);
        Assert.Equal(10m, charger.VatRate); Assert.Equal(1.09m, charger.VatAmount);
        Assert.Equal(0m, rice.VatRate); Assert.Equal(0m, rice.VatAmount);     // not registered: nothing
        Assert.Equal(23m, order.TotalAmount);                                  // prices already include it, so nothing is added
        Assert.Equal(1.09m, order.Items.Sum(i => i.VatAmount));
    }

    [Fact]
    public async Task Nothing_is_worked_out_while_VAT_is_switched_off_or_the_store_is_not_registered()
    {
        await SetupAsync(enabled: false);
        await shop.AddToCartAsync((shop.Charger, 1));
        Assert.Equal(0m, (await shop.PlaceOrderAsync()).Items.Sum(i => i.VatAmount));
        await SetupAsync(enabled: true, techHub: false);
        await shop.AddToCartAsync((shop.Charger, 1));
        Assert.Equal(0m, (await shop.PlaceOrderAsync()).Items.Sum(i => i.VatAmount));
    }

    [Fact]
    public async Task The_rate_is_frozen_on_the_line_when_the_rate_changes_later()
    {
        await SetupAsync(rate: 10m);
        await shop.AddToCartAsync((shop.Charger, 1));
        var old = await shop.PlaceOrderAsync();
        await SetupAsync(rate: 15m);
        await shop.AddToCartAsync((shop.Charger, 1));
        var recent = await shop.PlaceOrderAsync();
        Assert.Equal(10m, old.Items.Single().VatRate); Assert.Equal(1.09m, old.Items.Single().VatAmount);
        Assert.Equal(15m, recent.Items.Single().VatRate); Assert.Equal(1.57m, recent.Items.Single().VatAmount);   // 12 × 15 / 115
        shop.Db.ChangeTracker.Clear();
        Assert.Equal(1.09m, (await shop.Db.OrderItems.AsNoTracking().FirstAsync(i => i.OrderId == old.OrderId)).VatAmount);   // the old order is untouched
    }

    [Fact]
    public async Task The_stores_own_discounts_lower_the_VAT_but_marketplace_coupons_and_points_do_not()
    {
        await SetupAsync();
        await shop.CreateCouponAsync("STORE2", CouponType.Fixed, 2, Shop.TechHub);        // the store pays: sells for $10
        await shop.AddToCartAsync((shop.Charger, 1));
        await shop.AddCouponToCartAsync("STORE2", Shop.TechHub);
        var storeCoupon = await shop.PlaceOrderAsync();
        Assert.Equal(Vat.Included(10m, 10m), storeCoupon.Items.Single().VatAmount);       // 0.91

        await shop.CreateCouponAsync("MKT2", CouponType.Fixed, 2);                         // the marketplace pays: the store still sells for $12
        await shop.AddToCartAsync((shop.Charger, 1));
        await shop.AddCouponToCartAsync("MKT2", null);
        var marketCoupon = await shop.PlaceOrderAsync();
        Assert.Equal(Vat.Included(12m, 10m), marketCoupon.Items.Single().VatAmount);      // 1.09
    }

    [Fact]
    public async Task Delivery_is_taxed_only_when_the_marketplace_says_so()
    {
        await SetupAsync(onDelivery: false);
        await shop.AddToCartAsync((shop.Charger, 1));
        var without = (await shop.PlaceOrderAsync()).Items.Single();                       // $12 + $1.50 delivery
        Assert.Equal(1.09m, without.VatAmount);
        await SetupAsync(onDelivery: true);
        await shop.AddToCartAsync((shop.Charger, 1));
        var with = (await shop.PlaceOrderAsync()).Items.Single();
        Assert.Equal(Vat.Included(12m + with.DeliveryShare, 10m), with.VatAmount);
        Assert.True(with.VatAmount > without.VatAmount);
    }

    [Fact]
    public async Task A_seller_discount_given_later_recalculates_the_VAT()
    {
        await SetupAsync();
        await shop.AddToCartAsync((shop.Charger, 1));
        var order = await shop.PlaceOrderAsync();
        var r = await shop.Orders.SetSellerDiscountAsync(order.OrderId, Shop.TechHub, 2m, null, "regular customer");
        Assert.True(r.Succeeded, r.Error);
        var line = (await shop.ReloadOrderAsync(order.OrderId)).Items.Single();
        Assert.Equal(Vat.Included(10m, 10m), line.VatAmount);
    }

    [Fact]
    public async Task A_cancelled_item_no_longer_counts_in_the_orders_VAT()
    {
        await SetupAsync(green: true);
        await shop.AddToCartAsync((shop.Charger, 1), (shop.Rice, 1));
        var order = await shop.PlaceOrderAsync();
        Assert.Equal(Vat.Included(12m, 10m) + Vat.Included(8m, 10m), order.Items.Sum(i => i.VatAmount));
        Assert.True((await shop.Orders.CancelItemBySellerAsync(order.Items.Single(i => i.ProductId == shop.Rice).OrderItemId, Shop.Green)).Succeeded);
        shop.Db.ChangeTracker.Clear();
        var o = await shop.Db.Orders.Include(x => x.Items).AsNoTracking().FirstAsync(x => x.OrderId == order.OrderId);
        Assert.Equal(Vat.Included(12m, 10m), o.VatAmount);
    }

    // ------------------------------------------------------------------ returns and the report

    [Fact]
    public async Task A_refunded_return_takes_its_share_of_the_VAT_back_and_the_report_shows_it()
    {
        await SetupAsync();
        await shop.AddToCartAsync((shop.Charger, 2));                                       // $24, VAT 2.18
        var order = await shop.PlaceOrderAsync();
        var line = order.Items.Single();
        Assert.Equal(2.18m, line.VatAmount);
        shop.Db.ReturnRequests.Add(new ReturnRequest { ReturnNumber = "R-V1", OrderItemId = line.OrderItemId, BuyerId = Shop.Buyer, SellerId = Shop.TechHub, Quantity = 1, Reason = ReturnReason.Defective, Description = "x" });
        await shop.Db.SaveChangesAsync();
        var id = (await shop.Db.ReturnRequests.AsNoTracking().SingleAsync()).ReturnRequestId;
        var service = new ReturnService(shop.Db, shop.Notifier, NSubstitute.Substitute.For<IReturnPhotos>(), Microsoft.Extensions.Options.Options.Create(shop.Settings), shop.L, Microsoft.Extensions.Logging.Abstractions.NullLogger<ReturnService>.Instance);
        Assert.True((await service.ApproveAsync(id, Shop.TechHub, "ok", keepItem: true)).Succeeded);
        shop.Db.ChangeTracker.Clear();
        var item = await shop.Db.OrderItems.AsNoTracking().SingleAsync();
        Assert.Equal(1.09m, item.VatReturned); Assert.Equal(1.09m, item.VatAmount);         // half of 2.18 went back
        Assert.Equal(1.09m, (await shop.Db.ReturnRequests.AsNoTracking().SingleAsync()).VatReturned);
    }

    private async Task<DateOnly> DeliverAllAsync(Order order)
    {
        foreach (var i in order.Items) Assert.True((await shop.Orders.ShipItemAsync(i.OrderItemId, i.SellerId, "T")).Succeeded);
        foreach (var i in order.Items) Assert.True((await shop.Orders.DeliverItemAsync(i.OrderItemId, i.SellerId)).Succeeded);
        return new DateOnly(DateTime.Now.Year, DateTime.Now.Month, 1);
    }

    [Fact]
    public async Task The_report_adds_up_delivered_sales_of_registered_stores_for_the_month()
    {
        await SetupAsync(green: true);
        await shop.AddToCartAsync((shop.Charger, 2), (shop.Rice, 1));
        var month = await DeliverAllAsync(await shop.PlaceOrderAsync());
        await shop.AddToCartAsync((shop.Backpack, 1));                                       // placed but never delivered: not in the report
        await shop.PlaceOrderAsync();

        var rows = await VatReport.BuildAsync(shop.Db, month);
        Assert.Equal(2, rows.Count);
        var tech = rows.Single(r => r.SellerId == Shop.TechHub);
        Assert.Equal(24m, tech.SalesInclVat); Assert.Equal(2.18m, tech.VatCollected); Assert.Equal(0m, tech.VatReturned); Assert.Equal(2.18m, tech.VatNet);
        Assert.Equal("K001-123456789", tech.VatNumber);
        Assert.Equal(0.73m, rows.Single(r => r.SellerId == Shop.Green).VatNet);              // 8 × 10 / 110
        Assert.Single(await VatReport.BuildAsync(shop.Db, month, Shop.Green));               // a store sees only itself
        Assert.Empty(await VatReport.BuildAsync(shop.Db, month.AddMonths(-1)));              // other months are empty
        Assert.Empty(await VatReport.BuildAsync(shop.Db, month.AddMonths(1)));
    }

    [Fact]
    public async Task A_store_that_is_not_registered_is_not_in_the_report()
    {
        await SetupAsync(techHub: false);
        await shop.AddToCartAsync((shop.Charger, 1));
        var month = await DeliverAllAsync(await shop.PlaceOrderAsync());
        Assert.Empty(await VatReport.BuildAsync(shop.Db, month));
    }

    [Fact]
    public void The_CSV_is_safe_for_spreadsheets()
    {
        var csv = VatReport.Csv([new VatRow("s", "=SUM(A1)", "+123", 2, 24m, 2.18m, 1.09m)], new DateOnly(2026, 12, 1));
        Assert.StartsWith("Month,Store,VAT number,", csv);
        Assert.Contains("\"'=SUM(A1)\"", csv); Assert.Contains("\"'+123\"", csv);
        Assert.Contains("2026-12", csv); Assert.Contains(",24.00,2.18,1.09,1.09", csv);
    }

    [Theory]
    [InlineData("2026-03", 2026, 3)] [InlineData("garbage", 0, 0)] [InlineData(null, 0, 0)] [InlineData("2026-13", 0, 0)]
    public void The_month_box_is_parsed_safely(string? text, int y, int m)
    {
        var d = VatReport.ParseMonth(text);
        if (y == 0) { Assert.Equal(DateTime.Now.Year, d.Year); Assert.Equal(DateTime.Now.Month, d.Month); }
        else Assert.Equal(new DateOnly(y, m, 1), d);
    }

    // ------------------------------------------------------------------ settings and permissions

    [Fact]
    public void The_VAT_pages_are_only_for_the_right_people()
    {
        var admin = typeof(OnlineStore.Areas.Admin.Controllers.VatController);
        Assert.Contains(admin.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), true).Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>(), a => a.Roles == "Admin");
        Assert.Contains(admin.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), true).Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>(), a => a.Policy == StaffPolicies.Finance);
        var seller = typeof(OnlineStore.Areas.Seller.Controllers.VatController);
        Assert.Contains(seller.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), true).Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>(), a => a.Roles == "Seller");
    }
}
