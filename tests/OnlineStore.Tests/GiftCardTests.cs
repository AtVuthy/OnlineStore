using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using OnlineStore.Models;
using OnlineStore.Services;
using OnlineStore.Tests.Support;

namespace OnlineStore.Tests;

/// <summary>Gift cards: codes, buying, paying with one at checkout, and the value going back onto the card.</summary>
public class GiftCardTests : IDisposable
{
    private readonly Shop shop = new();
    public void Dispose() => shop.Dispose();

    private IGiftCardService Cards => new GiftCardService(shop.Db, shop.Notifier, shop.L, NullLogger<GiftCardService>.Instance);

    private async Task<GiftCard> CardAsync(decimal amount = 10m, int months = 12)
    {
        var r = await Cards.IssueAsync(amount, months, "admin", null, null, null);
        Assert.True(r.Succeeded, r.Error);
        return r.Value!;
    }

    private async Task<GiftCard> ReloadAsync(int id) { shop.Db.ChangeTracker.Clear(); return await shop.Db.GiftCards.Include(c => c.Entries).AsNoTracking().FirstAsync(c => c.GiftCardId == id); }

    // Charger $12 (TechHub) + Rice $8 (Green) + 2 deliveries of $1.50 = $23.00
    private async Task<Order> PlaceAsync(string? code, PaymentMethod method = PaymentMethod.CashOnDelivery, params (int, int)[]? items)
    {
        await shop.AddToCartAsync(items is { Length: > 0 } ? items : [(shop.Charger, 1), (shop.Rice, 1)]);
        var input = Shop.Checkout(method); input.GiftCardCode = code;
        var r = await shop.Orders.PlaceOrderAsync(Shop.Buyer, input);
        Assert.True(r.Succeeded, r.Error);
        return await ReloadOrderWithCardAsync(r.Value!.OrderId);
    }

    private async Task<Order> ReloadOrderWithCardAsync(int id)
    {
        shop.Db.ChangeTracker.Clear();
        return await shop.Db.Orders.Include(o => o.Items).Include(o => o.Payment).Include(o => o.GiftCard).AsNoTracking().FirstAsync(o => o.OrderId == id);
    }

    // ------------------------------------------------------------------ codes

    [Fact]
    public void Codes_have_a_clear_shape_and_do_not_repeat()
    {
        var codes = Enumerable.Range(0, 2000).Select(_ => GiftCardCodes.New()).ToList();
        Assert.Equal(codes.Count, codes.Distinct().Count());
        Assert.All(codes, c => Assert.Matches("^GC-[A-HJKMNP-Z2-9]{4}-[A-HJKMNP-Z2-9]{4}-[A-HJKMNP-Z2-9]{4}-[A-HJKMNP-Z2-9]{4}$", c));
    }

    [Fact]
    public void People_can_type_a_code_in_any_way()
    {
        // Many random codes: some contain "GC" or "GC-" inside, which must not confuse the prefix handling.
        for (var i = 0; i < 1000; i++)
        {
            var code = GiftCardCodes.New();
            var bare = code[3..].Replace("-", "");                       // just the 16 symbols
            Assert.Equal(16, bare.Length);
            Assert.Equal(code, GiftCardCodes.Normalize(code));
            Assert.Equal(code, GiftCardCodes.Normalize(code.ToLowerInvariant()));
            Assert.Equal(code, GiftCardCodes.Normalize("  " + code + " "));
            Assert.Equal(code, GiftCardCodes.Normalize(bare));
            Assert.Equal(code, GiftCardCodes.Normalize(bare.Insert(4, " ").Insert(9, " ")));
            Assert.Equal(code, GiftCardCodes.Normalize("GC" + bare));
        }
    }

    [Fact]
    public void A_code_that_starts_with_GC_itself_is_still_read_correctly()
    {
        Assert.Equal("GC-GCAB-CDEF-GHJK-MNPQ", GiftCardCodes.Normalize("GC-GCAB-CDEF-GHJK-MNPQ"));
        Assert.Equal("GC-GCAB-CDEF-GHJK-MNPQ", GiftCardCodes.Normalize("GCABCDEFGHJKMNPQ"));          // typed without the prefix
        Assert.Equal("GC-GCAB-CDEF-GHJK-MNPQ", GiftCardCodes.Normalize("GCGCABCDEFGHJKMNPQ"));
    }

