using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using OnlineStore.Models;
using OnlineStore.Services;
using OnlineStore.Tests.Support;

namespace OnlineStore.Tests;

/// <summary>
/// Search and the shop window after the speed work: the answers must be exactly what they were, only found faster
/// (the stores and categories are looked up first instead of being joined to every product).
/// </summary>
public class SearchAndSpeedTests : IDisposable
{
    private readonly Shop shop = new();
    private readonly IMemoryCache cache = new MemoryCache(new MemoryCacheOptions());
    public void Dispose() { shop.Dispose(); cache.Dispose(); }

    private SearchService Search => new(shop.Db, cache);

    private async Task<List<string>> FindAsync(string term, bool description = true)
    {
        var s = Search; var plan = await s.PlanAsync(term);
        return await s.Match(shop.Db.Products.AsNoTracking().Visible(), plan, description).OrderBy(p => p.ProductName).Select(p => p.ProductName).ToListAsync();
    }

    [Fact]
    public async Task A_word_is_found_in_the_name_the_store_or_the_category_in_any_case()
    {
        Assert.Equal(["Charger"], await FindAsync("Charger"));
        Assert.Equal(["Backpack", "Charger"], await FindAsync("TechHub"));          // the store name
        Assert.Equal(["Backpack", "Charger", "Rice 5kg"], await FindAsync("Things"));   // the category name
        Assert.Equal(["Rice 5kg"], await FindAsync("Green Market"));                // two words, both in the store name
        Assert.Empty(await FindAsync("nothingmatches"));
    }

    [Fact]
    public async Task Every_word_must_match_and_the_words_may_be_in_different_places()
    {
        Assert.Equal(["Charger"], await FindAsync("TechHub Charger"));      // store + name
        Assert.Equal(["Rice 5kg"], await FindAsync("Things Rice"));         // category + name
        Assert.Empty(await FindAsync("TechHub Rice"));                      // the rice is not from TechHub
    }

    [Fact]
    public async Task The_description_is_searched_only_when_asked()
    {
        var p = await shop.Db.Products.FirstAsync(x => x.ProductId == shop.Charger);
        p.Description = "Works with every laptop in the building";
        await shop.Db.SaveChangesAsync();
        Assert.Empty(await FindAsync("laptop", description: false));
        Assert.Equal(["Charger"], await FindAsync("laptop", description: true));
    }

    [Fact]
    public async Task The_descriptions_are_looked_at_only_when_names_stores_and_categories_find_too_few()
    {
        var s = Search;
        Assert.True(await s.NeedsDescriptionAsync(await s.PlanAsync("laptop")));          // nothing by name: look in the descriptions
        Assert.True(await s.NeedsDescriptionAsync(await s.PlanAsync("Charger")));         // 1 hit is "too few"
        var seller = await shop.Db.Users.FirstAsync(u => u.Id == Shop.TechHub);
        var cat = await shop.Db.Categories.FirstAsync();
        for (var i = 0; i < 15; i++) shop.Db.Products.Add(new Product { ProductName = "Widget " + i, Price = 1, Stock = 1, CategoryId = cat.CategoryId, SellerId = seller.Id });
        await shop.Db.SaveChangesAsync();
        Assert.False(await s.NeedsDescriptionAsync(await s.PlanAsync("Widget")));         // 15 hits by name: enough, the slow part is skipped
    }

    [Fact]
    public async Task A_very_long_word_does_not_break_the_search()
    {
        Assert.Empty(await FindAsync(new string('x', 5000)));
    }

    [Fact]
    public async Task Suggestions_find_products_stores_and_categories_and_are_shared_for_a_moment()
    {
        var r = await Search.SuggestAsync("Tech");
        Assert.Contains(r.Stores, s => s.Name == "TechHub");
        Assert.Contains(r.Products, p => p.Name == "Charger");
        var again = await Search.SuggestAsync("Tech ");
        Assert.Same(r, again);                                   // the second asker gets the same answer without asking the database
        Assert.Empty((await Search.SuggestAsync("t")).Products); // too short: nothing
    }

    // ------------------------------------------------------------------ the shop window must show exactly what Visible() shows

