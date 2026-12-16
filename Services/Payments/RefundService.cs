using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using OnlineStore.Data;
using OnlineStore.Localization;
using OnlineStore.Models;

namespace OnlineStore.Services.Payments;

public interface IRefundService
{
    /// <summary>The gateway that can send this order's refund by itself, or null (then an admin sends it by hand).</summary>
    Task<string?> AutomaticGatewayAsync(int orderId);

    /// <summary>
    /// Sends what the buyer is owed (Payment.RefundDue) back through the gateway that took the payment.
    /// Safe to call twice: while one refund is being sent, a second one is refused.
    /// </summary>
    Task<ServiceResult<PaymentRefund>> SendAsync(int orderId, string requestedBy, CancellationToken ct = default);

    /// <summary>Background job: sends refunds that are due, and flags refunds whose sending was cut off.</summary>
    Task SweepAsync(CancellationToken ct = default);
}

/// <summary>
/// Automatic refunds for card and KHQR payments.
/// 1) A <see cref="PaymentRefund"/> row is saved as Sending (inside a serializable transaction) before the gateway is called.
/// 2) The gateway is called.
/// 3) Sent: the amount moves from Refund due to Refunded. Refused or unclear: the row is Failed and the admin decides;
///    a failed refund is never tried again by itself, because an unclear answer may mean the money already went.
/// </summary>
public class RefundService(ApplicationDbContext db, IEnumerable<IPaymentGateway> gateways, IOptions<PaymentSettings> options,
    INotifier notifier, IStringLocalizer<SharedResource> L, ILogger<RefundService> logger) : IRefundService
{
    public const string Automatic = "Automatic";
    /// <summary>A refund still "Sending" after this long was cut off (the site stopped while waiting for the gateway).</summary>
    public static readonly TimeSpan StuckAfter = TimeSpan.FromMinutes(10);

    private IRefundGateway? RefunderFor(string provider) =>
        gateways.FirstOrDefault(g => g.Name == provider) is IRefundGateway r && r.CanRefund ? r : null;

    public async Task<string?> AutomaticGatewayAsync(int orderId)
    {
        var providers = await db.PaymentTransactions.AsNoTracking()
            .Where(t => t.OrderId == orderId && t.Status == TransactionStatus.Approved).Select(t => t.Provider).Distinct().ToListAsync();
        return providers.Select(p => gateways.FirstOrDefault(g => g.Name == p)).FirstOrDefault(g => g is IRefundGateway { CanRefund: true })?.DisplayName;
    }

    public async Task<ServiceResult<PaymentRefund>> SendAsync(int orderId, string requestedBy, CancellationToken ct = default)
    {
        // 1) Reserve the refund.
        PaymentRefund refund;
        IRefundGateway gateway;
        PaymentTransaction tx;
        await using (var dbtx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct))
        {
            var order = await db.Orders.Include(o => o.Payment).Include(o => o.Transactions).Include(o => o.Refunds)
                .FirstOrDefaultAsync(o => o.OrderId == orderId, ct);
            if (order?.Payment is null) return ServiceResult<PaymentRefund>.Fail(L["Order not found."]);
            var due = order.Payment.RefundDue;
            if (due <= 0) return ServiceResult<PaymentRefund>.Fail(L["No refund is due for this order."]);
            if (order.Refunds.Any(r => r.Status == RefundStatus.Sending))
                return ServiceResult<PaymentRefund>.Fail(L["A refund for this order is being sent. Please wait a moment."]);

            // The approved payment with the most money left to give back, through a gateway that can refund.
            var pick = order.Transactions
                .Where(t => t.Status == TransactionStatus.Approved)
                .Select(t => (Tx: t, Gateway: RefunderFor(t.Provider),
                    Left: t.Amount - order.Refunds.Where(r => r.PaymentTransactionId == t.PaymentTransactionId && r.Status is RefundStatus.Sent or RefundStatus.Sending).Sum(r => r.Amount)))
                .Where(x => x.Gateway is not null && x.Left > 0)
                .OrderByDescending(x => x.Left)
                .FirstOrDefault();
            if (pick.Gateway is null)
                return ServiceResult<PaymentRefund>.Fail(L["This payment can't be refunded automatically. Send the money back by hand, then mark the refund as sent."]);

            (tx, gateway) = (pick.Tx, pick.Gateway);
            // An admin who presses the button has looked at the earlier failures.
            if (requestedBy != Automatic)
                foreach (var failed in order.Refunds.Where(r => r.Status == RefundStatus.Failed)) failed.Status = RefundStatus.Dismissed;
            refund = new PaymentRefund
            {
                OrderId = order.OrderId, PaymentTransactionId = tx.PaymentTransactionId, Provider = tx.Provider,
                Amount = Math.Min(due, pick.Left), RefundId = NewRefundId(), RequestedBy = Trim(requestedBy, 256)!
            };
            order.Refunds.Add(refund);
            await db.SaveChangesAsync(ct);
            await dbtx.CommitAsync(ct);
        }

        // 2) Ask the gateway (outside the database transaction: it can take seconds).
        GatewayRefund answer;
        try { answer = await gateway.RefundAsync(tx, refund.Amount, refund.RefundId, ct); }
        catch (Exception ex)
        {
            logger.LogError(ex, "Refund {RefundId} for order {OrderId} failed in the gateway", refund.RefundId, orderId);
            answer = new GatewayRefund(RefundOutcome.Unknown, null, "Error while sending: " + ex.Message);
        }

        // 3) Record the answer.
        var payment = await db.Payments.FirstAsync(p => p.OrderId == orderId, CancellationToken.None);
        await db.Entry(refund).ReloadAsync(CancellationToken.None);
        refund.CompletedAtUtc = DateTime.UtcNow;
        refund.Message = Trim(answer.Message, 500);
        if (answer.Outcome == RefundOutcome.Sent)
        {
            refund.Status = RefundStatus.Sent;
            refund.ProviderReference = Trim(answer.Reference, 120);
            var applied = Math.Min(refund.Amount, payment.RefundDue);
            payment.RefundDue -= applied;
            payment.RefundedAmount += refund.Amount;
            payment.RefundedAtUtc = DateTime.UtcNow;
        }
        else
        {
            refund.Status = RefundStatus.Failed;
            if (answer.Outcome == RefundOutcome.Unknown)
                refund.Message = Trim("Unclear answer: check the gateway's portal before trying again. " + answer.Message, 500);
        }
        await db.SaveChangesAsync(CancellationToken.None);
        logger.LogInformation("Refund {RefundId} of {Amount} for order {OrderId} via {Provider}: {Status} ({Message})",
            refund.RefundId, refund.Amount, orderId, refund.Provider, refund.Status, refund.Message);

        if (refund.Status != RefundStatus.Sent)
            return ServiceResult<PaymentRefund>.Fail(L["The refund was not sent: {0}", refund.Message ?? ""]);
        try { await notifier.RefundSentAsync(orderId, refund.Amount); }
        catch (Exception ex) { logger.LogError(ex, "Refund e-mail failed"); }   // the money went back; a lost e-mail must not undo that
        return ServiceResult<PaymentRefund>.Ok(refund);
    }

    public async Task SweepAsync(CancellationToken ct = default)
    {
        // A refund left "Sending" was cut off: we don't know whether the gateway sent it, so an admin must check.
        var stuck = DateTime.UtcNow - StuckAfter;
        await db.PaymentRefunds.Where(r => r.Status == RefundStatus.Sending && r.CreatedAtUtc < stuck)
            .ExecuteUpdateAsync(u => u
                .SetProperty(r => r.Status, RefundStatus.Failed)
                .SetProperty(r => r.Message, "Sending was cut off: check the gateway's portal before trying again."), ct);

        if (!options.Value.AutoRefunds) return;
        var providers = gateways.Where(g => g is IRefundGateway { CanRefund: true }).Select(g => g.Name).ToList();
        if (providers.Count == 0) return;

        // Refunds due on online payments, except orders where a refund failed and an admin hasn't looked yet.
        var orderIds = await db.Payments.AsNoTracking()
            .Where(p => p.RefundDue > 0
                        && db.PaymentTransactions.Any(t => t.OrderId == p.OrderId && t.Status == TransactionStatus.Approved && providers.Contains(t.Provider))
                        && !db.PaymentRefunds.Any(r => r.OrderId == p.OrderId && (r.Status == RefundStatus.Failed || r.Status == RefundStatus.Sending)))
            .OrderBy(p => p.OrderId).Select(p => p.OrderId).Take(20).ToListAsync(ct);
        foreach (var id in orderIds)
        {
            if (ct.IsCancellationRequested) return;
            db.ChangeTracker.Clear();
            var r = await SendAsync(id, Automatic, ct);
            if (!r.Succeeded) logger.LogWarning("Automatic refund for order {OrderId} not sent: {Error}", id, r.Error);
        }
    }

    private static string? Trim(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];
    private static string NewRefundId() => $"R{DateTime.UtcNow:yyMMddHHmmss}{Random.Shared.Next(0, 100_000):D5}"; // 18 characters
}
