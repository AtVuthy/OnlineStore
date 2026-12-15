using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OnlineStore.Data;
using OnlineStore.Models;

namespace OnlineStore.Services;

/// <summary>Delivery for one seller's part of a cart or order.</summary>
public record SellerDelivery(string SellerId, string? StoreName, decimal Subtotal, decimal Fee, bool NoDelivery, decimal? FreeOver, bool UsesMarketplaceFees)
{
    /// <summary>How much more to buy from this seller for free delivery (null = not applicable).</summary>
    public decimal? MoreForFree => FreeOver is { } f && Fee > 0 && Subtotal < f ? f - Subtotal : null;
}

public interface IDeliveryService
{
    /// <summary>The marketplace default prices (created from appsettings the first time).</summary>
    Task<DeliveryProfile> MarketplaceAsync();
    /// <summary>The seller's own profile, or null when they use the marketplace prices.</summary>
    Task<DeliveryProfile?> SellerProfileAsync(string sellerId);
    /// <summary>Fee per seller for a province. Each seller ships separately, so each charges its own fee.</summary>
    Task<List<SellerDelivery>> QuoteAsync(string? province, IEnumerable<(string SellerId, string? StoreName, decimal Subtotal)> sellers);
}

public class DeliveryService(ApplicationDbContext db, IOptions<StoreSettings> store) : IDeliveryService
{
    public async Task<DeliveryProfile> MarketplaceAsync()
    {
        var p = await db.DeliveryProfiles.Include(x => x.Rates).FirstOrDefaultAsync(x => x.SellerId == null);
        if (p is not null) return p;
        // First run: other provinces $3.00, Phnom Penh at the old flat fee, free over the old threshold.
        p = new DeliveryProfile
        {
            DefaultFee = 3.00m,
            FreeOver = store.Value.FreeDeliveryThreshold > 0 ? store.Value.FreeDeliveryThreshold : null,
            Rates = [new DeliveryRate { Province = Provinces.PhnomPenh, Fee = store.Value.DeliveryFee }]
        };
        db.DeliveryProfiles.Add(p);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException)
        {
            db.Entry(p).State = EntityState.Detached;
            p = await db.DeliveryProfiles.Include(x => x.Rates).FirstAsync(x => x.SellerId == null);
        }
        return p;
    }

    public Task<DeliveryProfile?> SellerProfileAsync(string sellerId) =>
        db.DeliveryProfiles.Include(x => x.Rates).FirstOrDefaultAsync(x => x.SellerId == sellerId);

    public async Task<List<SellerDelivery>> QuoteAsync(string? province, IEnumerable<(string SellerId, string? StoreName, decimal Subtotal)> sellers)
    {
        var list = sellers.ToList();
        if (list.Count == 0) return [];
        var ids = list.Select(s => s.SellerId).Distinct().ToList();
        var own = await db.DeliveryProfiles.AsNoTracking().Include(x => x.Rates).Where(x => x.SellerId != null && ids.Contains(x.SellerId))
            .ToDictionaryAsync(x => x.SellerId!);
        var market = own.Count == ids.Count ? null : await MarketplaceAsync();
        return list.Select(s =>
        {
            var profile = own.GetValueOrDefault(s.SellerId) ?? market!;
            var (fee, no) = Compute(profile, province, s.Subtotal);
            return new SellerDelivery(s.SellerId, s.StoreName, s.Subtotal, fee, no, profile.FreeOver, profile.SellerId is null);
        }).ToList();
    }

    /// <summary>Price for one seller: the province's own price or the default; free over the threshold.</summary>
    public static (decimal Fee, bool NoDelivery) Compute(DeliveryProfile p, string? province, decimal subtotal)
    {
        if (subtotal <= 0) return (0, false);
        var rate = province is null ? null : p.Rates.FirstOrDefault(r => r.Province == province);
        if (rate?.NoDelivery == true) return (0, true);
        if (p.FreeOver is { } free && subtotal >= free) return (0, false);
        return (rate?.Fee ?? p.DefaultFee, false);
    }

    /// <summary>Spreads a seller's fee over their lines by value; the last line takes the rounding.</summary>
    public static void Allocate(IReadOnlyList<OrderItem> lines, decimal fee) => Spread(lines, fee, (l, s) => l.SetDeliveryShare(s));

    /// <summary>The seller's usual price for a province, ignoring free delivery (what a marketplace driver is paid at least).</summary>
    public static decimal NormalFee(DeliveryProfile p, string province) =>
        p.Rates.FirstOrDefault(r => r.Province == province && !r.NoDelivery)?.Fee ?? p.DefaultFee;

    /// <summary>Spreads an amount over lines by value; the last line takes the rounding.</summary>
    public static void Spread(IReadOnlyList<OrderItem> lines, decimal fee, Action<OrderItem, decimal> set)
    {
        var total = lines.Sum(l => l.LineTotal);
        var left = fee;
        for (var k = 0; k < lines.Count; k++)
        {
            var share = k == lines.Count - 1 || total == 0 ? left : Math.Round(fee * lines[k].LineTotal / total, 2, MidpointRounding.AwayFromZero);
            share = Math.Min(share, left);
            set(lines[k], share);
            left -= share;
        }
    }
}
