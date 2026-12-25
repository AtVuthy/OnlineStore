using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using OnlineStore.Data;
using OnlineStore.Localization;
using OnlineStore.Models;

namespace OnlineStore.Services;

/// <summary>What points can take off an order: points used and the dollars they are worth.</summary>
public record PointsPlan(int Points, decimal Dollars);

/// <summary>
/// Loyalty points and invite rewards.
/// Buyers earn points for delivered items, use them for a discount at checkout (paid by the marketplace, not the store),
/// get them back when the order is cancelled, lose earned points for refunded items, and both get a bonus when a friend they
/// invited receives a first order.
/// </summary>
public interface ILoyaltyService
{
    Task<int> BalanceAsync(string userId);
    /// <summary>The most points can do for items worth <paramref name="itemsAfterDiscounts"/> (after coupons), within the admin's limit.</summary>
    Task<PointsPlan> PlanAsync(int balance, decimal itemsAfterDiscounts);
    Task<string> ReferralCodeAsync(string userId);
    /// <summary>Links a new account to the friend whose invite code was used (ignored when the code is unknown or their own).</summary>
    Task AttachReferrerAsync(ApplicationUser newUser, string? code);
    Task<ServiceResult> AdjustAsync(string userId, int points, string note);
    /// <summary>Earns, gives back, takes back and pays invite bonuses (runs in the background every minute).</summary>
    Task SweepAsync(CancellationToken ct = default);
}

public class LoyaltyService(ApplicationDbContext db, IMarketplaceSettings settings, INotifier notifier, IStringLocalizer<SharedResource> L, ILogger<LoyaltyService> logger) : ILoyaltyService
{
    public const int MaxAdjust = 1_000_000;
    private const string CodeLetters = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";   // no 0/O or 1/I to avoid mix-ups

    public async Task<int> BalanceAsync(string userId) =>
        await db.PointsTransactions.Where(t => t.UserId == userId).SumAsync(t => (int?)t.Points) ?? 0;

    public async Task<PointsPlan> PlanAsync(int balance, decimal itemsAfterDiscounts)
    {
        var s = await settings.GetAsync();
        return Plan(s, balance, itemsAfterDiscounts);
    }

    public static PointsPlan Plan(MarketplaceSetting s, int balance, decimal itemsAfterDiscounts)
    {
        if (!s.LoyaltyEnabled || balance <= 0 || itemsAfterDiscounts <= 0 || s.PointsForOneDollar <= 0) return new(0, 0);
        var cap = Math.Floor(itemsAfterDiscounts * Math.Clamp(s.MaxRedeemPercent, 1, 100)) / 100m;     // whole cents
        var worth = Math.Floor(balance * 100m / s.PointsForOneDollar) / 100m;
        var dollars = Math.Min(cap, worth);
        if (dollars < 0.01m) return new(0, 0);
        var points = (int)Math.Ceiling(dollars * s.PointsForOneDollar);
        return new(Math.Min(points, balance), dollars);
    }

    /// <summary>Spreads an amount over lines by their size; the last line takes the cents left over.</summary>
    public static decimal[] Spread(decimal amount, IReadOnlyList<decimal> bases)
    {
        var result = new decimal[bases.Count];
        var total = bases.Sum();
        if (total <= 0 || amount <= 0) return result;
        var left = amount;
        for (var i = 0; i < bases.Count; i++)
        {
            var share = i == bases.Count - 1 ? left : Math.Min(left, Math.Round(amount * bases[i] / total, 2, MidpointRounding.ToZero));
            result[i] = share;
            left -= share;
        }
        return result;
    }

    public static int[] Spread(int points, IReadOnlyList<decimal> bases)
    {
        var result = new int[bases.Count];
        var total = bases.Sum();
        if (total <= 0 || points <= 0) return result;
        var left = points;
        for (var i = 0; i < bases.Count; i++)
        {
            var share = i == bases.Count - 1 ? left : Math.Min(left, (int)Math.Floor(points * bases[i] / total));
            result[i] = share;
            left -= share;
        }
        return result;
    }

