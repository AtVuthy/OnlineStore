using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace OnlineStore.Models;

public class Payment
{
    public int PaymentId { get; set; }
    public int OrderId { get; set; }
    public Order? Order { get; set; }

    [Display(Name = "Payment Method")]
    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.CashOnDelivery;

    public PaymentStatus Status { get; set; } = PaymentStatus.Pending;

    /// <summary>Bank transfer reference entered by the buyer, verified by an admin.</summary>
    [StringLength(100), Display(Name = "Reference")]
    public string? ProviderReference { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal Amount { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? PaidAtUtc { get; set; }

    [StringLength(256)]
    public string? ConfirmedBy { get; set; }

    /// <summary>Money the buyer paid that must be given back (cancelled items, or a payment that arrived after the order expired).</summary>
    [Column(TypeName = "decimal(18,2)"), Display(Name = "Refund due")]
    public decimal RefundDue { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal RefundedAmount { get; set; }

    public DateTime? RefundedAtUtc { get; set; }

    [NotMapped]
    public bool IsOnline => PaymentMethod is PaymentMethod.Card or PaymentMethod.Khqr;
}
