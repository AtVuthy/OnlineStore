using OnlineStore.Models;
using OnlineStore.Tests.Support;

namespace OnlineStore.Tests;

/// <summary>After checkout: shipping, delivery, cancelling, seller discounts and the refunds they create.</summary>
public class OrderLifecycleTests : IDisposable
{
    private readonly Shop shop = new();
    public void Dispose() => shop.Dispose();

    private async Task<Order> TwoStoreOrderAsync(PaymentMethod method = PaymentMethod.CashOnDelivery)
    {
        await shop.AddToCartAsync((shop.Charger, 1), (shop.Rice, 1));   // $12 + $8 + 2 × $1.50 = $23
        return await shop.PlaceOrderAsync(Shop.Checkout(method));
    }

    private static int LineOf(Order o, int productId) => o.Items.Single(i => i.ProductId == productId).OrderItemId;

    [Fact]
    public async Task Buyer_cancels_a_pending_order_and_the_stock_comes_back()
    {
        var order = await TwoStoreOrderAsync();
        Assert.Equal(9, await shop.StockAsync(shop.Charger));

        var r = await shop.Orders.CancelByBuyerAsync(order.OrderId, Shop.Buyer, null);
        Assert.True(r.Succeeded, r.Error);
        order = await shop.ReloadOrderAsync(order.OrderId);
        Assert.Equal(OrderStatus.Cancelled, order.Status);
        Assert.Equal(PaymentStatus.Cancelled, order.Payment!.Status);
        Assert.Equal(0m, order.Payment.RefundDue);               // nothing was paid
        Assert.Equal(10, await shop.StockAsync(shop.Charger));
        Assert.Equal(50, await shop.StockAsync(shop.Rice));
    }

    [Fact]
    public async Task Buyer_cannot_cancel_once_an_item_is_shipped()
    {
        var order = await TwoStoreOrderAsync();
        Assert.True((await shop.Orders.ShipItemAsync(LineOf(order, shop.Charger), Shop.TechHub, "TRK1")).Succeeded);

        var r = await shop.Orders.CancelByBuyerAsync(order.OrderId, Shop.Buyer, null);
        Assert.False(r.Succeeded);
        Assert.Equal(OrderStatus.Processing, (await shop.ReloadOrderAsync(order.OrderId)).Status);
    }

    [Fact]
    public async Task Another_buyer_cannot_cancel_the_order()
    {
        var order = await TwoStoreOrderAsync();
        var r = await shop.Orders.CancelByBuyerAsync(order.OrderId, "someone-else", null);
        Assert.False(r.Succeeded);
    }

    [Fact]
    public async Task A_seller_cannot_ship_another_sellers_item()
    {
        var order = await TwoStoreOrderAsync();
        var r = await shop.Orders.ShipItemAsync(LineOf(order, shop.Rice), Shop.TechHub, null);
        Assert.False(r.Succeeded);
    }

    [Fact]
    public async Task Order_status_follows_its_lines_and_cash_on_delivery_is_paid_on_delivery()
    {
        var order = await TwoStoreOrderAsync();
        int charger = LineOf(order, shop.Charger), rice = LineOf(order, shop.Rice);

        await shop.Orders.ShipItemAsync(charger, Shop.TechHub, null);
        Assert.Equal(OrderStatus.Processing, (await shop.ReloadOrderAsync(order.OrderId)).Status);
        await shop.Orders.ShipItemAsync(rice, Shop.Green, null);
        Assert.Equal(OrderStatus.Shipped, (await shop.ReloadOrderAsync(order.OrderId)).Status);
        await shop.Orders.DeliverItemAsync(charger, Shop.TechHub);
        var mid = await shop.ReloadOrderAsync(order.OrderId);
        Assert.Equal(OrderStatus.Shipped, mid.Status);
        Assert.Equal(PaymentStatus.Pending, mid.Payment!.Status);   // not all delivered yet

        await shop.Orders.DeliverItemAsync(rice, Shop.Green);
        var done = await shop.ReloadOrderAsync(order.OrderId);
        Assert.Equal(OrderStatus.Delivered, done.Status);
        Assert.Equal(PaymentStatus.Paid, done.Payment!.Status);
    }

    [Fact]
    public async Task An_unpaid_card_order_cannot_be_shipped()
    {
        var order = await TwoStoreOrderAsync(PaymentMethod.Card);
        var r = await shop.Orders.ShipItemAsync(LineOf(order, shop.Charger), Shop.TechHub, null);
        Assert.False(r.Succeeded);
        Assert.Contains("waiting for the buyer's online payment", r.Error);
    }

    [Fact]
    public async Task Cancelling_a_paid_order_makes_the_whole_total_due_back()
    {
        var order = await TwoStoreOrderAsync(PaymentMethod.Card);
        await shop.MarkPaidAsync(order.OrderId);

        var r = await shop.Orders.CancelByAdminAsync(order.OrderId, "admin", "Out of stock");
        Assert.True(r.Succeeded, r.Error);
        order = await shop.ReloadOrderAsync(order.OrderId);
        Assert.Equal(PaymentStatus.Refunded, order.Payment!.Status);
        Assert.Equal(23m, order.Payment.RefundDue);
    }

    [Fact]
    public async Task Admin_cannot_cancel_after_an_item_was_delivered()
    {
        var order = await TwoStoreOrderAsync();
        var charger = LineOf(order, shop.Charger);
        await shop.Orders.ShipItemAsync(charger, Shop.TechHub, null);
        await shop.Orders.DeliverItemAsync(charger, Shop.TechHub);

        var r = await shop.Orders.CancelByAdminAsync(order.OrderId, "admin", null);
        Assert.False(r.Succeeded);
    }

