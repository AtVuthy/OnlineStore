using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace OnlineStore.Models;

/// <summary>
/// Marketplace rules the admin changes on Admin → Settings (one row, Id = 1).
/// Values in appsettings.json stay for things set once at install; these change while the shop runs.
/// </summary>
public class MarketplaceSetting
{
    public const int PhotoLimitMax = 8;

    public int Id { get; set; } = 1;

    /// <summary>How many photos a seller can attach to one product (1–8). A store can have its own limit.</summary>
    [Range(1, PhotoLimitMax), Display(Name = "Photos per product")]
    public int MaxProductPhotos { get; set; } = PhotoLimitMax;

    // Guide videos: must the role watch the video before working? Version goes up when the admin asks everyone to watch again.
    [Display(Name = "Sellers must watch the guide")]
    public bool SellerGuideRequired { get; set; } = true;
    [Display(Name = "Drivers must watch the guide")]
    public bool DriverGuideRequired { get; set; } = true;
    [Display(Name = "Buyers must watch the guide")]
    public bool BuyerGuideRequired { get; set; }

    public int SellerGuideVersion { get; set; } = 1;
    public int DriverGuideVersion { get; set; } = 1;
    public int BuyerGuideVersion { get; set; } = 1;

    // Loyalty points and invite rewards (Admin → Settings → Loyalty points).
    [Display(Name = "Loyalty points are on")]
    public bool LoyaltyEnabled { get; set; } = true;

    /// <summary>Points for each $1 a buyer pays for delivered items.</summary>
    [Range(0, 100), Display(Name = "Points per $1 spent")]
    public int PointsPerDollar { get; set; } = 1;

    /// <summary>How many points make $1 off at checkout.</summary>
    [Range(1, 100000), Display(Name = "Points for $1 off")]
    public int PointsForOneDollar { get; set; } = 100;

    /// <summary>Points can pay at most this share of the items (before delivery).</summary>
    [Range(1, 100), Display(Name = "Points can pay up to (% of items)")]
    public int MaxRedeemPercent { get; set; } = 50;

    /// <summary>Points the inviter and the new buyer each get after the new buyer's first delivered order.</summary>
    [Range(0, 100000), Display(Name = "Invite bonus (points each)")]
    public int ReferralBonusPoints { get; set; } = 500;

    /// <summary>The new buyer's first order must be at least this much for the invite bonus.</summary>
    [Range(0, 100000), Display(Name = "Smallest first order for the bonus ($)")]
    [Column(TypeName = "decimal(18,2)")]
    public decimal ReferralMinOrder { get; set; } = 10;

    /// <summary>Money bonus (each) when an invited SELLER's first sale is payable. It goes to the new seller and to whoever invited them. 0 = off.</summary>
    [Range(0, 100000), Display(Name = "Invite a seller: bonus ($ each)")]
    [Column(TypeName = "decimal(18,2)")]
    public decimal SellerReferralBonus { get; set; } = 5;

    /// <summary>Money bonus (each) when an invited DRIVER's first delivery is payable. 0 = off.</summary>
    [Range(0, 100000), Display(Name = "Invite a driver: bonus ($ each)")]
    [Column(TypeName = "decimal(18,2)")]
    public decimal DriverReferralBonus { get; set; } = 3;

    /// <summary>Fee for each product a seller gets into a home page banner (Seller Center → Promote my products). Taken off the seller's next payout when the request is approved. 0 = free.</summary>
    [Range(0, 1000), Display(Name = "Banner fee per product ($)")]
    [Column(TypeName = "decimal(18,2)")]
    public decimal BannerFeePerProduct { get; set; }

    /// <summary>New products from sellers wait for Admin → Products to approve before buyers can see them.</summary>
    [Display(Name = "New products need approval")]
    public bool RequireProductApproval { get; set; } = true;

    /// <summary>E-mail buyers who left items in their cart.</summary>
    [Display(Name = "Cart reminder e-mails are on")]
    public bool CartRemindersEnabled { get; set; } = true;

    /// <summary>Hours after the last change of the cart before the reminder is sent (1–168).</summary>
    [Range(1, 168), Display(Name = "Send the reminder after (hours)")]
    public int CartReminderHours { get; set; } = 24;

    /// <summary>How the top menu bar behaves while scrolling (Admin → Settings → Top menu bar). New and existing shops start with "pinned".</summary>
    public OnlineStore.Helpers.MenuBarMode MenuBarMode { get; set; } = OnlineStore.Helpers.MenuBarMode.Pinned;

    /// <summary>On which screens the menu bar setting applies: everywhere, phones and small tablets only, or computers only.</summary>
    public OnlineStore.Helpers.MenuBarDevices MenuBarDevices { get; set; } = OnlineStore.Helpers.MenuBarDevices.All;

    /// <summary>Show the price in Riel (approximate) under the $ price.</summary>
    [Display(Name = "Show prices in Riel too")]
    public bool ShowRielPrices { get; set; } = true;

    /// <summary>Riel for one US dollar, typed in by the admin (no live rate service).</summary>
    [Range(RielRateMin, RielRateMax), Display(Name = "Riel for 1 US dollar")]
    public int RielPerDollar { get; set; } = 4100;

    public const int RielRateMin = 1000, RielRateMax = 10000;

    /// <summary>VAT: prices already include it. When on, stores that are VAT-registered have the VAT inside each sale worked out, shown on the order, the invoice and the VAT report.</summary>
    [Display(Name = "Work out VAT")]
    public bool VatEnabled { get; set; }

    /// <summary>The VAT rate in percent (Cambodia's standard rate is 10).</summary>
    [Column(TypeName = "decimal(5,2)"), Range(0, 30), Display(Name = "VAT rate (%)")]
    public decimal VatRatePercent { get; set; } = 10m;

    /// <summary>Also take the VAT out of the delivery fee of a VAT-registered store.</summary>
    [Display(Name = "VAT on delivery fees")]
    public bool VatOnDelivery { get; set; }

    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
