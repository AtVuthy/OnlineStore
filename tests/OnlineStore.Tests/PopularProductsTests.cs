using OnlineStore.Models;
using OnlineStore.Services;
using OnlineStore.Tests.Support;

namespace OnlineStore.Tests;

/// <summary>"Popular right now" on the home page: admin picks first, then the best sellers.</summary>
public class PopularProductsTests
{
    private static async Task SellAsync(Shop shop, int productId, int quantity, FulfilmentStatus status = FulfilmentStatus.Delivered)
    {
        var order = new Order { OrderNumber = "T" + Guid.NewGuid().ToString("N")[..8], BuyerId = Shop.Buyer, RecipientName = "A", Phone = "012", ShippingAddress = "x" };
        order.Items.Add(new OrderItem { ProductId = productId, ProductName = "x", SellerId = Shop.TechHub, Quantity = quantity, UnitPrice = 1m, FulfilmentStatus = status });
        shop.Db.Orders.Add(order);
        await shop.Db.SaveChangesAsync();
    }

    private static async Task<List<int>> PopularIdsAsync(Shop shop, int count = 8) =>
        (await shop.Db.PopularAsync(count)).Select(p => p.ProductId).ToList();

    [Fact]
    public async Task Best_sellers_are_ordered_by_units_sold_and_products_with_no_sales_are_left_out()
    {
        using var shop = new Shop();
        await SellAsync(shop, shop.Rice, 2);
        await SellAsync(shop, shop.Charger, 5);
        Assert.Equal([shop.Charger, shop.Rice], await PopularIdsAsync(shop));
    }

    [Fact]
    public async Task Cancelled_lines_do_not_count()
    {
        using var shop = new Shop();
        await SellAsync(shop, shop.Charger, 9, FulfilmentStatus.Cancelled);
        await SellAsync(shop, shop.Rice, 1);
        Assert.Equal([shop.Rice], await PopularIdsAsync(shop));
    }

    [Fact]
    public async Task Admin_picks_come_first_the_latest_pick_leading_then_best_sellers_fill_the_rest()
    {
        using var shop = new Shop();
        await SellAsync(shop, shop.Rice, 10);                      // best seller
        await SellAsync(shop, shop.Charger, 1);                    // second
        var backpack = await shop.Db.Products.FindAsync(shop.Backpack);
        var charger = await shop.Db.Products.FindAsync(shop.Charger);
        backpack!.FeaturedAtUtc = DateTime.UtcNow.AddMinutes(-10);
        charger!.FeaturedAtUtc = DateTime.UtcNow;                  // picked last: shown first
        await shop.Db.SaveChangesAsync();

        // Charger and Backpack are picked; Rice (best seller) fills the last place, and nothing is shown twice.
        Assert.Equal([shop.Charger, shop.Backpack, shop.Rice], await PopularIdsAsync(shop));
        // Only two places: the picks take both and the best seller is left out.
        Assert.Equal([shop.Charger, shop.Backpack], await PopularIdsAsync(shop, 2));
    }

    [Fact]
    public async Task A_pick_is_shown_even_when_it_has_no_sales()
    {
        using var shop = new Shop();
        (await shop.Db.Products.FindAsync(shop.Rice))!.FeaturedAtUtc = DateTime.UtcNow;
        await shop.Db.SaveChangesAsync();
        Assert.Equal([shop.Rice], await PopularIdsAsync(shop));
    }

    [Fact]
    public async Task Products_that_buyers_cannot_see_or_buy_are_never_shown()
    {
        using var shop = new Shop();
        foreach (var id in new[] { shop.Charger, shop.Backpack, shop.Rice }) await SellAsync(shop, id, 3);
        var unlisted = (await shop.Db.Products.FindAsync(shop.Charger))!;
        unlisted.IsActive = false; unlisted.FeaturedAtUtc = DateTime.UtcNow;
        (await shop.Db.Products.FindAsync(shop.Backpack))!.Stock = 0;
        var suspended = await shop.Db.Users.FindAsync(Shop.Green);
        suspended!.SellerStatus = SellerStatus.Suspended;
        await shop.Db.SaveChangesAsync();
        Assert.Empty(await PopularIdsAsync(shop));
    }
}
