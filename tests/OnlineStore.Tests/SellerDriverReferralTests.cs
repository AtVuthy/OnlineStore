using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using OnlineStore.Models;
using OnlineStore.Services;
using OnlineStore.Tests.Support;

namespace OnlineStore.Tests;

/// <summary>Invite a seller or a driver: money bonus for both, only after the new partner's first sale / delivery is payable.</summary>
public class SellerDriverReferralTests : IDisposable
{
    private readonly Shop shop = new();
    public void Dispose() => shop.Dispose();

    private ReferralRewardService Rewards => new(shop.Db, shop.Marketplace, shop.Loyalty, Options.Create(shop.Settings), shop.Notifier, NullLogger<ReferralRewardService>.Instance);
    private PayoutService Payouts => new(shop.Db, Options.Create(shop.Settings), shop.Notifier, shop.L, NullLogger<PayoutService>.Instance);

    private async Task<ApplicationUser> AddInviterAsync(string id, SellerStatus seller = SellerStatus.Approved, DriverStatus driver = DriverStatus.None)
    {
        var u = new ApplicationUser { Id = id, UserName = id + "@t", Email = id + "@t", FullName = id, StoreName = seller == SellerStatus.None ? null : id + " store", SellerStatus = seller, DriverStatus = driver,
                                      PayoutBankName = "ABA", PayoutAccountName = id, PayoutAccountNumber = "123" };
        shop.Db.Users.Add(u); await shop.Db.SaveChangesAsync(); return u;
    }

    private async Task InviteAsync(string friendId, string inviterId)
    {
        (await shop.Db.Users.FirstAsync(u => u.Id == friendId)).ReferredById = inviterId; await shop.Db.SaveChangesAsync();
    }

    /// <summary>The buyer buys from the store and the line is delivered and paid, days ago.</summary>
    private async Task<Order> DeliveredSaleAsync(int productId, int quantity = 1, int daysAgo = 30)
    {
        await shop.AddToCartAsync((productId, quantity));
        var order = await shop.PlaceOrderAsync();
        foreach (var i in await shop.Db.OrderItems.Where(i => i.OrderId == order.OrderId).ToListAsync()) { i.FulfilmentStatus = FulfilmentStatus.Delivered; i.DeliveredAtUtc = DateTime.UtcNow.AddDays(-daysAgo); }
        (await shop.Db.Payments.FirstAsync(p => p.OrderId == order.OrderId)).Status = PaymentStatus.Paid;
        await shop.Db.SaveChangesAsync();
        return order;
    }

    [Fact]
    public async Task A_seller_and_the_seller_who_invited_them_both_get_the_money_once_the_first_sale_is_payable()
    {
        await AddInviterAsync("inviter");
        await InviteAsync(Shop.TechHub, "inviter");
        await Rewards.SweepAsync();
        Assert.Empty(shop.Db.ReferralRewards);                            // no sale yet: nothing

        await DeliveredSaleAsync(shop.Charger);                           // $12, payable (30 days ago)
        await Rewards.SweepAsync();
        var all = await shop.Db.ReferralRewards.AsNoTracking().ToListAsync();
        Assert.Equal(2, all.Count);
        Assert.Contains(all, r => r.UserId == Shop.TechHub && !r.ForInviter && r.Amount == 5m);
        Assert.Contains(all, r => r.UserId == "inviter" && r.ForInviter && r.Amount == 5m);
        Assert.True((await shop.Db.Users.AsNoTracking().FirstAsync(u => u.Id == Shop.TechHub)).ReferralRewarded);

        await Rewards.SweepAsync();                                       // again: still only once
        Assert.Equal(2, await shop.Db.ReferralRewards.CountAsync());
    }

    [Fact]
    public async Task No_bonus_for_a_small_first_sale_a_sale_still_in_the_holding_period_or_a_sale_to_the_inviter_themself()
    {
        await AddInviterAsync("inviter");
        await InviteAsync(Shop.Green, "inviter");
        await DeliveredSaleAsync(shop.Rice);                              // $8: below the $10 smallest first order
        await Rewards.SweepAsync();
        Assert.Empty(shop.Db.ReferralRewards);

        await InviteAsync(Shop.TechHub, "inviter");
        await DeliveredSaleAsync(shop.Charger, daysAgo: 1);               // delivered yesterday, holding period is 7 days
        await Rewards.SweepAsync();
        Assert.Empty(shop.Db.ReferralRewards);

        await InviteAsync(Shop.TechHub, Shop.Buyer);                      // the buyer IS the one who invited: buying from the friend does not count
        await shop.Db.OrderItems.ExecuteUpdateAsync(s => s.SetProperty(i => i.DeliveredAtUtc, DateTime.UtcNow.AddDays(-30)));
        await Rewards.SweepAsync();
        Assert.Empty(shop.Db.ReferralRewards);
    }

    [Fact]
    public async Task A_sale_with_an_open_return_does_not_count_yet()
    {
        await AddInviterAsync("inviter");
        await InviteAsync(Shop.TechHub, "inviter");
        var order = await DeliveredSaleAsync(shop.Charger);
        var item = await shop.Db.OrderItems.FirstAsync(i => i.OrderId == order.OrderId);
        shop.Db.ReturnRequests.Add(new ReturnRequest { OrderItemId = item.OrderItemId, BuyerId = Shop.Buyer, SellerId = Shop.TechHub, Quantity = 1, Status = ReturnStatus.Requested, Reason = Enum.GetValues<ReturnReason>()[0] });
        await shop.Db.SaveChangesAsync();
        await Rewards.SweepAsync();
        Assert.Empty(shop.Db.ReferralRewards);
    }

