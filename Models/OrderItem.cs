using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace OnlineStore.Models;

public class OrderItem
{
    public int OrderItemId { get; set; }
    public int OrderId { get; set; }
    public Order? Order { get; set; }

    public int ProductId { get; set; }
    public Product? Product { get; set; }

    /// <summary>Name snapshot so the order stays readable if the product is renamed or removed; includes the option, e.g. "T-shirt (M / Red)".</summary>
    [StringLength(250)]
    public string ProductName { get; set; } = "";

    /// <summary>The option that was bought (null when the product has none, or the option was removed later).</summary>
    public int? ProductVariantId { get; set; }
    public ProductVariant? Variant { get; set; }

    /// <summary>Snapshot of the option's name, e.g. "M / Red".</summary>
    [StringLength(80)]
    public string? VariantName { get; set; }

    public string SellerId { get; set; } = "";
    public ApplicationUser? Seller { get; set; }

    public int Quantity { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal UnitPrice { get; set; }

    public FulfilmentStatus FulfilmentStatus { get; set; } = FulfilmentStatus.Pending;

    [StringLength(100), Display(Name = "Tracking #")]
    public string? TrackingNumber { get; set; }

    public DateTime? ShippedAtUtc { get; set; }
    public DateTime? DeliveredAtUtc { get; set; }

    /// <summary>All discounts on this line: marketplace coupon + store coupon + seller discount.</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal DiscountAmount { get; set; }

    /// <summary>Share of the marketplace coupon (paid by the marketplace).</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal PlatformDiscount { get; set; }

    /// <summary>Share of the store's own coupon (paid by the seller).</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal StoreDiscount { get; set; }

    /// <summary>Share of the discount the seller gave by hand before delivery (paid by the seller).</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal ManualDiscount { get; set; }

    /// <summary>The marketplace driver job carrying this item (null = the seller ships it with a courier).</summary>
    public int? DeliveryJobId { get; set; }
    public DeliveryJob? DeliveryJob { get; set; }

    /// <summary>Delivery company chosen when the item was shipped (name kept for history).</summary>
    public int? CourierId { get; set; }
    public Courier? Courier { get; set; }

    [StringLength(80), Display(Name = "Delivery company")]
    public string? CourierName { get; set; }

    [StringLength(80), Display(Name = "Driver")]
    public string? DriverName { get; set; }

    [StringLength(40), Display(Name = "Driver phone")]
    public string? DriverPhone { get; set; }

    /// <summary>Marketplace commission in percent, frozen when the order is placed.</summary>
    [Column(TypeName = "decimal(5,2)")]
    public decimal CommissionRate { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal CommissionAmount { get; set; }

    /// <summary>What the seller receives for this line: line total − seller-funded discount − commission.</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal SellerEarning { get; set; }

    /// <summary>This line's share of its seller's delivery fee. The seller ships, so it is added to the seller's earning.</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal DeliveryShare { get; set; }

    /// <summary>
    /// This line's part of the marketplace driver's fee, taken from the seller's earning (0 = the seller ships it).
    /// It is the buyer's delivery share, plus a top-up from the seller when they gave free delivery.
    /// </summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal DriverFee { get; set; }

    /// <summary>The payout that paid this line to the seller (null = not paid out yet).</summary>
    /// <summary>Loyalty points the buyer spent on this line (part of <see cref="PlatformDiscount"/>).</summary>
    public int PointsUsed { get; set; }

    /// <summary>Dollars those points took off this line.</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal PointsDiscount { get; set; }

    /// <summary>Loyalty points the buyer earned for this line once it was delivered.</summary>
    public int PointsEarned { get; set; }

    /// <summary>The loyalty sweep is done with this line (points earned, or spent points given back after a cancel).</summary>
    public bool PointsSettled { get; set; }

    /// <summary>VAT rate (percent) charged on this line when the order was placed: 0 for a store that is not VAT-registered. Frozen, so a later rate change does not touch old orders.</summary>
    [Column(TypeName = "decimal(5,2)")]
    public decimal VatRate { get; set; }

    /// <summary>The delivery share of this line is part of the VAT base too.</summary>
    public bool VatOnDelivery { get; set; }

    /// <summary>The VAT inside what the store sells this line for (price − the store's own discounts, plus delivery when taxed), after returns.</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal VatAmount { get; set; }

    /// <summary>VAT given back because items of this line were returned and refunded.</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal VatReturned { get; set; }

    /// <summary>The part of this line's discount that came from a "buy together" bundle (it is also inside <see cref="StoreDiscount"/>: the seller gives it).</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal BundleDiscount { get; set; }

    [StringLength(100)]
    public string? BundleName { get; set; }

    /// <summary>Pre-order: the seller may not ship this line before this day. Kept as it was when the order was placed, whatever the seller changes later.</summary>
    public DateOnly? ShipFrom { get; set; }

    [NotMapped]
    public bool IsWaitingForRelease => ShipFrom is { } d && d > DateOnly.FromDateTime(DateTime.Now);

    public int? PayoutId { get; set; }
    public SellerPayout? Payout { get; set; }

    public List<ReturnRequest> Returns { get; set; } = [];

    [NotMapped]
    public decimal LineTotal => UnitPrice * Quantity;

    [NotMapped]
    public decimal NetTotal => LineTotal - DiscountAmount;

    /// <summary>Discounts the seller pays (their coupon and their own discount).</summary>
    [NotMapped]
    public decimal SellerPaidDiscount => StoreDiscount + ManualDiscount;

    /// <summary>
    /// Sets the discounts, commission and earning for this line. Commission is taken on what the seller actually sells for
    /// (price − the seller's own discounts), never on delivery; marketplace coupons don't reduce the seller's earning.
    /// </summary>
    public void ApplyMoney(decimal platformDiscount, decimal storeDiscount, decimal commissionRate) =>
        Reprice(platformDiscount, storeDiscount, ManualDiscount, commissionRate);

    /// <summary>Changes the seller's hand-given discount on this line and recalculates the money.</summary>
    public void SetManualDiscount(decimal manual) => Reprice(PlatformDiscount, StoreDiscount, manual, CommissionRate);

    private void Reprice(decimal platform, decimal store, decimal manual, decimal commissionRate)
    {
        PlatformDiscount = platform;
        StoreDiscount = store;
        ManualDiscount = manual;
        DiscountAmount = platform + store + manual;
        CommissionRate = commissionRate;
        var sellerBase = LineTotal - store - manual;
        CommissionAmount = Math.Round(sellerBase * commissionRate / 100m, 2, MidpointRounding.AwayFromZero);
        SellerEarning = sellerBase - CommissionAmount + DeliveryShare - DriverFee;
        RecalculateVat();
    }

    /// <summary>VAT is worked out on what the store really sells for (the same base as commission, so marketplace coupons and points don't lower it), after returns.</summary>
    private void RecalculateVat()
    {
        if (VatRate <= 0) { VatAmount = 0; return; }
        var gross = LineTotal - StoreDiscount - ManualDiscount + (VatOnDelivery ? DeliveryShare : 0);
        VatAmount = Math.Max(0, OnlineStore.Helpers.Vat.Included(gross, VatRate) - VatReturned);
    }

    /// <summary>Changes the delivery share and keeps the earning in step.</summary>
    public void SetDeliveryShare(decimal share)
    {
        SellerEarning += share - DeliveryShare;
        DeliveryShare = share;
        RecalculateVat();
    }

    /// <summary>Changes this line's part of the driver's fee and keeps the earning in step.</summary>
    public void SetDriverFee(decimal fee)
    {
        SellerEarning -= fee - DriverFee;
        DriverFee = fee;
    }
}