    [Fact]
    public async Task Seller_cancels_one_line_of_a_paid_order_and_that_line_with_its_delivery_is_due_back()
    {
        var order = await TwoStoreOrderAsync(PaymentMethod.Card);
        await shop.MarkPaidAsync(order.OrderId);

        var r = await shop.Orders.CancelItemBySellerAsync(LineOf(order, shop.Charger), Shop.TechHub);
        Assert.True(r.Succeeded, r.Error);
        order = await shop.ReloadOrderAsync(order.OrderId);
        Assert.Equal(9.50m, order.TotalAmount);                   // rice + Green's delivery
        Assert.Equal(13.50m, order.Payment!.RefundDue);           // charger + TechHub's delivery
        Assert.Equal(PaymentStatus.Paid, order.Payment.Status);
        Assert.Equal(10, await shop.StockAsync(shop.Charger));
    }

    [Fact]
    public async Task Seller_cancels_one_line_of_an_unpaid_order_and_the_buyer_pays_less()
    {
        var order = await TwoStoreOrderAsync();
        await shop.Orders.CancelItemBySellerAsync(LineOf(order, shop.Rice), Shop.Green);
        order = await shop.ReloadOrderAsync(order.OrderId);
        Assert.Equal(13.50m, order.TotalAmount);
        Assert.Equal(13.50m, order.Payment!.Amount);
        Assert.Equal(0m, order.Payment.RefundDue);
    }

    [Fact]
    public async Task When_every_line_is_cancelled_the_paid_order_is_refunded()
    {
        await shop.AddToCartAsync((shop.Charger, 1));
        var order = await shop.PlaceOrderAsync(Shop.Checkout(PaymentMethod.Card));
        await shop.MarkPaidAsync(order.OrderId);

        await shop.Orders.CancelItemBySellerAsync(order.Items.Single().OrderItemId, Shop.TechHub);
        order = await shop.ReloadOrderAsync(order.OrderId);
        Assert.Equal(OrderStatus.Cancelled, order.Status);
        Assert.Equal(PaymentStatus.Refunded, order.Payment!.Status);
        Assert.Equal(13.50m, order.Payment.RefundDue);
        Assert.Equal(0m, order.TotalAmount);
    }

    [Fact]
    public async Task A_seller_discount_on_a_paid_order_is_given_back_and_paid_by_the_seller()
    {
        var order = await TwoStoreOrderAsync(PaymentMethod.Card);
        await shop.MarkPaidAsync(order.OrderId);

        var r = await shop.Orders.SetSellerDiscountAsync(order.OrderId, Shop.TechHub, amount: 2m, percent: null, reason: "Late");
        Assert.True(r.Succeeded, r.Error);
        order = await shop.ReloadOrderAsync(order.OrderId);
        Assert.Equal(21m, order.TotalAmount);
        Assert.Equal(2m, order.Payment!.RefundDue);
        var line = order.Items.Single(i => i.ProductId == shop.Charger);
        Assert.Equal(2m, line.ManualDiscount);
        Assert.Equal(1.00m, line.CommissionAmount);               // 10% of $10
        Assert.Equal(10.50m, line.SellerEarning);                 // 10 - 1.00 + 1.50

        var lower = await shop.Orders.SetSellerDiscountAsync(order.OrderId, Shop.TechHub, amount: 1m, percent: null, reason: "Oops");
        Assert.False(lower.Succeeded);                            // paid: it can only go up
    }

    [Fact]
    public async Task A_seller_discount_needs_a_reason_and_cannot_be_negative()
    {
        var order = await TwoStoreOrderAsync();
        Assert.False((await shop.Orders.SetSellerDiscountAsync(order.OrderId, Shop.TechHub, 1m, null, " ")).Succeeded);
        Assert.False((await shop.Orders.SetSellerDiscountAsync(order.OrderId, Shop.TechHub, -1m, null, "x")).Succeeded);
        Assert.False((await shop.Orders.SetSellerDiscountAsync(order.OrderId, Shop.TechHub, null, 101m, "x")).Succeeded);
    }

    [Fact]
    public async Task Marking_a_refund_sent_moves_it_from_due_to_refunded()
    {
        var order = await TwoStoreOrderAsync(PaymentMethod.Card);
        await shop.MarkPaidAsync(order.OrderId);
        await shop.Orders.CancelByAdminAsync(order.OrderId, "admin", null);

        Assert.True((await shop.Orders.MarkRefundedAsync(order.OrderId, "admin")).Succeeded);
        order = await shop.ReloadOrderAsync(order.OrderId);
        Assert.Equal(0m, order.Payment!.RefundDue);
        Assert.Equal(23m, order.Payment.RefundedAmount);
        Assert.NotNull(order.Payment.RefundedAtUtc);

        Assert.False((await shop.Orders.MarkRefundedAsync(order.OrderId, "admin")).Succeeded);   // nothing left
    }

    [Fact]
    public async Task Points_used_on_a_cancelled_order_come_back()
    {
        await shop.GivePointsAsync(1000);
        await shop.AddToCartAsync((shop.Charger, 2));
        var order = await shop.PlaceOrderAsync(Shop.Checkout(usePoints: true));
        Assert.Equal(0, await shop.Loyalty.BalanceAsync(Shop.Buyer));

        await shop.Orders.CancelByBuyerAsync(order.OrderId, Shop.Buyer, null);
        shop.Db.ChangeTracker.Clear();
        await shop.Loyalty.SweepAsync();
        Assert.Equal(1000, await shop.Loyalty.BalanceAsync(Shop.Buyer));
    }
}
