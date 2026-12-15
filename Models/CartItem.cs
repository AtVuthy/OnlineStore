using System.ComponentModel.DataAnnotations.Schema;

namespace OnlineStore.Models;

public class CartItem
{
    public int CartItemId { get; set; }
    public int CartId { get; set; }
    public Cart? Cart { get; set; }
    public int ProductId { get; set; }
    public Product? Product { get; set; }
    public int Quantity { get; set; }

    /// <summary>The chosen option (size, colour …), when the product has options.</summary>
    public int? ProductVariantId { get; set; }
    public ProductVariant? Variant { get; set; }

    /// <summary>Current price: the option's own price or the product's.</summary>
    [NotMapped]
    public decimal UnitPrice => Variant?.Price ?? Product!.CurrentPrice;   // sale price while a sale runs

    /// <summary>Units that can still be bought: of the option, or of the product.</summary>
    [NotMapped]
    public int Available => Variant?.Stock ?? Product!.Stock;

    /// <summary>Price when added. Checkout always charges the current price; this is used to flag changes.</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal UnitPriceAtAdd { get; set; }
}