    [Fact]
    public async Task A_buyer_who_invited_a_seller_gets_points_not_money()
    {
        await InviteAsync(Shop.TechHub, Shop.Buyer);
        // the sale must be made by someone else than the inviter, so use a second buyer
        shop.Db.Users.Add(new ApplicationUser { Id = "buyer-2", UserName = "b2@t", Email = "b2@t", FullName = "Buyer Two" }); await shop.Db.SaveChangesAsync();
        var order = await DeliveredSaleAsync(shop.Charger);
        await shop.Db.Orders.Where(o => o.OrderId == order.OrderId).ExecuteUpdateAsync(s => s.SetProperty(o => o.BuyerId, "buyer-2"));
        await Rewards.SweepAsync();
        Assert.Single(shop.Db.ReferralRewards, r => r.UserId == Shop.TechHub);      // the seller gets money
        Assert.DoesNotContain(shop.Db.ReferralRewards, r => r.UserId == Shop.Buyer);   // the buyer cannot be paid out ...
        Assert.Contains(shop.Db.PointsTransactions, t => t.UserId == Shop.Buyer && t.Reason == PointsReason.ReferralBonus && t.Points == 500);   // ... so gets invite points
    }

    [Fact]
    public async Task A_driver_and_the_one_who_invited_them_get_the_money_after_the_first_payable_delivery()
    {
        await AddInviterAsync("inviter");
        var driver = await AddInviterAsync("driver1", SellerStatus.None, DriverStatus.Approved);
        await InviteAsync("driver1", "inviter");
        var order = await DeliveredSaleAsync(shop.Charger);
        shop.Db.DeliveryJobs.Add(new DeliveryJob { OrderId = order.OrderId, SellerId = Shop.TechHub, DriverId = driver.Id, Status = JobStatus.Delivered, Fee = 1.5m, DeliveredAtUtc = DateTime.UtcNow.AddDays(-30) });
        await shop.Db.SaveChangesAsync();
        await Rewards.SweepAsync();
        var all = await shop.Db.ReferralRewards.AsNoTracking().ToListAsync();
        Assert.Contains(all, r => r.UserId == "driver1" && !r.ForInviter && r.Amount == 3m);
        Assert.Contains(all, r => r.UserId == "inviter" && r.ForInviter && r.Amount == 3m);
    }

    [Fact]
    public async Task The_admin_can_turn_each_bonus_off()
    {
        await AddInviterAsync("inviter");
        await InviteAsync(Shop.TechHub, "inviter");
        await shop.Marketplace.SaveAsync(s => s.SellerReferralBonus = 0);
        await DeliveredSaleAsync(shop.Charger);
        await Rewards.SweepAsync();
        Assert.Empty(shop.Db.ReferralRewards);
    }

    [Fact]
    public async Task The_bonus_joins_the_payout_and_comes_back_when_the_payout_is_rejected()
    {
        await AddInviterAsync("inviter");
        await InviteAsync(Shop.TechHub, "inviter");
        shop.Settings.MinimumPayout = 1;
        await DeliveredSaleAsync(shop.Charger);
        await Rewards.SweepAsync();

        var seller = await shop.Db.Users.FirstAsync(u => u.Id == Shop.TechHub);
        (seller.PayoutBankName, seller.PayoutAccountName, seller.PayoutAccountNumber) = ("ABA", "TechHub", "999"); await shop.Db.SaveChangesAsync();
        var before = await Payouts.SummaryAsync(Shop.TechHub);
        Assert.Equal(5m, before.ReferralBonus);
        var earnings = before.AvailableLines.Sum(i => i.SellerEarning);
        Assert.Equal(earnings + 5m, before.Available);                    // the bonus is part of what can be paid out

        var req = await Payouts.RequestAsync(Shop.TechHub);
        Assert.True(req.Succeeded, req.Error);
        Assert.Equal(earnings + 5m, req.Value!.Amount);
        Assert.Equal(0m, (await Payouts.SummaryAsync(Shop.TechHub)).ReferralBonus);   // used up

        Assert.True((await Payouts.RejectAsync(req.Value.PayoutId, "admin", "Wrong bank")).Succeeded);
        Assert.Equal(5m, (await Payouts.SummaryAsync(Shop.TechHub)).ReferralBonus);   // available again
    }

    [Fact]
    public async Task The_invite_card_has_a_seller_link_a_driver_link_and_the_numbers()
    {
        await AddInviterAsync("inviter");
        var card = await Rewards.CardAsync("inviter", "https://shop.example/Account/Register");
        Assert.StartsWith("https://shop.example/Account/Register?seller=true&ref=", card.SellerUrl);
        Assert.StartsWith("https://shop.example/Account/Register?driver=true&ref=", card.DriverUrl);
        Assert.Equal(card.SellerUrl.Split("ref=")[1], card.DriverUrl.Split("ref=")[1]);
        Assert.Equal((5m, 3m), (card.SellerBonus, card.DriverBonus));
        Assert.Equal((0, 0, 0m), (card.Joined, card.Rewarded, card.Earned));
    }
}
