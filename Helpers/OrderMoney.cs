using Microsoft.Extensions.Localization;
using OnlineStore.Models;

namespace OnlineStore.Helpers;

/// <summary>A discount line on an order: a marketplace coupon, a store coupon, or a seller's own discount.</summary>
public record DiscountRow(string Kind, string? Code, string? Store, string? Reason, decimal Amount);

public static class OrderMoney
{
    /// <summary>
    /// Discount lines worked out from the live order lines (so cancelled items no longer count).
    /// Needs Items (+Seller), Coupons and SellerDiscounts loaded.
    /// </summary>
    public static List<DiscountRow> Discounts(Order o)
    {
        var live = o.Items.Where(i => i.FulfilmentStatus != FulfilmentStatus.Cancelled).ToList();
        string? Store(string? sellerId) => o.Items.FirstOrDefault(i => i.SellerId == sellerId)?.Seller?.StoreName;
        var rows = new List<DiscountRow>();
        // Points are part of the marketplace discount on each line; show them as their own row.
        var points = live.Sum(i => i.PointsDiscount);
        foreach (var c in o.Coupons.OrderBy(c => c.SellerId is null ? 1 : 0))
        {
            var amount = c.SellerId is null ? live.Sum(i => i.PlatformDiscount) - points : live.Where(i => i.SellerId == c.SellerId).Sum(i => i.StoreDiscount - i.BundleDiscount);
            if (amount > 0) rows.Add(new DiscountRow(c.SellerId is null ? "marketplace" : "store", c.Code, Store(c.SellerId), null, amount));
        }
        if (points > 0) rows.Add(new DiscountRow("points", null, null, null, points));
        // "Buy together" bundles: the seller's discount, inside the store discount of the lines.
        foreach (var g in live.Where(i => i.BundleDiscount > 0).GroupBy(i => (i.SellerId, Name: i.BundleName ?? "")))
            rows.Add(new DiscountRow("bundle", g.Key.Name, Store(g.Key.SellerId), null, g.Sum(i => i.BundleDiscount)));
        foreach (var d in o.SellerDiscounts)
        {
            var amount = live.Where(i => i.SellerId == d.SellerId).Sum(i => i.ManualDiscount);
            if (amount > 0) rows.Add(new DiscountRow("seller", null, Store(d.SellerId), d.Reason, amount));
        }
        // Orders from before stacked coupons may have a discount without a coupon row.
        var shown = rows.Sum(r => r.Amount);
        if (o.DiscountAmount - shown > 0.009m) rows.Add(new DiscountRow("other", null, null, null, o.DiscountAmount - shown));
        return rows;
    }

    public static string Label(DiscountRow d, IStringLocalizer L) => d.Kind switch
    {
        "points" => L["Loyalty points"],
        "bundle" => L["Bundle {0}", d.Code ?? ""],
        "marketplace" => L["Coupon {0}", d.Code ?? ""],
        "store" => L["{0} coupon {1}", d.Store ?? "", d.Code ?? ""],
        "seller" => L["Discount from {0}", d.Store ?? ""],
        _ => L["Discount"]
    };
}
