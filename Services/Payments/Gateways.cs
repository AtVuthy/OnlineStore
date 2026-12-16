using System.Globalization;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using OnlineStore.Models;

namespace OnlineStore.Services.Payments;

/// <summary>What the buyer's browser does next: post a form to the gateway, open a page, or show our KHQR.</summary>
public record PaymentStart(string? Url, IReadOnlyDictionary<string, string>? FormFields, bool ShowQr);

/// <summary>Status as reported by the gateway's own API (never by the browser).</summary>
public record GatewayCheck(TransactionStatus Status, decimal? Amount, string? Currency, string? Reference, string? Message);

public interface IPaymentGateway
{
    /// <summary>Key used in settings and in the webhook URL: simulator, payway, bakong.</summary>
    string Name { get; }
    string DisplayName { get; }
    bool Supports(PaymentMethod method);
    bool IsConfigured { get; }
    Task<PaymentStart> StartAsync(PaymentTransaction tx, Order order, ApplicationUser buyer, string baseUrl, CancellationToken ct);
    Task<GatewayCheck> CheckAsync(PaymentTransaction tx, CancellationToken ct);

    /// <summary>
    /// Reads a webhook and returns the transaction id it is about, or null if it must be ignored.
    /// The result is never trusted as "paid": the service always confirms with <see cref="CheckAsync"/>.
    /// </summary>
    string? ReadWebhook(string body, IHeaderDictionary headers, string? contentType);
}

/// <summary>What the gateway said about a refund. <see cref="RefundOutcome.Unknown"/> means "maybe sent": never try again by itself.</summary>
public record GatewayRefund(RefundOutcome Outcome, string? Reference, string? Message);

public enum RefundOutcome { Sent, Refused, Unknown }

/// <summary>A gateway that can send money back to the buyer's card or account.</summary>
public interface IRefundGateway
{
    /// <summary>False when refunds are switched off or not set up for this gateway.</summary>
    bool CanRefund { get; }
    /// <summary>Refunds <paramref name="amount"/> of the approved payment <paramref name="tx"/>. Must not throw.</summary>
    Task<GatewayRefund> RefundAsync(PaymentTransaction tx, decimal amount, string refundId, CancellationToken ct);
}

// ====================================================================== Simulator

/// <summary>Test gateway: a page in this site approves or declines the payment and sends a signed webhook. No money moves.</summary>
public class SimulatorGateway(IOptions<PaymentSettings> options) : IPaymentGateway, IRefundGateway
{
    public bool CanRefund => true;

    /// <summary>Refunds always go through, unless <c>Payments:SimulatorRefunds</c> is "Refuse" (to try the failure path).</summary>
    public Task<GatewayRefund> RefundAsync(PaymentTransaction tx, decimal amount, string refundId, CancellationToken ct) =>
        Task.FromResult(options.Value.SimulatorRefunds.Equals("Refuse", StringComparison.OrdinalIgnoreCase)
            ? new GatewayRefund(RefundOutcome.Refused, null, "Refused by the simulator")
            : new GatewayRefund(RefundOutcome.Sent, "SIMR-" + refundId, $"Refunded {amount:0.00} {tx.Currency} by the simulator"));

    public const string SignatureHeader = "X-Simulator-Signature";
    public string Name => "simulator";
    public string DisplayName => "Payment simulator";
    public bool Supports(PaymentMethod method) => method is PaymentMethod.Card or PaymentMethod.Khqr;
    public bool IsConfigured => true;

    public Task<PaymentStart> StartAsync(PaymentTransaction tx, Order order, ApplicationUser buyer, string baseUrl, CancellationToken ct)
    {
        if (tx.Method == PaymentMethod.Khqr)
        {
            // A real KHQR payload for a demo account, so the page looks and behaves like the live one.
            tx.QrString = KhqrGenerator.Build(new KhqrGenerator.KhqrRequest("onlinestore@demo", "OnlineStore Demo", "Phnom Penh",
                tx.Amount, tx.Currency, tx.TranId, StoreLabel: order.OrderNumber, ExpiresAtUtc: tx.ExpiresAtUtc));
            tx.QrMd5 = KhqrGenerator.Md5(tx.QrString);
            return Task.FromResult(new PaymentStart(null, null, ShowQr: true));
        }
        return Task.FromResult(new PaymentStart($"/PaymentSimulator/Index/{tx.TranId}", null, ShowQr: false));
    }

