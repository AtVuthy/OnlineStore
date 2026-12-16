namespace OnlineStore.Services;

/// <summary>
/// Bound from the "Payments" section. "Card" and "Khqr" name the gateway for each method:
/// "PayWay" (ABA PayWay: cards and ABA KHQR), "Bakong" (Bakong KHQR, KHQR only), "Simulator" (testing), or "" (method off).
/// </summary>
public class PaymentSettings
{
    public string Card { get; set; } = "";
    public string Khqr { get; set; } = "";

    /// <summary>An unpaid card/KHQR order is cancelled (and its stock released) after this many minutes.</summary>
    public int PaymentTimeoutMinutes { get; set; } = 30;

    /// <summary>The simulator approves payments without money. It is refused outside Development unless this is true.</summary>
    public bool AllowSimulatorOutsideDevelopment { get; set; }

    /// <summary>Signs simulator webhooks (HMAC-SHA256).</summary>
    public string SimulatorSecret { get; set; } = "change-me-simulator-secret";

    /// <summary>Send refunds through the gateway by themselves (card and KHQR payments whose gateway can refund).</summary>
    public bool AutoRefunds { get; set; } = true;

    /// <summary>Simulator only: "Refuse" makes every refund fail, to try what admins see then.</summary>
    public string SimulatorRefunds { get; set; } = "Approve";

    public PayWaySettings PayWay { get; set; } = new();
    public BakongSettings Bakong { get; set; } = new();
}

public class PayWaySettings
{
    /// <summary>Sandbox: https://checkout-sandbox.payway.com.kh · Live: https://checkout.payway.com.kh</summary>
    public string BaseUrl { get; set; } = "https://checkout-sandbox.payway.com.kh";
    public string MerchantId { get; set; } = "";

    /// <summary>The "public key" / API key from the PayWay merchant portal. Keep it secret.</summary>
    public string ApiKey { get; set; } = "";

    /// <summary>Refunds through PayWay's Refund API. Off until you have the RSA key and tried a refund in the sandbox.</summary>
    public bool RefundsEnabled { get; set; }

    /// <summary>The RSA public key PayWay gives for the Refund API (PEM, or the Base64 text inside it).</summary>
    public string RsaPublicKey { get; set; } = "";
}

public class BakongSettings
{
    public string ApiUrl { get; set; } = "https://api-bakong.nbc.gov.kh";

    /// <summary>Token from https://api-bakong.nbc.gov.kh (renew it before it expires).</summary>
    public string Token { get; set; } = "";

    /// <summary>Bakong account that receives the money, e.g. onlinestore@aclb.</summary>
    public string AccountId { get; set; } = "";

    /// <summary>"Individual" (KHQR tag 29) or "Merchant" (tag 30, needs MerchantId and AcquiringBank).</summary>
    public string AccountType { get; set; } = "Individual";
    public string MerchantId { get; set; } = "";
    public string AcquiringBank { get; set; } = "";
    public string MerchantName { get; set; } = "OnlineStore";
    public string MerchantCity { get; set; } = "Phnom Penh";
}
