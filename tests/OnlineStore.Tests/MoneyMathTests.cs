using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Tests;

/// <summary>The small money rules every order line follows: commission, seller earning, and splitting amounts over lines.</summary>
public class MoneyMathTests
{
    private static OrderItem Line(decimal price, int qty) => new() { UnitPrice = price, Quantity = qty, SellerId = "s" };

    [Fact]
    public void Commission_is_taken_on_the_price_and_the_seller_keeps_the_rest()
    {
        var line = Line(12m, 2);
        line.ApplyMoney(platformDiscount: 0, storeDiscount: 0, commissionRate: 10);
        Assert.Equal(2.40m, line.CommissionAmount);
        Assert.Equal(21.60m, line.SellerEarning);
    }

    [Fact]
    public void A_marketplace_coupon_does_not_lower_what_the_seller_earns()
    {
        var line = Line(12m, 2);
        line.ApplyMoney(platformDiscount: 5m, storeDiscount: 0, commissionRate: 10);
        Assert.Equal(5m, line.DiscountAmount);
        Assert.Equal(2.40m, line.CommissionAmount);
        Assert.Equal(21.60m, line.SellerEarning);
        Assert.Equal(19m, line.NetTotal);
    }

    [Fact]
    public void A_store_coupon_is_paid_by_the_seller_and_commission_follows_the_lower_price()
    {
        var line = Line(10m, 1);
        line.ApplyMoney(platformDiscount: 0, storeDiscount: 2m, commissionRate: 10);
        Assert.Equal(0.80m, line.CommissionAmount);       // 10% of $8
        Assert.Equal(7.20m, line.SellerEarning);
    }

    [Fact]
    public void Delivery_share_is_added_to_the_earning_and_a_driver_fee_is_taken_off()
    {
        var line = Line(20m, 1);
        line.ApplyMoney(0, 0, 10);
        line.SetDeliveryShare(1.50m);
        Assert.Equal(19.50m, line.SellerEarning);
        line.SetDriverFee(2m);
        Assert.Equal(17.50m, line.SellerEarning);
        line.SetDriverFee(0);
        line.SetDeliveryShare(0);
        Assert.Equal(18m, line.SellerEarning);
    }

    [Fact]
    public void Commission_is_rounded_to_whole_cents()
    {
        var line = Line(3.33m, 1);
        line.ApplyMoney(0, 0, 7.5m);                        // 0.24975
        Assert.Equal(0.25m, line.CommissionAmount);
        Assert.Equal(3.08m, line.SellerEarning);
    }

    [Theory]
    [InlineData(1.50, new[] { 10.0, 10.0, 10.0 })]
    [InlineData(1.00, new[] { 1.0, 1.0, 1.0 })]
    [InlineData(3.00, new[] { 12.0, 25.0 })]
    [InlineData(0.01, new[] { 5.0, 5.0 })]
    public void Delivery_fee_split_over_lines_adds_up_to_the_fee(double fee, double[] prices)
    {
        var lines = prices.Select(p => Line((decimal)p, 1)).ToList();
        DeliveryService.Allocate(lines, (decimal)fee);
        Assert.Equal((decimal)fee, lines.Sum(l => l.DeliveryShare));
        Assert.All(lines, l => Assert.True(l.DeliveryShare >= 0));
    }

    [Theory]
    [InlineData(10.00, new[] { 3.0, 3.0, 3.0 })]
    [InlineData(0.05, new[] { 1.0, 1.0, 1.0, 1.0 })]
    [InlineData(7.77, new[] { 12.5, 0.5, 99.0 })]
    public void Points_discount_split_over_lines_adds_up_exactly(double amount, double[] bases)
    {
        var shares = LoyaltyService.Spread((decimal)amount, bases.Select(b => (decimal)b).ToList());
        Assert.Equal((decimal)amount, shares.Sum());
        Assert.All(shares, s => Assert.True(s >= 0));
    }

    [Fact]
    public void Points_can_pay_at_most_the_limit_and_never_more_than_the_balance()
    {
        var s = new MarketplaceSetting { LoyaltyEnabled = true, PointsForOneDollar = 100, MaxRedeemPercent = 50 };
        Assert.Equal(new PointsPlan(1000, 10m), LoyaltyService.Plan(s, balance: 1000, itemsAfterDiscounts: 24m));  // $10 < 50% of $24
        Assert.Equal(new PointsPlan(1200, 12m), LoyaltyService.Plan(s, balance: 5000, itemsAfterDiscounts: 24m));  // capped at $12
        Assert.Equal(new PointsPlan(0, 0), LoyaltyService.Plan(s, balance: 0, itemsAfterDiscounts: 24m));
        Assert.Equal(new PointsPlan(0, 0), LoyaltyService.Plan(s, balance: 50, itemsAfterDiscounts: 0m));
    }

    [Fact]
    public void Points_are_off_when_loyalty_is_switched_off()
    {
        var s = new MarketplaceSetting { LoyaltyEnabled = false };
        Assert.Equal(new PointsPlan(0, 0), LoyaltyService.Plan(s, 10_000, 100m));
    }
}
