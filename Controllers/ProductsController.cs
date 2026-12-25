using Microsoft.Extensions.Caching.Memory;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OnlineStore.Data;
using OnlineStore.Helpers;
using OnlineStore.Models;
using OnlineStore.Models.ViewModels;
using OnlineStore.Services;

namespace OnlineStore.Controllers;

/// <summary>Public product catalogue: search, filter, sort, paging and product details.</summary>
public class ProductsController(ApplicationDbContext db, UserManager<ApplicationUser> userManager, IOptions<StoreSettings> settings, IReviewService reviews, IDeliveryService delivery, ISearchService search, Microsoft.Extensions.Caching.Memory.IMemoryCache cache) : Controller
{
    private const int PageSize = 12;

    /// <summary>A search shows the same to everybody, and searching long texts is the most expensive thing the shop does: keep the answer for a moment.</summary>
    public static readonly TimeSpan SearchLifetime = TimeSpan.FromSeconds(30);

    public async Task<IActionResult> Index([FromQuery] ProductSearchViewModel model)
    {
        var cacheKey = string.IsNullOrWhiteSpace(model.Search) ? null : "search-page:" + Request.QueryString.Value?.ToLowerInvariant();
        if (cacheKey is not null && cache.TryGetValue(cacheKey, out ProductSearchViewModel? done) && done is not null) return View(done);
        var hiddenSellers = await db.HiddenSellerIdsAsync(cache);
        var query = db.Products.AsNoTracking().VisibleInList(hiddenSellers).Include(p => p.Category).Include(p => p.Seller).AsQueryable();
        if (!string.IsNullOrWhiteSpace(model.Search))
        {
            model.SearchPlan = await search.PlanAsync(model.Search);
            model.SearchInDescription = await search.NeedsDescriptionAsync(model.SearchPlan);
        }
        var filtered = await FilterAsync(model, query);
        // Nothing found: try the search with typos corrected ("lapotp" → "laptop"), unless the buyer asked for the exact words.
        if (!string.IsNullOrWhiteSpace(model.Search) && !model.Exact && !await Filter(model, query, model.Search).AnyAsync()
            && await search.DidYouMeanAsync(model.Search) is { } corrected)
        {
            var (plan, inDescription) = (model.SearchPlan, model.SearchInDescription);
            model.SearchPlan = await search.PlanAsync(corrected);
            model.SearchInDescription = await search.NeedsDescriptionAsync(model.SearchPlan);
            if (await Filter(model, query, corrected).AnyAsync())
            {
                model.CorrectedSearch = corrected;
                filtered = Filter(model, query, corrected);
            }
            else (model.SearchPlan, model.SearchInDescription) = (plan, inDescription);   // the correction finds nothing either: keep the buyer's own words
        }
        query = filtered;
        if (model.FlashSaleId is { } fsId) model.FlashSale = await db.FlashSales.AsNoTracking().FirstOrDefaultAsync(f => f.FlashSaleId == fsId);
        var now = DateTime.UtcNow;

        query = model.Sort switch
        {
            "price" => query.OrderBy(p => p.SalePrice != null && p.SalePrice > 0 && p.SalePrice < p.Price && p.SaleEndsAtUtc > now && (p.SaleStartsAtUtc == null || p.SaleStartsAtUtc <= now) ? p.SalePrice : p.Price),
            "price_desc" => query.OrderByDescending(p => p.SalePrice != null && p.SalePrice > 0 && p.SalePrice < p.Price && p.SaleEndsAtUtc > now && (p.SaleStartsAtUtc == null || p.SaleStartsAtUtc <= now) ? p.SalePrice : p.Price),
            "name" => query.OrderBy(p => p.ProductName),
            "rating" => query.OrderByDescending(p => p.RatingAverage).ThenByDescending(p => p.RatingCount),
            "popular" => query.OrderByDescending(p => db.OrderItems.Where(i => i.ProductId == p.ProductId && i.FulfilmentStatus != FulfilmentStatus.Cancelled).Sum(i => (int?)i.Quantity) ?? 0),
            _ => query.OrderByDescending(p => p.CreatedAtUtc)
        };

        model.Results = await PaginatedList<Product>.CreateAsync(query, model.Page, PageSize);
        model.Categories = await db.Categories.AsNoTracking().OrderBy(c => c.CategoryName).ToListAsync();
        if (cacheKey is not null) cache.Set(cacheKey, model, SearchLifetime);
        return View(model);
    }

