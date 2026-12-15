using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace OnlineStore.Models;

/// <summary>A delivery address a buyer keeps for later checkouts ("Home", "Work" …).</summary>
public class SavedAddress
{
    public const int MaxPerBuyer = 10;

    public int SavedAddressId { get; set; }

    public string UserId { get; set; } = "";
    public ApplicationUser? User { get; set; }

    [Required, StringLength(40), Display(Name = "Name of this address")]
    public string Label { get; set; } = "";

    [Required, StringLength(100), Display(Name = "Recipient Name")]
    public string RecipientName { get; set; } = "";

    [Required, Phone, StringLength(30), Display(Name = "Phone Number")]
    public string Phone { get; set; } = "";

    [Required, StringLength(300), Display(Name = "Shipping Address")]
    public string ShippingAddress { get; set; } = "";

    [Required(ErrorMessage = "Please choose your province or city."), StringLength(50), Display(Name = "Province / City")]
    public string Province { get; set; } = "";

    [StringLength(500), Display(Name = "Delivery Notes (optional)")]
    public string? Notes { get; set; }

    /// <summary>Map pin (optional).</summary>
    [Column(TypeName = "decimal(9,6)")] public decimal? Latitude { get; set; }
    [Column(TypeName = "decimal(9,6)")] public decimal? Longitude { get; set; }

    [Display(Name = "Use this address first")]
    public bool IsDefault { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