    public async Task<string> ReferralCodeAsync(string userId)
    {
        var user = await db.Users.FirstAsync(u => u.Id == userId);
        if (!string.IsNullOrEmpty(user.ReferralCode)) return user.ReferralCode;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var code = new string(Enumerable.Range(0, 8).Select(_ => CodeLetters[RandomNumberGenerator.GetInt32(CodeLetters.Length)]).ToArray());
            if (await db.Users.AnyAsync(u => u.ReferralCode == code)) continue;
            user.ReferralCode = code;
            try { await db.SaveChangesAsync(); return code; }
            catch (DbUpdateException) { user.ReferralCode = null; }   // taken at the same moment: try another
        }
        throw new InvalidOperationException("Could not make an invite code.");
    }

    public async Task AttachReferrerAsync(ApplicationUser newUser, string? code)
    {
        code = code?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(code) || code.Length > 12 || newUser.ReferredById is not null) return;
        var inviter = await db.Users.AsNoTracking().Where(u => u.ReferralCode == code).Select(u => u.Id).FirstOrDefaultAsync();
        if (inviter is null || inviter == newUser.Id) return;
        var tracked = await db.Users.FirstAsync(u => u.Id == newUser.Id);
        tracked.ReferredById = inviter;
        await db.SaveChangesAsync();
    }

    public async Task<ServiceResult> AdjustAsync(string userId, int points, string note)
    {
        if (points == 0 || Math.Abs(points) > MaxAdjust) return ServiceResult.Fail(L["Enter a number of points, e.g. 200 or -50."]);
        note = note?.Trim() ?? "";
        if (note.Length is 0 or > 200) return ServiceResult.Fail(L["Please write a short reason (up to 200 characters)."]);
        if (!await db.Users.AnyAsync(u => u.Id == userId)) return ServiceResult.Fail(L["User not found."]);
        if (points < 0 && await BalanceAsync(userId) + points < 0) return ServiceResult.Fail(L["The balance can't go below zero."]);
        db.PointsTransactions.Add(new PointsTransaction { UserId = userId, Points = points, Reason = PointsReason.AdminAdjust, Note = note });
        await db.SaveChangesAsync();
        return ServiceResult.Ok();
    }

    public async Task SweepAsync(CancellationToken ct = default)
    {
        var s = await settings.GetAsync();

        // 1. Spent points come back when their line (or the whole order) is cancelled.
        var cancelled = await db.OrderItems.Include(i => i.Order)
            .Where(i => i.PointsUsed > 0 && !i.PointsSettled && (i.FulfilmentStatus == FulfilmentStatus.Cancelled || i.Order!.Status == OrderStatus.Cancelled))
            .Take(500).ToListAsync(ct);
        foreach (var i in cancelled)
        {
            db.PointsTransactions.Add(new PointsTransaction { UserId = i.Order!.BuyerId, Points = i.PointsUsed, Reason = PointsReason.Restored, OrderId = i.OrderId, OrderItemId = i.OrderItemId, Note = i.Order.OrderNumber });
            i.PointsSettled = true;
        }

        // 2. Delivered lines earn points (on what the buyer paid for the item, after discounts).
        var delivered = await db.OrderItems.Include(i => i.Order)
            .Where(i => !i.PointsSettled && i.FulfilmentStatus == FulfilmentStatus.Delivered && i.Order!.Status != OrderStatus.Cancelled)
            .Take(500).ToListAsync(ct);
        foreach (var i in delivered)
        {
            i.PointsSettled = true;
            if (!s.LoyaltyEnabled || s.PointsPerDollar <= 0) continue;
            var earned = (int)Math.Floor(Math.Max(0, i.NetTotal) * s.PointsPerDollar);
            if (earned <= 0) continue;
            i.PointsEarned = earned;
            db.PointsTransactions.Add(new PointsTransaction { UserId = i.Order!.BuyerId, Points = earned, Reason = PointsReason.Earned, OrderId = i.OrderId, OrderItemId = i.OrderItemId, Note = i.Order.OrderNumber });
        }
        await db.SaveChangesAsync(ct);

        // 3. Refunded returns take back the points those units earned.
        var refunds = await db.ReturnRequests.Include(r => r.OrderItem).ThenInclude(i => i!.Order)
            .Where(r => r.Status == ReturnStatus.Refunded && !r.PointsReversed && r.OrderItem!.PointsEarned > 0)
            .Take(500).ToListAsync(ct);
        foreach (var r in refunds)
        {
            var item = r.OrderItem!;
            var back = (int)Math.Round((decimal)item.PointsEarned * Math.Min(r.Quantity, item.Quantity) / Math.Max(1, item.Quantity), MidpointRounding.AwayFromZero);
            r.PointsReversed = true;
            if (back > 0)
                db.PointsTransactions.Add(new PointsTransaction { UserId = r.BuyerId, Points = -back, Reason = PointsReason.Reversed, OrderId = item.OrderId, OrderItemId = item.OrderItemId, Note = r.ReturnNumber });
        }
        await db.SaveChangesAsync(ct);

        // 4. Invite bonus: once the invited buyer has a delivered order big enough, both get the bonus (once).
        if (s.LoyaltyEnabled && s.ReferralBonusPoints > 0)
        {
            var min = s.ReferralMinOrder;
            var ready = await db.Users
                .Where(u => u.ReferredById != null && !u.ReferralRewarded && u.SellerStatus == SellerStatus.None && u.DriverStatus == DriverStatus.None &&
                            db.Orders.Any(o => o.BuyerId == u.Id && o.Status == OrderStatus.Delivered && o.TotalAmount >= min))
                .Take(200).ToListAsync(ct);
            foreach (var u in ready)
            {
                u.ReferralRewarded = true;
                db.PointsTransactions.Add(new PointsTransaction { UserId = u.Id, Points = s.ReferralBonusPoints, Reason = PointsReason.ReferralBonus, Note = "Joined with an invite" });
                db.PointsTransactions.Add(new PointsTransaction { UserId = u.ReferredById!, Points = s.ReferralBonusPoints, Reason = PointsReason.ReferralBonus, Note = u.FullName });
            }
            await db.SaveChangesAsync(ct);
            foreach (var u in ready)
            {
                try
                {
                    await notifier.ReferralBonusAsync(u.Id, s.ReferralBonusPoints, inviter: false);
                    await notifier.ReferralBonusAsync(u.ReferredById!, s.ReferralBonusPoints, inviter: true);
                }
                catch (Exception ex) { logger.LogWarning(ex, "Invite bonus e-mail failed"); }
            }
        }
    }
}

public class LoyaltySweepService(IServiceScopeFactory scopes, IConfiguration config, ILogger<LoyaltySweepService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Loyalty:IntervalSeconds (default 60) – how often points are earned / given back.
        var every = TimeSpan.FromSeconds(Math.Clamp(config.GetValue("Loyalty:IntervalSeconds", 60), 2, 3600));
        await Task.Delay(TimeSpan.FromSeconds(Math.Min(10, every.TotalSeconds)), stoppingToken);
        using var timer = new PeriodicTimer(every);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<ILoyaltyService>().SweepAsync(stoppingToken);
                await scope.ServiceProvider.GetRequiredService<IReferralRewardService>().SweepAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Loyalty points sweep failed");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
