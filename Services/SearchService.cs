using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using OnlineStore.Data;
using OnlineStore.Models;

namespace OnlineStore.Services;

public record SuggestProduct(int Id, string Name, string? Image, decimal Price, decimal? OldPrice, string? Store);
public record SuggestStore(string Id, string Name);
public record SuggestCategory(int Id, string Name);
public record SuggestResult(List<SuggestProduct> Products, List<SuggestStore> Stores, List<SuggestCategory> Categories, string? DidYouMean);

/// <summary>
/// Better search: every word must match (name, description, store or category, in any order),
/// suggestions while typing, "did you mean" for typos, and "customers also bought" on product pages.
/// </summary>
public interface ISearchService
{
    /// <summary>Keeps products that contain every word of the search.</summary>
    IQueryable<Product> Match(IQueryable<Product> query, string term);
    /// <summary>A corrected search when some words look like typos of words in the catalogue (null when nothing to fix).</summary>
    Task<string?> DidYouMeanAsync(string term);
    Task<SuggestResult> SuggestAsync(string term);
    /// <summary>Products bought in the same orders as this one (most often first); same-category products fill up.</summary>
    Task<List<Product>> AlsoBoughtAsync(Product product, int take = 4);
}

public partial class SearchService(ApplicationDbContext db, IMemoryCache cache) : ISearchService
{
    public const int MaxWords = 6;
    private const string VocabularyKey = "search-vocabulary";

    [GeneratedRegex(@"[\p{L}\p{M}\p{N}]+")]
    private static partial Regex WordRegex();

    /// <summary>The longest word searched for. A longer one cannot be in any name, and a very long one used to make SQL Server fail ("string or binary data would be truncated", a 500 error that anyone could trigger).</summary>
    public const int MaxWordLength = 50;

