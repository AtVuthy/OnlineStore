using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace OnlineStore.Models;

public enum ReturnReason
{
    [Display(Name = "Damaged or broken")] Damaged,
    [Display(Name = "Wrong item or option")] WrongItem,
    [Display(Name = "Not as described")] NotAsDescribed,
    [Display(Name = "Parts missing")] MissingParts,
    [Display(Name = "Doesn't work")] Defective,
    [Display(Name = "Other")] Other
}

public enum ReturnStatus
{
    /// <summary>Waiting for the seller's answer.</summary>
    [Display(Name = "Waiting for the store")] Requested,
    /// <summary>The seller agreed; the buyer sends the item back.</summary>
    [Display(Name = "Approved: send it back")] Approved,
    /// <summary>The seller said no; the buyer can ask the marketplace to decide.</summary>
    [Display(Name = "Refused by the store")] Rejected,
    /// <summary>The buyer asked the marketplace team to decide.</summary>
    [Display(Name = "Marketplace is deciding")] Disputed,
    /// <summary>Money goes back to the buyer (Payment.RefundDue).</summary>
    [Display(Name = "Refunded")] Refunded,
    /// <summary>The marketplace decided against the return; final.</summary>
    [Display(Name = "Closed")] Closed,
    [Display(Name = "Withdrawn")] Cancelled
}

/// <summary>A buyer's request to return (part of) a delivered item, or to report a problem with it.</summary>
public class ReturnRequest
{
    public int ReturnRequestId { get; set; }

    [StringLength(20)]
    public string ReturnNumber { get; set; } = "";

    public int OrderItemId { get; set; }
    public OrderItem? OrderItem { get; set; }

    public string BuyerId { get; set; } = "";
    public ApplicationUser? Buyer { get; set; }

    public string SellerId { get; set; } = "";
    public ApplicationUser? Seller { get; set; }

    [Range(1, 1000)]
    public int Quantity { get; set; } = 1;

    /// <summary>The VAT that goes back with this refund (the store's VAT report is lowered by it).</summary>
    [System.ComponentModel.DataAnnotations.Schema.Column(TypeName = "decimal(18,2)")]
    public decimal VatReturned { get; set; }

    public ReturnReason Reason { get; set; }

    [Required, StringLength(1000)]
    public string Description { get; set; } = "";

    /// <summary>Up to 3 photo file names in App_Data/returns, separated by ';'.</summary>
    [StringLength(400)]
    public string? Photos { get; set; }

    public ReturnStatus Status { get; set; } = ReturnStatus.Requested;

    /// <summary>Loyalty points earned for the refunded units were taken back.</summary>
    public bool PointsReversed { get; set; }

    /// <summary>The seller's answer: return address / instructions, or why they refused.</summary>
    [StringLength(1000)]
    public string? SellerNote { get; set; }

    /// <summary>The marketplace team's decision note.</summary>
    [StringLength(1000)]
    public string? AdminNote { get; set; }

    /// <summary>Refund without sending the item back (cheap items, or the item is useless).</summary>
    public bool KeepItem { get; set; }

    /// <summary>What the buyer gets back: their share of the line after discounts (no delivery fee).</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal RefundAmount { get; set; }

    /// <summary>Taken back from the seller's earning for the line.</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal SellerDeduction { get; set; }

    /// <summary>Commission the marketplace gives back.</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal CommissionReturned { get; set; }

    public bool Restocked { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? AnsweredAtUtc { get; set; }
    public DateTime? DisputedAtUtc { get; set; }
    public DateTime? ClosedAtUtc { get; set; }

    [Timestamp]
    public byte[]? RowVersion { get; set; }

    [NotMapped]
    public string[] PhotoList => (Photos ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries);

    [NotMapped]
    public bool IsOpen => Status is ReturnStatus.Requested or ReturnStatus.Approved or ReturnStatus.Rejected or ReturnStatus.Disputed;
}
