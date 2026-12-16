using Microsoft.EntityFrameworkCore;
using OnlineStore.Models;
using OnlineStore.Tests.Support;

namespace OnlineStore.Tests;

/// <summary>Placing an order: totals, delivery per store, coupons, points, commission and stock.</summary>
public class CheckoutTests : IDisposable
{
    private readonly Shop shop = new();
    public void Dispose() => shop.Dispose();

    [Fact]
    public async Task Total_is_items_plus_delivery_and_stock_goes_down()
    {
        await shop.AddToCartAsync((shop.Charger, 2));
        var order = await shop.PlaceOrderAsync();

        Assert.Equal(24m, order.Subtotal);
        Assert.Equal(1.50m, order.DeliveryFee);                 // Phnom Penh, under $30
        Assert.Equal(25.50m, order.TotalAmount);
        Assert.Equal(25.50m, order.Payment!.Amount);
        Assert.Equal(PaymentStatus.Pending, order.Payment.Status);
        Assert.Equal(8, await shop.StockAsync(shop.Charger));
        Assert.False(await shop.Db.CartItems.AnyAsync());       // cart is emptied
    }

    [Fact]
    public async Task Commission_and_seller_earning_are_frozen_on_each_line()
    {
        await shop.AddToCartAsync((shop.Charger, 2), (shop.Rice, 1));
        var order = await shop.PlaceOrderAsync();

        var charger = order.Items.Single(i => i.ProductId == shop.Charger);
        Assert.Equal(10m, charger.CommissionRate);              // marketplace default
        Assert.Equal(2.40m, charger.CommissionAmount);
        Assert.Equal(1.50m, charger.DeliveryShare);
        Assert.Equal(23.10m, charger.SellerEarning);            // 24 - 2.40 + 1.50 delivery

        var rice = order.Items.Single(i => i.ProductId == shop.Rice);
        Assert.Equal(5m, rice.CommissionRate);                  // Green Market's own rate
        Assert.Equal(0.40m, rice.CommissionAmount);
        Assert.Equal(9.10m, rice.SellerEarning);
    }

    [Fact]
    public async Task Each_store_charges_its_own_delivery()
    {
        await shop.AddToCartAsync((shop.Charger, 1), (shop.Rice, 1));
        var order = await shop.PlaceOrderAsync();
        Assert.Equal(3.00m, order.DeliveryFee);                 // $1.50 from each store
        Assert.Equal(23.00m, order.TotalAmount);
    }

    [Fact]
    public async Task Delivery_is_free_from_30_dollars_per_store()
    {
        await shop.AddToCartAsync((shop.Backpack, 2));
        var order = await shop.PlaceOrderAsync();
        Assert.Equal(0m, order.DeliveryFee);
        Assert.Equal(50m, order.TotalAmount);
    }

    [Fact]
    public async Task Other_provinces_pay_the_default_delivery_fee()
    {
        await shop.AddToCartAsync((shop.Charger, 1));
        var order = await shop.PlaceOrderAsync(Shop.Checkout(province: "Battambang"));
        Assert.Equal(3.00m, order.DeliveryFee);
        Assert.Equal("Battambang", order.Province);
    }

    [Fact]
    public async Task The_price_comes_from_the_database_not_the_cart()
    {
        await shop.AddToCartAsync((shop.Charger, 1));           // added at $12
        var p = await shop.Db.Products.FindAsync(shop.Charger);
        p!.Price = 15m;
        await shop.Db.SaveChangesAsync();

        var order = await shop.PlaceOrderAsync();
        Assert.Equal(15m, order.Items.Single().UnitPrice);
        Assert.Equal(16.50m, order.TotalAmount);
    }

    [Fact]
    public async Task A_running_sale_price_is_charged()
    {
        var p = await shop.Db.Products.FindAsync(shop.Charger);
        p!.SalePrice = 9m;
        p.SaleEndsAtUtc = DateTime.UtcNow.AddDays(1);
        await shop.Db.SaveChangesAsync();
        await shop.AddToCartAsync((shop.Charger, 1));

        var order = await shop.PlaceOrderAsync();
        Assert.Equal(9m, order.Items.Single().UnitPrice);
    }

    [Fact]
    public async Task Buying_more_than_the_stock_is_refused_and_nothing_changes()
    {
        await shop.AddToCartAsync((shop.Backpack, 4));          // only 3 in stock
        var result = await shop.Orders.PlaceOrderAsync(Shop.Buyer, Shop.Checkout());
        Assert.False(result.Succeeded);
        Assert.Contains("Only 3", result.Error);
        Assert.Equal(3, await shop.StockAsync(shop.Backpack));
        Assert.False(await shop.Db.Orders.AnyAsync());
    }

    [Fact]
    public async Task Products_of_a_suspended_store_cannot_be_bought()
    {
        await shop.AddToCartAsync((shop.Rice, 1));
        var green = await shop.Db.Users.FindAsync(Shop.Green);
        green!.SellerStatus = SellerStatus.Suspended;
        await shop.Db.SaveChangesAsync();

        var result = await shop.Orders.PlaceOrderAsync(Shop.Buyer, Shop.Checkout());
        Assert.False(result.Succeeded);
        Assert.Contains("no longer available", result.Error);
    }