    [Theory]
    [InlineData(null)] [InlineData("")] [InlineData("hello")] [InlineData("GC-AAAA-AAAA-AAAA")] [InlineData("GC-0000-1111-IIII-OOOO")]   // 0, 1, I, O are never in a code
    public void Wrong_codes_are_refused(string? input) => Assert.Null(GiftCardCodes.Normalize(input));

    // ------------------------------------------------------------------ making and checking

    [Fact]
    public async Task A_card_is_made_with_its_value_expiry_and_first_history_line()
    {
        var c = await CardAsync(25m, 6);
        var back = await ReloadAsync(c.GiftCardId);
        Assert.Equal(25m, back.Balance); Assert.Equal(25m, back.InitialAmount);
        Assert.InRange(back.ExpiresAtUtc, DateTime.UtcNow.AddMonths(6).AddMinutes(-1), DateTime.UtcNow.AddMonths(6).AddMinutes(1));
        Assert.Equal(GiftCardEntryKind.Issued, back.Entries.Single().Kind);
        await shop.Notifier.Received(1).GiftCardIssuedAsync(c.GiftCardId);
    }

    [Theory]
    [InlineData(4.99, 12)] [InlineData(500.01, 12)] [InlineData(10, 0)] [InlineData(10, 37)]
    public async Task Amounts_and_months_outside_the_limits_are_refused(double amount, int months)
    {
        var r = await Cards.IssueAsync((decimal)amount, months, "admin", null, null, null);
        Assert.False(r.Succeeded);
        Assert.Empty(await shop.Db.GiftCards.ToListAsync());
    }

    [Fact]
    public async Task A_bad_recipient_address_is_refused()
        => Assert.False((await Cards.IssueAsync(10, 12, "admin", null, "not an address", null)).Succeeded);

    [Fact]
    public async Task Checking_a_code_tells_good_from_bad()
    {
        var good = await CardAsync(10);
        Assert.True((await Cards.CheckAsync(good.Code.ToLowerInvariant())).Ok);
        Assert.False((await Cards.CheckAsync("GC-AAAA-BBBB-CCCC-DDDD")).Ok);          // well formed, nobody has it
        Assert.False((await Cards.CheckAsync("nonsense")).Ok);

        var expired = await CardAsync(10);
        (await shop.Db.GiftCards.FindAsync(expired.GiftCardId))!.ExpiresAtUtc = DateTime.UtcNow.AddDays(-1);
        var empty = await CardAsync(10);
        (await shop.Db.GiftCards.FindAsync(empty.GiftCardId))!.Balance = 0;
        await shop.Db.SaveChangesAsync();
        Assert.False((await Cards.CheckAsync(expired.Code)).Ok);
        Assert.False((await Cards.CheckAsync(empty.Code)).Ok);
        Assert.True((await Cards.VoidAsync(good.GiftCardId, "admin", "lost")).Succeeded);
        Assert.False((await Cards.CheckAsync(good.Code)).Ok);
    }

    [Fact]
    public async Task Voiding_takes_the_balance_off_and_keeps_the_history()
    {
        var c = await CardAsync(40);
        Assert.True((await Cards.VoidAsync(c.GiftCardId, "admin", null)).Succeeded);
        var back = await ReloadAsync(c.GiftCardId);
        Assert.Equal(GiftCardStatus.Voided, back.Status); Assert.Equal(0m, back.Balance);
        Assert.Contains(back.Entries, e => e.Kind == GiftCardEntryKind.Voided && e.Amount == -40m);
        Assert.False((await Cards.VoidAsync(c.GiftCardId, "admin", null)).Succeeded);           // not twice
    }

    // ------------------------------------------------------------------ buying by bank transfer

