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

    [NotMapped]
    public bool IsLive => IsActive && (StartsAtUtc is null || StartsAtUtc <= DateTime.UtcNow) && (EndsAtUtc is null || EndsAtUtc > DateTime.UtcNow);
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
