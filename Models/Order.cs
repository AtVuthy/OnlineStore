using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace OnlineStore.Models;

public class Order
{
    public int OrderId { get; set; }

    [Required, StringLength(20), Display(Name = "Order #")]
    public string OrderNumber { get; set; } = "";

    public string BuyerId { get; set; } = "";
    public ApplicationUser? Buyer { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public OrderStatus Status { get; set; } = OrderStatus.Pending;

    [Required, StringLength(100), Display(Name = "Recipient")]
    public string RecipientName { get; set; } = "";

    [Required, StringLength(30)]
    public string Phone { get; set; } = "";

    [Required, StringLength(300), Display(Name = "Shipping Address")]
    public string ShippingAddress { get; set; } = "";

    /// <summary>Delivery province (null for orders placed before provinces existed).</summary>
    [StringLength(50), Display(Name = "Province / City")]
    public string? Province { get; set; }

    [StringLength(500)]
    public string? Notes { get; set; }

    /// <summary>Part of the day the buyer wants the delivery.</summary>
    [Display(Name = "Delivery time")]
    public DeliverySlot DeliverySlot { get; set; }

    /// <summary>Map pin (optional): helps the driver find the place.</summary>
    [Column(TypeName = "decimal(9,6)")] public decimal? Latitude { get; set; }
    [Column(TypeName = "decimal(9,6)")] public decimal? Longitude { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal Subtotal { get; set; }

    [Column(TypeName = "decimal(18,2)"), Display(Name = "Delivery Fee")]
    public decimal DeliveryFee { get; set; }

    /// <summary>Total of all discounts (coupons and seller discounts) on the live lines.</summary>
    [Column(TypeName = "decimal(18,2)"), Display(Name = "Discount")]
    public decimal DiscountAmount { get; set; }

    [Column(TypeName = "decimal(18,2)"), Display(Name = "Total")]
    public decimal TotalAmount { get; set; }

    /// <summary>Loyalty points used on this order, and the dollars they took off (already inside <see cref="DiscountAmount"/>).</summary>
    public int PointsUsed { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal PointsDiscount { get; set; }

    public DateTime? CancelledAtUtc { get; set; }

    [StringLength(500)]
    public string? CancellationReason { get; set; }

    public ICollection<OrderItem> Items { get; set; } = new List<OrderItem>();
    public Payment? Payment { get; set; }
    public ICollection<PaymentTransaction> Transactions { get; set; } = new List<PaymentTransaction>();
    public ICollection<PaymentRefund> Refunds { get; set; } = new List<PaymentRefund>();
    public ICollection<OrderCoupon> Coupons { get; set; } = new List<OrderCoupon>();
    public ICollection<OrderSellerDiscount> SellerDiscounts { get; set; } = new List<OrderSellerDiscount>();
    public ICollection<DeliveryJob> Jobs { get; set; } = new List<DeliveryJob>();
}
