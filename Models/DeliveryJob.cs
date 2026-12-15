using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace OnlineStore.Models;

/// <summary>
/// A marketplace delivery: one seller's items of one order, carried by an approved driver.
/// Open → Accepted (driver going to the store) → PickedUp (on the way) → Delivered (buyer gave the 4-digit code).
/// The delivery fee goes to the driver.
/// </summary>
public class DeliveryJob
{
    public int DeliveryJobId { get; set; }

    public int OrderId { get; set; }
    public Order? Order { get; set; }

    public string SellerId { get; set; } = "";
    public ApplicationUser? Seller { get; set; }

    public string? DriverId { get; set; }
    public ApplicationUser? Driver { get; set; }

    /// <summary>The seller's favourite driver: only they see the job until the offer runs out.</summary>
    public string? OfferedToDriverId { get; set; }
    public DateTime? OfferExpiresAtUtc { get; set; }

    public JobStatus Status { get; set; } = JobStatus.Open;

    [StringLength(50)]
    public string Province { get; set; } = "";

    [StringLength(400)]
    public string PickupAddress { get; set; } = "";

    /// <summary>Store's map pin when the job was made (null when the store has none).</summary>
    [Column(TypeName = "decimal(9,6)")] public decimal? PickupLatitude { get; set; }
    [Column(TypeName = "decimal(9,6)")] public decimal? PickupLongitude { get; set; }

    /// <summary>The delivery fee (what the driver earns).</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal Fee { get; set; }

    /// <summary>Cash the driver collects from the buyer (cash on delivery), set at delivery.</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal CashCollected { get; set; }

    /// <summary>When an admin received the collected cash from the driver.</summary>
    public DateTime? CashSettledAtUtc { get; set; }

    /// <summary>The buyer shows this code to the driver when the parcel arrives.</summary>
    [StringLength(4)]
    public string Code { get; set; } = "";

    /// <summary>Wrong codes typed by the driver; after 5 the job is locked for safety (4-digit codes must not be guessable).</summary>
    public int WrongCodeAttempts { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? AcceptedAtUtc { get; set; }
    public DateTime? PickedUpAtUtc { get; set; }
    public DateTime? DeliveredAtUtc { get; set; }
    public DateTime? CancelledAtUtc { get; set; }

    [StringLength(300)]
    public string? Note { get; set; }

    /// <summary>The buyer's rating of the driver after delivery (1–5 stars), once per delivery.</summary>
    [Range(1, 5)]
    public int? DriverRating { get; set; }

    [StringLength(500)]
    public string? DriverRatingComment { get; set; }

    public DateTime? RatedAtUtc { get; set; }

    /// <summary>The payout that paid this delivery fee to the driver.</summary>
    public int? PayoutId { get; set; }
    public SellerPayout? Payout { get; set; }

    public List<OrderItem> Items { get; set; } = [];

    [Timestamp]
    public byte[]? RowVersion { get; set; }

    [NotMapped]
    public bool IsActive => Status is JobStatus.Open or JobStatus.Accepted or JobStatus.PickedUp;
}
