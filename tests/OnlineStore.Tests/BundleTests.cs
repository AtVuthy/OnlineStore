using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OnlineStore.Areas.Seller.Controllers;
using OnlineStore.Models;
using OnlineStore.Services;
using OnlineStore.Tests.Support;

namespace OnlineStore.Tests;

/// <summary>"Buy together and save": the seller's discount when a cart holds all the items of a bundle.</summary>
public class BundleTests : IDisposable
{
    private readonly Shop shop = new();
    public void Dispose() => shop.Dispose();

    private ICartService Cart => new CartService(shop.Db, Options.Create(shop.Settings), shop.Coupons, shop.Delivery, shop.L);

    private async Task<Bundle> MakeAsync(decimal price, params (int ProductId, int Qty)[] parts)
    {
        var b = new Bundle { Name = "Starter kit", SellerId = Shop.TechHub, Price = price, Items = parts.Select(p => new BundleItem { ProductId = p.ProductId, Quantity = p.Qty }).ToList() };
        shop.Db.Bundles.Add(b);
        await shop.Db.SaveChangesAsync();
        return b;
    }

    private static BundleRule Rule(int id, decimal price, params (int, int)[] parts) => new(id, "B" + id, price, parts);

    // ------------------------------------------------------------------ the maths

    [Fact]
    public void A_complete_set_gets_the_bundle_price_and_the_cents_add_up()
    {
        var lines = new[] { new BundleLine(1, 12m, 1), new BundleLine(2, 25m, 1) };
        var r = BundleMath.Apply([Rule(1, 30m, (1, 1), (2, 1))], lines);
        Assert.Equal(7m, r.Total);
        Assert.Equal(7m, r.PerLine.Sum());
        Assert.True(r.PerLine[0] > 0 && r.PerLine[1] > 0);
        Assert.Equal(1, r.Applied.Single().Sets);
    }

    [Fact]
    public void An_odd_amount_is_spread_without_losing_a_cent()
    {
        var lines = new[] { new BundleLine(1, 3.33m, 1), new BundleLine(2, 3.33m, 1), new BundleLine(3, 3.33m, 1) };
        var r = BundleMath.Apply([Rule(1, 9.00m, (1, 1), (2, 1), (3, 1))], lines);
        Assert.Equal(0.99m, r.Total);
        Assert.Equal(0.99m, r.PerLine.Sum());
    }

    [Fact]
    public void An_incomplete_set_gets_nothing()
    {
        var r = BundleMath.Apply([Rule(1, 30m, (1, 1), (2, 1))], [new BundleLine(1, 12m, 1)]);
        Assert.Empty(r.Applied);
        Assert.Equal(0m, r.PerLine.Sum());
    }

    [Fact]
    public void Two_sets_and_a_leftover_only_discount_the_sets()
    {
        var lines = new[] { new BundleLine(1, 12m, 3), new BundleLine(2, 25m, 2) };
        var r = BundleMath.Apply([Rule(1, 30m, (1, 1), (2, 1))], lines);
        Assert.Equal(2, r.Applied.Single().Sets);
        Assert.Equal(14m, r.Total);                         // 2 × (37 − 30); the third charger is at full price
        Assert.True(r.PerLine[0] > 0 && r.PerLine[1] > 0);
        Assert.True(r.PerLine[0] <= 24m);                   // never more than the units used are worth
    }

    [Fact]
    public void A_quantity_in_the_set_needs_that_many()
    {
        var rule = Rule(1, 40m, (1, 2), (2, 1));            // 2 chargers + 1 backpack = 49, bundle 40
        Assert.Empty(BundleMath.Apply([rule], [new BundleLine(1, 12m, 1), new BundleLine(2, 25m, 1)]).Applied);
        Assert.Equal(9m, BundleMath.Apply([rule], [new BundleLine(1, 12m, 2), new BundleLine(2, 25m, 1)]).Total);
    }

