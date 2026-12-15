using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace OnlineStore.Models;

public enum GiveawayKind
{
    /// <summary>Winners are picked at random on the draw date; each qualifying order is one entry.</summary>
    [Display(Name = "Lucky draw")] LuckyDraw,
    /// <summary>Each qualifying order gives the buyer one spin of a prize wheel.</summary>
    [Display(Name = "Spin the wheel")] SpinWheel
}

public enum GiveawayStatus
{
    [Display(Name = "Waiting for approval")] Pending,
    [Display(Name = "Approved")] Approved,
    [Display(Name = "Rejected")] Rejected,
    [Display(Name = "Cancelled by the store")] Cancelled,
    [Display(Name = "Stopped by the marketplace")] Stopped,
    /// <summary>Lucky draw: winners were picked.</summary>
    [Display(Name = "Winners picked")] Drawn
}

public enum PrizeType
{
    [Display(Name = "Coupon: % off")] CouponPercent,
    [Display(Name = "Coupon: $ off")] CouponAmount,
    [Display(Name = "Free delivery")] FreeDelivery,
    [Display(Name = "Loyalty points")] Points,
    [Display(Name = "Free product")] FreeProduct,
    /// <summary>Spin the wheel only: an empty slot.</summary>
    [Display(Name = "Try again")] Nothing
}

/// <summary>
/// A store's game for its buyers (Seller Center → Giveaways): a lucky draw on a date, or a prize wheel after each order.
/// The marketplace approves it before it starts.
/// </summary>
public class Giveaway
{
    public const int MaxDays = 62, MaxPrizes = 8, MaxWinners = 50, SpinDaysAfterEnd = 7;

    public int GiveawayId { get; set; }

    [Required, StringLength(450)]
    public string SellerId { get; set; } = "";
    public ApplicationUser? Seller { get; set; }

    public GiveawayKind Kind { get; set; }

    [Required, StringLength(100)]
    public string Title { get; set; } = "";

    [StringLength(500)]
    public string? Description { get; set; }

    /// <summary>Orders delivered from this moment count (UTC).</summary>
    public DateTime StartsAtUtc { get; set; }

    /// <summary>Last moment an order can be delivered to count; the lucky draw happens right after (UTC).</summary>
    public DateTime EndsAtUtc { get; set; }

    /// <summary>The store's part of an order must be at least this much to count.</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal MinOrder { get; set; }

    public GiveawayStatus Status { get; set; } = GiveawayStatus.Pending;

    /// <summary>Why the marketplace rejected or stopped it (shown to the store).</summary>
    [StringLength(500)]
    public string? ReviewNote { get; set; }

    [StringLength(256)]
    public string? ReviewedBy { get; set; }
    public DateTime? ReviewedAtUtc { get; set; }
    public DateTime? DrawnAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public List<GiveawayPrize> Prizes { get; set; } = [];
    public List<GiveawayEntry> Entries { get; set; } = [];

    [NotMapped] public bool IsLive => Status == GiveawayStatus.Approved && StartsAtUtc <= DateTime.UtcNow && EndsAtUtc > DateTime.UtcNow;
    [NotMapped] public bool CanEdit => Status is GiveawayStatus.Pending or GiveawayStatus.Rejected;
    /// <summary>Spins can still be used (until a week after the end).</summary>
    [NotMapped] public bool SpinsOpen => Kind == GiveawayKind.SpinWheel && Status == GiveawayStatus.Approved && EndsAtUtc.AddDays(SpinDaysAfterEnd) > DateTime.UtcNow;
}

/// <summary>A prize of a giveaway. Lucky draw: Quantity = number of winners of this prize. Wheel: a slot with odds (Weight) and a limit (Quantity).</summary>
public class GiveawayPrize
{
    public int GiveawayPrizeId { get; set; }
    public int GiveawayId { get; set; }
    public Giveaway? Giveaway { get; set; }

    public PrizeType Type { get; set; }

    /// <summary>% off, $ off, the most free delivery covers, or the number of points.</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal Value { get; set; }

    public int? ProductId { get; set; }
    public Product? Product { get; set; }

    /// <summary>How many can be won (wheel: the most this slot can give).</summary>
    public int Quantity { get; set; } = 1;

    /// <summary>Wheel only: bigger = more likely (1–100).</summary>
    public int Weight { get; set; } = 10;

    public int SortOrder { get; set; }
}

/// <summary>One entry (lucky draw) or one spin (wheel), earned by one delivered order. Holds the prize when won.</summary>
public class GiveawayEntry
{
    public long GiveawayEntryId { get; set; }
    public int GiveawayId { get; set; }
    public Giveaway? Giveaway { get; set; }

    [Required, StringLength(450)]
    public string BuyerId { get; set; } = "";
    public ApplicationUser? Buyer { get; set; }

    /// <summary>The order that earned it (one entry per order and giveaway).</summary>
    public int OrderId { get; set; }
    public Order? Order { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>Wheel: the spin was used. Lucky draw: the draw has happened.</summary>
    public DateTime? UsedAtUtc { get; set; }

    /// <summary>The prize won (null = not won / "try again").</summary>
    public int? PrizeId { get; set; }
    public GiveawayPrize? Prize { get; set; }

    /// <summary>What the buyer received: the coupon code, or the free order.</summary>
    [StringLength(30)]
    public string? CouponCode { get; set; }
    public int? PrizeOrderId { get; set; }
}