    [Fact]
    public async Task A_purchase_becomes_a_card_only_once_the_admin_has_seen_the_money()
    {
        var p = await Cards.RequestPurchaseAsync(Shop.Buyer, 50m, "Dara", "dara@example.com", "Happy birthday", "TRF-1");
        Assert.True(p.Succeeded, p.Error);
        Assert.Empty(await shop.Db.GiftCards.ToListAsync());                                   // nothing yet

        Assert.True((await Cards.ConfirmPurchaseAsync(p.Value!.GiftCardPurchaseId, "admin")).Succeeded);
        Assert.False((await Cards.ConfirmPurchaseAsync(p.Value.GiftCardPurchaseId, "admin")).Succeeded);   // a second click makes no second card
        var card = await shop.Db.GiftCards.AsNoTracking().SingleAsync();
        Assert.Equal(50m, card.Balance); Assert.Equal("dara@example.com", card.RecipientEmail); Assert.Equal(Shop.Buyer, card.BuyerId);
        Assert.Equal(card.GiftCardId, (await shop.Db.GiftCardPurchases.AsNoTracking().SingleAsync()).GiftCardId);
    }

    [Fact]
    public async Task A_declined_purchase_needs_a_reason_makes_no_card_and_tells_the_buyer()
    {
        var p = (await Cards.RequestPurchaseAsync(Shop.Buyer, 20m, null, null, null, "TRF-2")).Value!;
        Assert.False((await Cards.DeclinePurchaseAsync(p.GiftCardPurchaseId, "admin", " ")).Succeeded);
        Assert.True((await Cards.DeclinePurchaseAsync(p.GiftCardPurchaseId, "admin", "We did not receive the transfer")).Succeeded);
        Assert.Empty(await shop.Db.GiftCards.ToListAsync());
        await shop.Notifier.Received(1).GiftCardPurchaseDeclinedAsync(p.GiftCardPurchaseId);
        Assert.False((await Cards.ConfirmPurchaseAsync(p.GiftCardPurchaseId, "admin")).Succeeded);
    }

    [Fact]
    public async Task A_purchase_needs_a_transfer_reference_a_fair_amount_and_not_too_many_waiting()
    {
        Assert.False((await Cards.RequestPurchaseAsync(Shop.Buyer, 20m, null, null, null, "  ")).Succeeded);
        Assert.False((await Cards.RequestPurchaseAsync(Shop.Buyer, 1m, null, null, null, "R")).Succeeded);
        for (var i = 0; i < 5; i++) Assert.True((await Cards.RequestPurchaseAsync(Shop.Buyer, 10m, null, null, null, "R" + i)).Succeeded);
        Assert.False((await Cards.RequestPurchaseAsync(Shop.Buyer, 10m, null, null, null, "R6")).Succeeded);
    }

    // ------------------------------------------------------------------ paying with a card

    [Fact]
    public async Task A_card_that_covers_part_of_the_order_leaves_the_rest_to_pay_the_usual_way()
    {
        var card = await CardAsync(10m);
        var order = await PlaceAsync(card.Code);
        Assert.Equal(23m, order.TotalAmount);                       // the order is worth the same
        Assert.Equal(10m, order.GiftCardAmount);
        Assert.Equal(13m, order.Payment!.Amount);                   // what is left to pay
        Assert.Equal(PaymentStatus.Pending, order.Payment.Status);
        Assert.Equal(PaymentMethod.CashOnDelivery, order.Payment.PaymentMethod);
        var back = await ReloadAsync(card.GiftCardId);
        Assert.Equal(0m, back.Balance);
        Assert.Contains(back.Entries, e => e.Kind == GiftCardEntryKind.Used && e.Amount == -10m && e.OrderId == order.OrderId);
    }

    [Fact]
    public async Task A_bigger_card_pays_everything_and_keeps_the_change_for_next_time()
    {
        var card = await CardAsync(50m);
        var order = await PlaceAsync(card.Code.ToLowerInvariant(), PaymentMethod.BankTransfer);
        Assert.Equal(23m, order.GiftCardAmount);
        Assert.Equal(0m, order.Payment!.Amount);
        Assert.Equal(PaymentStatus.Paid, order.Payment.Status);
        Assert.Equal(PaymentMethod.GiftCard, order.Payment.PaymentMethod);
        Assert.False(order.Payment.IsOnline);
        Assert.Equal(27m, (await ReloadAsync(card.GiftCardId)).Balance);
    }