    [Fact]
    public void A_bundle_that_is_not_cheaper_today_gives_nothing()
    {
        // the products went on sale and are now cheaper than the bundle
        var r = BundleMath.Apply([Rule(1, 30m, (1, 1), (2, 1))], [new BundleLine(1, 5m, 1), new BundleLine(2, 20m, 1)]);
        Assert.Empty(r.Applied);
    }

    [Fact]
    public void One_unit_is_never_used_by_two_bundles_and_the_better_bundle_goes_first()
    {
        var lines = new[] { new BundleLine(1, 12m, 1), new BundleLine(2, 25m, 1), new BundleLine(3, 8m, 1) };
        var small = Rule(1, 33m, (1, 1), (2, 1));           // saves 4
        var big = Rule(2, 34m, (1, 1), (2, 1), (3, 1));     // saves 11
        var r = BundleMath.Apply([small, big], lines);
        Assert.Equal(2, r.Applied.Single().BundleId);       // all three units went to the big one
        Assert.Equal(11m, r.Total);
    }

    [Fact]
    public void Lines_that_can_not_be_in_a_bundle_are_ignored()
    {
        var r = BundleMath.Apply([Rule(1, 30m, (1, 1), (2, 1))], [new BundleLine(1, 12m, 1), new BundleLine(0, 25m, 1)]);
        Assert.Empty(r.Applied);
    }

    // ------------------------------------------------------------------ cart and order

    [Fact]
    public async Task The_cart_shows_the_bundle_and_a_lower_total()
    {
        await MakeAsync(30m, (shop.Charger, 1), (shop.Backpack, 1));
        await shop.AddToCartAsync((shop.Charger, 1), (shop.Backpack, 1));
        var cart = await Cart.GetAsync(Shop.Buyer, Provinces.PhnomPenh);
        Assert.Equal(37m, cart.Subtotal);
        Assert.Equal(7m, cart.BundleDiscount);
        Assert.Equal("Starter kit", cart.Bundles.Single().Name);
        Assert.Equal(30m + cart.DeliveryFee, cart.Total);
    }

    [Fact]
    public async Task A_turned_off_bundle_gives_no_discount()
    {
        var b = await MakeAsync(30m, (shop.Charger, 1), (shop.Backpack, 1));
        b.IsActive = false; await shop.Db.SaveChangesAsync();
        await shop.AddToCartAsync((shop.Charger, 1), (shop.Backpack, 1));
        Assert.Equal(0m, (await Cart.GetAsync(Shop.Buyer, Provinces.PhnomPenh)).BundleDiscount);
    }

    [Fact]
    public async Task The_order_has_normal_lines_with_the_discount_on_them_and_the_seller_gives_it()
    {
        await MakeAsync(30m, (shop.Charger, 1), (shop.Backpack, 1));
        await shop.AddToCartAsync((shop.Charger, 1), (shop.Backpack, 1), (shop.Rice, 1));
        var order = await shop.PlaceOrderAsync();

        Assert.Equal(3, order.Items.Count);
        var bundled = order.Items.Where(i => i.ProductId != shop.Rice).ToList();
        Assert.Equal(7m, bundled.Sum(i => i.BundleDiscount));
        Assert.All(bundled, i => { Assert.Equal("Starter kit", i.BundleName); Assert.Equal(i.BundleDiscount, i.StoreDiscount); Assert.Equal(0m, i.PlatformDiscount); });
        Assert.Equal(0m, order.Items.Single(i => i.ProductId == shop.Rice).DiscountAmount);   // other stores are not touched
        Assert.Equal(37m + 8m, order.Subtotal);
        Assert.Equal(7m, order.DiscountAmount);
        Assert.Equal(order.Subtotal - 7m + order.DeliveryFee, order.TotalAmount);
        Assert.Equal(order.TotalAmount, order.Payment!.Amount);
        // the seller's commission is on what the seller really sells for
        Assert.All(bundled, i => Assert.Equal(Math.Round((i.LineTotal - i.StoreDiscount) * i.CommissionRate / 100m, 2, MidpointRounding.AwayFromZero), i.CommissionAmount));
        Assert.Equal(7m, order.Items.Sum(i => i.StoreDiscount));
    }

