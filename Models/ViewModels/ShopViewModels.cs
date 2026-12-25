using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using OnlineStore.Helpers;

namespace OnlineStore.Models.ViewModels;

public class ProductSearchViewModel
{
    public string? Search { get; set; }
    public int? CategoryId { get; set; }
    public string? SellerId { get; set; }

    [Display(Name = "Min price")]
    public decimal? MinPrice { get; set; }

    [Display(Name = "Max price")]
    public decimal? MaxPrice { get; set; }

    [Display(Name = "In stock only")]
    public bool InStock { get; set; }
    /// <summary>Only products with a running sale.</summary>
    public bool OnSale { get; set; }

    [Display(Name = "Rating")]
    public int? MinRating { get; set; }

    public string Sort { get; set; } = "newest";
    public int Page { get; set; } = 1;

    /// <summary>Only products in this marketplace flash sale (the sale page).</summary>
    public int? FlashSaleId { get; set; }
    /// <summary>Search the exact words (no typo correction).</summary>
    public bool Exact { get; set; }

    [BindNever] public string? CorrectedSearch { get; set; }
    /// <summary>Set by the page: look in the long descriptions too (only when names, stores and categories give too few results).</summary>
    [BindNever] public bool SearchInDescription { get; set; }
    /// <summary>Set by the page: the words of the search and the stores and categories they match.</summary>
    [BindNever] public OnlineStore.Services.SearchPlan? SearchPlan { get; set; }
    [BindNever] public FlashSale? FlashSale { get; set; }

    [BindNever] public PaginatedList<Product>? Results { get; set; }
    [BindNever] public List<Category> Categories { get; set; } = [];
    [BindNever] public ApplicationUser? Seller { get; set; }
}

/// <summary>A "buy together" offer that a buyer can add to the cart from a product page.</summary>
public class BundleOffer
{
    public Bundle Bundle { get; set; } = null!;
    public List<(Product Product, int Quantity)> Parts { get; set; } = [];
    public decimal RegularPrice => Parts.Sum(p => p.Product.CurrentPrice * p.Quantity);
    public decimal Savings => RegularPrice - Bundle.Price;
}

public class ProductDetailsViewModel
{
    public List<BundleOffer> Bundles { get; set; } = [];
    public Product Product { get; set; } = null!;
    public List<Product> Related { get; set; } = [];
    /// <summary>Products other buyers ordered together with this one.</summary>
    public List<Product> AlsoBought { get; set; } = [];
    public int InCart { get; set; }
    public int MaxQuantity { get; set; }
    /// <summary>Delivery for this product to the buyer's province (null province = not known).</summary>
    public string? DeliveryProvince { get; set; }
    public decimal DeliveryFee { get; set; }
    public bool NoDelivery { get; set; }
    public decimal DeliveryFrom { get; set; }
    public decimal? FreeOver { get; set; }
    public List<Review> Reviews { get; set; } = [];
    public int[] RatingCounts { get; set; } = new int[5];
    /// <summary>The signed-in buyer received this product and may review it.</summary>
    public bool CanReview { get; set; }
    public Review? MyReview { get; set; }

    /// <summary>Answered questions everyone can see (newest first).</summary>
    public List<ProductQuestion> Questions { get; set; } = [];
    public int QuestionCount { get; set; }
    /// <summary>The signed-in buyer's own questions still waiting for an answer.</summary>
    public List<ProductQuestion> MyOpenQuestions { get; set; } = [];
}

public record CartLine(CartItem Item, string? Problem, bool PriceChanged)
{
    /// <summary>What a "buy together" bundle takes off this line.</summary>
    public decimal BundleDiscount { get; init; }
}

/// <summary>A coupon in the cart: SellerId = the store it belongs to (null = marketplace coupon).</summary>
public record CartCouponRow(string? SellerId, string? StoreName, string Code, decimal Amount, string? Error);