    [Fact]
    public async Task The_gift_card_is_not_a_discount_so_the_stores_are_paid_in_full()
    {
        var card = await CardAsync(50m);
        var order = await PlaceAsync(card.Code);
        Assert.All(order.Items, i =>
        {
            Assert.Equal(0m, i.DiscountAmount);
            Assert.Equal(i.LineTotal - i.CommissionAmount + i.DeliveryShare, i.SellerEarning);
        });
        Assert.Equal(0m, order.DiscountAmount);
    }

    [Fact]
    public async Task A_card_with_a_card_payment_online_asks_the_gateway_only_for_the_rest()
    {
        var card = await CardAsync(10m);
        var order = await PlaceAsync(card.Code, PaymentMethod.Card);
        Assert.Equal(13m, order.Payment!.Amount);                   // this is the amount sent to the card / KHQR gateway
        Assert.True(order.Payment.IsOnline);
    }

    [Theory]
    [InlineData("expired")] [InlineData("voided")] [InlineData("empty")] [InlineData("unknown")]
    public async Task A_card_that_cannot_be_used_stops_the_order_and_nothing_changes(string problem)
    {
        var card = await CardAsync(10m);
        var row = await shop.Db.GiftCards.FirstAsync();
        switch (problem) { case "expired": row.ExpiresAtUtc = DateTime.UtcNow.AddDays(-1); break; case "voided": row.Status = GiftCardStatus.Voided; break; case "empty": row.Balance = 0; break; }
        await shop.Db.SaveChangesAsync();
        await shop.AddToCartAsync((shop.Charger, 1));
        var input = Shop.Checkout(); input.GiftCardCode = problem == "unknown" ? "GC-AAAA-BBBB-CCCC-DDDD" : card.Code;
        var r = await shop.Orders.PlaceOrderAsync(Shop.Buyer, input);
        Assert.False(r.Succeeded);
        Assert.Empty(await shop.Db.Orders.ToListAsync());
        Assert.Equal(10, await shop.StockAsync(shop.Charger));
        Assert.Single(await shop.Db.CartItems.ToListAsync());       // the cart is still there
    }

    [Fact]
    public async Task One_card_cannot_pay_two_orders_beyond_its_balance()
    {
        var card = await CardAsync(15m);
        var first = await PlaceAsync(card.Code, items: [(shop.Charger, 1)]);          // $12 + $1.50 delivery = $13.50
        Assert.Equal(13.5m, first.GiftCardAmount);
        var second = await PlaceAsync(card.Code, items: [(shop.Charger, 1)]);          // only $1.50 is left on it
        Assert.Equal(1.5m, second.GiftCardAmount);
        Assert.Equal(12m, second.Payment!.Amount);
        Assert.Equal(0m, (await ReloadAsync(card.GiftCardId)).Balance);
    }

    // ------------------------------------------------------------------ the value goes back

    [Fact]
    public async Task Cancelling_an_unpaid_order_puts_the_whole_gift_card_part_back()
    {
        var card = await CardAsync(10m);
        var order = await PlaceAsync(card.Code);
        Assert.True((await shop.Orders.CancelByBuyerAsync(order.OrderId, Shop.Buyer, null)).Succeeded);
        var back = await ReloadAsync(card.GiftCardId);
        Assert.Equal(10m, back.Balance);
        Assert.Contains(back.Entries, e => e.Kind == GiftCardEntryKind.Returned && e.Amount == 10m);
        var o = await ReloadOrderWithCardAsync(order.OrderId);
        Assert.Equal(10m, o.GiftCardReturned);
        Assert.Equal(0m, o.Payment!.RefundDue);                       // nothing was paid in money
    }

    [Fact]
    public async Task Cancelling_a_paid_order_gives_the_card_its_part_and_refunds_only_the_money()
    {
        var card = await CardAsync(10m);
        var order = await PlaceAsync(card.Code, PaymentMethod.BankTransfer);
        await shop.MarkPaidAsync(order.OrderId);
        Assert.True((await shop.Orders.CancelByAdminAsync(order.OrderId, "admin", null)).Succeeded);
        Assert.Equal(10m, (await ReloadAsync(card.GiftCardId)).Balance);
        var o = await ReloadOrderWithCardAsync(order.OrderId);
        Assert.Equal(13m, o.Payment!.RefundDue);                       // the $13 that was paid in money, not the whole $23
        Assert.Equal(PaymentStatus.Refunded, o.Payment.Status);
    }

