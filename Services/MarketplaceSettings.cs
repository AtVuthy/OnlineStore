using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using OnlineStore.Data;
using OnlineStore.Models;

namespace OnlineStore.Services;

/// <summary>Reads and saves the admin's marketplace rules (Admin → Settings). Cached for a minute; saving clears the cache.</summary>
public interface IMarketplaceSettings
{
    Task<MarketplaceSetting> GetAsync();
    Task SaveAsync(Action<MarketplaceSetting> change);
    /// <summary>The photo limit for one store: its own limit, or the marketplace one.</summary>
    Task<int> PhotoLimitAsync(string sellerId);
}

public class MarketplaceSettings(ApplicationDbContext db, IMemoryCache cache) : IMarketplaceSettings
{
    private const string Key = "marketplace-settings";

    public async Task<MarketplaceSetting> GetAsync()
    {
        if (cache.TryGetValue(Key, out MarketplaceSetting? s) && s is not null) return s;
        s = await db.MarketplaceSettings.AsNoTracking().FirstOrDefaultAsync(x => x.Id == 1) ?? new MarketplaceSetting();
        cache.Set(Key, s, TimeSpan.FromMinutes(1));
        return s;
    }

    public async Task SaveAsync(Action<MarketplaceSetting> change)
    {
        var s = await db.MarketplaceSettings.FirstOrDefaultAsync(x => x.Id == 1);
        if (s is null) { s = new MarketplaceSetting(); db.MarketplaceSettings.Add(s); }
        change(s);
        s.MaxProductPhotos = Math.Clamp(s.MaxProductPhotos, 1, MarketplaceSetting.PhotoLimitMax);
        s.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync();
        cache.Remove(Key);
    }

    public async Task<int> PhotoLimitAsync(string sellerId)
    {
        var own = await db.Users.Where(u => u.Id == sellerId).Select(u => u.MaxProductPhotos).FirstOrDefaultAsync();
        return Math.Clamp(own ?? (await GetAsync()).MaxProductPhotos, 1, MarketplaceSetting.PhotoLimitMax);
    }
}

/// <summary>Which payment methods a store takes: what the admin allows, minus what the seller switched off.</summary>
public static class StorePayments
{
    public static readonly PaymentMethod[] All = [PaymentMethod.Khqr, PaymentMethod.Card, PaymentMethod.CashOnDelivery, PaymentMethod.BankTransfer];

    public static HashSet<PaymentMethod> Parse(string? list) =>
        (list ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => Enum.TryParse<PaymentMethod>(x, out var m) ? (PaymentMethod?)m : null)
            .Where(m => m is not null).Select(m => m!.Value).ToHashSet();

    public static string? Join(IEnumerable<PaymentMethod> methods)
    {
        var list = All.Where(methods.Contains).ToList();
        return list.Count == 0 ? "" : string.Join(",", list);
    }

    /// <summary>What the admin allows (null = everything).</summary>
    public static HashSet<PaymentMethod> Allowed(ApplicationUser store) =>
        store.AllowedPaymentMethods is null ? All.ToHashSet() : Parse(store.AllowedPaymentMethods);

    /// <summary>What buyers can use for this store.</summary>
    public static HashSet<PaymentMethod> Enabled(ApplicationUser store) => Enabled(store.AllowedPaymentMethods, store.DisabledPaymentMethods);

    public static HashSet<PaymentMethod> Enabled(string? allowed, string? disabled)
    {
        var set = allowed is null ? All.ToHashSet() : Parse(allowed);
        set.ExceptWith(Parse(disabled));
        return set;
    }

    /// <summary>Methods every one of these stores takes (an order is paid once, for all its stores).</summary>
    public static async Task<HashSet<PaymentMethod>> CommonAsync(ApplicationDbContext db, IEnumerable<string> sellerIds)
    {
        var ids = sellerIds.Distinct().ToList();
        var stores = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id))
            .Select(u => new { u.AllowedPaymentMethods, u.DisabledPaymentMethods }).ToListAsync();
        var set = All.ToHashSet();
        foreach (var s in stores) set.IntersectWith(Enabled(s.AllowedPaymentMethods, s.DisabledPaymentMethods));
        return set;
    }
}