    [Fact]
    public async Task The_fast_list_rule_shows_the_same_products_as_the_exact_rule()
    {
        var cat = await shop.Db.Categories.FirstAsync();
        var pending = new ApplicationUser { Id = "s-pending", UserName = "p@t", Email = "p@t", StoreName = "Pending", SellerStatus = SellerStatus.Pending };
        var suspended = new ApplicationUser { Id = "s-susp", UserName = "s@t", Email = "s@t", StoreName = "Suspended", SellerStatus = SellerStatus.Suspended };
        shop.Db.Users.AddRange(pending, suspended);
        shop.Db.Products.AddRange(
            new Product { ProductName = "P pending seller", Price = 1, Stock = 1, CategoryId = cat.CategoryId, SellerId = pending.Id },
            new Product { ProductName = "P suspended seller", Price = 1, Stock = 1, CategoryId = cat.CategoryId, SellerId = suspended.Id },
            new Product { ProductName = "P hidden by seller", Price = 1, Stock = 1, CategoryId = cat.CategoryId, SellerId = Shop.TechHub, IsActive = false },
            new Product { ProductName = "P waiting for approval", Price = 1, Stock = 1, CategoryId = cat.CategoryId, SellerId = Shop.TechHub, Approval = ProductApproval.Pending });
        await shop.Db.SaveChangesAsync();

        var exact = await shop.Db.Products.AsNoTracking().Visible().Select(p => p.ProductId).OrderBy(x => x).ToListAsync();
        var hidden = await shop.Db.HiddenSellerIdsAsync(cache);
        var fast = await shop.Db.Products.AsNoTracking().VisibleInList(hidden).Select(p => p.ProductId).OrderBy(x => x).ToListAsync();
        Assert.Equal(exact, fast);
        Assert.Equal(3, fast.Count);                                           // only the three ordinary products
        Assert.Equal(["s-pending", "s-susp"], hidden.OrderBy(x => x).ToList());   // and exactly the unapproved stores that have products
    }

    [Fact]
    public async Task A_store_that_is_approved_later_joins_the_shop_window_after_the_short_wait()
    {
        var cat = await shop.Db.Categories.FirstAsync();
        shop.Db.Users.Add(new ApplicationUser { Id = "s-new", UserName = "n@t", Email = "n@t", StoreName = "New", SellerStatus = SellerStatus.Pending });
        shop.Db.Products.Add(new Product { ProductName = "New store item", Price = 1, Stock = 1, CategoryId = cat.CategoryId, SellerId = "s-new" });
        await shop.Db.SaveChangesAsync();
        Assert.Contains("s-new", await shop.Db.HiddenSellerIdsAsync(cache));
        (await shop.Db.Users.FindAsync("s-new"))!.SellerStatus = SellerStatus.Approved; await shop.Db.SaveChangesAsync();
        Assert.Contains("s-new", await shop.Db.HiddenSellerIdsAsync(cache));          // still remembered for up to 30 seconds ...
        cache.Remove("hidden-seller-ids");                                              // ... then asked again
        Assert.DoesNotContain("s-new", await shop.Db.HiddenSellerIdsAsync(cache));
        Assert.True(ProductQueries.HiddenSellersLifetime <= TimeSpan.FromMinutes(1));
    }

    // ------------------------------------------------------------------ best sellers

    [Fact]
    public async Task Best_sellers_are_ordered_by_units_sold_and_cancelled_lines_do_not_count()
    {
        await shop.AddToCartAsync((shop.Rice, 5), (shop.Charger, 2));
        var order = await shop.PlaceOrderAsync();
        await shop.AddToCartAsync((shop.Backpack, 1));
        await shop.PlaceOrderAsync();
        var cancel = order.Items.Single(i => i.ProductId == shop.Rice);
        Assert.True((await shop.Orders.CancelItemBySellerAsync(cancel.OrderItemId, Shop.Green)).Succeeded);   // the 5 rice no longer count
        var popular = (await shop.Db.PopularAsync(8)).Select(p => p.ProductName).ToList();
        Assert.Equal(["Charger", "Backpack"], popular);     // 2 chargers first, then 1 backpack; rice has no sales left
    }
}
