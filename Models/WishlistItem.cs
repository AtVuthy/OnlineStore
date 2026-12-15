using System.ComponentModel.DataAnnotations.Schema;

namespace OnlineStore.Models;

/// <summary>A product a buyer saved for later (heart button).</summary>
public class WishlistItem
{
    public int WishlistItemId { get; set; }

    public string UserId { get; set; } = "";
    public ApplicationUser? User { get; set; }

    public int ProductId { get; set; }
    public Product? Product { get; set; }

    /// <summary>The price when it was saved, to show "Price dropped".</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal PriceWhenAdded { get; set; }

    /// <summary>The price in the last "price dropped" e-mail; the next e-mail needs a new lower price.</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal? LastAlertPrice { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