    /// <summary>Suggestions under the search box while typing: products, stores and categories (JSON).</summary>
    [HttpGet]
    public async Task<IActionResult> Suggest(string? q)
    {
        var r = await search.SuggestAsync(q ?? "");
        return Json(new
        {
            products = r.Products.Select(p => new { p.Id, p.Name, p.Image, price = p.Price.Money(), oldPrice = p.OldPrice?.Money(), p.Store, url = Url.Action(nameof(Details), new { id = p.Id }) }),
            stores = r.Stores.Select(s => new { s.Name, url = Url.Action(nameof(Index), new { sellerId = s.Id }) }),
            categories = r.Categories.Select(c => new { c.Id, c.Name, url = Url.Action(nameof(Index), new { categoryId = c.Id }) }),
            didYouMean = r.DidYouMean,
            didYouMeanUrl = r.DidYouMean is null ? null : Url.Action(nameof(Index), new { search = r.DidYouMean })
        });
    }

    private async Task<IQueryable<Product>> FilterAsync(ProductSearchViewModel model, IQueryable<Product> query)
    {
        if (!string.IsNullOrEmpty(model.SellerId))
            model.Seller = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == model.SellerId && u.SellerStatus == SellerStatus.Approved);
        return Filter(model, query, model.Search);
    }

    /// <summary>All filters except sorting; <paramref name="term"/> is the search (possibly corrected).</summary>
    private IQueryable<Product> Filter(ProductSearchViewModel model, IQueryable<Product> query, string? term)
    {
        if (!string.IsNullOrWhiteSpace(term) && model.SearchPlan is { } plan) query = search.Match(query, plan, model.SearchInDescription);
        if (model.FlashSaleId is { } fsId) query = query.Where(p => p.FlashSaleId == fsId);
        if (model.CategoryId.HasValue) query = query.Where(p => p.CategoryId == model.CategoryId);
        if (!string.IsNullOrEmpty(model.SellerId)) query = query.Where(p => p.SellerId == model.SellerId);
        // The price the buyer pays now (sale price while a sale runs), written so SQL can read it.
        var now = DateTime.UtcNow;
        if (model.MinPrice.HasValue) query = query.Where(p => (p.SalePrice != null && p.SalePrice > 0 && p.SalePrice < p.Price && p.SaleEndsAtUtc > now && (p.SaleStartsAtUtc == null || p.SaleStartsAtUtc <= now) ? p.SalePrice : p.Price) >= model.MinPrice);
        if (model.MaxPrice.HasValue) query = query.Where(p => (p.SalePrice != null && p.SalePrice > 0 && p.SalePrice < p.Price && p.SaleEndsAtUtc > now && (p.SaleStartsAtUtc == null || p.SaleStartsAtUtc <= now) ? p.SalePrice : p.Price) <= model.MaxPrice);
        if (model.OnSale) query = query.Where(p => p.SalePrice != null && p.SalePrice > 0 && p.SalePrice < p.Price && p.SaleEndsAtUtc > now && (p.SaleStartsAtUtc == null || p.SaleStartsAtUtc <= now));
        if (model.InStock) query = query.Where(p => p.Stock > 0);
        if (model.MinRating is >= 1 and <= 5) query = query.Where(p => p.RatingCount > 0 && p.RatingAverage >= model.MinRating);
        return query;
    }

    public async Task<IActionResult> Details(int id)
    {
        var product = await db.Products.AsNoTracking().Visible()
            .Include(p => p.Category).Include(p => p.Seller).Include(p => p.Images.OrderBy(i => i.SortOrder))
            .Include(p => p.Variants.OrderBy(v => v.SortOrder)).Include(p => p.FlashSale)
            .FirstOrDefaultAsync(p => p.ProductId == id);
        if (product is null) return NotFound();
        RecentlyViewed.Add(HttpContext, id);

        // "Customers also bought": products in the same orders; "More in this category" fills the rest.
        var alsoBought = await search.AlsoBoughtAsync(product);
        var skip = alsoBought.Select(p => p.ProductId).Append(id).ToList();
        var related = await db.Products.AsNoTracking().VisibleInList(await db.HiddenSellerIdsAsync(cache)).Include(p => p.Seller)
            .Where(p => p.CategoryId == product.CategoryId && !skip.Contains(p.ProductId) && p.Stock > 0)
            .OrderByDescending(p => p.CreatedAtUtc).Take(4).ToListAsync();

        var inCart = 0;
        var canReview = false;
        Review? mine = null;
        if (User.IsInRole(Roles.Buyer))
        {
            var userId = userManager.GetUserId(User)!;
            inCart = await db.CartItems.Where(i => i.Cart!.BuyerId == userId && i.ProductId == id).Select(i => i.Quantity).FirstOrDefaultAsync();
            canReview = await reviews.CanReviewAsync(id, userId);
            mine = await db.Reviews.AsNoTracking().FirstOrDefaultAsync(r => r.ProductId == id && r.BuyerId == userId);
            ViewData["WaitingForStock"] = product.Stock == 0 && await db.StockAlerts.AnyAsync(a => a.UserId == userId && a.ProductId == id && a.NotifiedAtUtc == null);
            ViewData["Reported"] = await db.ProductReports.AnyAsync(r => r.ReporterId == userId && r.ProductId == id);
        }
        // Delivery price of this store, for the buyer's province if we know it.
        string? province = null;
        if (User.Identity?.IsAuthenticated == true)
        {
            var uid = userManager.GetUserId(User);
            province = await db.Users.Where(u => u.Id == uid).Select(u => u.Province).FirstOrDefaultAsync();
        }
        var profile = await delivery.SellerProfileAsync(product.SellerId) ?? await delivery.MarketplaceAsync();
        var (fee, noDelivery) = DeliveryService.Compute(profile, Provinces.IsValid(province) ? province : null, product.CurrentPrice);
        var from = profile.Rates.Where(r => !r.NoDelivery && r.Fee.HasValue).Select(r => r.Fee!.Value).Append(profile.DefaultFee).Min();

        var visibleReviews = db.Reviews.AsNoTracking().Where(r => r.ProductId == id && !r.IsHidden);
        var counts = new int[5];
        foreach (var g in await visibleReviews.GroupBy(r => r.Rating).Select(g => new { g.Key, Count = g.Count() }).ToListAsync())
            counts[g.Key - 1] = g.Count;

        var answered = db.ProductQuestions.AsNoTracking().Where(q => q.ProductId == id && !q.IsHidden && q.AnsweredAtUtc != null);
        var myId = User.IsInRole(Roles.Buyer) ? userManager.GetUserId(User) : null;
        return View(new ProductDetailsViewModel
        {
            Questions = await answered.Include(q => q.Asker).OrderByDescending(q => q.AnsweredAtUtc).Take(30).ToListAsync(),
            QuestionCount = await answered.CountAsync(),
            MyOpenQuestions = myId is null ? [] : await db.ProductQuestions.AsNoTracking()
                .Where(q => q.ProductId == id && q.AskerId == myId && q.AnsweredAtUtc == null && !q.IsHidden).OrderBy(q => q.CreatedAtUtc).ToListAsync(),
            Product = product,
            Bundles = await BundleOffers.ForProductAsync(db, product),
            Related = related,
            AlsoBought = alsoBought,
            InCart = inCart,
            DeliveryProvince = Provinces.IsValid(province) ? province : null,
            DeliveryFee = fee,
            NoDelivery = noDelivery,
            DeliveryFrom = from,
            FreeOver = profile.FreeOver,
            Reviews = await visibleReviews.Include(r => r.Buyer).OrderByDescending(r => r.UpdatedAtUtc).Take(30).ToListAsync(),
            RatingCounts = counts,
            CanReview = canReview,
            MyReview = mine,
            // With options, the limit depends on the option chosen (checked again when adding to the cart).
            MaxQuantity = product.Variants.Count > 0
                ? (product.Stock > 0 ? settings.Value.MaxQuantityPerItem : 0)
                : Math.Max(0, Math.Min(product.Stock, settings.Value.MaxQuantityPerItem) - inCart)
        });
    }

    /// <summary>Empties "You looked at these" (the list lives in a cookie in this browser).</summary>
    [HttpPost]
    public IActionResult ClearRecent(string? returnUrl)
    {
        RecentlyViewed.Clear(HttpContext);
        return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl : "/");
    }

    /// <summary>A buyer asks the store a question on the product page.</summary>
    [HttpPost, Authorize(Roles = Roles.Buyer), Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(OnlineStore.Services.RequestLimits.Forms)]
    public async Task<IActionResult> Ask(int productId, string? question, [FromServices] IQuestionService questions, [FromServices] Microsoft.Extensions.Localization.IStringLocalizer<OnlineStore.Localization.SharedResource> L)
    {
        var r = await questions.AskAsync(productId, userManager.GetUserId(User)!, question);
        if (r.Succeeded) TempData["Success"] = L["Thank you! Your question was sent to the store. You get an e-mail when it is answered."].Value;
        else TempData["Error"] = r.Error;
        return Redirect(Url.Action(nameof(Details), new { id = productId }) + "#questions");
    }
}
