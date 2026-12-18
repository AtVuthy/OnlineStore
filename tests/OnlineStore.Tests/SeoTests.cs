using System.Text.Json;
using System.Xml.Linq;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using OnlineStore.Controllers;
using OnlineStore.Helpers;
using OnlineStore.Models;
using OnlineStore.Services;
using OnlineStore.Tests.Support;

namespace OnlineStore.Tests;

/// <summary>robots.txt, sitemap.xml and the schema.org data on product pages.</summary>
public class SeoTests
{
    private static SeoController NewController(Shop shop, string publicBaseUrl = "")
    {
        var http = new DefaultHttpContext();
        http.Request.Scheme = "https";
        http.Request.Host = new HostString("shop.test");
        return new SeoController(shop.Db, Options.Create(new StoreSettings { PublicBaseUrl = publicBaseUrl }), new MemoryCache(new MemoryCacheOptions()))
        { ControllerContext = new ControllerContext { HttpContext = http } };
    }

    private static List<string> Locs(ContentResult r) =>
        XDocument.Parse(r.Content!).Descendants().Where(e => e.Name.LocalName == "loc").Select(e => e.Value).ToList();

    [Fact]
    public void Robots_hides_the_private_pages_and_points_to_the_sitemap()
    {
        using var shop = new Shop();
        var text = ((ContentResult)NewController(shop).Robots()).Content!;
        Assert.Contains("User-agent: *", text);
        foreach (var path in new[] { "/Admin", "/Seller", "/Driver", "/Cart", "/Checkout", "/Account", "/Pay" })
            Assert.Contains($"Disallow: {path}", text.Split('\n').Select(l => l.Trim()));
        Assert.DoesNotContain("Disallow: /Products\r", text + "\r");   // the shop itself stays open
        Assert.Contains("Sitemap: https://shop.test/sitemap.xml", text);
    }

    [Fact]
    public async Task Sitemap_lists_only_products_buyers_can_see()
    {
        using var shop = new Shop();
        (await shop.Db.Products.FindAsync(shop.Backpack))!.IsActive = false;                          // unlisted
        (await shop.Db.Users.FindAsync(Shop.Green))!.SellerStatus = SellerStatus.Suspended;           // Rice is hidden with its store
        await shop.Db.SaveChangesAsync();

        var locs = Locs((ContentResult)await NewController(shop).Sitemap());
        Assert.Contains($"https://shop.test/Products/Details/{shop.Charger}", locs);
        Assert.DoesNotContain($"https://shop.test/Products/Details/{shop.Backpack}", locs);
        Assert.DoesNotContain($"https://shop.test/Products/Details/{shop.Rice}", locs);
        Assert.Contains("https://shop.test/", locs);
        Assert.Contains(locs, l => l.StartsWith("https://shop.test/Products?sellerId=" + Shop.TechHub));
        Assert.DoesNotContain(locs, l => l.Contains(Shop.Green));
    }

    [Fact]
    public async Task Sitemap_uses_the_public_address_when_it_is_set()
    {
        using var shop = new Shop();
        var locs = Locs((ContentResult)await NewController(shop, "https://www.mystore.com/").Sitemap());
        Assert.All(locs, l => Assert.StartsWith("https://www.mystore.com/", l));
    }

    [Fact]
    public void Private_paths_are_recognised_whatever_the_letter_case()
    {
        Assert.True(StructuredData.IsPrivatePath("/Admin/Users"));
        Assert.True(StructuredData.IsPrivatePath("/cart"));
        Assert.True(StructuredData.IsPrivatePath("/Seller"));
        Assert.False(StructuredData.IsPrivatePath("/Products/Details/3"));
        Assert.False(StructuredData.IsPrivatePath("/"));
        Assert.False(StructuredData.IsPrivatePath("/Cartoons"));   // only whole path segments
    }

    [Fact]
    public async Task Product_json_has_price_stock_and_stars_and_is_safe_inside_a_script_tag()
    {
        using var shop = new Shop();
        var p = (await shop.Db.Products.FindAsync(shop.Charger))!;
        p.ProductName = "Fast </script><b>charger";
        p.Description = "Charges \"fast\"";
        p.RatingCount = 4; p.RatingAverage = 4.5m;
        p.ImageUrl = "/uploads/products/a.jpg";
        p.Seller = await shop.Db.Users.FindAsync(Shop.TechHub);

        var json = StructuredData.ProductJson(p, "https://shop.test/");
        Assert.DoesNotContain("</script>", json);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.Equal("Product", root.GetProperty("@type").GetString());
        Assert.Equal("Fast </script><b>charger", root.GetProperty("name").GetString());
        Assert.Equal("12.00", root.GetProperty("offers").GetProperty("price").GetString());
        Assert.Equal("https://schema.org/InStock", root.GetProperty("offers").GetProperty("availability").GetString());
        Assert.Equal("https://shop.test/uploads/products/a.jpg", root.GetProperty("image")[0].GetString());
        Assert.Equal("4.5", root.GetProperty("aggregateRating").GetProperty("ratingValue").GetString());
        Assert.Equal("TechHub", root.GetProperty("brand").GetProperty("name").GetString());
    }

    [Fact]
    public async Task Product_json_says_out_of_stock_and_leaves_out_stars_when_there_are_no_reviews()
    {
        using var shop = new Shop();
        var p = (await shop.Db.Products.FindAsync(shop.Backpack))!;
        p.Stock = 0;
        using var doc = JsonDocument.Parse(StructuredData.ProductJson(p, "https://shop.test"));
        Assert.Equal("https://schema.org/OutOfStock", doc.RootElement.GetProperty("offers").GetProperty("availability").GetString());
        Assert.False(doc.RootElement.TryGetProperty("aggregateRating", out _));
    }

    [Fact]
    public void Website_json_has_a_search_action()
    {
        using var doc = JsonDocument.Parse(StructuredData.WebSiteJson("My Store", "https://shop.test/"));
        Assert.Equal("https://shop.test/Products?q={search_term_string}", doc.RootElement.GetProperty("potentialAction").GetProperty("target").GetString());
    }
}
