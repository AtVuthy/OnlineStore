using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Data;
using OnlineStore.Models;

namespace OnlineStore.Services;

/// <summary>
/// "You left items in your cart": one e-mail per change of the cart, some hours after the buyer last added something
/// (Admin → Settings). Stores can add a personal % coupon for their items (Seller Center → Cart reminder).
/// </summary>
public interface ICartReminderService
{
    /// <summary>Sends the reminders that are due. Returns how many were sent.</summary>
    Task<int> SweepAsync(CancellationToken ct = default);
}

public class CartReminderService(ApplicationDbContext db, IMarketplaceSettings settings, INotifier notifier, ILogger<CartReminderService> logger) : ICartReminderService
{
    public const int CouponDays = 3;
    /// <summary>A buyer gets a reminder coupon from the same store at most once in this many days.</summary>
    public const int CouponGapDays = 30;
    /// <summary>Carts untouched for longer than this are not reminded any more.</summary>
    public const int MaxAgeDays = 7;
    private const string CodeLetters = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public async Task<int> SweepAsync(CancellationToken ct = default)
    {
        var s = await settings.GetAsync();
        if (!s.CartRemindersEnabled) return 0;
        var now = DateTime.UtcNow;
        var due = now.AddHours(-s.CartReminderHours);
        var oldest = due.AddDays(-MaxAgeDays);
        var carts = await db.Carts
            .Where(c => c.Items.Any() && c.UpdatedAtUtc <= due && c.UpdatedAtUtc > oldest
                        && (c.ReminderSentAtUtc == null || c.ReminderSentAtUtc < c.UpdatedAtUtc)
                        && db.Users.Any(u => u.Id == c.BuyerId && !u.CartRemindersOff && u.Email != null))
            .Include(c => c.Items).ThenInclude(i => i.Product).ThenInclude(p => p!.Seller)
            .OrderBy(c => c.UpdatedAtUtc).Take(200).ToListAsync(ct);
        var sent = 0;
        foreach (var cart in carts)
        {
            var coupons = new List<(string Store, string Code, int Percent, DateTime EndsAtUtc)>();
            var gap = now.AddDays(-CouponGapDays);
            foreach (var seller in cart.Items.Select(i => i.Product?.Seller).Where(x => x is { CartReminderCouponPercent: > 0, SellerStatus: SellerStatus.Approved, ClosedUntilToday: null }).DistinctBy(x => x!.Id))
            {
                var had = await db.Coupons.AnyAsync(c => c.SellerId == seller!.Id && c.OnlyForUserId == cart.BuyerId && c.Code.StartsWith("BACK") && c.CreatedAtUtc > gap, ct);
                if (had) continue;
                var pct = Math.Clamp(seller!.CartReminderCouponPercent, 1, 30);
                var code = await NewCodeAsync(ct);
                var ends = now.AddDays(CouponDays);
                db.Coupons.Add(new Coupon
                {
                    Code = code, SellerId = seller.Id, OnlyForUserId = cart.BuyerId, Type = CouponType.Percent, Value = pct,
                    UsageLimit = 1, PerBuyerLimit = 1, StartsAtUtc = now, EndsAtUtc = ends, IsActive = true,
                    Description = $"Cart reminder ({pct}%)"
                });
                coupons.Add((seller.StoreName ?? seller.FullName, code, pct, ends));
            }
            cart.ReminderSentAtUtc = now;
            await db.SaveChangesAsync(ct);
            await notifier.CartReminderAsync(cart.CartId, coupons);
            sent++;
        }
        if (sent > 0) logger.LogInformation("Sent {Count} cart reminder(s)", sent);
        return sent;
    }

    private async Task<string> NewCodeAsync(CancellationToken ct)
    {
        while (true)
        {
            var code = "BACK" + new string(Enumerable.Range(0, 6).Select(_ => CodeLetters[RandomNumberGenerator.GetInt32(CodeLetters.Length)]).ToArray());
            if (!await db.Coupons.AnyAsync(c => c.Code == code, ct)) return code;
        }
    }
}

public class CartReminderSweepService(IServiceScopeFactory scopes, IConfiguration config, ILogger<CartReminderSweepService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // CartReminders:IntervalSeconds (default 300) – how often due reminders are looked for.
        var every = TimeSpan.FromSeconds(Math.Clamp(config.GetValue("CartReminders:IntervalSeconds", 300), 2, 3600));
        await Task.Delay(TimeSpan.FromSeconds(Math.Min(15, every.TotalSeconds)), stoppingToken);
        using var timer = new PeriodicTimer(every);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<ICartReminderService>().SweepAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Cart reminder sweep failed");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
