using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace OnlineStore.Models;

/// <summary>
/// One option of a product a buyer must choose, e.g. "M / Red". Each option has its own stock and, if set, its own price.
/// When a product has options, Product.Stock is kept as the sum of their stock, so lists and filters keep working.
/// </summary>
public class ProductVariant
{
    public int ProductVariantId { get; set; }
    public int ProductId { get; set; }
    public Product? Product { get; set; }

    [Required, StringLength(80)]
    public string Name { get; set; } = "";

    /// <summary>Own price; null = the product's price.</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal? Price { get; set; }

    [Range(0, int.MaxValue)]
    public int Stock { get; set; }

    public int SortOrder { get; set; }

    /// <summary>Concurrency token: protects the option's stock from being oversold.</summary>
    [Timestamp]
    public byte[]? RowVersion { get; set; }

    [NotMapped]
    public decimal EffectivePrice => Price ?? Product?.Price ?? 0;
}
