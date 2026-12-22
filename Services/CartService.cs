using OnlineStore.Helpers;
using OnlineStore.Localization;
using Microsoft.Extensions.Localization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OnlineStore.Data;
using OnlineStore.Models;
using OnlineStore.Models.ViewModels;

namespace OnlineStore.Services;

public interface ICartService
{
    /// <param name="province">Province to price delivery for; null = the buyer's saved province.</param>
    Task<CartViewModel> GetAsync(string buyerId, string? province = null);
    Task<int> CountAsync(string buyerId);
    /// <param name="variantId">The chosen option; required when the product has options.</param>
    Task<ServiceResult> AddAsync(string buyerId, int productId, int quantity, int? variantId = null);
    Task<ServiceResult> UpdateAsync(string buyerId, int cartItemId, int quantity);
    /// <summary>Puts one set of a "buy together" bundle in the cart (all of it, or nothing).</summary>
    Task<ServiceResult> AddBundleAsync(string buyerId, int bundleId);
    /// <summary>"Buy again": puts the items of a past order back in the cart (as many as are in stock), skipping what can't be bought.</summary>
    Task<BuyAgainResult?> BuyAgainAsync(string buyerId, int orderId);
    Task<ServiceResult> RemoveAsync(string buyerId, int cartItemId);
    /// <summary>Adds a code to the right place: a store coupon to that store, a marketplace coupon to the order. Replaces the code that was there.</summary>
    Task<ServiceResult<Coupon>> ApplyCouponAsync(string buyerId, string? code);
    /// <summary>Removes the coupon of one store (sellerId) or the marketplace coupon (null).</summary>
    Task RemoveCouponAsync(string buyerId, string? sellerId);
}

public class CartService(ApplicationDbContext db, IOptions<StoreSettings> options, ICouponService coupons, IDeliveryService delivery, IStringLocalizer<SharedResource> L) : ICartService
{
    private readonly StoreSettings settings = options.Value;

