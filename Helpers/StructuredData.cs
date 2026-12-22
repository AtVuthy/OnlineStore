using System.Globalization;
using System.Text.Json;
using OnlineStore.Models;

namespace OnlineStore.Helpers;

/// <summary>JSON-LD for search engines (schema.org): lets Google show price, stock and stars next to a product.</summary>
public static class StructuredData
{
    /// <summary>Paths that only make sense for a signed-in person: search engines are told not to index them.</summary>
    public static readonly string[] PrivatePaths =
    [
        "/Admin", "/Seller", "/Driver", "/Account", "/Cart", "/Checkout", "/Pay", "/Orders", "/Wishlist", "/Messages",
        "/Returns", "/Addresses", "/Points", "/Reports", "/StockAlerts", "/Follows", "/Games", "/Phone", "/TwoFactor",
        "/Language", "/Dev", "/telegram", "/hubs", "/Unsubscribe"
    ];

    public static bool IsPrivatePath(PathString path) =>
        PrivatePaths.Any(p => path.StartsWithSegments(p, StringComparison.OrdinalIgnoreCase));

    /// <summary>The address search engines should use for a product page (no query string, no tracking parameters).</summary>
    public static string ProductUrl(string baseUrl, int productId) => $"{baseUrl.TrimEnd('/')}/Products/Details/{productId}";

    /// <summary>schema.org <c>Product</c> with price, stock and (when there are reviews) the star rating.</summary>
    public static string ProductJson(Product p, string baseUrl)
    {
        string Abs(string u) => u.StartsWith("http://") || u.StartsWith("https://") ? u : baseUrl.TrimEnd('/') + (u.StartsWith('/') ? u : "/" + u);
        var price = p.Variants.Count > 0 ? p.Variants.Min(v => v.Price ?? p.CurrentPrice) : p.CurrentPrice;
        var images = new[] { p.ImageUrl }.Concat(p.Images.Select(i => i.Url)).Where(u => !string.IsNullOrWhiteSpace(u)).Select(u => Abs(u!)).Distinct().ToList();
        var offer = new Dictionary<string, object?>
        {
            ["@type"] = "Offer",
            ["url"] = ProductUrl(baseUrl, p.ProductId),
            ["price"] = price.ToString("0.00", CultureInfo.InvariantCulture),
            ["priceCurrency"] = "USD",
            ["availability"] = p.Stock <= 0 ? "https://schema.org/OutOfStock" : p.IsPreOrder ? "https://schema.org/PreOrder" : "https://schema.org/InStock",
            ["itemCondition"] = "https://schema.org/NewCondition"
        };
        if (p.OnSale && p.SaleEndsAtUtc is { } ends) offer["priceValidUntil"] = ends.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        var data = new Dictionary<string, object?>
        {
            ["@context"] = "https://schema.org",
            ["@type"] = "Product",
            ["name"] = p.ProductName,
            ["sku"] = p.ProductId.ToString(CultureInfo.InvariantCulture),
            ["url"] = ProductUrl(baseUrl, p.ProductId),
            ["offers"] = offer
        };
        if (images.Count > 0) data["image"] = images;
        if (!string.IsNullOrWhiteSpace(p.Description)) data["description"] = p.Description.Trim().Length > 500 ? p.Description.Trim()[..500] : p.Description.Trim();
        if (!string.IsNullOrWhiteSpace(p.Seller?.StoreName)) data["brand"] = new Dictionary<string, object?> { ["@type"] = "Brand", ["name"] = p.Seller!.StoreName };
        if (p.RatingCount > 0)
            data["aggregateRating"] = new Dictionary<string, object?>
            {
                ["@type"] = "AggregateRating",
                ["ratingValue"] = p.RatingAverage.ToString("0.0", CultureInfo.InvariantCulture),
                ["reviewCount"] = p.RatingCount
            };
        return JsonSerializer.Serialize(data);   // the default encoder writes < > & as \u003C etc., so it is safe inside <script>
    }

    /// <summary>schema.org <c>WebSite</c> with a search box action (home page).</summary>
    public static string WebSiteJson(string storeName, string baseUrl) => JsonSerializer.Serialize(new Dictionary<string, object?>
    {
        ["@context"] = "https://schema.org",
        ["@type"] = "WebSite",
        ["name"] = storeName,
        ["url"] = baseUrl.TrimEnd('/') + "/",
        ["potentialAction"] = new Dictionary<string, object?>
        {
            ["@type"] = "SearchAction",
            ["target"] = baseUrl.TrimEnd('/') + "/Products?q={search_term_string}",
            ["query-input"] = "required name=search_term_string"
        }
    });
}
