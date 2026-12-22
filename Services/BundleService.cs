using Microsoft.EntityFrameworkCore;
using OnlineStore.Data;
using OnlineStore.Models;
using OnlineStore.Models.ViewModels;

namespace OnlineStore.Services;

public record BundleRule(int BundleId, string Name, decimal Price, IReadOnlyList<(int ProductId, int Quantity)> Parts);

/// <summary>A cart line as the bundle maths sees it. ProductId 0 = this line can't be part of a bundle (it has options or a problem).</summary>
public record BundleLine(int ProductId, decimal UnitPrice, int Quantity);

public record AppliedBundle(int BundleId, string Name, int Sets, decimal Amount);

public class BundleResult
{
    public required decimal[] PerLine { get; init; }
    public required string?[] NameOfLine { get; init; }
    public required List<AppliedBundle> Applied { get; init; }
    public decimal Total => Applied.Sum(a => a.Amount);
    public static BundleResult None(int lines) => new() { PerLine = new decimal[lines], NameOfLine = new string?[lines], Applied = [] };
}

/// <summary>
/// The "buy together" discount. Each unit is used by at most one bundle; the bundle that saves the most goes first.
/// A bundle gives its discount only when the price of one set is really lower than buying the items one by one at today's prices.
/// </summary>
public static class BundleMath
{
    public static BundleResult Apply(IReadOnlyList<BundleRule> rules, IReadOnlyList<BundleLine> lines)
    {
        var result = BundleResult.None(lines.Count);
        if (rules.Count == 0 || lines.Count == 0) return result;
        var left = lines.Select(l => Math.Max(0, l.Quantity)).ToArray();

        decimal UnitOf(int productId) => lines.FirstOrDefault(l => l.ProductId == productId && l.ProductId != 0)?.UnitPrice ?? 0;
        decimal OneSet(BundleRule r) => r.Parts.Sum(p => UnitOf(p.ProductId) * p.Quantity) - r.Price;

        foreach (var rule in rules.OrderByDescending(OneSet).ThenBy(r => r.BundleId))
        {
            if (rule.Parts.Count == 0 || rule.Parts.Select(p => p.ProductId).Distinct().Count() != rule.Parts.Count) continue;
            var sets = rule.Parts.Min(p => Available(p.ProductId) / Math.Max(1, p.Quantity));
            if (sets < 1) continue;

            var take = new int[lines.Count];
            decimal value = 0;
            foreach (var (productId, qty) in rule.Parts)
            {
                var need = sets * qty;
                for (var i = 0; i < lines.Count && need > 0; i++)
                {
                    if (lines[i].ProductId != productId) continue;
                    var t = Math.Min(left[i] - take[i], need);
                    take[i] += t; need -= t; value += t * lines[i].UnitPrice;
                }
            }
            var amount = value - sets * rule.Price;
            if (amount <= 0) continue;

            var used = Enumerable.Range(0, lines.Count).Where(i => take[i] > 0).ToList();
            var shares = LoyaltyService.Spread(amount, used.Select(i => take[i] * lines[i].UnitPrice).ToList());
            for (var k = 0; k < used.Count; k++)
            {
                left[used[k]] -= take[used[k]];
                result.PerLine[used[k]] += shares[k];
                result.NameOfLine[used[k]] ??= rule.Name;
            }
            result.Applied.Add(new AppliedBundle(rule.BundleId, rule.Name, sets, amount));
        }
        return result;

        int Available(int productId) => productId == 0 ? 0 : lines.Select((l, i) => (l, i)).Where(x => x.l.ProductId == productId).Sum(x => left[x.i]);
    }

    /// <summary>The active bundles of the stores in this cart, then the discount for these lines.</summary>
    public static async Task<BundleResult> QuoteAsync(ApplicationDbContext db, IReadOnlyList<BundleLine> lines)
    {
        var productIds = lines.Select(l => l.ProductId).Where(id => id != 0).Distinct().ToList();
        if (productIds.Count == 0) return BundleResult.None(lines.Count);
        var bundles = await db.Bundles.AsNoTracking().Include(b => b.Items)
            .Where(b => b.IsActive && b.Items.Any(i => productIds.Contains(i.ProductId))).ToListAsync();
        var rules = bundles.Select(b => new BundleRule(b.BundleId, b.Name, b.Price, b.Items.Select(i => (i.ProductId, i.Quantity)).ToList())).ToList();
        return Apply(rules, lines);
    }
}

/// <summary>The bundles a buyer can be offered on a product page: every item can be bought now and the set really is cheaper.</summary>
public static class BundleOffers
{
    public static async Task<List<BundleOffer>> ForProductAsync(ApplicationDbContext db, Product product)
    {
        var bundles = await db.Bundles.AsNoTracking().Where(b => b.IsActive && b.Items.Any(i => i.ProductId == product.ProductId))
            .Include(b => b.Items).ThenInclude(i => i.Product!).ThenInclude(p => p.Variants)
            .Include(b => b.Seller).OrderBy(b => b.Price).Take(3).ToListAsync();
        var offers = new List<BundleOffer>();
        foreach (var b in bundles)
        {
            if (b.Seller?.SellerStatus != SellerStatus.Approved || b.Seller.ClosedUntilToday is not null) continue;
            var parts = b.Items.Select(i => (Product: i.Product!, i.Quantity)).ToList();
            if (parts.Any(p => !p.Product.IsActive || p.Product.HiddenByAdmin || p.Product.Approval != ProductApproval.Approved
                               || p.Product.Variants.Count > 0 || p.Product.Stock < p.Quantity || p.Product.SellerId != b.SellerId)) continue;
            var offer = new BundleOffer { Bundle = b, Parts = parts };
            if (offer.Savings > 0) offers.Add(offer);
        }
        return offers;
    }
}
