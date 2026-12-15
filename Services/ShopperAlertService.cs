using Microsoft.EntityFrameworkCore;
using OnlineStore.Data;
using OnlineStore.Models;

namespace OnlineStore.Services;

/// <summary>
/// Two kinds of e-mails that bring buyers back:
/// news from stores they follow (new products, new sales; at most one e-mail per store a day)
/// and "price dropped" for products in their wishlist (only for a new, lower price).
/// </summary>
public interface IShopperAlertService
{
    Task<int> SweepFollowsAsync(CancellationToken ct = default);
    Task<int> SweepPriceDropsAsync(CancellationToken ct = default);
}

public class ShopperAlertService(ApplicationDbContext db, INotifier notifier, ILogger<ShopperAlertService> logger) : IShopperAlertService
{
    /// <summary>A follower gets news from the same store at most once in this many hours.</summary>
    public const int FollowGapHours = 20;
    /// <summary>The most products listed in one e-mail (per kind).</summary>
    public const int MaxListed = 6;
    /// <summary>A wishlist price must be at least this much lower (in %) than the price the buyer last heard of.</summary>
    public const int MinDropPercent = 5;

    public async Task<int> SweepFollowsAsync(CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var gap = now.AddHours(-FollowGapHours);
        var follows = await db.StoreFollows
            .Where(f => (f.LastNotifiedAtUtc == null || f.LastNotifiedAtUtc < gap)
                        && f.Seller!.SellerStatus == SellerStatus.Approved
                        && f.Buyer!.Email != null && (f.Buyer.LockoutEnd == null || f.Buyer.LockoutEnd < DateTimeOffset.UtcNow))
            .Include(f => f.Seller)
            .OrderBy(f => f.LastNotifiedAtUtc).Take(500).ToListAsync(ct);
        var sent = 0;
        foreach (var f in follows)
        {
            if (f.Seller!.ClosedUntilToday is not null) continue;   // news waits until the store is open again
            var since = f.LastNotifiedAtUtc ?? f.CreatedAtUtc;
            var products = await db.Products.AsNoTracking().Visible()
                .Where(p => p.SellerId == f.SellerId && p.Stock > 0
                            && ((p.ApprovalCheckedAtUtc ?? p.CreatedAtUtc) > since || p.SaleSetAtUtc > since || p.SaleStartsAtUtc > since))
                .ToListAsync(ct);
            var fresh = products.Where(p => (p.ApprovalCheckedAtUtc ?? p.CreatedAtUtc) > since)
                .OrderByDescending(p => p.CreatedAtUtc).Select(p => p.ProductId).ToList();
            var sales = products.Where(p => p.OnSale && !fresh.Contains(p.ProductId) && SaleBegan(p) > since)
                .OrderByDescending(SaleBegan).Select(p => p.ProductId).ToList();
            if (fresh.Count == 0 && sales.Count == 0) continue;
            f.LastNotifiedAtUtc = now;
            await db.SaveChangesAsync(ct);
            await notifier.StoreNewsAsync(f.StoreFollowId, fresh, sales);
            sent++;
        }
        if (sent > 0) logger.LogInformation("Sent {Count} store news e-mail(s)", sent);
        return sent;
    }

    /// <summary>When buyers could first see the sale price: set by the seller, or the start of a flash sale.</summary>
    private static DateTime SaleBegan(Product p) =>
        new[] { p.SaleSetAtUtc ?? DateTime.MinValue, p.SaleStartsAtUtc ?? DateTime.MinValue }.Max();

    public async Task<int> SweepPriceDropsAsync(CancellationToken ct = default)
    {
        var items = await db.WishlistItems
            .Where(w => db.Users.Any(u => u.Id == w.UserId && !u.PriceAlertsOff && u.Email != null)
                        && db.Products.Visible().Any(p => p.ProductId == w.ProductId && p.Stock > 0))
            .Include(w => w.Product!).ThenInclude(p => p.Seller)
            .ToListAsync(ct);
        var sent = 0;
        foreach (var buyer in items.GroupBy(w => w.UserId))
        {
            var drops = new List<(int ProductId, string Name, decimal Was, decimal Now)>();
            foreach (var w in buyer)
            {
                var p = w.Product!;
                if (p.Seller?.ClosedUntilToday is not null) continue;
                var was = w.LastAlertPrice ?? w.PriceWhenAdded;
                var current = p.CurrentPrice;
                if (current <= 0 || was <= 0 || current > was * (100 - MinDropPercent) / 100m) continue;
                drops.Add((p.ProductId, p.ProductName, was, current));
                w.LastAlertPrice = current;
            }
            if (drops.Count == 0) continue;
            await db.SaveChangesAsync(ct);
            await notifier.PriceDropAsync(buyer.Key, drops);
            sent++;
        }
        if (sent > 0) logger.LogInformation("Sent {Count} price drop e-mail(s)", sent);
        return sent;
    }
}

public class ShopperAlertSweepService(IServiceScopeFactory scopes, IConfiguration config, ILogger<ShopperAlertSweepService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // ShopperAlerts:IntervalSeconds (default 900) – how often store news and price drops are looked for.
        var every = TimeSpan.FromSeconds(Math.Clamp(config.GetValue("ShopperAlerts:IntervalSeconds", 900), 2, 86400));
        await Task.Delay(TimeSpan.FromSeconds(Math.Min(20, every.TotalSeconds)), stoppingToken);
        using var timer = new PeriodicTimer(every);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var alerts = scope.ServiceProvider.GetRequiredService<IShopperAlertService>();
                await alerts.SweepFollowsAsync(stoppingToken);
                await alerts.SweepPriceDropsAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Shopper alert sweep failed");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
