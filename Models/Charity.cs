using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace OnlineStore.Models;

public enum DonationKind { Money, Supplies }
public enum DonationStatus { Pending, Received, Declined }
public enum HandOver { DropOff, Pickup }

/// <summary>A charity campaign made by the marketplace's administrator. Signed-in people give money (bank transfer) or supplies.</summary>
public class CharityCampaign
{
    public const decimal MinDonation = 1m;
    public const decimal MaxDonation = 10000m;
    public const int MaxPendingPerPerson = 10;

    public int CharityCampaignId { get; set; }

    [Required, StringLength(150)]
    public string Title { get; set; } = "";

    [StringLength(300)]
    public string? Summary { get; set; }

    [StringLength(4000)]
    public string? Story { get; set; }

    /// <summary>The money the campaign hopes to raise (null = no goal).</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal? GoalAmount { get; set; }

    /// <summary>Supplies the campaign needs, one per line (shown to donors).</summary>
    [StringLength(1000)]
    public string? NeededSupplies { get; set; }

    public DateOnly? StartsOn { get; set; }
    public DateOnly? EndsOn { get; set; }

    /// <summary>Published: visible and open for gifts (within its dates).</summary>
    public bool IsActive { get; set; } = true;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public List<CharityUpdate> Updates { get; set; } = [];
    public List<CharityDonation> Donations { get; set; } = [];

    [NotMapped]
    public bool IsOpen
    {
        get
        {
            var today = DateOnly.FromDateTime(DateTime.Now);
            return IsActive && (StartsOn is null || StartsOn <= today) && (EndsOn is null || EndsOn >= today);
        }
    }
}

/// <summary>A progress note from the administrator ("we delivered the rice").</summary>
public class CharityUpdate
{
    public int CharityUpdateId { get; set; }
    public int CharityCampaignId { get; set; }
    public CharityCampaign? Campaign { get; set; }

    [Required, StringLength(1000)]
    public string Text { get; set; } = "";

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// One gift: money (a bank transfer the administrator checks) or supplies (the administrator marks them received).
/// It only counts once it is <see cref="DonationStatus.Received"/>.
/// </summary>
public class CharityDonation
{
    public int CharityDonationId { get; set; }
    public int CharityCampaignId { get; set; }
    public CharityCampaign? Campaign { get; set; }

    public string DonorId { get; set; } = "";
    public ApplicationUser? Donor { get; set; }

    public DonationKind Kind { get; set; }

    /// <summary>Money: the amount given (when received, what the administrator saw arrive).</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal Amount { get; set; }

    [StringLength(100)] public string? TransferReference { get; set; }

    /// <summary>Supplies: what the person gives (for example "rice, 20 kg").</summary>
    [StringLength(300)] public string? Supplies { get; set; }
    public HandOver? HandOver { get; set; }
    [StringLength(300)] public string? Address { get; set; }
    [StringLength(40)] public string? Phone { get; set; }

    [StringLength(300)] public string? Message { get; set; }

    /// <summary>Hidden from the public thank-you list. The administrator always sees who it is.</summary>
    public bool IsAnonymous { get; set; }

    public DonationStatus Status { get; set; } = DonationStatus.Pending;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ProcessedAtUtc { get; set; }
    [StringLength(256)] public string? ProcessedBy { get; set; }

    /// <summary>Received: what really came (supplies), or a note. Declined: the reason for the donor.</summary>
    [StringLength(300)] public string? AdminNote { get; set; }
}
