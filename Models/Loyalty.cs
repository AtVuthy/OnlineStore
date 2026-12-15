using System.ComponentModel.DataAnnotations;

namespace OnlineStore.Models;

public enum PointsReason
{
    /// <summary>For a delivered order.</summary>
    [Display(Name = "Earned for a delivered order")] Earned,
    /// <summary>Used as a discount at checkout (negative).</summary>
    [Display(Name = "Used for a discount")] Redeemed,
    /// <summary>Given back because the order using them was cancelled.</summary>
    [Display(Name = "Given back (order cancelled)")] Restored,
    /// <summary>Taken back after a refund.</summary>
    [Display(Name = "Taken back (item refunded)")] Reversed,
    /// <summary>For inviting a friend, or for joining through a friend.</summary>
    [Display(Name = "Invite bonus")] ReferralBonus,
    /// <summary>Changed by the marketplace.</summary>
    [Display(Name = "Changed by the marketplace")] AdminAdjust,
    [Display(Name = "Prize from a store game")] GiveawayPrize
}

/// <summary>One change to a buyer's points. The balance is the sum of all lines.</summary>
public class PointsTransaction
{
    public long Id { get; set; }

    [Required, StringLength(450)]
    public string UserId { get; set; } = "";
    public ApplicationUser? User { get; set; }

    /// <summary>Positive = added, negative = used or taken back.</summary>
    public int Points { get; set; }

    public PointsReason Reason { get; set; }

    public int? OrderId { get; set; }
    public Order? Order { get; set; }

    /// <summary>For earned/reversed points: the order line (an order line earns once).</summary>
    public int? OrderItemId { get; set; }

    [StringLength(200)]
    public string? Note { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