    [Fact]
    public async Task The_buyer_cancelling_an_order_the_card_paid_in_full_gets_it_all_back_on_the_card_and_no_money()
    {
        var card = await CardAsync(50m);
        var order = await PlaceAsync(card.Code);
        Assert.Equal(PaymentStatus.Paid, order.Payment!.Status);         // paid by the card, the order itself is still waiting for the store
        Assert.True((await shop.Orders.CancelByBuyerAsync(order.OrderId, Shop.Buyer, null)).Succeeded);
        Assert.Equal(50m, (await ReloadAsync(card.GiftCardId)).Balance);
        var o = await ReloadOrderWithCardAsync(order.OrderId);
        Assert.Equal(0m, o.Payment!.RefundDue);
        Assert.Equal(23m, o.GiftCardReturned);
    }

    [Fact]
    public async Task A_fully_gift_card_paid_order_cancelled_by_the_store_team_returns_everything_to_the_card()
    {
        var card = await CardAsync(50m);
        var order = await PlaceAsync(card.Code);
        Assert.True((await shop.Orders.CancelByAdminAsync(order.OrderId, "admin", null)).Succeeded);
        Assert.Equal(50m, (await ReloadAsync(card.GiftCardId)).Balance);
        Assert.Equal(0m, (await ReloadOrderWithCardAsync(order.OrderId)).Payment!.RefundDue);
    }

    [Fact]
    public async Task A_seller_cancelling_one_item_of_an_unpaid_order_lowers_what_the_buyer_pays_first()
    {
        var card = await CardAsync(10m);
        var order = await PlaceAsync(card.Code);                       // total 23: card 10 + 13 to pay
        var rice = order.Items.Single(i => i.ProductId == shop.Rice);   // $8 + $1.50 delivery = $9.50 less
        Assert.True((await shop.Orders.CancelItemBySellerAsync(rice.OrderItemId, Shop.Green)).Succeeded);
        var o = await ReloadOrderWithCardAsync(order.OrderId);
        Assert.Equal(13.5m, o.TotalAmount);
        Assert.Equal(3.5m, o.Payment!.Amount);                         // 13 - 9.50: the buyer pays less
        Assert.Equal(0m, o.GiftCardReturned);                          // the card still pays its $10
        Assert.Equal(o.TotalAmount, o.Payment.Amount + o.GiftCardOutstanding);
        Assert.Equal(0m, (await ReloadAsync(card.GiftCardId)).Balance);
    }

    [Fact]
    public async Task When_the_cut_is_bigger_than_the_money_still_to_pay_the_rest_goes_back_to_the_card()
    {
        var card = await CardAsync(20m);
        var order = await PlaceAsync(card.Code);                       // card 20 + 3 to pay
        var charger = order.Items.Single(i => i.ProductId == shop.Charger);   // $12 + 1.50 = 13.50 less
        Assert.True((await shop.Orders.CancelItemBySellerAsync(charger.OrderItemId, Shop.TechHub)).Succeeded);
        var o = await ReloadOrderWithCardAsync(order.OrderId);
        Assert.Equal(9.5m, o.TotalAmount);
        Assert.Equal(0m, o.Payment!.Amount);                            // the $3 is gone and
        Assert.Equal(10.5m, o.GiftCardReturned);                        // the other $10.50 went back on the card
        Assert.Equal(o.TotalAmount, o.Payment.Amount + o.GiftCardOutstanding);
        Assert.Equal(10.5m, (await ReloadAsync(card.GiftCardId)).Balance);
    }

    [Fact]
    public async Task In_a_paid_order_a_cancelled_item_goes_to_the_card_first()
    {
        var card = await CardAsync(10m);
        var order = await PlaceAsync(card.Code, PaymentMethod.BankTransfer);
        await shop.MarkPaidAsync(order.OrderId);
        var rice = order.Items.Single(i => i.ProductId == shop.Rice);   // 9.50 less
        Assert.True((await shop.Orders.CancelItemBySellerAsync(rice.OrderItemId, Shop.Green)).Succeeded);
        var o = await ReloadOrderWithCardAsync(order.OrderId);
        Assert.Equal(9.5m, o.GiftCardReturned);
        Assert.Equal(0m, o.Payment!.RefundDue);                         // no money back: it all went to the card
        Assert.Equal(9.5m, (await ReloadAsync(card.GiftCardId)).Balance);
    }

