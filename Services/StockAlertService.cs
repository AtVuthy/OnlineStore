using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using OnlineStore.Data;
using OnlineStore.Localization;
using OnlineStore.Models;

namespace OnlineStore.Services;

/// <summary>
/// "Tell me when it's back in stock". Buyers ask on a sold-out product page; a background job checks every minute
/// and tells them once (e-mail, and Telegram when connected) when the product can be bought again.
/// </summary>
public interface IStockAlertService
{
    Task<bool> IsWaitingAsync(string userId, int productId);
    /// <summary>Starts waiting (only for a sold-out product) or stops. Returns whether the buyer is now waiting.</summary>
    Task<ServiceResult<bool>> ToggleAsync(string userId, int productId);
    Task<List<StockAlert>> WaitingAsync(string userId);
    /// <summary>Buyers waiting per product, for the seller's product list.</summary>
    Task<Dictionary<int, int>> WaitingCountsAsync(string sellerId);
    /// <summary>Tells everyone whose product is back. Returns how many notices were sent.</summary>
    Task<int> SweepAsync(CancellationToken ct = default);
}

public class StockAlertService(ApplicationDbContext db, INotifier notifier, IStringLocalizer<SharedResource> L, ILogger<StockAlertService> logger) : IStockAlertService
{
    public const int MaxWaiting = 100;   // per buyer

    public Task<bool> IsWaitingAsync(string userId, int productId) =>
        db.StockAlerts.AnyAsync(a => a.UserId == userId && a.ProductId == productId && a.NotifiedAtUtc == null);

    public async Task<ServiceResult<bool>> ToggleAsync(string userId, int productId)
    {
        var alert = await db.StockAlerts.FirstOrDefaultAsync(a => a.UserId == userId && a.ProductId == productId);
        if (alert is { NotifiedAtUtc: null })
        {
            db.StockAlerts.Remove(alert);
            await db.SaveChangesAsync();
            return ServiceResult<bool>.Ok(false);
        }
        var product = await db.Products.AsNoTracking().Visible().FirstOrDefaultAsync(p => p.ProductId == productId);
        if (product is null) return ServiceResult<bool>.Fail(L["Product not found."]);
        if (product.Stock > 0) return ServiceResult<bool>.Fail(L["This product is in stock – you can buy it now."]);
        if (await db.StockAlerts.CountAsync(a => a.UserId == userId && a.NotifiedAtUtc == null) >= MaxWaiting)
            return ServiceResult<bool>.Fail(L["You are already waiting for {0} products.", MaxWaiting]);
        if (alert is null) db.StockAlerts.Add(new StockAlert { UserId = userId, ProductId = productId });
        else { alert.NotifiedAtUtc = null; alert.CreatedAtUtc = DateTime.UtcNow; }   // asked again after an earlier notice
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException) { /* the same click twice at once: already waiting */ }
        return ServiceResult<bool>.Ok(true);
    }

    public Task<List<StockAlert>> WaitingAsync(string userId) =>
        db.StockAlerts.AsNoTracking().Include(a => a.Product!).ThenInclude(p => p.Seller)
            .Where(a => a.UserId == userId && a.NotifiedAtUtc == null)
            .OrderByDescending(a => a.CreatedAtUtc).ToListAsync();

    public Task<Dictionary<int, int>> WaitingCountsAsync(string sellerId) =>
        db.StockAlerts.Where(a => a.NotifiedAtUtc == null && a.Product!.SellerId == sellerId)
            .GroupBy(a => a.ProductId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);

    public async Task<int> SweepAsync(CancellationToken ct = default)
    {
        var visible = db.Products.Visible().Where(p => p.Stock > 0).Select(p => p.ProductId);
        var due = await db.StockAlerts.Where(a => a.NotifiedAtUtc == null && visible.Contains(a.ProductId))
            .OrderBy(a => a.StockAlertId).Take(500).ToListAsync(ct);
        if (due.Count == 0) return 0;
        // Mark first, then send: a buyer is never told twice, even if two servers sweep at once.
        var now = DateTime.UtcNow;
        foreach (var a in due) a.NotifiedAtUtc = now;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return 0; }
        foreach (var byUser in due.GroupBy(a => a.UserId))
        {
            try { await notifier.BackInStockAsync(byUser.Key, byUser.Select(a => a.ProductId).ToList()); }
            catch (Exception ex) { logger.LogWarning(ex, "Back-in-stock notice failed for {User}", byUser.Key); }
        }
        return due.Count;
    }
}

/// <summary>Runs <see cref="IStockAlertService.SweepAsync"/> every minute (StockAlerts:IntervalSeconds).</summary>
public class StockAlertSweepService(IServiceScopeFactory scopes, IConfiguration config, ILogger<StockAlertSweepService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // StockAlerts:IntervalSeconds (default 60) – how often to check.
        var every = TimeSpan.FromSeconds(Math.Clamp(config.GetValue("StockAlerts:IntervalSeconds", 60), 5, 3600));
        await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
        using var timer = new PeriodicTimer(every);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<IStockAlertService>().SweepAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Back-in-stock sweep failed");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
