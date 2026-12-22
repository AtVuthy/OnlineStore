using Microsoft.EntityFrameworkCore;
using OnlineStore.Helpers;
using OnlineStore.Models;
using OnlineStore.Tests.Support;

namespace OnlineStore.Tests;

/// <summary>Pre-orders: sell before it is in stock, pay now, the seller can't ship before the release day.</summary>
public class PreOrderTests : IDisposable
{
    private readonly Shop shop = new();
    public void Dispose() => shop.Dispose();

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

    private async Task MakePreOrderAsync(int productId, DateOnly? on)
    {
        var p = await shop.Db.Products.FirstAsync(x => x.ProductId == productId);
        p.PreOrderReleaseDate = on;
        await shop.Db.SaveChangesAsync();
    }

    [Theory]
    [InlineData(false, null, 0, PreOrderProblem.None)]          // an ordinary product needs nothing
    [InlineData(true, null, 5, PreOrderProblem.DateMissing)]
    [InlineData(true, 0, 5, PreOrderProblem.DateNotInFuture)]    // today is too late: it is "in stock" then
    [InlineData(true, -3, 5, PreOrderProblem.DateNotInFuture)]
    [InlineData(true, 1, 5, PreOrderProblem.None)]
    [InlineData(true, 180, 5, PreOrderProblem.None)]
    [InlineData(true, 181, 5, PreOrderProblem.DateTooFar)]
    [InlineData(true, 10, 0, PreOrderProblem.NoQuota)]           // stock = how many pre-orders are accepted
    public void Release_date_and_quota_rules(bool on, int? days, int quota, PreOrderProblem expected)
    {
        DateOnly? date = days is null ? null : Today.AddDays(days.Value);
        Assert.Equal(expected, PreOrders.Check(on, date, quota, Today));
    }

    [Fact]
    public async Task A_pre_order_is_a_pre_order_only_until_its_day()
    {
        await MakePreOrderAsync(shop.Charger, Today.AddDays(5));
        Assert.True((await shop.Db.Products.FindAsync(shop.Charger))!.IsPreOrder);
        await MakePreOrderAsync(shop.Charger, Today);                      // the day has come: an ordinary product
        Assert.False((await shop.Db.Products.FindAsync(shop.Charger))!.IsPreOrder);
        await MakePreOrderAsync(shop.Charger, Today.AddDays(-9));
        Assert.False((await shop.Db.Products.FindAsync(shop.Charger))!.IsPreOrder);
    }

    [Fact]
    public async Task The_order_line_remembers_the_release_day_and_the_seller_cannot_ship_before_it()
    {
        var day = Today.AddDays(7);
        await MakePreOrderAsync(shop.Charger, day);
        await shop.AddToCartAsync((shop.Charger, 2), (shop.Rice, 1));
        var order = await shop.PlaceOrderAsync();

        var charger = order.Items.Single(i => i.ProductId == shop.Charger);
        var rice = order.Items.Single(i => i.ProductId == shop.Rice);
        Assert.Equal(day, charger.ShipFrom);
        Assert.Null(rice.ShipFrom);                                         // other items are not held back
        Assert.Equal(8, await shop.StockAsync(shop.Charger));               // the quota is used up like stock

        var early = await shop.Orders.ShipItemAsync(charger.OrderItemId, Shop.TechHub, "TRK");
        Assert.False(early.Succeeded);
        Assert.Contains("pre-order", early.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(FulfilmentStatus.Pending, (await shop.ReloadOrderAsync(order.OrderId)).Items.Single(i => i.ProductId == shop.Charger).FulfilmentStatus);
        Assert.True((await shop.Orders.ShipItemAsync(rice.OrderItemId, Shop.Green, null)).Succeeded);   // the ordinary item can go now
    }

    [Fact]
    public async Task The_seller_changing_the_day_later_does_not_change_an_order_already_placed()
    {
        await MakePreOrderAsync(shop.Charger, Today.AddDays(30));
        await shop.AddToCartAsync((shop.Charger, 1));
        var order = await shop.PlaceOrderAsync();
        await MakePreOrderAsync(shop.Charger, Today.AddDays(2));            // moved earlier (or the product is in stock now)
        var line = (await shop.ReloadOrderAsync(order.OrderId)).Items.Single();
        Assert.Equal(Today.AddDays(30), line.ShipFrom);
    }

    [Fact]
    public async Task Once_the_day_has_come_the_seller_can_ship()
    {
        await MakePreOrderAsync(shop.Charger, Today.AddDays(3));
        await shop.AddToCartAsync((shop.Charger, 1));
        var order = await shop.PlaceOrderAsync();
        var line = order.Items.Single();
        Assert.False((await shop.Orders.ShipItemAsync(line.OrderItemId, Shop.TechHub, null)).Succeeded);

        // Three days pass.
        var row = await shop.Db.OrderItems.FirstAsync(i => i.OrderItemId == line.OrderItemId);
        row.ShipFrom = Today;
        await shop.Db.SaveChangesAsync();
        Assert.True((await shop.Orders.ShipItemAsync(line.OrderItemId, Shop.TechHub, "TRK")).Succeeded);
    }

    [Fact]
    public async Task A_buyer_can_cancel_a_pre_order_before_it_ships_and_the_quota_comes_back()
    {
        await MakePreOrderAsync(shop.Charger, Today.AddDays(10));
        await shop.AddToCartAsync((shop.Charger, 3));
        var order = await shop.PlaceOrderAsync();
        Assert.Equal(7, await shop.StockAsync(shop.Charger));
        Assert.True((await shop.Orders.CancelByBuyerAsync(order.OrderId, Shop.Buyer, null)).Succeeded);
        Assert.Equal(10, await shop.StockAsync(shop.Charger));
    }

    [Fact]
    public async Task Pre_orders_cannot_go_beyond_the_quota()
    {
        await MakePreOrderAsync(shop.Backpack, Today.AddDays(10));          // quota 3
        await shop.AddToCartAsync((shop.Backpack, 3));
        var first = await shop.PlaceOrderAsync();
        Assert.Equal(0, await shop.StockAsync(shop.Backpack));
        await shop.AddToCartAsync((shop.Backpack, 1));
        var second = await shop.Orders.PlaceOrderAsync(Shop.Buyer, Shop.Checkout());
        Assert.False(second.Succeeded);
        Assert.NotNull(first);
    }
}