    [Fact]
    public async Task A_returned_item_is_refunded_to_the_card_first_then_in_money()
    {
        var card = await CardAsync(10m);
        var order = await PlaceAsync(card.Code, PaymentMethod.BankTransfer);
        await shop.MarkPaidAsync(order.OrderId);
        var charger = order.Items.Single(i => i.ProductId == shop.Charger);
        shop.Db.ReturnRequests.Add(new ReturnRequest { ReturnNumber = "R-1", OrderItemId = charger.OrderItemId, BuyerId = Shop.Buyer, SellerId = Shop.TechHub, Quantity = 1, Reason = ReturnReason.Defective, Description = "broken" });
        await shop.Db.SaveChangesAsync();
        var id = (await shop.Db.ReturnRequests.AsNoTracking().SingleAsync()).ReturnRequestId;
        var service = new ReturnService(shop.Db, shop.Notifier, Substitute.For<IReturnPhotos>(), Options.Create(shop.Settings), shop.L, NullLogger<ReturnService>.Instance);
        var r = await service.ApproveAsync(id, Shop.TechHub, "ok", keepItem: true);       // refund, buyer keeps the item
        Assert.True(r.Succeeded, r.Error);
        var o = await ReloadOrderWithCardAsync(order.OrderId);
        Assert.Equal(10m, o.GiftCardReturned);                           // the card's $10 first
        Assert.Equal(2m, o.Payment!.RefundDue);                          // then $2 in money (the item was $12)
        Assert.Equal(10m, (await ReloadAsync(card.GiftCardId)).Balance);
    }

    [Fact]
    public async Task A_card_that_expired_while_the_order_was_open_gets_a_month_when_the_value_comes_back()
    {
        var card = await CardAsync(10m);
        var order = await PlaceAsync(card.Code);
        (await shop.Db.GiftCards.FirstAsync()).ExpiresAtUtc = DateTime.UtcNow.AddDays(-2);
        await shop.Db.SaveChangesAsync();
        Assert.True((await shop.Orders.CancelByBuyerAsync(order.OrderId, Shop.Buyer, null)).Succeeded);
        var back = await ReloadAsync(card.GiftCardId);
        Assert.True(back.ExpiresAtUtc > DateTime.UtcNow.AddDays(29));
        Assert.True(back.IsUsable);
    }

    [Fact]
    public void The_money_to_pay_and_the_card_always_add_up_to_the_total()
    {
        var card = new GiftCard { Balance = 0, Status = GiftCardStatus.Active, ExpiresAtUtc = DateTime.UtcNow.AddDays(5) };
        var o = new Order { OrderId = 1, TotalAmount = 30m, GiftCard = card, GiftCardId = 1, GiftCardAmount = 12m, Payment = new Payment { Status = PaymentStatus.Pending, Amount = 18m } };
        o.TotalAmount = 25m; o.ApplyReduction(5m, "x");                  // buyer owes 5 less
        Assert.Equal(13m, o.Payment!.Amount); Assert.Equal(12m, o.GiftCardOutstanding); Assert.Equal(o.TotalAmount, o.Payment.Amount + o.GiftCardOutstanding);
        o.TotalAmount = 5m; o.ApplyReduction(20m, "y");                  // 13 from money, 7 from the card
        Assert.Equal(0m, o.Payment.Amount); Assert.Equal(5m, o.GiftCardOutstanding); Assert.Equal(o.TotalAmount, o.Payment.Amount + o.GiftCardOutstanding);
        Assert.Equal(7m, card.Balance);
    }

    [Fact]
    public void An_order_with_a_card_that_was_not_loaded_fails_loudly_instead_of_refunding_cash()
    {
        var o = new Order { GiftCardId = 7, GiftCardAmount = 5m, TotalAmount = 5m, Payment = new Payment { Status = PaymentStatus.Paid } };
        Assert.Throws<InvalidOperationException>(() => o.ApplyReduction(1m, "x"));
    }
}
