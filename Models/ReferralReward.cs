using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace OnlineStore.Models;

/// <summary>
/// Invite bonus in MONEY for sellers and drivers. When an invited seller makes a first sale (or an invited driver a first delivery)
/// that is already payable, both the new partner and the one who invited them get a reward. It joins the payout of its owner
/// (seller payout or driver payout), so the marketplace pays it with the next bank transfer.
/// </summary>
public class ReferralReward
{
    public int ReferralRewardId { get; set; }

    /// <summary>Who receives the money.</summary>
    public string UserId { get; set; } = "";
    public ApplicationUser? User { get; set; }

    /// <summary>The invited partner this reward is about (not a foreign key: the account may be deleted later).</summary>
    [StringLength(450)] public string FriendId { get; set; } = "";

    /// <summary>True for the one who invited, false for the invited partner.</summary>
    public bool ForInviter { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal Amount { get; set; }

    [StringLength(200)] public string Note { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>The payout that includes this reward (null = still available).</summary>
    public int? PayoutId { get; set; }
    public SellerPayout? Payout { get; set; }
}