    [Fact]
    public async Task A_marketplace_coupon_works_on_the_bundle_price_not_the_full_prices()
    {
        await MakeAsync(30m, (shop.Charger, 1), (shop.Backpack, 1));
        await shop.CreateCouponAsync("TEN", CouponType.Percent, 10);
        await shop.AddToCartAsync((shop.Charger, 1), (shop.Backpack, 1));
        await shop.AddCouponToCartAsync("TEN", null);
        var cart = await Cart.GetAsync(Shop.Buyer, Provinces.PhnomPenh);
        Assert.Equal(3m, cart.Discount);                    // 10% of 30, not of 37
        var order = await shop.PlaceOrderAsync();
        Assert.Equal(3m + 7m, order.DiscountAmount);
        Assert.Equal(3m, order.Items.Sum(i => i.PlatformDiscount));
    }

    [Fact]
    public async Task The_discount_rows_of_an_order_show_the_bundle_and_the_store_coupon_separately_and_add_up()
    {
        await MakeAsync(30m, (shop.Charger, 1), (shop.Backpack, 1));
        await shop.CreateCouponAsync("TECH10", CouponType.Percent, 10, Shop.TechHub);
        await shop.AddToCartAsync((shop.Charger, 1), (shop.Backpack, 1));
        await shop.AddCouponToCartAsync("TECH10", Shop.TechHub);
        var placed = await shop.PlaceOrderAsync();
        shop.Db.ChangeTracker.Clear();
        var order = await shop.Db.Orders.AsNoTracking().Include(o => o.Items).ThenInclude(i => i.Seller).Include(o => o.Coupons).Include(o => o.SellerDiscounts)
            .FirstAsync(o => o.OrderId == placed.OrderId);
        var rows = OnlineStore.Helpers.OrderMoney.Discounts(order);
        Assert.Equal(3m, rows.Single(r => r.Kind == "store").Amount);      // 10% of the bundle price 30
        Assert.Equal(7m, rows.Single(r => r.Kind == "bundle").Amount);
        Assert.Equal(order.DiscountAmount, rows.Sum(r => r.Amount));       // nothing hidden, nothing counted twice
        Assert.DoesNotContain(rows, r => r.Kind == "other");
    }

    [Fact]
    public async Task Cancelling_one_item_of_a_paid_order_refunds_what_that_line_cost_after_the_discount()
    {
        await MakeAsync(30m, (shop.Charger, 1), (shop.Backpack, 1));
        await shop.AddToCartAsync((shop.Charger, 1), (shop.Backpack, 1));
        var order = await shop.PlaceOrderAsync(Shop.Checkout(PaymentMethod.BankTransfer));
        await shop.MarkPaidAsync(order.OrderId);
        var charger = order.Items.Single(i => i.ProductId == shop.Charger);
        var r = await shop.Orders.CancelItemBySellerAsync(charger.OrderItemId, Shop.TechHub);
        Assert.True(r.Succeeded, r.Error);
        var after = await shop.ReloadOrderAsync(order.OrderId);
        var chargerNet = charger.LineTotal - charger.DiscountAmount;      // what the buyer really paid for the charger
        Assert.True(charger.DiscountAmount > 0);
        Assert.Equal(chargerNet, after.Payment!.RefundDue);               // the same store still delivers the backpack, so the delivery fee stays
        Assert.Equal(order.TotalAmount - chargerNet, after.TotalAmount);
    }

    // ------------------------------------------------------------------ adding a bundle to the cart

    [Fact]
    public async Task Adding_a_bundle_puts_every_item_in_the_cart()
    {
        var b = await MakeAsync(30m, (shop.Charger, 2), (shop.Backpack, 1));
        var r = await Cart.AddBundleAsync(Shop.Buyer, b.BundleId);
        Assert.True(r.Succeeded, r.Error);
        var items = await shop.Db.CartItems.AsNoTracking().ToListAsync();
        Assert.Equal(2, items.Single(i => i.ProductId == shop.Charger).Quantity);
        Assert.Equal(1, items.Single(i => i.ProductId == shop.Backpack).Quantity);
    }

