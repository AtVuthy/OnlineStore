using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace OnlineStore.Models;

/// <summary>Cambodia's 24 provinces and the capital. The English name is stored; the UI translates it.</summary>
public static class Provinces
{
    public const string PhnomPenh = "Phnom Penh";

    public static readonly string[] All =
    [
        PhnomPenh, "Banteay Meanchey", "Battambang", "Kampong Cham", "Kampong Chhnang", "Kampong Speu", "Kampong Thom",
        "Kampot", "Kandal", "Kep", "Koh Kong", "Kratie", "Mondulkiri", "Oddar Meanchey", "Pailin", "Preah Sihanouk",
        "Preah Vihear", "Prey Veng", "Pursat", "Ratanakiri", "Siem Reap", "Stung Treng", "Svay Rieng", "Takeo", "Tbong Khmum"
    ];

    public static bool IsValid(string? name) => name is not null && All.Contains(name);
}

/// <summary>
/// Delivery prices of one seller (SellerId set) or the marketplace defaults (SellerId null),
/// used for sellers who have not set their own.
/// </summary>
public class DeliveryProfile
{
    public int DeliveryProfileId { get; set; }

    public string? SellerId { get; set; }
    public ApplicationUser? Seller { get; set; }

    /// <summary>Fee for provinces without their own price.</summary>
    [Column(TypeName = "decimal(18,2)"), Range(typeof(decimal), "0", "1000"), Display(Name = "Default delivery fee ($)")]
    public decimal DefaultFee { get; set; } = 3m;

    /// <summary>Free delivery when this seller's items in one order reach this amount (null = never free).</summary>
    [Column(TypeName = "decimal(18,2)"), Range(typeof(decimal), "0.01", "1000000"), Display(Name = "Free delivery over ($)")]
    public decimal? FreeOver { get; set; }

    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public List<DeliveryRate> Rates { get; set; } = [];
}

/// <summary>A province with its own price, or one the seller does not deliver to.</summary>
public class DeliveryRate
{
    public int DeliveryRateId { get; set; }
    public int DeliveryProfileId { get; set; }
    public DeliveryProfile? Profile { get; set; }

    [Required, StringLength(50)]
    public string Province { get; set; } = "";

    /// <summary>null = use the profile's default fee.</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal? Fee { get; set; }

    /// <summary>The seller does not deliver to this province.</summary>
    public bool NoDelivery { get; set; }
}
