using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.AspNetCore.Identity;

namespace OnlineStore.Models;

public class ApplicationUser : IdentityUser
{
    [Required, StringLength(100)]
    public string FullName { get; set; } = "";

    [StringLength(300)]
    public string? Address { get; set; }

    /// <summary>
    /// The phone number this person logs in with (+85512345678), set once they typed the SMS code we sent to it.
    /// Unique. Accounts made with a phone number have no e-mail; their user name is this number.
    /// </summary>
    [StringLength(20)]
    public string? LoginPhone { get; set; }

    /// <summary>Admins only: null = full admin; otherwise the parts of the admin area this staff member may use.</summary>
    public StaffArea? StaffAreas { get; set; }

    /// <summary>Sellers: map pin of the store, so drivers get directions to the pickup.</summary>
    [Column(TypeName = "decimal(9,6)")] public decimal? StoreLatitude { get; set; }
    [Column(TypeName = "decimal(9,6)")] public decimal? StoreLongitude { get; set; }

    /// <summary>Buyer's province (one of <see cref="Provinces.All"/>); used for delivery fees.</summary>
    [StringLength(50), Display(Name = "Province / City")]
    public string? Province { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    // Seller profile (only used for users in the Seller role)
    [StringLength(100), Display(Name = "Store Name")]
    public string? StoreName { get; set; }

    [StringLength(1000), Display(Name = "Store Description")]
    public string? StoreDescription { get; set; }

    public SellerStatus SellerStatus { get; set; } = SellerStatus.None;

    /// <summary>Language for e-mails (en, km, zh-Hans). Updated when the user picks a language.</summary>
    [StringLength(10)]
    public string? PreferredLanguage { get; set; }

    /// <summary>Telegram chat that receives this user's notifications (null = not connected).</summary>
    public long? TelegramChatId { get; set; }

    /// <summary>One-time code used to connect Telegram (sent to the bot with /start), and when it stops working.</summary>
    [StringLength(32)]
    public string? TelegramLinkCode { get; set; }
    public DateTime? TelegramLinkExpiresAtUtc { get; set; }

    /// <summary>Commission override for this seller in percent; null = the marketplace default.</summary>
    [System.ComponentModel.DataAnnotations.Schema.Column(TypeName = "decimal(5,2)"), Range(0, 100), Display(Name = "Commission (%)")]
    public decimal? CommissionPercent { get; set; }

    /// <summary>The store is registered for VAT (it says so itself; the marketplace does not check it). Only then is VAT worked out on its sales.</summary>
    public bool VatRegistered { get; set; }

    /// <summary>The store's VAT number, printed on its invoices.</summary>
    [System.ComponentModel.DataAnnotations.StringLength(40)]
    public string? VatNumber { get; set; }

    // Delivery driver profile (only used for users in the Driver role)
    public DriverStatus DriverStatus { get; set; } = DriverStatus.None;

    [Display(Name = "Vehicle")]
    public VehicleType? VehicleType { get; set; }

    [StringLength(20), Display(Name = "Plate number")]
    public string? VehiclePlate { get; set; }

    /// <summary>Provinces the driver delivers in, separated by ";".</summary>
    [StringLength(1000), Display(Name = "Provinces you deliver in")]
    public string? DriverProvinces { get; set; }

    /// <summary>ID card / driving licence photo, stored outside wwwroot (App_Data/driver-documents); only admins can open it.</summary>
    [StringLength(100)]
    public string? DriverDocument { get; set; }

    /// <summary>The driver is available for new jobs.</summary>
    public bool DriverOnline { get; set; }

    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public string[] DriverProvinceList => (DriverProvinces ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries);

    // Where the seller's (or driver's) payouts are sent
    [StringLength(100), Display(Name = "Bank")]
    public string? PayoutBankName { get; set; }

    [StringLength(100), Display(Name = "Account name")]
    public string? PayoutAccountName { get; set; }

    [StringLength(50), Display(Name = "Account number")]
    public string? PayoutAccountNumber { get; set; }

    /// <summary>This store's own photo limit per product; null = the marketplace setting.</summary>
    [Range(1, MarketplaceSetting.PhotoLimitMax), Display(Name = "Photos per product")]
    public int? MaxProductPhotos { get; set; }

    /// <summary>Payment methods the admin allows for this store, comma separated (e.g. "Khqr,CashOnDelivery"); null = all.</summary>
    [StringLength(100)]
    public string? AllowedPaymentMethods { get; set; }

    /// <summary>Allowed methods the seller has switched off for their store, comma separated.</summary>
    [StringLength(100)]
    public string? DisabledPaymentMethods { get; set; }

    // Guide video watched: the version of each role's guide this user watched to the end (0 = never).
    public int SellerGuideWatched { get; set; }
    public int DriverGuideWatched { get; set; }
    public int BuyerGuideWatched { get; set; }
    public DateTime? GuideWatchedAtUtc { get; set; }

    /// <summary>Code in the buyer's invite link (/Account/Register?ref=CODE). Made the first time the Points page opens.</summary>
    [StringLength(12)]
    public string? ReferralCode { get; set; }

    /// <summary>Who invited this person (their invite link was used to sign up).</summary>
    [StringLength(450)]
    public string? ReferredById { get; set; }

    /// <summary>The invite bonus was given (after this person's first delivered order).</summary>
    public bool ReferralRewarded { get; set; }

    /// <summary>
    /// Set when the account was deleted at the person's request (or by an admin on their request). The row stays, because orders,
    /// payouts and chats point to it, but every personal detail is erased and nobody can log in to it.
    /// </summary>
    public DateTime? DeletedAtUtc { get; set; }
    public bool IsDeleted => DeletedAtUtc is not null;

    /// <summary>When the person agreed to the Terms of Use and Privacy Policy at sign-up, and which wording (<c>Legal.Version</c>). Null for accounts made before the pages existed.</summary>
    public DateTime? TermsAcceptedAtUtc { get; set; }
    [StringLength(10)] public string? TermsVersion { get; set; }

    /// <summary>Buyer switched off "you left items in your cart" e-mails (My Profile).</summary>
    public bool CartRemindersOff { get; set; }

    /// <summary>Buyer switched off "price dropped" e-mails for their wishlist.</summary>
    public bool PriceAlertsOff { get; set; }

    /// <summary>Store setting: % off coupon added to cart reminder e-mails for this store's items (0 = no coupon).</summary>
    public int CartReminderCouponPercent { get; set; }

    /// <summary>Store holiday: first and last closed day (server dates). Buyers can't order from the store on these days.</summary>
    public DateOnly? HolidayFrom { get; set; }
    public DateOnly? HolidayUntil { get; set; }

    /// <summary>Short note shown to buyers while the store is closed.</summary>
    [StringLength(200)]
    public string? HolidayMessage { get; set; }

    /// <summary>The last closed day if the store is on holiday today, otherwise null. Reopens by itself the day after.</summary>
    public DateOnly? ClosedUntil(DateOnly today) => ClosedUntil(HolidayFrom, HolidayUntil, today);

    public static DateOnly? ClosedUntil(DateOnly? from, DateOnly? until, DateOnly today) =>
        from is { } f && until is { } u && f <= today && today <= u ? u : null;

    [NotMapped]
    public DateOnly? ClosedUntilToday => ClosedUntil(DateOnly.FromDateTime(DateTime.Now));

    public ICollection<Product> Products { get; set; } = new List<Product>();
}