public class CartViewModel
{
    public List<CartLine> Lines { get; set; } = [];
    public decimal Subtotal { get; set; }
    /// <summary>Sum of the per-store delivery fees.</summary>
    public decimal DeliveryFee { get; set; }
    /// <summary>Province the fees are calculated for (null = not chosen yet: fees are estimates).</summary>
    public string? Province { get; set; }
    public List<OnlineStore.Services.SellerDelivery> Deliveries { get; set; } = [];
    /// <summary>All coupon discounts (store coupons + marketplace coupon).</summary>
    public decimal Discount { get; set; }
    public List<CartCouponRow> Coupons { get; set; } = [];
    /// <summary>"Buy together" bundles that apply to this cart (the seller gives this discount).</summary>
    public List<OnlineStore.Services.AppliedBundle> Bundles { get; set; } = [];
    public decimal BundleDiscount => Bundles.Sum(b => b.Amount);
    public decimal Total => Subtotal - Discount - BundleDiscount + DeliveryFee;
    public bool CanCheckout => Lines.Count > 0 && Lines.All(l => l.Problem is null);
    public int ItemCount => Lines.Sum(l => l.Item.Quantity);
}

public class CheckoutViewModel
{
    [Required, StringLength(100), Display(Name = "Recipient Name")]
    public string RecipientName { get; set; } = "";

    [Required, Phone, StringLength(30), Display(Name = "Phone Number")]
    public string Phone { get; set; } = "";

    [Required, StringLength(300), Display(Name = "Shipping Address")]
    public string ShippingAddress { get; set; } = "";

    [Required(ErrorMessage = "Please choose your province or city."), StringLength(50), Display(Name = "Province / City")]
    public string? Province { get; set; }

    /// <summary>A gift card code that pays part or all of the order.</summary>
    [StringLength(40), Display(Name = "Gift card code (optional)")]
    public string? GiftCardCode { get; set; }

    [StringLength(500), Display(Name = "Delivery Notes (optional)")]
    public string? Notes { get; set; }

    [Display(Name = "Delivery time")]
    public DeliverySlot DeliverySlot { get; set; }

    [Range(-90, 90)] public decimal? Latitude { get; set; }
    [Range(-180, 180)] public decimal? Longitude { get; set; }

    /// <summary>Keep this address in the buyer's saved addresses after the order is placed.</summary>
    [Display(Name = "Save this address for next time")]
    public bool SaveAddress { get; set; }

    [StringLength(40), Display(Name = "Name of this address")]
    public string? SaveAddressLabel { get; set; }

    [Display(Name = "Payment Method")]
    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.CashOnDelivery;

    [StringLength(100), Display(Name = "Bank Transfer Reference")]
    public string? TransferReference { get; set; }

    /// <summary>Pay part of the items with loyalty points.</summary>
    [Display(Name = "Use my points")]
    public bool UsePoints { get; set; }

    /// <summary>Loyalty points the buyer has and what they can take off this order (shown at checkout).</summary>
    [BindNever, ValidateNever] public int PointsBalance { get; set; }
    [BindNever, ValidateNever] public int PointsUsable { get; set; }
    [BindNever, ValidateNever] public decimal PointsValue { get; set; }

    [MustBeTrue(ErrorMessage = "Please confirm your order details.")]
    [Display(Name = "I confirm the items, quantities and shipping address are correct")]
    public bool Confirm { get; set; }

    [BindNever, ValidateNever] public CartViewModel? Cart { get; set; }
}

public class OrderFilterViewModel
{
    public string? Q { get; set; }
    public OrderStatus? Status { get; set; }
    public PaymentStatus? Payment { get; set; }
    public bool RefundDue { get; set; }
    public string? Province { get; set; }
    public int? CourierId { get; set; }

    [DataType(DataType.Date)] public DateOnly? From { get; set; }
    [DataType(DataType.Date)] public DateOnly? To { get; set; }

    public string Sort { get; set; } = "newest";
    public int Page { get; set; } = 1;

    [BindNever] public PaginatedList<Order>? Results { get; set; }
}

/// <summary>The "Export" drop-down: optional date range, Excel and CSV buttons. Hidden = the page's current filters.</summary>
public record ExportBox(string Url, string Label, bool Dates = true, DateOnly? From = null, DateOnly? To = null,
    IReadOnlyDictionary<string, string?>? Hidden = null, string? Csv2Label = null, string? Css = null);

/// <summary>Settings for the shared map pin picker (Views/Shared/_MapPicker.cshtml).</summary>
public record MapPickerModel(string Label, string Help, decimal? Latitude, decimal? Longitude, string LatName = "Latitude", string LngName = "Longitude");
