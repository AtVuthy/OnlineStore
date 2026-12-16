using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using OnlineStore.Data;
using OnlineStore.Localization;
using OnlineStore.Models;

namespace OnlineStore.Services.Payments;

public record StartResult(PaymentTransaction Transaction, PaymentStart Start);

public interface IPaymentService
{
    /// <summary>Online methods that are switched on, with the gateway that handles each.</summary>
    IReadOnlyList<(PaymentMethod Method, IPaymentGateway Gateway)> AvailableMethods();
    bool IsAvailable(PaymentMethod method);
    DateTime DeadlineFor(Order order);
    Task<ServiceResult<StartResult>> StartAsync(int orderId, string buyerId, PaymentMethod method, string baseUrl);
    /// <summary>Asks the gateway about a transaction and, if it is paid, marks the order paid. Safe to call many times.</summary>
    Task<PaymentTransaction?> ConfirmAsync(string tranId, string source);
    Task<ServiceResult> HandleWebhookAsync(string provider, string body, IHeaderDictionary headers, string? contentType);
    /// <summary>Background job: re-checks pending payments and cancels orders whose payment time ran out.</summary>
    Task SweepAsync(CancellationToken ct);
}

public class PaymentService(ApplicationDbContext db, IEnumerable<IPaymentGateway> gateways, IOptions<PaymentSettings> options,
    IWebHostEnvironment env, IOrderService orders, INotifier notifier, IStringLocalizer<SharedResource> L, ILogger<PaymentService> logger) : IPaymentService
{
    private PaymentSettings S => options.Value;

    public IReadOnlyList<(PaymentMethod Method, IPaymentGateway Gateway)> AvailableMethods()
    {
        var list = new List<(PaymentMethod, IPaymentGateway)>();
        foreach (var (method, name) in new[] { (PaymentMethod.Card, S.Card), (PaymentMethod.Khqr, S.Khqr) })
            if (Gateway(name) is { } g && g.Supports(method)) list.Add((method, g));
        return list;
    }

    public bool IsAvailable(PaymentMethod method) => AvailableMethods().Any(m => m.Method == method);

    public DateTime DeadlineFor(Order order) => order.CreatedAtUtc.AddMinutes(S.PaymentTimeoutMinutes);

    private IPaymentGateway? Gateway(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var g = gateways.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (g is null || !g.IsConfigured) return null;
        if (g is SimulatorGateway && !env.IsDevelopment() && !S.AllowSimulatorOutsideDevelopment) return null;
        return g;
    }

    private IPaymentGateway? GatewayFor(PaymentMethod method) => AvailableMethods().FirstOrDefault(m => m.Method == method).Gateway;

    public async Task<ServiceResult<StartResult>> StartAsync(int orderId, string buyerId, PaymentMethod method, string baseUrl)
    {
        var order = await db.Orders.Include(o => o.Payment).Include(o => o.Items).Include(o => o.Transactions).Include(o => o.Buyer)
            .FirstOrDefaultAsync(o => o.OrderId == orderId && o.BuyerId == buyerId);
        if (order?.Payment is null) return ServiceResult<StartResult>.Fail(L["Order not found."]);
        if (order.Status == OrderStatus.Cancelled) return ServiceResult<StartResult>.Fail(L["This order is cancelled."]);
        if (order.Payment.Status != PaymentStatus.Pending || !order.Payment.IsOnline) return ServiceResult<StartResult>.Fail(L["This order does not need an online payment."]);
        if (DateTime.UtcNow >= DeadlineFor(order)) return ServiceResult<StartResult>.Fail(L["The time to pay this order has run out."]);
        var gateway = GatewayFor(method);
        if (gateway is null) return ServiceResult<StartResult>.Fail(L["This payment method is not available right now."]);

        // A new attempt replaces any earlier unfinished one (e.g. the buyer switches from card to KHQR).
        foreach (var old in order.Transactions.Where(t => t.Status == TransactionStatus.Pending))
        {
            old.Status = TransactionStatus.Expired;
            old.LastMessage = "Replaced by a new attempt";
        }
        var tx = new PaymentTransaction
        {
            OrderId = order.OrderId, Provider = gateway.Name, Method = method, Amount = order.Payment.Amount,
            TranId = NewTranId(), ExpiresAtUtc = DeadlineFor(order)
        };
        order.Payment.PaymentMethod = method;
        order.Transactions.Add(tx);
        var start = await gateway.StartAsync(tx, order, order.Buyer!, baseUrl.TrimEnd('/'), CancellationToken.None);
        await db.SaveChangesAsync();
        logger.LogInformation("Payment {TranId} started for order {Order} via {Gateway} ({Amount})", tx.TranId, order.OrderNumber, gateway.Name, tx.Amount);
        return ServiceResult<StartResult>.Ok(new StartResult(tx, start));
    }

    public async Task<PaymentTransaction?> ConfirmAsync(string tranId, string source)
    {
        var tx = await db.PaymentTransactions.FirstOrDefaultAsync(t => t.TranId == tranId);
        if (tx is null) return null;
        if (tx.Status is TransactionStatus.Approved or TransactionStatus.Declined) return tx;
        // The pay page polls every few seconds: don't hammer the gateway.
        if (source == "poll" && tx.LastCheckedAtUtc > DateTime.UtcNow.AddSeconds(-3)) return tx;

        var gateway = gateways.FirstOrDefault(g => g.Name == tx.Provider);
        if (gateway is null) return tx;
        var check = await gateway.CheckAsync(tx, CancellationToken.None);

        bool paidNow = false, refund = false;
        await using (var dbtx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            // Re-read inside the transaction so a webhook and a poll arriving together are applied once.
            await db.Entry(tx).ReloadAsync();
            tx.LastCheckedAtUtc = DateTime.UtcNow;
            if (tx.Status is TransactionStatus.Approved or TransactionStatus.Declined)
            {
                await db.SaveChangesAsync(); await dbtx.CommitAsync(); return tx;
            }
            if (check.Message is not null) tx.LastMessage = check.Message.Length > 500 ? check.Message[..500] : check.Message;

            if (check.Status == TransactionStatus.Approved)
            {
                var amountOk = check.Amount is null || check.Amount.Value == tx.Amount;
                var currencyOk = string.IsNullOrEmpty(check.Currency) || check.Currency.Equals(tx.Currency, StringComparison.OrdinalIgnoreCase);
                if (!amountOk || !currencyOk)
                {
                    tx.Status = TransactionStatus.Declined;
                    tx.LastMessage = $"Amount mismatch: gateway reported {check.Amount} {check.Currency}, expected {tx.Amount} {tx.Currency}";
                    logger.LogError("Payment {TranId}: {Message}", tx.TranId, tx.LastMessage);
                }
                else
                {
                    tx.Status = TransactionStatus.Approved;
                    tx.CompletedAtUtc = DateTime.UtcNow;
                    tx.ProviderReference = check.Reference is { Length: > 120 } r ? r[..120] : check.Reference;
                    var order = await db.Orders.Include(o => o.Payment).FirstAsync(o => o.OrderId == tx.OrderId);
                    var p = order.Payment!;
                    if (order.Status != OrderStatus.Cancelled && p.Status == PaymentStatus.Pending && tx.Amount >= p.Amount)
                    {
                        p.Status = PaymentStatus.Paid;
                        p.PaymentMethod = tx.Method;
                        p.PaidAtUtc = DateTime.UtcNow;
                        p.ConfirmedBy = gateway.DisplayName;
                        p.ProviderReference = tx.ProviderReference ?? tx.TranId;
                        p.RefundDue += tx.Amount - p.Amount; // only if an item was cancelled while the buyer was paying
                        paidNow = true;
                    }
                    else
                    {
                        // Paid after the order expired or was cancelled, or paid twice: the money must go back.
                        p.RefundDue += tx.Amount;
                        refund = true;
                        logger.LogWarning("Payment {TranId} for order {Order} arrived but the order no longer needs it; refund {Amount} due", tx.TranId, order.OrderNumber, tx.Amount);
                    }
                }
            }
            else if (check.Status == TransactionStatus.Declined)
            {
                tx.Status = TransactionStatus.Declined;
                tx.CompletedAtUtc = DateTime.UtcNow;
            }
            await db.SaveChangesAsync();
            await dbtx.CommitAsync();
        }
        logger.LogInformation("Payment {TranId} checked ({Source}): {Status}{Refund}", tx.TranId, source, tx.Status, refund ? " (refund due)" : "");
        if (paidNow) await notifier.PaymentReceivedAsync(tx.OrderId);
        return tx;
    }

    public async Task<ServiceResult> HandleWebhookAsync(string provider, string body, IHeaderDictionary headers, string? contentType)
    {
        var gateway = gateways.FirstOrDefault(g => g.Name.Equals(provider, StringComparison.OrdinalIgnoreCase));
        if (gateway is null) return ServiceResult.Fail("Unknown payment provider.");
        var tranId = gateway.ReadWebhook(body, headers, contentType);
        if (string.IsNullOrEmpty(tranId))
        {
            logger.LogWarning("Rejected {Provider} webhook (unreadable or bad signature)", provider);
            return ServiceResult.Fail("Invalid webhook.");
        }
        var tx = await db.PaymentTransactions.AsNoTracking().FirstOrDefaultAsync(t => t.TranId == tranId);
        if (tx is null || tx.Provider != gateway.Name) return ServiceResult.Fail("Unknown transaction.");
        await ConfirmAsync(tranId, "webhook");
        return ServiceResult.Ok();
    }

    public async Task SweepAsync(CancellationToken ct)
    {
        // 1) Webhooks can be lost: ask the gateway about recent pending attempts.
        var pending = await db.PaymentTransactions.AsNoTracking()
            .Where(t => t.Status == TransactionStatus.Pending && t.CreatedAtUtc < DateTime.UtcNow.AddSeconds(-30))
            .Select(t => t.TranId).Take(100).ToListAsync(ct);
        foreach (var id in pending)
        {
            if (ct.IsCancellationRequested) return;
            await ConfirmAsync(id, "sweep");
        }

        // 2) Cancel card/KHQR orders that were not paid in time, so their stock is released.
        var cutoff = DateTime.UtcNow.AddMinutes(-S.PaymentTimeoutMinutes);
        var overdue = await db.Orders.AsNoTracking()
            .Where(o => o.Status == OrderStatus.Pending && o.CreatedAtUtc < cutoff && o.Payment!.Status == PaymentStatus.Pending
                        && (o.Payment.PaymentMethod == PaymentMethod.Card || o.Payment.PaymentMethod == PaymentMethod.Khqr))
            .Select(o => o.OrderId).Take(100).ToListAsync(ct);
        foreach (var orderId in overdue)
        {
            var r = await orders.CancelUnpaidAsync(orderId, "Payment was not completed in time");
            if (r.Succeeded)
            {
                await db.PaymentTransactions.Where(t => t.OrderId == orderId && t.Status == TransactionStatus.Pending)
                    .ExecuteUpdateAsync(u => u.SetProperty(t => t.Status, TransactionStatus.Expired), ct);
                logger.LogInformation("Order {OrderId} cancelled: payment not completed in time", orderId);
            }
        }
    }

    private static string NewTranId() => $"P{DateTime.UtcNow:yyMMddHHmmss}{Random.Shared.Next(0, 100_000):D5}"; // 18 characters
}

/// <summary>Runs <see cref="IPaymentService.SweepAsync"/> and <see cref="IRefundService.SweepAsync"/> every minute.</summary>
public class PaymentSweepService(IServiceScopeFactory scopes, ILogger<PaymentSweepService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken);
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<IPaymentService>().SweepAsync(stoppingToken);
                await scope.ServiceProvider.GetRequiredService<IRefundService>().SweepAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Payment sweep failed");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
