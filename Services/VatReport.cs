using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Data;
using OnlineStore.Models;

namespace OnlineStore.Services;

/// <summary>One VAT-registered store's line in a VAT report.</summary>
public record VatRow(string SellerId, string Store, string? VatNumber, int Lines, decimal SalesInclVat, decimal VatCollected, decimal VatReturned)
{
    /// <summary>The VAT the store owes for the period: collected minus what went back with refunds.</summary>
    public decimal VatNet => VatCollected - VatReturned;
}

/// <summary>
/// The VAT report: delivered items sold by VAT-registered stores in a period (by the day they were delivered).
/// Sales are what the store sold for including VAT (price − the store's own discounts, plus delivery when it is taxed).
/// </summary>
public static class VatReport
{
    /// <param name="month">Any day of the month.</param>
    public static (DateTime FromUtc, DateTime ToUtc) MonthRange(DateOnly month)
    {
        var from = new DateTime(month.Year, month.Month, 1, 0, 0, 0, DateTimeKind.Local);
        return (from.ToUniversalTime(), from.AddMonths(1).ToUniversalTime());
    }

    public static async Task<List<VatRow>> BuildAsync(ApplicationDbContext db, DateOnly month, string? sellerId = null)
    {
        var (from, to) = MonthRange(month);
        var q = db.OrderItems.AsNoTracking().Include(i => i.Seller)
            .Where(i => i.VatRate > 0 && i.FulfilmentStatus == FulfilmentStatus.Delivered && i.DeliveredAtUtc >= from && i.DeliveredAtUtc < to);
        if (sellerId is not null) q = q.Where(i => i.SellerId == sellerId);
        var items = await q.ToListAsync();
        return items.GroupBy(i => i.SellerId).Select(g => new VatRow(
                g.Key, g.First().Seller?.StoreName ?? g.First().Seller?.FullName ?? "", g.First().Seller?.VatNumber, g.Count(),
                g.Sum(i => i.LineTotal - i.StoreDiscount - i.ManualDiscount + (i.VatOnDelivery ? i.DeliveryShare : 0)),
                g.Sum(i => i.VatAmount + i.VatReturned), g.Sum(i => i.VatReturned)))
            .OrderBy(r => r.Store).ToList();
    }

    /// <summary>A spreadsheet-safe CSV (a cell starting with = + - @ gets a leading quote).</summary>
    public static string Csv(IEnumerable<VatRow> rows, DateOnly month)
    {
        static string Cell(string? v)
        {
            v ??= "";
            if (v.Length > 0 && "=+-@\t\r".Contains(v[0])) v = "'" + v;
            return "\"" + v.Replace("\"", "\"\"") + "\"";
        }
        static string M(decimal d) => d.ToString("0.00", CultureInfo.InvariantCulture);
        var sb = new StringBuilder("Month,Store,VAT number,Items,Sales incl. VAT,VAT collected,VAT returned,VAT to pay\r\n");
        foreach (var r in rows)
            sb.Append(string.Join(",", Cell(month.ToString("yyyy-MM", CultureInfo.InvariantCulture)), Cell(r.Store), Cell(r.VatNumber), r.Lines.ToString(CultureInfo.InvariantCulture),
                M(r.SalesInclVat), M(r.VatCollected), M(r.VatReturned), M(r.VatNet))).Append("\r\n");
        return sb.ToString();
    }

    public static DateOnly ParseMonth(string? text) =>
        DateOnly.TryParseExact((text ?? "") + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : new DateOnly(DateTime.Now.Year, DateTime.Now.Month, 1);
}
