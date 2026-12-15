using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using OnlineStore.Data;
using OnlineStore.Helpers;
using OnlineStore.Localization;
using OnlineStore.Models;

namespace OnlineStore.Services;

/// <summary>A line the coupon may apply to.</summary>
public record CouponLine(int ProductId, string SellerId, decimal LineTotal);

/// <summary>Result of checking a coupon: total discount and its share per line (same order as the input lines).</summary>
public record CouponQuote(Coupon? Coupon, decimal Discount, decimal[] PerLine, string? Error)
{
    public bool IsValid => Coupon is not null && Error is null;
    public bool SellerFunded => Coupon?.SellerId is not null;
}

/// <summary>A coupon that applies to the cart: Box = the store it belongs to (null = marketplace).</summary>
public record AppliedCoupon(Coupon Coupon, string? Box, decimal Amount);

/// <summary>All coupons of a cart together: per line the store-coupon and marketplace-coupon discount, plus problems per box.</summary>
public record CartCouponQuote(decimal[] Store, decimal[] Platform, List<AppliedCoupon> Applied, Dictionary<string, (string Code, string Error)> Errors)
{
    public decimal Total => Store.Sum() + Platform.Sum();
    public static string Key(string? box) => box ?? "";
}

public interface ICouponService
{
    Task<CouponQuote> QuoteAsync(string? code, string buyerId, IReadOnlyList<CouponLine> lines);

    /// <summary>
    /// One coupon per store (only for that store's items, paid by the store) plus one marketplace coupon
    /// (worked out on what is left after the store coupons, paid by the marketplace).
    /// </summary>
    Task<CartCouponQuote> QuoteAllAsync(string buyerId, IReadOnlyList<(string? Box, string Code)> codes, IReadOnlyList<CouponLine> lines);

    /// <summary>The coupon behind a code (any state), to know which box it belongs to.</summary>
    Task<Coupon?> FindAsync(string? code);
}

public class CouponService(ApplicationDbContext db, IStringLocalizer<SharedResource> L) : ICouponService
{
    public async Task<CouponQuote> QuoteAsync(string? code, string buyerId, IReadOnlyList<CouponLine> lines)
    {
        var none = new decimal[lines.Count];
        if (string.IsNullOrWhiteSpace(code)) return new(null, 0, none, null);
        var normalized = code.Trim().ToUpperInvariant();
        var c = await db.Coupons.AsNoTracking().Include(x => x.Seller).FirstOrDefaultAsync(x => x.Code == normalized);
        CouponQuote Fail(string error) => new(c, 0, none, error);

        if (c is null || !c.IsActive) return Fail(L["This coupon code is not valid."]);
        if (c.OnlyForUserId is not null && c.OnlyForUserId != buyerId) return Fail(L["This coupon code is not valid."]);
        var now = DateTime.UtcNow;
        if (c.StartsAtUtc > now) return Fail(L["This coupon is not valid yet."]);
        if (c.EndsAtUtc <= now) return Fail(L["This coupon has expired."]);
        if (c.SellerId is not null && c.Seller?.SellerStatus != SellerStatus.Approved) return Fail(L["This coupon code is not valid."]);

        var used = db.OrderCoupons.Where(oc => oc.CouponId == c.CouponId && oc.Order!.Status != OrderStatus.Cancelled);
        if (c.UsageLimit is { } limit && await used.CountAsync() >= limit) return Fail(L["This coupon has been fully used."]);
        if (await used.CountAsync(oc => oc.Order!.BuyerId == buyerId) >= c.PerBuyerLimit) return Fail(L["You have already used this coupon."]);

        // A seller's coupon only covers that seller's products.
        var eligible = lines.Select((l, i) => (l, i)).Where(x => c.SellerId is null || x.l.SellerId == c.SellerId).ToList();
        if (eligible.Count == 0) return Fail(L["This coupon is only for products from {0}.", c.Seller?.StoreName ?? ""]);
        var eligibleTotal = eligible.Sum(x => x.l.LineTotal);
        if (eligibleTotal < c.MinSubtotal)
            return Fail(c.SellerId is null
                ? L["Spend at least {0} to use this coupon.", c.MinSubtotal.Money()]
                : L["Spend at least {0} at {1} to use this coupon.", c.MinSubtotal.Money(), c.Seller?.StoreName ?? ""]);

        var discount = c.Type == CouponType.Percent
            ? Math.Round(eligibleTotal * c.Value / 100m, 2, MidpointRounding.AwayFromZero)
            : c.Value;
        if (c.MaxDiscount is { } max && discount > max) discount = max;
        discount = Math.Min(discount, eligibleTotal);

        // Share the discount over the eligible lines in proportion to their value; the last line takes the rounding.
        var perLine = new decimal[lines.Count];
        var left = discount;
        for (var k = 0; k < eligible.Count; k++)
        {
            var (l, i) = eligible[k];
            var share = k == eligible.Count - 1 ? left : Math.Round(discount * l.LineTotal / eligibleTotal, 2, MidpointRounding.AwayFromZero);
            share = Math.Min(share, Math.Min(left, l.LineTotal));
            perLine[i] = share;
            left -= share;
        }
        return new(c, discount, perLine, null);
    }

    public Task<Coupon?> FindAsync(string? code) => string.IsNullOrWhiteSpace(code)
        ? Task.FromResult<Coupon?>(null)
        : db.Coupons.AsNoTracking().Include(x => x.Seller).FirstOrDefaultAsync(x => x.Code == code.Trim().ToUpperInvariant());

    public async Task<CartCouponQuote> QuoteAllAsync(string buyerId, IReadOnlyList<(string? Box, string Code)> codes, IReadOnlyList<CouponLine> lines)
    {
        var store = new decimal[lines.Count];
        var platform = new decimal[lines.Count];
        var applied = new List<AppliedCoupon>();
        var errors = new Dictionary<string, (string, string)>();

        // 1) Store coupons, each on its own store's items.
        foreach (var (box, code) in codes.Where(c => c.Box is not null))
        {
            var coupon = await FindAsync(code);
            if (coupon is not null && coupon.SellerId != box)
            {
                errors[CartCouponQuote.Key(box)] = (code, L["This code is not a coupon of this store."]);
                continue;
            }
            if (!lines.Any(l => l.SellerId == box)) continue; // the store's items left the cart
            var q = await QuoteAsync(code, buyerId, lines);
            if (!q.IsValid) { errors[CartCouponQuote.Key(box)] = (code, q.Error ?? L["This coupon code is not valid."]); continue; }
            for (var i = 0; i < lines.Count; i++) store[i] += q.PerLine[i];
            applied.Add(new AppliedCoupon(q.Coupon!, box, q.Discount));
        }

        // 2) The marketplace coupon on what is left.
        if (codes.FirstOrDefault(c => c.Box is null) is { Code: not null } m)
        {
            var coupon = await FindAsync(m.Code);
            if (coupon?.SellerId is not null)
                errors[""] = (m.Code, L["This is a store coupon."]);
            else
            {
                var rest = lines.Select((l, i) => l with { LineTotal = l.LineTotal - store[i] }).ToList();
                var q = await QuoteAsync(m.Code, buyerId, rest);
                if (!q.IsValid) errors[""] = (m.Code, q.Error ?? L["This coupon code is not valid."]);
                else
                {
                    for (var i = 0; i < lines.Count; i++) platform[i] = q.PerLine[i];
                    applied.Add(new AppliedCoupon(q.Coupon!, null, q.Discount));
                }
            }
        }
        return new CartCouponQuote(store, platform, applied, errors);
    }
}
