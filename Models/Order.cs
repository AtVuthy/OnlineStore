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

    /// <summary>The gift card that paid part (or all) of this order, how much it paid, and how much went back onto the card since.</summary>
    public int? GiftCardId { get; set; }
    public GiftCard? GiftCard { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal GiftCardAmount { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal GiftCardReturned { get; set; }

    /// <summary>The VAT inside this order's live lines (after returns). Needs Items loaded.</summary>
    [NotMapped]
    public decimal VatAmount => Items.Where(i => i.FulfilmentStatus != FulfilmentStatus.Cancelled).Sum(i => i.VatAmount);

    /// <summary>What the gift card still pays for on this order.</summary>
    [NotMapped]
    public decimal GiftCardOutstanding => GiftCardAmount - GiftCardReturned;

    /// <summary>What is left to pay with money: the total minus what the gift card still covers.</summary>
    [NotMapped]
    public decimal CashDue => Math.Max(0, TotalAmount - GiftCardOutstanding);

    /// <summary>
    /// The order got cheaper by this much: the gift card gets its value back first (so a cancelled order never turns gift card value into cash),
    /// then the money. Returns what went back onto the card; the caller refunds or lowers the rest.
    /// The card must be loaded (Include GiftCard) whenever the order has one.
    /// </summary>
    public decimal ReturnToGiftCard(decimal amount, string note)
    {
        if (GiftCardId is null || amount <= 0) return 0;
        var card = GiftCard ?? throw new InvalidOperationException("The order's gift card must be loaded.");
        var back = Math.Min(amount, GiftCardOutstanding);
        if (back <= 0) return 0;
        card.Balance += back;
        if (card.IsExpired) card.ExpiresAtUtc = DateTime.UtcNow.AddDays(30);   // the buyer gets a month to use what came back
        card.Entries.Add(new GiftCardEntry { Kind = GiftCardEntryKind.Returned, Amount = back, BalanceAfter = card.Balance, OrderId = OrderId, Note = note });
        GiftCardReturned += back;
        return back;
    }

    /// <summary>
    /// The order got cheaper by this much (an item cancelled, a seller discount, a returned item). Paid: the gift card gets its value back first,
    /// the rest is refunded. Not paid yet: the buyer simply owes less money, and the gift card only gets back what goes beyond that.
    /// </summary>
    public void ApplyReduction(decimal amount, string note)
    {
        if (amount <= 0 || Payment is null) return;
        if (Payment.Status == PaymentStatus.Paid)
            Payment.RefundDue += amount - ReturnToGiftCard(amount, note);
        else if (Payment.Status == PaymentStatus.Pending)
        {
            var newCash = Math.Max(0, Payment.Amount - amount);
            ReturnToGiftCard(amount - (Payment.Amount - newCash), note);
            Payment.Amount = newCash;
        }
    }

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