    public Task<GatewayCheck> CheckAsync(PaymentTransaction tx, CancellationToken ct) => Task.FromResult(tx.SimulatorDecision switch
    {
        "Approved" => new GatewayCheck(TransactionStatus.Approved, tx.Amount, tx.Currency, "SIM-" + tx.TranId, "Approved by the simulator"),
        "Declined" => new GatewayCheck(TransactionStatus.Declined, null, null, null, "Declined by the simulator"),
        _ => new GatewayCheck(TransactionStatus.Pending, null, null, null, null)
    });

    public string? ReadWebhook(string body, IHeaderDictionary headers, string? contentType)
    {
        var signature = headers[SignatureHeader].ToString();
        if (string.IsNullOrEmpty(signature) || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Sign(body)), Encoding.ASCII.GetBytes(signature.ToLowerInvariant())))
            return null;
        try { return JsonDocument.Parse(body).RootElement.GetProperty("tranId").GetString(); }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { return null; }
    }

    public string Sign(string body) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(options.Value.SimulatorSecret), Encoding.UTF8.GetBytes(body)));
}

// ====================================================================== ABA PayWay

/// <summary>
/// ABA PayWay hosted checkout (cards and ABA KHQR). The browser posts a signed form to PayWay; PayWay calls our
/// webhook ("return_url" / pushback) and redirects the buyer back. Every webhook is confirmed with the Check Transaction API.
/// Check the field list against the PayWay documentation of your merchant account before going live.
/// </summary>
public class PayWayGateway(IOptions<PaymentSettings> options, IHttpClientFactory http, ILogger<PayWayGateway> logger) : IPaymentGateway, IRefundGateway
{
    public bool CanRefund => IsConfigured && S.RefundsEnabled && !string.IsNullOrWhiteSpace(S.RsaPublicKey);

    /// <summary>
    /// PayWay Refund API: merchant_auth is {mc_id, tran_id, refund_amount} encrypted with the RSA public key PayWay gives the
    /// merchant, and the hash is HMAC-SHA512(request_time + merchant_id + merchant_auth) with the API key.
    /// Off until Payments:PayWay:RefundsEnabled is true. Check the fields against your PayWay documentation and refund once in
    /// the sandbox before switching it on for live payments.
    /// </summary>
    public async Task<GatewayRefund> RefundAsync(PaymentTransaction tx, decimal amount, string refundId, CancellationToken ct)
    {
        string auth;
        try { auth = RsaEncrypt(JsonSerializer.Serialize(new { mc_id = S.MerchantId, tran_id = tx.TranId, refund_amount = Money(amount) }), S.RsaPublicKey); }
        catch (CryptographicException ex)
        {
            logger.LogError(ex, "PayWay refund: the RSA public key can't be read");
            return new(RefundOutcome.Refused, null, "PayWay RSA public key is not valid");
        }
        var reqTime = DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        var payload = new { request_time = reqTime, merchant_id = S.MerchantId, merchant_auth = auth, hash = Hash(reqTime + S.MerchantId + auth) };
        try
        {
            using var res = await http.CreateClient("payments").PostAsJsonAsync($"{S.BaseUrl.TrimEnd('/')}/api/merchant-portal/merchant-access/online-transaction/refund", payload, ct);
            var text = await res.Content.ReadAsStringAsync(ct);
            if ((int)res.StatusCode >= 500) return new(RefundOutcome.Unknown, null, $"PayWay HTTP {(int)res.StatusCode}");
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            var status = root.TryGetProperty("status", out var st) && st.ValueKind == JsonValueKind.Object ? st : root;
            var code = Str(status, "code");
            var message = Str(status, "message");
            var txStatus = Str(root, "transaction_status")?.ToUpperInvariant();
            if (code is "00" or "0" && txStatus is null or "REFUNDED" or "PARTIALLY_REFUNDED" or "PARTIAL-REFUNDED")
                return new(RefundOutcome.Sent, Str(root, "refund_id") ?? Str(root, "apv") ?? refundId, message ?? "Refunded by ABA PayWay");
            if (!res.IsSuccessStatusCode || code is not null)
                return new(RefundOutcome.Refused, null, $"PayWay: {code} {message}".Trim());
            return new(RefundOutcome.Unknown, null, "PayWay gave an answer the site does not understand");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            // The refund may or may not have gone through: never retry by itself.
            logger.LogWarning(ex, "PayWay refund {RefundId} for {TranId}: no clear answer", refundId, tx.TranId);
            return new(RefundOutcome.Unknown, null, "PayWay could not be reached or gave no clear answer");
        }
    }

