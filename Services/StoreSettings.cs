namespace OnlineStore.Services;

/// <summary>Bound from the "Store" section of appsettings.json.</summary>
public class StoreSettings
{
    public string StoreName { get; set; } = "OnlineStore";
    public decimal DeliveryFee { get; set; } = 1.50m;
    public decimal FreeDeliveryThreshold { get; set; } = 30m;
    public int LowStockThreshold { get; set; } = 5;
    public int MaxQuantityPerItem { get; set; } = 20;
    public string BankName { get; set; } = "";
    public string BankAccountName { get; set; } = "";
    public string BankAccountNumber { get; set; } = "";

    /// <summary>Site address used in e-mails and payment callbacks, e.g. https://shop.example.com (no trailing slash).</summary>
    public string PublicBaseUrl { get; set; } = "";

    /// <summary>Map pictures for the location pins. OpenStreetMap is free for small sites; busy sites should use a tile provider.</summary>
    public string MapTileUrl { get; set; } = "https://tile.openstreetmap.org/{z}/{x}/{y}.png";
    public string MapAttribution { get; set; } = "© OpenStreetMap contributors";

    /// <summary>Marketplace commission taken from every sale, in percent. Can be changed per seller.</summary>
    public decimal CommissionPercent { get; set; } = 10m;

    /// <summary>Days after delivery before a sale can be paid out (time for returns and complaints).</summary>
    public int PayoutHoldDays { get; set; } = 7;

    /// <summary>Smallest payout a seller can request.</summary>
    public decimal MinimumPayout { get; set; } = 10m;

    /// <summary>Highest discount a seller can give by hand on an order, in percent of their items (after coupons).</summary>
    public decimal MaxSellerDiscountPercent { get; set; } = 100m;

    /// <summary>A driver holding this much cash on delivery (not yet handed in) can't accept new jobs.</summary>
    public decimal DriverCashLimit { get; set; } = 100m;

    /// <summary>Buyers see their driver on a map while the delivery is on the way. Drivers choose to share their location; only the latest position is kept, in memory.</summary>
    public bool DriverTracking { get; set; } = true;

    /// <summary>A job offered to the seller's favourite driver opens to all drivers after this many minutes.</summary>
    public int DriverOfferMinutes { get; set; } = 10;

    /// <summary>Buyers can ask to return an item for this many days after delivery. Keep it at or below PayoutHoldDays.</summary>
    public int ReturnDays { get; set; } = 7;

    /// <summary>If the store hasn't answered a return request after this many days, the buyer can ask the marketplace to decide.</summary>
    public int ReturnAnswerDays { get; set; } = 3;

    // Shown on invoices (empty = not printed).
    public string InvoiceCompanyName { get; set; } = "";
    public string InvoiceAddress { get; set; } = "";

    /// <summary>The shop's contact e-mail, shown on the Privacy Policy and Terms pages.</summary>
    public string ContactEmail { get; set; } = "";
    public string InvoicePhone { get; set; } = "";
    public string InvoiceEmail { get; set; } = "";
    /// <summary>VAT TIN, e.g. "K001-123456789".</summary>
    public string InvoiceTaxId { get; set; } = "";
    public string InvoiceFooter { get; set; } = "";

    public decimal DeliveryFeeFor(decimal subtotal) =>
        subtotal <= 0 || (FreeDeliveryThreshold > 0 && subtotal >= FreeDeliveryThreshold) ? 0 : DeliveryFee;
}