    [Fact]
    public async Task An_empty_cart_cannot_be_ordered()
    {
        var result = await shop.Orders.PlaceOrderAsync(Shop.Buyer, Shop.Checkout());
        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task An_unknown_province_is_refused()
    {
        await shop.AddToCartAsync((shop.Charger, 1));
        var result = await shop.Orders.PlaceOrderAsync(Shop.Buyer, Shop.Checkout(province: "Atlantis"));
        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task A_store_coupon_only_lowers_that_store_and_the_store_pays_for_it()
    {
        await shop.CreateCouponAsync("GREEN2", CouponType.Fixed, 2m, sellerId: Shop.Green, minSubtotal: 10m);
        await shop.AddToCartAsync((shop.Rice, 2), (shop.Charger, 1));
        await shop.AddCouponToCartAsync("GREEN2", Shop.Green);

        var order = await shop.PlaceOrderAsync();
        Assert.Equal(2m, order.DiscountAmount);
        Assert.Equal(28m - 2m + 3m, order.TotalAmount);

        var rice = order.Items.Single(i => i.ProductId == shop.Rice);
        Assert.Equal(2m, rice.StoreDiscount);
        Assert.Equal(0m, rice.PlatformDiscount);
        Assert.Equal(0.70m, rice.CommissionAmount);             // 5% of $14
        Assert.Equal(14.80m, rice.SellerEarning);               // 14 - 0.70 + 1.50

        var charger = order.Items.Single(i => i.ProductId == shop.Charger);
        Assert.Equal(0m, charger.DiscountAmount);
        Assert.Single(order.Coupons);
    }

    [Fact]
    public async Task A_marketplace_coupon_is_paid_by_the_marketplace()
    {
        await shop.CreateCouponAsync("WELCOME10", CouponType.Percent, 10m);
        await shop.AddToCartAsync((shop.Charger, 2));
        await shop.AddCouponToCartAsync("WELCOME10", null);

        var order = await shop.PlaceOrderAsync();
        var line = order.Items.Single();
        Assert.Equal(2.40m, line.PlatformDiscount);
        Assert.Equal(23.10m, order.TotalAmount);                // 24 - 2.40 + 1.50
        Assert.Equal(23.10m, line.SellerEarning);               // same as without the coupon
        Assert.Equal(2.40m, line.CommissionAmount);
    }

    [Fact]
    public async Task A_coupon_below_its_minimum_spend_stops_checkout()
    {
        await shop.CreateCouponAsync("BIG", CouponType.Fixed, 5m, minSubtotal: 100m);
        await shop.AddToCartAsync((shop.Charger, 1));
        await shop.AddCouponToCartAsync("BIG", null);

        var result = await shop.Orders.PlaceOrderAsync(Shop.Buyer, Shop.Checkout());
        Assert.False(result.Succeeded);
        Assert.Contains("BIG", result.Error);
    }

    [Fact]
    public async Task A_coupon_can_be_used_once_per_buyer()
    {
        await shop.CreateCouponAsync("ONCE", CouponType.Fixed, 1m);
        await shop.AddToCartAsync((shop.Charger, 1));
        await shop.AddCouponToCartAsync("ONCE", null);
        await shop.PlaceOrderAsync();

        await shop.AddToCartAsync((shop.Charger, 1));
        await shop.AddCouponToCartAsync("ONCE", null);
        var second = await shop.Orders.PlaceOrderAsync(Shop.Buyer, Shop.Checkout());
        Assert.False(second.Succeeded);
    }

    [Fact]
    public async Task Points_take_money_off_the_items_and_the_store_still_earns_its_full_price()
    {
        await shop.GivePointsAsync(1000);                       // worth $10
        await shop.AddToCartAsync((shop.Charger, 2));

        var order = await shop.PlaceOrderAsync(Shop.Checkout(usePoints: true));
        Assert.Equal(1000, order.PointsUsed);
        Assert.Equal(10m, order.PointsDiscount);
        Assert.Equal(15.50m, order.TotalAmount);                // 24 - 10 + 1.50
        Assert.Equal(23.10m, order.Items.Single().SellerEarning);
        Assert.Equal(0, await shop.Loyalty.BalanceAsync(Shop.Buyer));
    }

    [Fact]
    public async Task Points_pay_at_most_half_of_the_items()
    {
        await shop.GivePointsAsync(10_000);                     // worth $100
        await shop.AddToCartAsync((shop.Charger, 2));

        var order = await shop.PlaceOrderAsync(Shop.Checkout(usePoints: true));
        Assert.Equal(12m, order.PointsDiscount);                // 50% of $24
        Assert.Equal(1200, order.PointsUsed);
        Assert.Equal(8800, await shop.Loyalty.BalanceAsync(Shop.Buyer));
    }

    [Fact]
    public async Task Bank_transfer_keeps_the_buyers_reference()
    {
        await shop.AddToCartAsync((shop.Charger, 1));
        var order = await shop.PlaceOrderAsync(Shop.Checkout(PaymentMethod.BankTransfer));
        Assert.Equal("REF123", order.Payment!.ProviderReference);
        Assert.Equal(PaymentStatus.Pending, order.Payment.Status);
    }
}
