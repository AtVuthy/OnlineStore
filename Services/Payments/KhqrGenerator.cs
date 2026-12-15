using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace OnlineStore.Services.Payments;

/// <summary>
/// Builds a dynamic KHQR payload (EMVCo merchant-presented QR, Cambodian KHQR profile) for one amount.
/// Any Bakong-member banking app can scan it. Layout: ID + length (2 digits) + value; CRC16-CCITT at the end.
/// </summary>
public static class KhqrGenerator
{
    public record KhqrRequest(string AccountId, string MerchantName, string MerchantCity, decimal Amount, string Currency,
        string BillNumber, string? StoreLabel = null, string? TerminalLabel = null,
        bool IsMerchant = false, string? MerchantId = null, string? AcquiringBank = null, DateTime? ExpiresAtUtc = null);

    public static string Build(KhqrRequest r)
    {
        var sb = new StringBuilder();
        sb.Append(Tag("00", "01"));                        // payload format indicator
        sb.Append(Tag("01", "12"));                        // 12 = dynamic (one amount, one payment)
        var account = Tag("00", Limit(r.AccountId, 32));
        if (r.IsMerchant)
        {
            account += Tag("01", Limit(r.MerchantId ?? "", 32)) + Tag("02", Limit(r.AcquiringBank ?? "", 32));
            sb.Append(Tag("30", account));                 // merchant account
        }
        else
        {
            if (!string.IsNullOrEmpty(r.AcquiringBank)) account += Tag("02", Limit(r.AcquiringBank, 32));
            sb.Append(Tag("29", account));                 // individual account
        }
        sb.Append(Tag("52", "5999"));                      // merchant category code
        sb.Append(Tag("53", r.Currency == "KHR" ? "116" : "840"));
        sb.Append(Tag("54", r.Currency == "KHR"
            ? Math.Round(r.Amount, 0).ToString("0", CultureInfo.InvariantCulture)
            : r.Amount.ToString("0.00", CultureInfo.InvariantCulture)));
        sb.Append(Tag("58", "KH"));
        sb.Append(Tag("59", Limit(Ascii(r.MerchantName), 25)));
        sb.Append(Tag("60", Limit(Ascii(r.MerchantCity), 15)));
        var additional = Tag("01", Limit(r.BillNumber, 25));
        if (!string.IsNullOrEmpty(r.StoreLabel)) additional += Tag("03", Limit(Ascii(r.StoreLabel), 25));
        if (!string.IsNullOrEmpty(r.TerminalLabel)) additional += Tag("07", Limit(Ascii(r.TerminalLabel), 25));
        sb.Append(Tag("62", additional));
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
        var timestamps = Tag("00", now);
        if (r.ExpiresAtUtc is { } exp) timestamps += Tag("01", new DateTimeOffset(exp, TimeSpan.Zero).ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture));
        sb.Append(Tag("99", timestamps));
        sb.Append("6304");
        sb.Append(Crc16(sb.ToString()).ToString("X4"));
        return sb.ToString();
    }

    /// <summary>Bakong looks payments up by the MD5 of the QR payload.</summary>
    public static string Md5(string payload) => Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(payload)));

    /// <summary>Checks the CRC of a payload (used by tests and to reject damaged payloads).</summary>
    public static bool IsValid(string payload) =>
        payload.Length > 8 && payload[^8..^4] == "6304" && Crc16(payload[..^4]).ToString("X4") == payload[^4..];

    public static string Tag(string id, string value)
    {
        var len = Encoding.UTF8.GetByteCount(value);
        if (len > 99) throw new ArgumentException($"KHQR field {id} is longer than 99 bytes.");
        return id + len.ToString("00", CultureInfo.InvariantCulture) + value;
    }

    /// <summary>CRC-16/CCITT-FALSE: polynomial 0x1021, initial value 0xFFFF.</summary>
    public static ushort Crc16(string data)
    {
        ushort crc = 0xFFFF;
        foreach (var b in Encoding.UTF8.GetBytes(data))
        {
            crc ^= (ushort)(b << 8);
            for (var i = 0; i < 8; i++) crc = (crc & 0x8000) != 0 ? (ushort)((crc << 1) ^ 0x1021) : (ushort)(crc << 1);
        }
        return crc;
    }

    private static string Limit(string s, int max) => s.Length <= max ? s : s[..max];
    private static string Ascii(string s) => new(s.Where(c => c is >= ' ' and <= '~').ToArray());
}