    [Fact]
    public async Task If_one_item_is_short_nothing_is_added()
    {
        var b = await MakeAsync(60m, (shop.Charger, 1), (shop.Backpack, 4));      // only 3 backpacks exist
        var r = await Cart.AddBundleAsync(Shop.Buyer, b.BundleId);
        Assert.False(r.Succeeded);
        Assert.Empty(await shop.Db.CartItems.AsNoTracking().ToListAsync());
    }

    [Fact]
    public async Task A_seller_cannot_buy_their_own_bundle()
    {
        var b = await MakeAsync(30m, (shop.Charger, 1), (shop.Backpack, 1));
        Assert.False((await Cart.AddBundleAsync(Shop.TechHub, b.BundleId)).Succeeded);
    }

    // ------------------------------------------------------------------ the product page offer

    [Fact]
    public async Task The_product_page_offers_a_bundle_only_when_every_item_can_be_bought_and_it_saves_money()
    {
        var b = await MakeAsync(30m, (shop.Charger, 1), (shop.Backpack, 1));
        var charger = await shop.Db.Products.AsNoTracking().FirstAsync(p => p.ProductId == shop.Charger);
        Assert.Single(await BundleOffers.ForProductAsync(shop.Db, charger));

        var backpack = await shop.Db.Products.FirstAsync(p => p.ProductId == shop.Backpack);
        backpack.Stock = 0; await shop.Db.SaveChangesAsync();
        Assert.Empty(await BundleOffers.ForProductAsync(shop.Db, charger));        // one item is sold out
        backpack.Stock = 3; await shop.Db.SaveChangesAsync();
        b.Price = 40m; await shop.Db.SaveChangesAsync();
        Assert.Empty(await BundleOffers.ForProductAsync(shop.Db, charger));        // no saving
    }

    // ------------------------------------------------------------------ the seller's form rules

    private BundlesController Controller() => new(shop.Db, null!, shop.L);
    private async Task<List<Product>> OwnAsync() => await shop.Db.Products.Include(p => p.Variants).Where(p => p.SellerId == Shop.TechHub).ToListAsync();
    private static BundleRowInput Row(int id, int q = 1) => new() { ProductId = id, Quantity = q };

    [Fact]
    public async Task The_form_accepts_a_good_bundle_and_refuses_the_bad_ones()
    {
        var c = Controller();
        var own = await OwnAsync();
        Assert.Null(c.Check("Kit", 30m, [Row(shop.Charger), Row(shop.Backpack)], own));
        Assert.NotNull(c.Check("", 30m, [Row(shop.Charger), Row(shop.Backpack)], own));                 // no name
        Assert.NotNull(c.Check("Kit", 30m, [Row(shop.Charger)], own));                                 // one product
        Assert.NotNull(c.Check("Kit", 30m, [Row(shop.Charger), Row(shop.Charger)], own));              // twice
        Assert.NotNull(c.Check("Kit", 30m, [Row(shop.Charger, 0), Row(shop.Backpack)], own));          // quantity
        Assert.NotNull(c.Check("Kit", 30m, [Row(shop.Charger, 11), Row(shop.Backpack)], own));
        Assert.NotNull(c.Check("Kit", 0m, [Row(shop.Charger), Row(shop.Backpack)], own));              // no price
        Assert.NotNull(c.Check("Kit", 37m, [Row(shop.Charger), Row(shop.Backpack)], own));             // not lower
        Assert.NotNull(c.Check("Kit", 30m, [Row(shop.Charger), Row(shop.Rice)], own));                 // someone else's product
    }

    [Fact]
    public async Task A_product_with_options_cannot_be_in_a_bundle_yet()
    {
        var p = await shop.Db.Products.FirstAsync(x => x.ProductId == shop.Charger);
        p.Variants.Add(new ProductVariant { Name = "Black", Stock = 5 }); await shop.Db.SaveChangesAsync();
        Assert.NotNull(Controller().Check("Kit", 30m, [Row(shop.Charger), Row(shop.Backpack)], await OwnAsync()));
    }
}