    public async Task<CartViewModel> GetAsync(string buyerId, string? province = null)
    {
        province = Provinces.IsValid(province) ? province
            : await db.Users.Where(u => u.Id == buyerId).Select(u => u.Province).FirstOrDefaultAsync();
        if (!Provinces.IsValid(province)) province = null;
        var items = await db.CartItems.AsNoTracking()
            .Where(i => i.Cart!.BuyerId == buyerId)
            .Include(i => i.Product!).ThenInclude(p => p.Seller)
            .Include(i => i.Product!).ThenInclude(p => p.Category)
            .Include(i => i.Product!).ThenInclude(p => p.Variants)
            .Include(i => i.Variant)
            .OrderBy(i => i.CartItemId)
            .ToListAsync();

        var lines = items.Select(i =>
        {
            var p = i.Product!;
            string? problem = null;
            if (!p.IsActive || p.Seller?.SellerStatus != SellerStatus.Approved) problem = L["No longer available"];
            else if (p.Seller.ClosedUntilToday is { } back) problem = L["{0} is on holiday until {1}. You can order again from {2}.", p.Seller.StoreName ?? "", back.ToDate(), back.AddDays(1).ToDate()];
            else if (i.ProductVariantId is null && p.Variants.Count > 0) problem = L["Please choose an option"];
            else if (i.Available == 0) problem = L["Out of stock"];
            else if (i.Quantity > i.Available) problem = L["Only {0} left", i.Available];
            return new CartLine(i, problem, i.UnitPriceAtAdd != i.UnitPrice);
        }).ToList();

        // "Buy together" bundles: the seller's discount when the cart holds all the items of a bundle.
        var bundle = await BundleMath.QuoteAsync(db, lines.Select(l => l.Problem is null && l.Item.ProductVariantId is null
            ? new BundleLine(l.Item.ProductId, l.Item.UnitPrice, l.Item.Quantity) : new BundleLine(0, l.Item.UnitPrice, l.Item.Quantity)).ToList());
        lines = lines.Select((l, k) => l with { BundleDiscount = bundle.PerLine[k] }).ToList();

        // Each store ships separately: one delivery fee per store, priced for the buyer's province.
        var quotes = await delivery.QuoteAsync(province, lines.Where(l => l.Problem is null)
            .GroupBy(l => l.Item.Product!.SellerId)
            .Select(g => (g.Key, g.First().Item.Product!.Seller?.StoreName, g.Sum(l => l.Item.UnitPrice * l.Item.Quantity - l.BundleDiscount))));
        var noDelivery = quotes.Where(q => q.NoDelivery).Select(q => q.SellerId).ToHashSet();
        if (noDelivery.Count > 0)
            lines = lines.Select(l => l.Problem is null && noDelivery.Contains(l.Item.Product!.SellerId)
                ? l with { Problem = L["{0} does not deliver to {1}.", l.Item.Product.Seller?.StoreName ?? "", L[province!]] } : l).ToList();

        var subtotal = lines.Where(l => l.Problem is null).Sum(l => l.Item.UnitPrice * l.Item.Quantity);
        var model = new CartViewModel
        {
            Lines = lines,
            Subtotal = subtotal,
            Bundles = bundle.Applied,
            Province = province,
            Deliveries = quotes.Where(q => !q.NoDelivery).ToList(),
            DeliveryFee = quotes.Where(q => !q.NoDelivery).Sum(q => q.Fee)
        };
        var codes = await db.CartCoupons.AsNoTracking().Where(c => c.Cart!.BuyerId == buyerId).Select(c => new { c.SellerId, c.Code }).ToListAsync();
        if (codes.Count > 0)
        {
            var quote = await coupons.QuoteAllAsync(buyerId, codes.Select(c => (c.SellerId, c.Code)).ToList(), CouponLines(lines));
            var stores = lines.Select(l => l.Item.Product!).Where(p => p.Seller is not null).GroupBy(p => p.SellerId).ToDictionary(g => g.Key, g => g.First().Seller!.StoreName);
            model.Discount = quote.Total;
            model.Coupons = codes.Select(c =>
            {
                var a = quote.Applied.FirstOrDefault(x => x.Box == c.SellerId);
                var err = quote.Errors.TryGetValue(CartCouponQuote.Key(c.SellerId), out var e) ? e.Error : null;
                return new CartCouponRow(c.SellerId, c.SellerId is null ? null : stores.GetValueOrDefault(c.SellerId), c.Code, a?.Amount ?? 0, err);
            }).OrderBy(r => r.SellerId is null ? 1 : 0).ThenBy(r => r.StoreName).ToList();
        }
        return model;
    }

    private static List<CouponLine> CouponLines(IEnumerable<CartLine> lines) => lines.Where(l => l.Problem is null)
        .Select(l => new CouponLine(l.Item.ProductId, l.Item.Product!.SellerId, l.Item.UnitPrice * l.Item.Quantity - l.BundleDiscount)).ToList();

    public async Task<ServiceResult<Coupon>> ApplyCouponAsync(string buyerId, string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return ServiceResult<Coupon>.Fail(L["Please enter a coupon code."]);
        var cart = await GetAsync(buyerId);
        if (cart.Lines.Count == 0) return ServiceResult<Coupon>.Fail(L["Your cart is empty."]);
        var coupon = await coupons.FindAsync(code);
        var box = coupon?.SellerId;   // a store coupon goes in that store's place, others in the marketplace place

        // Check it together with the coupons already applied (the marketplace coupon works on what the store coupons leave).
        var entity = await GetOrCreateCartAsync(buyerId);
        await db.Entry(entity).Collection(c => c.Coupons).LoadAsync();
        var codes = entity.Coupons.Where(c => c.SellerId != box).Select(c => (c.SellerId, c.Code)).Append((box, code.Trim())).ToList();
        var quote = await coupons.QuoteAllAsync(buyerId, codes, CouponLines(cart.Lines));
        if (quote.Errors.TryGetValue(CartCouponQuote.Key(box), out var error)) return ServiceResult<Coupon>.Fail(error.Error);
        var applied = quote.Applied.FirstOrDefault(a => a.Box == box);
        if (applied is null) return ServiceResult<Coupon>.Fail(L["This coupon code is not valid."]);

        var slot = entity.Coupons.FirstOrDefault(c => c.SellerId == box);
        if (slot is null) entity.Coupons.Add(new CartCoupon { SellerId = box, Code = applied.Coupon.Code });
        else slot.Code = applied.Coupon.Code;
        await db.SaveChangesAsync();
        return ServiceResult<Coupon>.Ok(applied.Coupon);
    }

