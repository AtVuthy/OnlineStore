using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace OnlineStore.Models;

public enum GiftCardStatus { Active, Voided }

public enum GiftCardEntryKind
{
    Issued,
    /// <summary>Spent on an order.</summary>
    Used,
    /// <summary>Put back after an order (or part of it) was cancelled or returned.</summary>
    Returned,
    Voided
}

public enum GiftCardPurchaseStatus { Pending, Paid, Declined }

/// <summary>
/// A marketplace gift card: a code worth money that pays for any order in any store. The marketplace funds it (sellers are paid in full),
/// the balance carries over, it expires after a time, and the value of a cancelled or returned order goes back onto the card.
/// </summary>
public class GiftCard
{
    public const decimal MinAmount = 5m;
    public const decimal MaxAmount = 500m;
    public const int DefaultMonths = 12;
    public const int MaxMonths = 36;

    public int GiftCardId { get; set; }

    /// <summary>"GC-XXXX-XXXX-XXXX-XXXX" (letters and digits that can't be mixed up). A code is a bearer instrument: anyone who has it can spend it.</summary>
    [Required, StringLength(32)]
    public string Code { get; set; } = "";

    [Column(TypeName = "decimal(18,2)")]
    public decimal InitialAmount { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal Balance { get; set; }

    public GiftCardStatus Status { get; set; } = GiftCardStatus.Active;
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>Who issued it: an admin's name, or "purchase".</summary>
    [StringLength(256)]
    public string? IssuedBy { get; set; }

    /// <summary>The buyer who bought it (null = issued by the marketplace).</summary>
    public string? BuyerId { get; set; }

    [StringLength(100)] public string? RecipientName { get; set; }
    [StringLength(256)] public string? RecipientEmail { get; set; }
    [StringLength(300)] public string? Message { get; set; }

    public DateTime? VoidedAtUtc { get; set; }
    [StringLength(300)] public string? VoidReason { get; set; }

    /// <summary>Concurrency token: two checkouts can't spend the same balance twice.</summary>
    [Timestamp]
    public byte[]? RowVersion { get; set; }

    public List<GiftCardEntry> Entries { get; set; } = [];

    [NotMapped] public bool IsExpired => ExpiresAtUtc <= DateTime.UtcNow;
    [NotMapped] public bool IsUsable => Status == GiftCardStatus.Active && !IsExpired && Balance > 0;
}

/// <summary>One line of a card's history: what happened, how much, and the balance afterwards.</summary>
public class GiftCardEntry
{
    public int GiftCardEntryId { get; set; }
    public int GiftCardId { get; set; }
    public GiftCard? GiftCard { get; set; }
    public GiftCardEntryKind Kind { get; set; }

    /// <summary>Positive adds to the card, negative takes from it.</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal Amount { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal BalanceAfter { get; set; }

    public int? OrderId { get; set; }
    public Order? Order { get; set; }

    [StringLength(300)]
    public string? Note { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>A buyer's request to buy a gift card by bank transfer. The card is made when the marketplace has seen the money.</summary>
public class GiftCardPurchase
{
    public int GiftCardPurchaseId { get; set; }
    public string BuyerId { get; set; } = "";
    public ApplicationUser? Buyer { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal Amount { get; set; }

    [StringLength(100)] public string? RecipientName { get; set; }
    /// <summary>Where the card is sent (null = to the buyer).</summary>
    [StringLength(256)] public string? RecipientEmail { get; set; }
    [StringLength(300)] public string? Message { get; set; }

    [Required, StringLength(100)]
    public string TransferReference { get; set; } = "";

    public GiftCardPurchaseStatus Status { get; set; } = GiftCardPurchaseStatus.Pending;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ProcessedAtUtc { get; set; }
    [StringLength(256)] public string? ProcessedBy { get; set; }
    [StringLength(300)] public string? Note { get; set; }

    public int? GiftCardId { get; set; }
    public GiftCard? GiftCard { get; set; }
}
