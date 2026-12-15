using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace OnlineStore.Models;

/// <summary>A coupon code in a buyer's cart: one per store (SellerId) plus one marketplace coupon (SellerId null).</summary>
public class CartCoupon
{
    public int CartCouponId { get; set; }
    public int CartId { get; set; }
    public Cart? Cart { get; set; }

    /// <summary>The store whose box the code was entered in; null = the marketplace coupon.</summary>
    public string? SellerId { get; set; }

    [Required, StringLength(30)]
    public string Code { get; set; } = "";
}

/// <summary>A coupon used on an order, with the discount it gave.</summary>
public class OrderCoupon
{
    public int OrderCouponId { get; set; }
    public int OrderId { get; set; }
    public Order? Order { get; set; }

    public int? CouponId { get; set; }
    public Coupon? Coupon { get; set; }

    [Required, StringLength(30)]
    public string Code { get; set; } = "";

    /// <summary>The store that pays this discount; null = the marketplace pays.</summary>
    public string? SellerId { get; set; }
    public ApplicationUser? Seller { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal Amount { get; set; }
}

/// <summary>A discount a seller gives on their part of an order before delivery (e.g. damaged box). Paid by the seller.</summary>
public class OrderSellerDiscount
{
    public int OrderSellerDiscountId { get; set; }
    public int OrderId { get; set; }
    public Order? Order { get; set; }

    public string SellerId { get; set; } = "";
    public ApplicationUser? Seller { get; set; }

    /// <summary>The discount actually given (after any cap).</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal Amount { get; set; }

    /// <summary>Set when the seller entered a percentage instead of an amount.</summary>
    [Column(TypeName = "decimal(5,2)")]
    public decimal? Percent { get; set; }

    [Required, StringLength(300)]
    public string Reason { get; set; } = "";

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>A delivery company (J&T Express, Grab…) or the seller's own driver.</summary>
public class Courier
{
    public int CourierId { get; set; }

    [Required, StringLength(80), Display(Name = "Name")]
    public string Name { get; set; } = "";

    [StringLength(40), Display(Name = "Phone")]
    public string? Phone { get; set; }

    /// <summary>Tracking page; {0} is replaced by the tracking number. Empty = no tracking link.</summary>
    [StringLength(300), Display(Name = "Tracking page")]
    public string? TrackingUrl { get; set; }

    /// <summary>"Own delivery": the seller's driver. The seller enters the driver's name and phone.</summary>
    [Display(Name = "Seller's own driver")]
    public bool IsOwnDelivery { get; set; }

    [Display(Name = "Active")]
    public bool IsActive { get; set; } = true;

    public int SortOrder { get; set; }

    /// <summary>Tracking link for a number, or null when the courier has no tracking page.</summary>
    public string? TrackingLink(string? trackingNumber) =>
        string.IsNullOrWhiteSpace(TrackingUrl) || string.IsNullOrWhiteSpace(trackingNumber) || !TrackingUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? null
            : TrackingUrl.Contains("{0}") ? TrackingUrl.Replace("{0}", Uri.EscapeDataString(trackingNumber.Trim())) : TrackingUrl;
}

/// <summary>Couriers a seller works with (their short list when shipping); one can be the default.</summary>
public class SellerCourier
{
    public int SellerCourierId { get; set; }
    public string SellerId { get; set; } = "";
    public ApplicationUser? Seller { get; set; }
    public int CourierId { get; set; }
    public Courier? Courier { get; set; }
    public bool IsDefault { get; set; }
}