    public Task RemoveCouponAsync(string buyerId, string? sellerId) =>
        db.CartCoupons.Where(c => c.Cart!.BuyerId == buyerId && c.SellerId == sellerId).ExecuteDeleteAsync();

    public async Task<int> CountAsync(string buyerId) =>
        await db.CartItems.Where(i => i.Cart!.BuyerId == buyerId).SumAsync(i => (int?)i.Quantity) ?? 0;

    public async Task<ServiceResult> AddAsync(string buyerId, int productId, int quantity, int? variantId = null)
    {
        if (quantity < 1) return ServiceResult.Fail(L["Quantity must be at least 1."]);
        var product = await db.Products.Visible().Include(p => p.Variants).FirstOrDefaultAsync(p => p.ProductId == productId);
        if (product is null) return ServiceResult.Fail(L["This product is not available."]);
        if (product.SellerId == buyerId) return ServiceResult.Fail(L["You cannot buy your own product."]);
        if (await db.Users.Where(u => u.Id == product.SellerId).Select(u => new { u.StoreName, u.HolidayFrom, u.HolidayUntil }).FirstOrDefaultAsync() is { } store
            && ApplicationUser.ClosedUntil(store.HolidayFrom, store.HolidayUntil, DateOnly.FromDateTime(DateTime.Now)) is { } back)
            return ServiceResult.Fail(L["{0} is on holiday until {1}. You can order again from {2}.", store.StoreName ?? "", back.ToDate(), back.AddDays(1).ToDate()]);
        ProductVariant? variant = null;
        if (product.Variants.Count > 0)
        {
            variant = product.Variants.FirstOrDefault(v => v.ProductVariantId == variantId);
            if (variant is null) return ServiceResult.Fail(L["Please choose {0}.", product.VariantLabel ?? L["an option"]]);
        }

        var cart = await GetOrCreateCartAsync(buyerId);
        var item = cart.Items.FirstOrDefault(i => i.ProductId == productId && i.ProductVariantId == variant?.ProductVariantId);
        var newQty = (item?.Quantity ?? 0) + quantity;
        var error = CheckQuantity(variant?.Stock ?? product.Stock, newQty);
        if (error is not null) return ServiceResult.Fail(error);

        var price = variant?.Price ?? product.CurrentPrice;
        if (item is null)
            cart.Items.Add(new CartItem { ProductId = productId, ProductVariantId = variant?.ProductVariantId, Quantity = quantity, UnitPriceAtAdd = price });
        else
        {
            item.Quantity = newQty;
            item.UnitPriceAtAdd = price;
        }
        cart.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> AddBundleAsync(string buyerId, int bundleId)
    {
        var bundle = await db.Bundles.AsNoTracking().Include(b => b.Items).FirstOrDefaultAsync(b => b.BundleId == bundleId && b.IsActive);
        if (bundle is null || bundle.Items.Count == 0) return ServiceResult.Fail(L["This bundle is not available."]);
        await using var tx = await db.Database.BeginTransactionAsync();
        foreach (var item in bundle.Items)
        {
            var r = await AddAsync(buyerId, item.ProductId, item.Quantity);
            if (!r.Succeeded) { await tx.RollbackAsync(); db.ChangeTracker.Clear(); return r; }   // nothing is added if one item can't be
        }
        await tx.CommitAsync();
        return ServiceResult.Ok();
    }

    public async Task<BuyAgainResult?> BuyAgainAsync(string buyerId, int orderId)
    {
        var lines = await db.OrderItems.AsNoTracking().Where(i => i.OrderId == orderId && i.Order!.BuyerId == buyerId)
            .GroupBy(i => new { i.ProductId, i.ProductVariantId })
            .Select(g => new { g.Key.ProductId, g.Key.ProductVariantId, Name = g.First().ProductName, Quantity = g.Sum(i => i.Quantity) })
            .ToListAsync();
        if (lines.Count == 0) return null;
        var ids = lines.Select(l => l.ProductId).ToList();
        var products = await db.Products.AsNoTracking().Visible().Include(p => p.Variants).Where(p => ids.Contains(p.ProductId)).ToDictionaryAsync(p => p.ProductId);
        var inCart = await db.CartItems.AsNoTracking().Where(i => i.Cart!.BuyerId == buyerId)
            .Select(i => new { i.ProductId, i.ProductVariantId, i.Quantity }).ToListAsync();
        var result = new BuyAgainResult();
        foreach (var l in lines)
        {
            if (!products.TryGetValue(l.ProductId, out var p)) { result.Skipped.Add((l.Name, L["no longer sold"])); continue; }
            ProductVariant? v = null;
            if (p.Variants.Count > 0)
            {
                v = p.Variants.FirstOrDefault(x => x.ProductVariantId == l.ProductVariantId);
                if (v is null) { result.Skipped.Add((l.Name, L["this option is no longer sold"])); continue; }
            }
            var already = inCart.Where(i => i.ProductId == l.ProductId && i.ProductVariantId == v?.ProductVariantId).Sum(i => i.Quantity);
            var qty = Math.Min(l.Quantity, Math.Min(v?.Stock ?? p.Stock, settings.MaxQuantityPerItem) - already);
            if ((v?.Stock ?? p.Stock) == 0) { result.Skipped.Add((l.Name, L["sold out"])); continue; }
            if (qty <= 0) { result.Skipped.Add((l.Name, L["already in your cart"])); continue; }
            var r = await AddAsync(buyerId, l.ProductId, qty, v?.ProductVariantId);
            if (!r.Succeeded) { result.Skipped.Add((l.Name, r.Error ?? "")); continue; }
            result.Added += qty;
            if (qty < l.Quantity) result.Fewer.Add((l.Name, qty));
        }
        return result;
    }

    public async Task<ServiceResult> UpdateAsync(string buyerId, int cartItemId, int quantity)
    {
        var item = await db.CartItems.Include(i => i.Product).Include(i => i.Variant)
            .FirstOrDefaultAsync(i => i.CartItemId == cartItemId && i.Cart!.BuyerId == buyerId);
        if (item is null) return ServiceResult.Fail(L["Item not found in your cart."]);
        if (quantity <= 0)
        {
            db.CartItems.Remove(item);
        }
        else
        {
            var error = CheckQuantity(item.Available, quantity);
            if (error is not null) return ServiceResult.Fail(error);
            item.Quantity = quantity;
            item.UnitPriceAtAdd = item.UnitPrice;
        }
        await db.Carts.Where(c => c.CartId == item.CartId).ExecuteUpdateAsync(c => c.SetProperty(x => x.UpdatedAtUtc, DateTime.UtcNow));
        await db.SaveChangesAsync();
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> RemoveAsync(string buyerId, int cartItemId)
    {
        var item = await db.CartItems.FirstOrDefaultAsync(i => i.CartItemId == cartItemId && i.Cart!.BuyerId == buyerId);
        if (item is null) return ServiceResult.Fail(L["Item not found in your cart."]);
        db.CartItems.Remove(item);
        await db.SaveChangesAsync();
        return ServiceResult.Ok();
    }

    private string? CheckQuantity(int stock, int quantity)
    {
        if (quantity > settings.MaxQuantityPerItem) return L["You can order at most {0} of one item.", settings.MaxQuantityPerItem];
        if (quantity > stock) return stock == 0 ? L["This product is out of stock."] : L["Only {0} in stock.", stock];
        return null;
    }

    private async Task<Cart> GetOrCreateCartAsync(string buyerId)
    {
        var cart = await db.Carts.Include(c => c.Items).FirstOrDefaultAsync(c => c.BuyerId == buyerId);
        if (cart is null)
        {
            cart = new Cart { BuyerId = buyerId };
            db.Carts.Add(cart);
        }
        return cart;
    }
}

public class BuyAgainResult
{
    /// <summary>How many pieces were put in the cart.</summary>
    public int Added { get; set; }
    /// <summary>Items put in the cart with fewer pieces than in the order (not enough stock).</summary>
    public List<(string Name, int Quantity)> Fewer { get; } = [];
    /// <summary>Items that could not be put in the cart, with the reason.</summary>
    public List<(string Name, string Reason)> Skipped { get; } = [];
}
