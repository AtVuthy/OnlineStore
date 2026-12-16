using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using OnlineStore.Models;
using OnlineStore.Services;
using OnlineStore.Services.Payments;
using OnlineStore.Tests.Support;

namespace OnlineStore.Tests;

/// <summary>Automatic refunds of card and KHQR payments through the gateway (the simulator, or a fake gateway).</summary>
public class RefundTests : IDisposable
{
    private readonly Shop shop = new();
    private readonly PaymentSettings settings = new();
    public void Dispose() => shop.Dispose();

    /// <summary>A gateway whose refund answer the test chooses.</summary>
    private sealed class FakeGateway(RefundOutcome outcome) : IPaymentGateway, IRefundGateway
    {
        public int Calls;
        public string Name => "fake";
        public string DisplayName => "Fake bank";
        public bool Supports(PaymentMethod method) => true;
        public bool IsConfigured => true;
        public bool CanRefund => true;
        public Task<PaymentStart> StartAsync(PaymentTransaction tx, Order order, ApplicationUser buyer, string baseUrl, CancellationToken ct) => throw new NotSupportedException();
        public Task<GatewayCheck> CheckAsync(PaymentTransaction tx, CancellationToken ct) => throw new NotSupportedException();
        public string? ReadWebhook(string body, IHeaderDictionary headers, string? contentType) => null;
        public Task<GatewayRefund> RefundAsync(PaymentTransaction tx, decimal amount, string refundId, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(new GatewayRefund(outcome, outcome == RefundOutcome.Sent ? "BANK-1" : null, outcome.ToString()));
        }
    }

    private IRefundService Refunds(params IPaymentGateway[] extra) =>
        new RefundService(shop.Db, [new SimulatorGateway(Options.Create(settings)), .. extra], Options.Create(settings), shop.Notifier, shop.L, NullLogger<RefundService>.Instance);

    /// <summary>A two-store card order ($23) paid through <paramref name="provider"/>.</summary>
    private async Task<int> PaidOrderAsync(string provider = "simulator", PaymentMethod method = PaymentMethod.Card)
    {
        await shop.AddToCartAsync((shop.Charger, 1), (shop.Rice, 1));
        var order = await shop.PlaceOrderAsync(Shop.Checkout(method));
        if (method is PaymentMethod.Card or PaymentMethod.Khqr)
        {
            shop.Db.PaymentTransactions.Add(new PaymentTransaction
            {
                OrderId = order.OrderId, Provider = provider, Method = method, Amount = order.TotalAmount,
                TranId = "T" + order.OrderId, Status = TransactionStatus.Approved, ExpiresAtUtc = DateTime.UtcNow.AddMinutes(30)
            });
            await shop.Db.SaveChangesAsync();
        }
        await shop.MarkPaidAsync(order.OrderId);
        return order.OrderId;
    }

    private async Task<List<PaymentRefund>> RefundRowsAsync(int orderId)
    {
        shop.Db.ChangeTracker.Clear();
        return await shop.Db.PaymentRefunds.AsNoTracking().Where(r => r.OrderId == orderId).OrderBy(r => r.PaymentRefundId).ToListAsync();
    }

    [Fact]
    public async Task A_cancelled_card_order_is_refunded_through_the_gateway()
    {
        var id = await PaidOrderAsync();
        await shop.Orders.CancelByAdminAsync(id, "admin", "Sold out");

        var r = await Refunds().SendAsync(id, "admin@test");
        Assert.True(r.Succeeded, r.Error);
        var order = await shop.ReloadOrderAsync(id);
        Assert.Equal(0m, order.Payment!.RefundDue);
        Assert.Equal(23m, order.Payment.RefundedAmount);
        Assert.NotNull(order.Payment.RefundedAtUtc);

        var row = Assert.Single(await RefundRowsAsync(id));
        Assert.Equal(RefundStatus.Sent, row.Status);
        Assert.Equal(23m, row.Amount);
        Assert.StartsWith("SIMR-", row.ProviderReference);
        Assert.Equal("admin@test", row.RequestedBy);
        await shop.Notifier.Received(1).RefundSentAsync(id, 23m);
    }

