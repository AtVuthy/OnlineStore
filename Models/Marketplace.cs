using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace OnlineStore.Models;

/// <summary>One of up to 8 photos of a product. The first (lowest SortOrder) is the cover.</summary>
public class ProductImage
{
    public int ProductImageId { get; set; }
    public int ProductId { get; set; }
    public Product? Product { get; set; }

    [Required, StringLength(300)]
    public string Url { get; set; } = "";

    public int SortOrder { get; set; }
}

/// <summary>A buyer's rating of a product they received. One review per buyer and product.</summary>
public class Review
{
    public int ReviewId { get; set; }
    public int ProductId { get; set; }
    public Product? Product { get; set; }

    public string BuyerId { get; set; } = "";
    public ApplicationUser? Buyer { get; set; }

    [Range(1, 5)]
    public int Rating { get; set; }

    [StringLength(1000)]
    public string? Comment { get; set; }

    [StringLength(1000), Display(Name = "Seller reply")]
    public string? SellerReply { get; set; }

    public DateTime? RepliedAtUtc { get; set; }

    /// <summary>Hidden by an admin (e.g. abusive). Hidden reviews don't count in the rating.</summary>
    public bool IsHidden { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Discount code. SellerId = null: a marketplace coupon for every product, paid by the marketplace.
/// SellerId set: the seller's own coupon, only for their products and paid by the seller.
/// </summary>
public class Coupon
{
    public int CouponId { get; set; }

    [Required, StringLength(30), RegularExpression("^[A-Za-z0-9_-]+$", ErrorMessage = "Use letters, digits, - or _ only.")]
    public string Code { get; set; } = "";

    public string? SellerId { get; set; }
    public ApplicationUser? Seller { get; set; }

    [StringLength(200)]
    public string? Description { get; set; }

    public CouponType Type { get; set; } = CouponType.Percent;

    [Column(TypeName = "decimal(18,2)"), Range(typeof(decimal), "0.01", "100000")]
    public decimal Value { get; set; }

    [Column(TypeName = "decimal(18,2)"), Display(Name = "Minimum spend ($)"), Range(typeof(decimal), "0", "1000000")]
    public decimal MinSubtotal { get; set; }

    [Column(TypeName = "decimal(18,2)"), Display(Name = "Maximum discount ($)")]
    public decimal? MaxDiscount { get; set; }

    [Display(Name = "Starts")]
    public DateTime? StartsAtUtc { get; set; }

    [Display(Name = "Ends")]
    public DateTime? EndsAtUtc { get; set; }

    [Display(Name = "Total uses allowed"), Range(1, 1_000_000)]
    public int? UsageLimit { get; set; }

    [Display(Name = "Uses per buyer"), Range(1, 1000)]
    public int PerBuyerLimit { get; set; } = 1;

    [Display(Name = "Active")]
    public bool IsActive { get; set; } = true;

    /// <summary>A personal coupon (e.g. a giveaway prize): only this buyer can use it.</summary>
    [StringLength(450)]
    public string? OnlyForUserId { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>Money sent to a seller for delivered and paid order lines.</summary>
public class SellerPayout
{
    [Key]
    public int PayoutId { get; set; }

    public string SellerId { get; set; } = "";
    public ApplicationUser? Seller { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal Amount { get; set; }

    public PayoutStatus Status { get; set; } = PayoutStatus.Requested;

    // Bank details copied from the seller profile when requested
    [StringLength(100)] public string BankName { get; set; } = "";
    [StringLength(100)] public string AccountName { get; set; } = "";
    [StringLength(50)] public string AccountNumber { get; set; } = "";

    public DateTime RequestedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ProcessedAtUtc { get; set; }

    [StringLength(256)]
    public string? ProcessedBy { get; set; }

    /// <summary>Bank transfer reference when paid, or the reason when rejected.</summary>
    [StringLength(300)]
    public string? Note { get; set; }

    public List<OrderItem> Items { get; set; } = [];

    /// <summary>Banner fees taken off this payout (the amount is already net of them).</summary>
    public List<BannerRequest> BannerFees { get; set; } = [];

    /// <summary>Invite bonuses paid with this payout.</summary>
    public List<ReferralReward> Rewards { get; set; } = [];

    /// <summary>Driver payouts: the deliveries whose fees are paid.</summary>
    public List<DeliveryJob> Jobs { get; set; } = [];
}

/// <summary>
/// Money sent back to the buyer through the payment gateway (card or KHQR refund).
/// The row is written as <see cref="RefundStatus.Sending"/> before the gateway is called, so the same money is never sent twice.
/// </summary>
public class PaymentRefund
{
    public int PaymentRefundId { get; set; }
    public int OrderId { get; set; }
    public Order? Order { get; set; }

    /// <summary>The payment that is refunded (a refund can't be more than what that payment brought in).</summary>
    public int PaymentTransactionId { get; set; }
    public PaymentTransaction? Transaction { get; set; }

    [StringLength(20)]
    public string Provider { get; set; } = "";

    [Column(TypeName = "decimal(18,2)")]
    public decimal Amount { get; set; }

    public RefundStatus Status { get; set; } = RefundStatus.Sending;

    /// <summary>Our id for the refund, sent to the gateway when it takes one.</summary>
    [StringLength(20)]
    public string RefundId { get; set; } = "";

    [StringLength(120)]
    public string? ProviderReference { get; set; }

    [StringLength(500)]
    public string? Message { get; set; }

    /// <summary>"Automatic" or the admin who pressed the button.</summary>
    [StringLength(256)]
    public string RequestedBy { get; set; } = "";

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAtUtc { get; set; }
}

/// <summary>One online payment attempt (card or KHQR) for an order.</summary>
public class PaymentTransaction
{
    public int PaymentTransactionId { get; set; }
    public int OrderId { get; set; }
    public Order? Order { get; set; }

    /// <summary>Gateway that handles it: Simulator, PayWay or Bakong.</summary>
    [StringLength(20)]
    public string Provider { get; set; } = "";

    public PaymentMethod Method { get; set; }

    /// <summary>Our unique id sent to the gateway (max 20 characters for ABA PayWay).</summary>
    [StringLength(20)]
    public string TranId { get; set; } = "";

    [Column(TypeName = "decimal(18,2)")]
    public decimal Amount { get; set; }

    [StringLength(3)]
    public string Currency { get; set; } = "USD";

    public TransactionStatus Status { get; set; } = TransactionStatus.Pending;

    /// <summary>KHQR payload shown as a QR code (KHQR only).</summary>
    [StringLength(600)]
    public string? QrString { get; set; }

    /// <summary>MD5 of the KHQR payload, used to look the payment up at Bakong.</summary>
    [StringLength(32)]
    public string? QrMd5 { get; set; }

    /// <summary>Gateway reference (approval code, Bakong hash…).</summary>
    [StringLength(120)]
    public string? ProviderReference { get; set; }

    /// <summary>Simulator only: the decision taken on the simulator page.</summary>
    [StringLength(20)]
    public string? SimulatorDecision { get; set; }

    [StringLength(500)]
    public string? LastMessage { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
    public DateTime? LastCheckedAtUtc { get; set; }
}
