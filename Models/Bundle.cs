using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace OnlineStore.Models;

/// <summary>
/// "Buy together and save": a seller's offer of several of their products at one price. It is a discount rule, not a product:
/// when a cart holds all the items, the seller's discount is taken off, and the order then has the normal lines of each product
/// (so stock, shipping, returns and payouts work as always).
/// </summary>
public class Bundle
{
    public const int MaxItems = 6;
    public const int MaxQuantity = 10;

    public int BundleId { get; set; }

    [Required, StringLength(100)]
    public string Name { get; set; } = "";

    public string SellerId { get; set; } = "";
    public ApplicationUser? Seller { get; set; }

    /// <summary>What one set costs together.</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal Price { get; set; }

    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public List<BundleItem> Items { get; set; } = [];
}

public class BundleItem
{
    public int BundleItemId { get; set; }
    public int BundleId { get; set; }
    public Bundle? Bundle { get; set; }
    public int ProductId { get; set; }
    public Product? Product { get; set; }
    /// <summary>How many of this product are in one set.</summary>
    public int Quantity { get; set; } = 1;
}