    [Fact]
    public async Task The_background_job_sends_refunds_that_are_due_by_itself()
    {
        var id = await PaidOrderAsync();
        await shop.Orders.CancelItemBySellerAsync((await shop.ReloadOrderAsync(id)).Items.Single(i => i.ProductId == shop.Charger).OrderItemId, Shop.TechHub);

        await Refunds().SweepAsync();
        var row = Assert.Single(await RefundRowsAsync(id));
        Assert.Equal(13.50m, row.Amount);                    // only the cancelled item and its delivery
        Assert.Equal(RefundService.Automatic, row.RequestedBy);
        Assert.Equal(0m, (await shop.ReloadOrderAsync(id)).Payment!.RefundDue);

        await Refunds().SweepAsync();                        // nothing more to do
        Assert.Single(await RefundRowsAsync(id));
    }

    [Fact]
    public async Task A_refused_refund_stays_due_and_is_not_tried_again_by_itself()
    {
        settings.SimulatorRefunds = "Refuse";
        var id = await PaidOrderAsync();
        await shop.Orders.CancelByAdminAsync(id, "admin", null);

        await Refunds().SweepAsync();
        await Refunds().SweepAsync();
        var row = Assert.Single(await RefundRowsAsync(id));
        Assert.Equal(RefundStatus.Failed, row.Status);
        Assert.Equal(23m, (await shop.ReloadOrderAsync(id)).Payment!.RefundDue);
        await shop.Notifier.DidNotReceive().RefundSentAsync(Arg.Any<int>(), Arg.Any<decimal>());

        // The admin fixes the problem and presses the button again.
        settings.SimulatorRefunds = "Approve";
        Assert.True((await Refunds().SendAsync(id, "admin@test")).Succeeded);
        var rows = await RefundRowsAsync(id);
        Assert.Equal([RefundStatus.Dismissed, RefundStatus.Sent], rows.Select(r => r.Status));
        Assert.Equal(0m, (await shop.ReloadOrderAsync(id)).Payment!.RefundDue);
    }

    [Fact]
    public async Task An_unclear_answer_is_never_retried_because_the_money_may_have_gone()
    {
        var bank = new FakeGateway(RefundOutcome.Unknown);
        var id = await PaidOrderAsync(provider: "fake");
        await shop.Orders.CancelByAdminAsync(id, "admin", null);

        var r = await Refunds(bank).SendAsync(id, RefundService.Automatic);
        Assert.False(r.Succeeded);
        await Refunds(bank).SweepAsync();
        Assert.Equal(1, bank.Calls);
        var row = Assert.Single(await RefundRowsAsync(id));
        Assert.Equal(RefundStatus.Failed, row.Status);
        Assert.Contains("check the gateway's portal", row.Message);
        Assert.Equal(23m, (await shop.ReloadOrderAsync(id)).Payment!.RefundDue);
    }

    [Fact]
    public async Task A_refund_is_never_more_than_the_payment_brought_in()
    {
        var id = await PaidOrderAsync();
        var payment = await shop.Db.Payments.FirstAsync(p => p.OrderId == id);
        payment.RefundDue = 30m;                             // more than the $23 that was paid
        await shop.Db.SaveChangesAsync();

        Assert.True((await Refunds().SendAsync(id, "admin")).Succeeded);
        Assert.Equal(23m, Assert.Single(await RefundRowsAsync(id)).Amount);
        Assert.Equal(7m, (await shop.ReloadOrderAsync(id)).Payment!.RefundDue);   // the rest must be sent by hand
        Assert.False((await Refunds().SendAsync(id, "admin")).Succeeded);         // nothing left on that payment
    }

    [Fact]
    public async Task Bank_transfers_and_gateways_without_refunds_stay_manual()
    {
        var id = await PaidOrderAsync(method: PaymentMethod.BankTransfer);
        await shop.Orders.CancelByAdminAsync(id, "admin", null);

        var r = await Refunds().SendAsync(id, "admin");
        Assert.False(r.Succeeded);
        Assert.Contains("by hand", r.Error);
        Assert.Null(await Refunds().AutomaticGatewayAsync(id));
        await Refunds().SweepAsync();
        Assert.Empty(await RefundRowsAsync(id));
        Assert.Equal(23m, (await shop.ReloadOrderAsync(id)).Payment!.RefundDue);
    }

    [Fact]
    public async Task Automatic_refunds_can_be_switched_off_but_the_button_still_works()
    {
        settings.AutoRefunds = false;
        var id = await PaidOrderAsync();
        await shop.Orders.CancelByAdminAsync(id, "admin", null);

        await Refunds().SweepAsync();
        Assert.Empty(await RefundRowsAsync(id));
        Assert.Equal("Payment simulator", await Refunds().AutomaticGatewayAsync(id));
        Assert.True((await Refunds().SendAsync(id, "admin")).Succeeded);
    }