    /// <summary>RSA (PKCS#1 v1.5) in blocks that fit the key, joined and Base64-encoded.</summary>
    internal static string RsaEncrypt(string text, string publicKeyPem)
    {
        using var rsa = RSA.Create();
        var pem = publicKeyPem.Trim();
        if (!pem.StartsWith("-----", StringComparison.Ordinal)) pem = $"-----BEGIN PUBLIC KEY-----\n{pem}\n-----END PUBLIC KEY-----";
        rsa.ImportFromPem(pem);
        var data = Encoding.UTF8.GetBytes(text);
        var block = rsa.KeySize / 8 - 11;
        using var output = new MemoryStream();
        for (var i = 0; i < data.Length; i += block)
            output.Write(rsa.Encrypt(data.AsSpan(i, Math.Min(block, data.Length - i)).ToArray(), RSAEncryptionPadding.Pkcs1));
        return Convert.ToBase64String(output.ToArray());
    }

    private PayWaySettings S => options.Value.PayWay;
    public string Name => "payway";
    public string DisplayName => "ABA PayWay";
    public bool Supports(PaymentMethod method) => method is PaymentMethod.Card or PaymentMethod.Khqr;
    public bool IsConfigured => !string.IsNullOrWhiteSpace(S.MerchantId) && !string.IsNullOrWhiteSpace(S.ApiKey);

    public Task<PaymentStart> StartAsync(PaymentTransaction tx, Order order, ApplicationUser buyer, string baseUrl, CancellationToken ct)
    {
        var items = order.Items.Where(i => i.FulfilmentStatus != FulfilmentStatus.Cancelled)
            .Select(i => new { name = i.ProductName, quantity = i.Quantity, price = Money(i.UnitPrice) });
        var names = (buyer.FullName ?? "").Trim().Split(' ', 2);
        var f = new Dictionary<string, string>
        {
            ["req_time"] = DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture),
            ["merchant_id"] = S.MerchantId,
            ["tran_id"] = tx.TranId,
            ["amount"] = Money(tx.Amount),
            ["items"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(items))),
            ["shipping"] = Money(order.DeliveryFee),
            ["firstname"] = names[0],
            ["lastname"] = names.Length > 1 ? names[1] : "",
            ["email"] = buyer.Email ?? "",
            ["phone"] = order.Phone,
            ["type"] = "purchase",
            ["payment_option"] = tx.Method == PaymentMethod.Khqr ? "abapay_khqr" : "cards",
            ["return_url"] = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{baseUrl}/payments/webhook/payway")),
            ["cancel_url"] = $"{baseUrl}/Pay/Index/{order.OrderId}",
            ["continue_success_url"] = $"{baseUrl}/Pay/Return/{tx.TranId}",
            ["currency"] = tx.Currency
        };
        // The hash covers the fields in PayWay's documented order.
        string[] order_ = ["req_time", "merchant_id", "tran_id", "amount", "items", "shipping", "firstname", "lastname", "email", "phone",
            "type", "payment_option", "return_url", "cancel_url", "continue_success_url", "return_deeplink", "currency", "custom_fields",
            "return_params", "payout", "lifetime", "additional_params", "google_pay_token", "skip_success_page"];
        f["hash"] = Hash(string.Concat(order_.Select(k => f.GetValueOrDefault(k, ""))));
        return Task.FromResult(new PaymentStart($"{S.BaseUrl.TrimEnd('/')}/api/payment-gateway/v1/payments/purchase", f, ShowQr: false));
    }

    public async Task<GatewayCheck> CheckAsync(PaymentTransaction tx, CancellationToken ct)
    {
        var reqTime = DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        var payload = new { req_time = reqTime, merchant_id = S.MerchantId, tran_id = tx.TranId, hash = Hash(reqTime + S.MerchantId + tx.TranId) };
        try
        {
            using var res = await http.CreateClient("payments").PostAsJsonAsync($"{S.BaseUrl.TrimEnd('/')}/api/payment-gateway/v1/payments/check-transaction-2", payload, ct);
            var text = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode) return new(TransactionStatus.Pending, null, null, null, $"PayWay HTTP {(int)res.StatusCode}");
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            var data = root.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Object ? d : root;
            var status = Str(data, "payment_status")?.ToUpperInvariant();
            var code = Str(data, "payment_status_code");
            var amount = Dec(data, "total_amount") ?? Dec(data, "payment_amount") ?? Dec(data, "original_amount");
            var currency = Str(data, "payment_currency") ?? Str(data, "currency");
            var apv = Str(data, "apv") ?? Str(data, "transaction_id");
            return status switch
            {
                "APPROVED" or "PRE-AUTH" => new(TransactionStatus.Approved, amount, currency, apv, "Approved by ABA PayWay"),
                "DECLINED" or "CANCELLED" or "REFUNDED" => new(TransactionStatus.Declined, null, null, null, $"PayWay: {status}"),
                null when code == "0" => new(TransactionStatus.Approved, amount, currency, apv, "Approved by ABA PayWay"),
                _ => new(TransactionStatus.Pending, null, null, null, status is null ? null : $"PayWay: {status}")
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            logger.LogWarning(ex, "PayWay check failed for {TranId}", tx.TranId);
            return new(TransactionStatus.Pending, null, null, null, "PayWay could not be reached");
        }
    }

    public string? ReadWebhook(string body, IHeaderDictionary headers, string? contentType)
    {
        // PayWay posts tran_id and status (JSON or form). We only take the id and ask PayWay for the real status.
        try
        {
            if (body.TrimStart().StartsWith('{')) return Str(JsonDocument.Parse(body).RootElement, "tran_id");
            var form = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(body);
            return form.TryGetValue("tran_id", out var v) ? v.ToString() : null;
        }
        catch (JsonException) { return null; }
    }

    private string Hash(string data) => Convert.ToBase64String(HMACSHA512.HashData(Encoding.UTF8.GetBytes(S.ApiKey), Encoding.UTF8.GetBytes(data)));
    private static string Money(decimal v) => v.ToString("0.00", CultureInfo.InvariantCulture);

    internal static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) ? v.ValueKind switch { JsonValueKind.String => v.GetString(), JsonValueKind.Number => v.GetRawText(), _ => null } : null;

    internal static decimal? Dec(JsonElement e, string name) =>
        decimal.TryParse(Str(e, name), NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : null;
}

