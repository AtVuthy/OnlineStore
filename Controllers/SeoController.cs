using System.Text;
using System.Xml.Linq;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using OnlineStore.Data;
using OnlineStore.Helpers;
using OnlineStore.Services;

namespace OnlineStore.Controllers;

/// <summary>/robots.txt and /sitemap.xml: tell search engines what to read and what to leave alone.</summary>
[AllowAnonymous]
public class SeoController(ApplicationDbContext db, IOptions<StoreSettings> store, IMemoryCache cache) : Controller
{
    /// <summary>The sitemap standard allows 50,000 addresses in one file.</summary>
    public const int MaxUrls = 50_000;

    private string BaseUrl => !string.IsNullOrWhiteSpace(store.Value.PublicBaseUrl)
        ? store.Value.PublicBaseUrl.TrimEnd('/') : $"{Request.Scheme}://{Request.Host}{Request.PathBase}";

    [HttpGet("/robots.txt")]
    public IActionResult Robots()
    {
        var sb = new StringBuilder();
        sb.AppendLine("User-agent: *");
        foreach (var path in StructuredData.PrivatePaths) sb.AppendLine($"Disallow: {path}");
        sb.AppendLine("Disallow: /Products/Suggest");     // search-box suggestions (JSON)
        sb.AppendLine("Disallow: /b/");                   // banner click counters redirect to pages that are listed elsewhere
        sb.AppendLine("Disallow: /*?*sort=");              // the same list in another order is a duplicate page
        sb.AppendLine();
        sb.AppendLine($"Sitemap: {BaseUrl}/sitemap.xml");
        return Content(sb.ToString(), "text/plain", Encoding.UTF8);
    }

    [HttpGet("/sitemap.xml")]
    public async Task<IActionResult> Sitemap()
    {
        var baseUrl = BaseUrl;
        var xml = await cache.GetOrCreateAsync("sitemap:" + baseUrl, async e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1);
            return await BuildAsync(baseUrl);
        });
        return Content(xml!, "application/xml", Encoding.UTF8);
    }

    private async Task<string> BuildAsync(string baseUrl)
    {
        XNamespace ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
        var urls = new List<XElement>();
        void Add(string loc, DateTime? lastMod = null, string? freq = null, string? priority = null)
        {
            if (urls.Count >= MaxUrls) return;
            var u = new XElement(ns + "url", new XElement(ns + "loc", loc));
            if (lastMod is { } d) u.Add(new XElement(ns + "lastmod", d.ToString("yyyy-MM-dd")));
            if (freq is not null) u.Add(new XElement(ns + "changefreq", freq));
            if (priority is not null) u.Add(new XElement(ns + "priority", priority));
            urls.Add(u);
        }

        Add(baseUrl + "/", null, "daily", "1.0");
        Add(baseUrl + "/Products", null, "daily", "0.9");
        Add(baseUrl + "/privacy", null, "yearly", "0.2");
        Add(baseUrl + "/terms", null, "yearly", "0.2");

        // Only what a visitor can really open: listed, approved products of approved stores.
        var visible = db.Products.AsNoTracking().Visible();
        foreach (var c in await visible.Select(p => p.CategoryId).Distinct().OrderBy(i => i).ToListAsync())
            Add($"{baseUrl}/Products?categoryId={c}", null, "daily", "0.6");
        foreach (var s in await visible.Select(p => p.SellerId).Distinct().OrderBy(i => i).ToListAsync())
            Add($"{baseUrl}/Products?sellerId={Uri.EscapeDataString(s)}", null, "weekly", "0.5");
        foreach (var p in await visible.OrderByDescending(p => p.CreatedAtUtc).Select(p => new { p.ProductId, p.CreatedAtUtc }).Take(MaxUrls).ToListAsync())
            Add(StructuredData.ProductUrl(baseUrl, p.ProductId), p.CreatedAtUtc, "weekly", "0.8");

        var doc = new XDocument(new XDeclaration("1.0", "utf-8", null), new XElement(ns + "urlset", urls));
        return doc.Declaration + Environment.NewLine + doc.Root;
    }
}
