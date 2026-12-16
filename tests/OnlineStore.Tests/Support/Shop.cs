using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using OnlineStore.Data;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Models.ViewModels;
using OnlineStore.Services;

namespace OnlineStore.Tests.Support;

/// <summary>
/// A small marketplace for tests: one buyer, two approved stores (TechHub with 10% commission, Green with its own 5%),
/// and a few products. Services are the real ones; e-mails and live updates are a fake <see cref="INotifier"/>.
/// Delivery uses the marketplace defaults: Phnom Penh $1.50, other provinces $3.00, free from $30 per store.
/// </summary>
public sealed class Shop : IDisposable
{
    public const string Buyer = "buyer-1";
    public const string TechHub = "seller-tech";
    public const string Green = "seller-green";

    private readonly TestDb database = new();
    public ApplicationDbContext Db { get; }
    public INotifier Notifier { get; } = Substitute.For<INotifier>();
    public StoreSettings Settings { get; } = new();
    public IStringLocalizer<SharedResource> L { get; } = new EnglishLocalizer();
    public IMemoryCache Cache { get; } = new MemoryCache(new MemoryCacheOptions());

    public int Charger { get; private set; }    // TechHub, $12.00, 10 in stock
    public int Backpack { get; private set; }   // TechHub, $25.00, 3 in stock
    public int Rice { get; private set; }       // Green, $8.00, 50 in stock

    public Shop()
    {
        Db = database.NewContext();
        Db.Users.AddRange(
            new ApplicationUser { Id = Buyer, UserName = "buyer@test", Email = "buyer@test", FullName = "Sok Dara" },
            new ApplicationUser { Id = TechHub, UserName = "tech@test", Email = "tech@test", StoreName = "TechHub", SellerStatus = SellerStatus.Approved },
            new ApplicationUser { Id = Green, UserName = "green@test", Email = "green@test", StoreName = "Green Market", SellerStatus = SellerStatus.Approved, CommissionPercent = 5 });
        var category = new Category { CategoryName = "Things" };
        Db.Categories.Add(category);
        var charger = new Product { ProductName = "Charger", Price = 12m, Stock = 10, Category = category, SellerId = TechHub };
        var backpack = new Product { ProductName = "Backpack", Price = 25m, Stock = 3, Category = category, SellerId = TechHub };
        var rice = new Product { ProductName = "Rice 5kg", Price = 8m, Stock = 50, Category = category, SellerId = Green };
        Db.Products.AddRange(charger, backpack, rice);
        Db.SaveChanges();
        (Charger, Backpack, Rice) = (charger.ProductId, backpack.ProductId, rice.ProductId);
    }

    // ------------------------------------------------------------------ services

    public IMarketplaceSettings Marketplace => new MarketplaceSettings(Db, Cache);
    public ICouponService Coupons => new CouponService(Db, L);
    public IDeliveryService Delivery => new DeliveryService(Db, Options.Create(Settings));
    public ILoyaltyService Loyalty => new LoyaltyService(Db, Marketplace, Notifier, L, NullLogger<LoyaltyService>.Instance);
    public IOrderService Orders => new OrderService(Db, Options.Create(Settings), Coupons, Delivery, Notifier, Loyalty, NullLogger<OrderService>.Instance, L);

    // ------------------------------------------------------------------ helpers

    /// <summary>Puts products in the buyer's cart (quantity per product id).</summary>
    public async Task AddToCartAsync(params (int ProductId, int Quantity)[] items)
    {
        var cart = await Db.Carts.Include(c => c.Items).FirstOrDefaultAsync(c => c.BuyerId == Buyer);
        if (cart is null) { cart = new Cart { BuyerId = Buyer }; Db.Carts.Add(cart); }
        foreach (var (id, qty) in items)
        {
            var p = await Db.Products.FindAsync(id);
            cart.Items.Add(new CartItem { ProductId = id, Quantity = qty, UnitPriceAtAdd = p!.Price });
        }
        await Db.SaveChangesAsync();
    }

    public async Task AddCouponToCartAsync(string code, string? sellerId)
    {
        var cart = await Db.Carts.FirstAsync(c => c.BuyerId == Buyer);
        Db.CartCoupons.Add(new CartCoupon { CartId = cart.CartId, Code = code, SellerId = sellerId });
        await Db.SaveChangesAsync();
    }

    public async Task<Coupon> CreateCouponAsync(string code, CouponType type, decimal value, string? sellerId = null, decimal minSubtotal = 0)
    {
        var c = new Coupon { Code = code, Type = type, Value = value, SellerId = sellerId, MinSubtotal = minSubtotal };
        Db.Coupons.Add(c);
        await Db.SaveChangesAsync();
        return c;
    }

    public async Task GivePointsAsync(int points)
    {
        Db.PointsTransactions.Add(new PointsTransaction { UserId = Buyer, Points = points, Reason = PointsReason.AdminAdjust, Note = "test" });
        await Db.SaveChangesAsync();
    }

    public static CheckoutViewModel Checkout(PaymentMethod method = PaymentMethod.CashOnDelivery, string province = Provinces.PhnomPenh, bool usePoints = false) => new()
    {
        RecipientName = "Sok Dara", Phone = "012345678", ShippingAddress = "St 271", Province = province,
        PaymentMethod = method, TransferReference = method == PaymentMethod.BankTransfer ? "REF123" : null, UsePoints = usePoints
    };

    /// <summary>Checks out the cart and returns the saved order, read fresh from the database.</summary>
    public async Task<Order> PlaceOrderAsync(CheckoutViewModel? input = null)
    {
        var result = await Orders.PlaceOrderAsync(Buyer, input ?? Checkout());
        Assert.True(result.Succeeded, result.Error);
        return await ReloadOrderAsync(result.Value!.OrderId);
    }

    public async Task<Order> ReloadOrderAsync(int orderId)
    {
        Db.ChangeTracker.Clear();
        return await Db.Orders.Include(o => o.Items).Include(o => o.Payment).Include(o => o.Coupons).Include(o => o.Transactions)
            .AsNoTracking().FirstAsync(o => o.OrderId == orderId);
    }

    public async Task<int> StockAsync(int productId)
    {
        Db.ChangeTracker.Clear();
        return (await Db.Products.AsNoTracking().FirstAsync(p => p.ProductId == productId)).Stock;
    }

    /// <summary>Marks an online order as paid, like a confirmed card or KHQR payment.</summary>
    public async Task MarkPaidAsync(int orderId)
    {
        var r = await Orders.MarkPaidAsync(orderId, "test");
        Assert.True(r.Succeeded, r.Error);
        Db.ChangeTracker.Clear();
    }

    public void Dispose()
    {
        Db.Dispose();
        database.Dispose();
        Cache.Dispose();
    }
}

/// <summary>Returns the English text with its {0} values filled in, like the site does for English visitors.</summary>
public sealed class EnglishLocalizer : IStringLocalizer<SharedResource>
{
    public LocalizedString this[string name] => new(name, name);
    public LocalizedString this[string name, params object[] arguments] => new(name, string.Format(CultureInfo.InvariantCulture, name, arguments));
    public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
}