// ====================================================================== Bakong KHQR

/// <summary>
/// Bakong KHQR (National Bank of Cambodia): we show a dynamic KHQR, any Bakong-member bank app pays it, and we ask the
/// Bakong Open API whether a payment with that QR's MD5 arrived. Bakong sends no webhook, so the pay page and a
/// background job check instead. Note: the Bakong API may only accept calls from servers in Cambodia.
/// </summary>
public class BakongGateway(IOptions<PaymentSettings> options, IOptions<StoreSettings> store, IHttpClientFactory http, ILogger<BakongGateway> logger) : IPaymentGateway
{
    private BakongSettings S => options.Value.Bakong;
    public string Name => "bakong";
    public string DisplayName => "Bakong KHQR";
    public bool Supports(PaymentMethod method) => method == PaymentMethod.Khqr;
    public bool IsConfigured => !string.IsNullOrWhiteSpace(S.Token) && !string.IsNullOrWhiteSpace(S.AccountId);

    public Task<PaymentStart> StartAsync(PaymentTransaction tx, Order order, ApplicationUser buyer, string baseUrl, CancellationToken ct)
    {
        tx.QrString = KhqrGenerator.Build(new KhqrGenerator.KhqrRequest(S.AccountId, S.MerchantName, S.MerchantCity, tx.Amount, tx.Currency, tx.TranId,
            StoreLabel: store.Value.StoreName, TerminalLabel: order.OrderNumber,
            IsMerchant: S.AccountType.Equals("Merchant", StringComparison.OrdinalIgnoreCase), MerchantId: S.MerchantId, AcquiringBank: S.AcquiringBank,
            ExpiresAtUtc: tx.ExpiresAtUtc));
        tx.QrMd5 = KhqrGenerator.Md5(tx.QrString);
        return Task.FromResult(new PaymentStart(null, null, ShowQr: true));
    }

    public async Task<GatewayCheck> CheckAsync(PaymentTransaction tx, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(tx.QrMd5)) return new(TransactionStatus.Pending, null, null, null, null);
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{S.ApiUrl.TrimEnd('/')}/v1/check_transaction_by_md5")
            {
                Content = JsonContent.Create(new { md5 = tx.QrMd5 })
            };
            req.Headers.Authorization = new("Bearer", S.Token);
            using var res = await http.CreateClient("payments").SendAsync(req, ct);
            var text = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode) return new(TransactionStatus.Pending, null, null, null, $"Bakong HTTP {(int)res.StatusCode}");
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            var code = PayWayGateway.Str(root, "responseCode");
            if (code == "0" && root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
            {
                return new(TransactionStatus.Approved, PayWayGateway.Dec(data, "amount"), PayWayGateway.Str(data, "currency"),
                    PayWayGateway.Str(data, "hash") ?? PayWayGateway.Str(data, "externalRef"), "Paid via Bakong KHQR");
            }
            return new(TransactionStatus.Pending, null, null, null, PayWayGateway.Str(root, "responseMessage"));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            logger.LogWarning(ex, "Bakong check failed for {TranId}", tx.TranId);
            return new(TransactionStatus.Pending, null, null, null, "Bakong could not be reached");
        }
    }

    public string? ReadWebhook(string body, IHeaderDictionary headers, string? contentType) => null; // Bakong has no webhook
}