    [Fact]
    public async Task While_a_refund_is_being_sent_no_second_one_starts_and_the_manual_button_waits()
    {
        var id = await PaidOrderAsync();
        await shop.Orders.CancelByAdminAsync(id, "admin", null);
        var tx = await shop.Db.PaymentTransactions.FirstAsync(t => t.OrderId == id);
        shop.Db.PaymentRefunds.Add(new PaymentRefund { OrderId = id, PaymentTransactionId = tx.PaymentTransactionId, Provider = "simulator", Amount = 23m, RefundId = "R-SENDING", RequestedBy = "x" });
        await shop.Db.SaveChangesAsync();

        Assert.False((await Refunds().SendAsync(id, "admin")).Succeeded);
        var manual = await shop.Orders.MarkRefundedAsync(id, "admin");
        Assert.False(manual.Succeeded);
        Assert.Contains("being sent", manual.Error);
    }

    [Fact]
    public async Task A_refund_cut_off_while_sending_is_flagged_for_the_admin()
    {
        var id = await PaidOrderAsync();
        await shop.Orders.CancelByAdminAsync(id, "admin", null);
        var tx = await shop.Db.PaymentTransactions.FirstAsync(t => t.OrderId == id);
        shop.Db.PaymentRefunds.Add(new PaymentRefund
        {
            OrderId = id, PaymentTransactionId = tx.PaymentTransactionId, Provider = "simulator", Amount = 23m, RefundId = "R-OLD",
            RequestedBy = "x", CreatedAtUtc = DateTime.UtcNow.AddMinutes(-30)
        });
        await shop.Db.SaveChangesAsync();

        await Refunds().SweepAsync();
        var row = Assert.Single(await RefundRowsAsync(id));    // flagged, and no new refund on top of it
        Assert.Equal(RefundStatus.Failed, row.Status);
        Assert.Contains("cut off", row.Message);
    }

    [Fact]
    public async Task Marking_a_refund_sent_by_hand_closes_failed_automatic_refunds()
    {
        settings.SimulatorRefunds = "Refuse";
        var id = await PaidOrderAsync();
        await shop.Orders.CancelByAdminAsync(id, "admin", null);
        await Refunds().SweepAsync();

        Assert.True((await shop.Orders.MarkRefundedAsync(id, "admin")).Succeeded);
        Assert.Equal(RefundStatus.Dismissed, Assert.Single(await RefundRowsAsync(id)).Status);
        Assert.Equal(23m, (await shop.ReloadOrderAsync(id)).Payment!.RefundedAmount);
    }

    [Fact]
    public void PayWay_refunds_are_off_until_switched_on_with_a_key()
    {
        var s = new PaymentSettings { PayWay = { MerchantId = "m", ApiKey = "k" } };
        var gateway = new PayWayGateway(Options.Create(s), Substitute.For<IHttpClientFactory>(), NullLogger<PayWayGateway>.Instance);
        Assert.False(gateway.CanRefund);
        s.PayWay.RefundsEnabled = true;
        Assert.False(gateway.CanRefund);                        // still needs the RSA key
        s.PayWay.RsaPublicKey = "key";
        Assert.True(gateway.CanRefund);
    }

    [Fact]
    public void PayWay_merchant_auth_is_RSA_encrypted_in_blocks_the_key_can_read()
    {
        using var rsa = RSA.Create(1024);
        var pem = rsa.ExportSubjectPublicKeyInfoPem();
        var text = """{"mc_id":"merchant","tran_id":"P26121601020300001","refund_amount":"13.50"}""" + new string('x', 200);   // longer than one block

        foreach (var key in new[] { pem, string.Concat(pem.Split('\n').Where(l => !l.StartsWith("-----"))) })   // PEM, or just the Base64
        {
            var bytes = Convert.FromBase64String(PayWayGateway.RsaEncrypt(text, key));
            Assert.Equal(0, bytes.Length % 128);
            var plain = string.Concat(bytes.Chunk(128).Select(c => Encoding.UTF8.GetString(rsa.Decrypt(c, RSAEncryptionPadding.Pkcs1))));
            Assert.Equal(text, plain);
        }
    }
}