    public static List<string> Words(string term) =>
        WordRegex().Matches(term).Select(m => m.Value.Length > MaxWordLength ? m.Value[..MaxWordLength] : m.Value)
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxWords).ToList();

    public IQueryable<Product> Match(IQueryable<Product> query, string term)
    {
        var words = Words(term);
        if (words.Count == 0) return query;
        foreach (var w in words)
        {
            var word = w;   // each word narrows the results (AND)
            query = query.Where(p => p.ProductName.Contains(word) ||
                                     (p.Description != null && p.Description.Contains(word)) ||
                                     (p.Seller!.StoreName != null && p.Seller.StoreName.Contains(word)) ||
                                     p.Category!.CategoryName.Contains(word));
        }
        return query;
    }

    /// <summary>Lower-case words of listed product names, store names and categories (refreshed every 10 minutes).</summary>
    private async Task<HashSet<string>> VocabularyAsync()
    {
        if (cache.TryGetValue(VocabularyKey, out HashSet<string>? words) && words is not null) return words;
        var names = await db.Products.AsNoTracking().Visible().Select(p => p.ProductName).Take(20000).ToListAsync();
        names.AddRange(await db.Categories.AsNoTracking().Select(c => c.CategoryName).ToListAsync());
        names.AddRange(await db.Users.AsNoTracking().Where(u => u.SellerStatus == SellerStatus.Approved && u.StoreName != null).Select(u => u.StoreName!).ToListAsync());
        words = names.SelectMany(n => WordRegex().Matches(n).Select(m => m.Value.ToLowerInvariant())).Where(w => w.Length >= 3).ToHashSet();
        cache.Set(VocabularyKey, words, TimeSpan.FromMinutes(10));
        return words;
    }

    public async Task<string?> DidYouMeanAsync(string term)
    {
        var words = Words(term);
        if (words.Count == 0) return null;
        var vocab = await VocabularyAsync();
        var changed = false;
        var fixedWords = new List<string>();
        foreach (var w in words)
        {
            var lower = w.ToLowerInvariant();
            if (lower.Length < 3 || vocab.Contains(lower) || vocab.Any(v => v.StartsWith(lower))) { fixedWords.Add(w); continue; }
            var allowed = lower.Length <= 4 ? 1 : 2;
            var best = vocab.Where(v => Math.Abs(v.Length - lower.Length) <= allowed)
                .Select(v => (Word: v, Distance: Distance(lower, v, allowed)))
                .Where(x => x.Distance <= allowed)
                .OrderBy(x => x.Distance).ThenBy(x => x.Word, StringComparer.Ordinal).FirstOrDefault();
            if (best.Word is null) { fixedWords.Add(w); continue; }
            fixedWords.Add(best.Word);
            changed = true;
        }
        return changed ? string.Join(' ', fixedWords) : null;
    }

    /// <summary>Edit distance (letters added, removed, changed or swapped), stopping early above <paramref name="max"/>.</summary>
    public static int Distance(string a, string b, int max = int.MaxValue)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            var rowMin = int.MaxValue;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                var v = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) v = Math.Min(v, d[i - 2, j - 2] + 1);
                d[i, j] = v;
                rowMin = Math.Min(rowMin, v);
            }
            if (rowMin > max) return rowMin;
        }
        return d[a.Length, b.Length];
    }

    public async Task<SuggestResult> SuggestAsync(string term)
    {
        term = term.Trim();
        if (term.Length < 2) return new([], [], [], null);
        var now = DateTime.UtcNow;
        var products = await Match(db.Products.AsNoTracking().Visible(), term)
            .OrderByDescending(p => p.ProductName.StartsWith(term)).ThenByDescending(p => p.Stock > 0).ThenByDescending(p => p.RatingCount)
            .Select(p => new { p.ProductId, p.ProductName, p.ImageUrl, p.Price, p.SalePrice, p.SaleEndsAtUtc, p.SaleStartsAtUtc, Store = p.Seller!.StoreName })
            .Take(6).ToListAsync();
        var stores = await db.Users.AsNoTracking()
            .Where(u => u.SellerStatus == SellerStatus.Approved && u.StoreName != null && u.StoreName.Contains(term))
            .OrderBy(u => u.StoreName).Select(u => new SuggestStore(u.Id, u.StoreName!)).Take(3).ToListAsync();
        var categories = await db.Categories.AsNoTracking().Where(c => c.CategoryName.Contains(term))
            .OrderBy(c => c.CategoryName).Select(c => new SuggestCategory(c.CategoryId, c.CategoryName)).Take(3).ToListAsync();
        var list = products.Select(p =>
        {
            var onSale = p.SalePrice is > 0 && p.SalePrice < p.Price && p.SaleEndsAtUtc > now && (p.SaleStartsAtUtc is null || p.SaleStartsAtUtc <= now);
            return new SuggestProduct(p.ProductId, p.ProductName, p.ImageUrl, onSale ? p.SalePrice!.Value : p.Price, onSale ? p.Price : null, p.Store);
        }).ToList();
        var didYouMean = list.Count == 0 && stores.Count == 0 && categories.Count == 0 ? await DidYouMeanAsync(term) : null;
        return new(list, stores, categories, didYouMean);
    }

    public async Task<List<Product>> AlsoBoughtAsync(Product product, int take = 4)
    {
        var id = product.ProductId;
        // Orders (not cancelled) that contain this product, most recent 500.
        var orderIds = db.OrderItems.Where(i => i.ProductId == id && i.FulfilmentStatus != FulfilmentStatus.Cancelled && i.Order!.Status != OrderStatus.Cancelled)
            .OrderByDescending(i => i.OrderId).Select(i => i.OrderId).Distinct().Take(500);
        var together = await db.OrderItems.AsNoTracking()
            .Where(i => orderIds.Contains(i.OrderId) && i.ProductId != id && i.FulfilmentStatus != FulfilmentStatus.Cancelled)
            .GroupBy(i => i.ProductId).Select(g => new { ProductId = g.Key, Orders = g.Select(i => i.OrderId).Distinct().Count() })
            .OrderByDescending(x => x.Orders).Take(20).ToListAsync();
        var ids = together.Select(x => x.ProductId).ToList();
        var found = await db.Products.AsNoTracking().Visible().Include(p => p.Seller)
            .Where(p => ids.Contains(p.ProductId) && p.Stock > 0).ToListAsync();
        return found.OrderBy(p => ids.IndexOf(p.ProductId)).Take(take).ToList();
    }
}
