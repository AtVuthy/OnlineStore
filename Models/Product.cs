using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace OnlineStore.Models;

public class Product
{
    public int ProductId { get; set; }

    [Required, StringLength(160), Display(Name = "Product Name")]
    public string ProductName { get; set; } = "";

    [StringLength(2000)]
    public string? Description { get; set; }

    [Range(typeof(decimal), "0.01", "999999999")]
    [Column(TypeName = "decimal(18,2)")]
    public decimal Price { get; set; }

    /// <summary>Discounted price while the sale runs (null = no sale).</summary>
    [Column(TypeName = "decimal(18,2)"), Display(Name = "Sale price ($)")]
    public decimal? SalePrice { get; set; }

    /// <summary>The sale stops at this moment (UTC): midnight after the last sale day.</summary>
    [Display(Name = "Sale ends")]
    public DateTime? SaleEndsAtUtc { get; set; }

    /// <summary>The sale starts at this moment (UTC). Null = straight away. Set by flash sales that start later.</summary>
    public DateTime? SaleStartsAtUtc { get; set; }

    /// <summary>When the seller (or a flash sale) last set the sale price; used for "news from stores you follow".</summary>
    public DateTime? SaleSetAtUtc { get; set; }

    /// <summary>The marketplace flash sale this product joined (its sale price then comes from the campaign).</summary>
    public int? FlashSaleId { get; set; }
    public FlashSale? FlashSale { get; set; }

    /// <summary>True while the sale is running.</summary>
    [NotMapped]
    public bool OnSale => SalePrice is > 0 && SalePrice < Price && SaleEndsAtUtc > DateTime.UtcNow && (SaleStartsAtUtc is null || SaleStartsAtUtc <= DateTime.UtcNow);

    /// <summary>The price buyers pay right now (sale price while the sale runs).</summary>
    [NotMapped]
    public decimal CurrentPrice => OnSale ? SalePrice!.Value : Price;

    /// <summary>Percentage off during the sale, e.g. 18.</summary>
    [NotMapped]
    public int SalePercent => OnSale ? (int)Math.Round(100 - SalePrice!.Value * 100 / Price) : 0;

    [Range(0, int.MaxValue)]
    public int Stock { get; set; }

    public int CategoryId { get; set; }
    public Category? Category { get; set; }

    /// <summary>Identity user ID of the seller who owns this listing.</summary>
    [Required]
    public string SellerId { get; set; } = "";
    public ApplicationUser? Seller { get; set; }

    /// <summary>Cover photo: always the first of <see cref="Images"/> (kept here so lists need no join).</summary>
    [StringLength(300)]
    public string? ImageUrl { get; set; }

    public List<ProductImage> Images { get; set; } = [];

    /// <summary>Options the buyer chooses from (size, colour …). Empty = the product is sold as it is.</summary>
    public List<ProductVariant> Variants { get; set; } = [];

    /// <summary>Label for the options shown to buyers, e.g. "Size / Colour" (null = "Option").</summary>
    [StringLength(60)]
    public string? VariantLabel { get; set; }

    /// <summary>Average of visible reviews (0 when none), kept up to date by ReviewService.</summary>
    [Column(TypeName = "decimal(3,2)")]
    public decimal RatingAverage { get; set; }

    public int RatingCount { get; set; }

    /// <summary>
    /// Pre-order: the day the product is expected (null = not a pre-order). Until that day buyers can order it even though it is not in stock yet;
    /// <see cref="Stock"/> is then the number of pre-orders the seller accepts. After the day it is an ordinary product.
    /// </summary>
    public DateOnly? PreOrderReleaseDate { get; set; }

    [NotMapped]
    public bool IsPreOrder => PreOrderReleaseDate is { } d && d > DateOnly.FromDateTime(DateTime.Now);

    /// <summary>Seller can hide a listing; admin can also deactivate it.</summary>
    [Display(Name = "Listed")]
    public bool IsActive { get; set; } = true;

    /// <summary>Hidden by the marketplace (unlisted by an admin or after reports). Only an admin can list it again.</summary>
    public bool HiddenByAdmin { get; set; }

    /// <summary>Why the marketplace hid it, shown to the seller.</summary>
    [StringLength(500)]
    public string? HiddenReason { get; set; }

    /// <summary>Set by an admin to show the product in "Popular right now" on the home page. The latest pick is shown first. Null = not picked.</summary>
    public DateTime? FeaturedAtUtc { get; set; }

    /// <summary>New products wait for the marketplace when Admin → Settings asks for approval. Only approved products are shown to buyers.</summary>
    public ProductApproval Approval { get; set; } = ProductApproval.Approved;

    /// <summary>Why the marketplace did not approve it, shown to the seller.</summary>
    [StringLength(500)]
    public string? ApprovalNote { get; set; }

    public DateTime? ApprovalCheckedAtUtc { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>Concurrency token: protects stock from being oversold by parallel checkouts.</summary>
    [Timestamp]
    public byte[]? RowVersion { get; set; }
}
