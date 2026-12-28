using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace OnlineStore.Models;

/// <summary>A picture with a heading shown at the top of the home page (Admin → Banners).</summary>
public class Banner
{
    public int BannerId { get; set; }

    [Required, StringLength(100), Display(Name = "Heading")]
    public string Title { get; set; } = "";

    [StringLength(200), Display(Name = "Text under the heading")]
    public string? Subtitle { get; set; }

    [StringLength(300)]
    public string? ImageUrl { get; set; }

    /// <summary>Where the button goes: a page of this shop (/Products?...) or an https:// address.</summary>
    [StringLength(300), Display(Name = "Button link")]
    public string? LinkUrl { get; set; }

    [StringLength(40), Display(Name = "Button text")]
    public string? ButtonText { get; set; }

    /// <summary>Shown from / until (UTC). Empty = no limit.</summary>
    public DateTime? StartsAtUtc { get; set; }
    public DateTime? EndsAtUtc { get; set; }

    [Display(Name = "Order")]
    public int SortOrder { get; set; }

    [Display(Name = "Show on the home page")]
    public bool IsActive { get; set; } = true;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>How the banner looks. Classic = one wide picture with a heading (the first kind). The others show several pictures together.</summary>
    [Display(Name = "Style")]
    public BannerStyle Style { get; set; } = BannerStyle.Classic;

    /// <summary>An optional picture behind the others (styles A, D and E).</summary>
    [StringLength(300)]
    public string? BackgroundImageUrl { get; set; }

    /// <summary>0 = sharp, 1 = soft blur, 2 = very blurred (a stronger tint keeps the words easy to read).</summary>
    public int BackgroundLook { get; set; } = 1;

    public List<BannerImage> Images { get; set; } = [];

    public const int MinImages = 2, MaxImages = 6;

    [NotMapped]
    public bool IsLive => IsActive && (StartsAtUtc is null || StartsAtUtc <= DateTime.UtcNow) && (EndsAtUtc is null || EndsAtUtc > DateTime.UtcNow);
}

/// <summary>The look of a home page banner (what the admin picks in Admin → Banners).</summary>
public enum BannerStyle
{
    Classic = 0,
    /// <summary>A: one big picture with small round ones around it.</summary>
    BigPlate = 1,
    /// <summary>B: the pictures side by side across the whole banner, with a card in the middle.</summary>
    PhotoStrip = 2,
    /// <summary>C: sliding panels; the one under the mouse opens wide.</summary>
    Panels = 3,
    /// <summary>D: tilted pictures like photos on a table.</summary>
    Scrapbook = 4,
    /// <summary>E: round pictures in a row with their names.</summary>
    RoundRow = 5
}

/// <summary>One picture of a banner. It can open a seller's product (ProductId) or any page of the shop / https address (LinkUrl).</summary>
public class BannerImage
{
    public int BannerImageId { get; set; }
    public int BannerId { get; set; }
    public Banner? Banner { get; set; }

    [Required, StringLength(300)]
    public string ImageUrl { get; set; } = "";

    [StringLength(80)]
    public string? Title { get; set; }

    /// <summary>Small text under the title, e.g. the store and price.</summary>
    [StringLength(80)]
    public string? Subtitle { get; set; }

    [StringLength(300)]
    public string? LinkUrl { get; set; }

    public int? ProductId { get; set; }
    public Product? Product { get; set; }

    public int SortOrder { get; set; }
}

public enum BannerRequestStatus { Pending, Approved, Rejected, Cancelled }

/// <summary>A seller asks the marketplace to put one of their products in a home page banner (Seller Center → Promote my products).</summary>
public class BannerRequest
{
    public const int MaxPendingPerSeller = 3;

    public int BannerRequestId { get; set; }

    [Required]
    public string SellerId { get; set; } = "";
    public ApplicationUser? Seller { get; set; }

    public int ProductId { get; set; }
    public Product? Product { get; set; }

    /// <summary>A picture the seller uploaded for the banner. Empty = the product's own photo is copied when approved.</summary>
    [StringLength(300)]
    public string? ImageUrl { get; set; }

    [StringLength(300)]
    public string? Note { get; set; }

    public BannerRequestStatus Status { get; set; } = BannerRequestStatus.Pending;

    /// <summary>The admin's reason (shown to the seller), needed when rejecting.</summary>
    [StringLength(500)]
    public string? AdminNote { get; set; }

    /// <summary>Where it was placed when approved. Empty again if the banner or the picture is removed later.</summary>
    public int? BannerId { get; set; }
    public Banner? Banner { get; set; }
    public int? BannerImageId { get; set; }

    [StringLength(100)]
    public string? ReviewedBy { get; set; }
    public DateTime? ReviewedAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// A marketplace-wide sale with a countdown, e.g. "Khmer New Year sale – 3 days only" (Admin → Flash sales).
/// Sellers add their products; each joined product gets the campaign's discount as its sale price for the campaign's time.
/// </summary>
public class FlashSale
{
    public const int MinPercent = 5, MaxPercent = 90, MaxDays = 14;

    public int FlashSaleId { get; set; }

    [Required, StringLength(100), Display(Name = "Name")]
    public string Name { get; set; } = "";

    [StringLength(500), Display(Name = "Description")]
    public string? Description { get; set; }

    [Range(MinPercent, MaxPercent), Display(Name = "Discount (%)")]
    public int DiscountPercent { get; set; } = 20;

    public DateTime StartsAtUtc { get; set; }
    public DateTime EndsAtUtc { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public List<Product> Products { get; set; } = [];

    [NotMapped] public bool IsRunning => StartsAtUtc <= DateTime.UtcNow && EndsAtUtc > DateTime.UtcNow;
    [NotMapped] public bool IsUpcoming => StartsAtUtc > DateTime.UtcNow;
    [NotMapped] public bool IsOver => EndsAtUtc <= DateTime.UtcNow;

    /// <summary>The flash-sale price for a product: price minus the discount, rounded to cents.</summary>
    public decimal PriceFor(decimal price) => Math.Max(0.01m, Math.Round(price * (100 - DiscountPercent) / 100m, 2, MidpointRounding.AwayFromZero));
}
