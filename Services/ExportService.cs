using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using OnlineStore.Data;
using OnlineStore.Helpers;
using OnlineStore.Localization;
using OnlineStore.Models;

namespace OnlineStore.Services;

/// <summary>One table of an export: a sheet in Excel, or the whole file in CSV.</summary>
public record ExportSheet(string Name, string[] Headers, List<object?[]> Rows);

public record ExportFile(byte[] Content, string ContentType, string FileName);

/// <summary>
/// Downloads for accounting: Excel (.xlsx, one sheet per table, real numbers and dates) or CSV (UTF-8 with BOM so Excel
/// shows Khmer and Chinese correctly). Headers are in the user's language. Text that starts with = + - @ is written so
/// spreadsheet programs never run it as a formula.
/// </summary>
public interface IExportService
{
    /// <summary>format: "xlsx" (all sheets), "csv" (first sheet) or "csv2" (second sheet).</summary>
    ExportFile Build(IReadOnlyList<ExportSheet> sheets, string? format, string baseName);
    Task<List<ExportSheet>> OrdersAsync(IQueryable<Order> orders, string? sellerId = null);
    Task<ExportSheet> PayoutsAsync(IQueryable<SellerPayout> payouts);
    Task<ExportSheet> ReturnsAsync(IQueryable<ReturnRequest> returns);
    Task<ExportSheet> SalesByStoreAsync(DateTime fromUtc, DateTime toUtc);
}

public class ExportService(ApplicationDbContext db, IStringLocalizer<SharedResource> L) : IExportService
{
    public const int MaxRows = 100_000;

    private static DateTime? Local(DateTime? utc) => utc?.ToLocalTime();

    public ExportFile Build(IReadOnlyList<ExportSheet> sheets, string? format, string baseName)
    {
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture);
        if (format is "csv" or "csv2")
        {
            var second = format == "csv2" && sheets.Count > 1;
            return new ExportFile(Csv(sheets[second ? 1 : 0]), "text/csv; charset=utf-8", $"{baseName}{(second ? "-lines" : "")}-{stamp}.csv");
        }
        return new ExportFile(Xlsx(sheets), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"{baseName}-{stamp}.xlsx");
    }

    private static string Safe(string s) => s.Length > 0 && "=+-@\t\r".Contains(s[0]) ? "'" + s : s;

    private static byte[] Csv(ExportSheet s)
    {
        var sb = new StringBuilder();
        static string Cell(object? v) => v switch
        {
            null => "",
            DateTime d => d.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            decimal m => m.ToString("0.00", CultureInfo.InvariantCulture),
            int or long => Convert.ToString(v, CultureInfo.InvariantCulture)!,
            bool b => b ? "1" : "0",
            _ => Quote(Safe(v.ToString() ?? ""))
        };
        static string Quote(string t) => t.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + t.Replace("\"", "\"\"") + "\"" : t;
        sb.AppendLine(string.Join(',', s.Headers.Select(h => Quote(h))));
        foreach (var row in s.Rows) sb.AppendLine(string.Join(',', row.Select(Cell)));
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(sb.ToString())];
    }

    private static byte[] Xlsx(IReadOnlyList<ExportSheet> sheets)
    {
        using var wb = new XLWorkbook();
        var used = new HashSet<string>();
        foreach (var s in sheets)
        {
            var name = new string(s.Name.Where(c => !"[]:*?/\\".Contains(c)).ToArray());
            name = name.Length > 31 ? name[..31] : name;
            if (name.Length == 0 || !used.Add(name)) name = "Sheet" + (used.Count + 1);
            var ws = wb.Worksheets.Add(name);
            for (var c = 0; c < s.Headers.Length; c++) ws.Cell(1, c + 1).Value = s.Headers[c];
            var header = ws.Range(1, 1, 1, Math.Max(1, s.Headers.Length));
            header.Style.Font.Bold = true;
            header.Style.Fill.BackgroundColor = XLColor.FromHtml("#FFF3CD");
            for (var r = 0; r < s.Rows.Count; r++)
            {
                var row = s.Rows[r];
                for (var c = 0; c < row.Length; c++)
                {
                    var cell = ws.Cell(r + 2, c + 1);
                    switch (row[c])
                    {
                        case null: break;
                        case DateTime d: cell.Value = d; cell.Style.DateFormat.Format = "yyyy-mm-dd hh:mm"; break;
                        case decimal m: cell.Value = m; cell.Style.NumberFormat.Format = "#,##0.00"; break;
                        case int i: cell.Value = i; break;
                        case long l: cell.Value = l; break;
                        case bool b: cell.Value = b; break;
                        default: cell.Value = row[c]!.ToString(); break;   // always text, never a formula
                    }
                }
            }
            ws.SheetView.FreezeRows(1);
            if (s.Rows.Count > 0) ws.Range(1, 1, s.Rows.Count + 1, s.Headers.Length).SetAutoFilter();
            ws.Columns(1, s.Headers.Length).AdjustToContents(1, Math.Min(s.Rows.Count + 1, 300), 8, 60);
        }
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    /// <summary>Orders and their lines. For a seller: only their lines, and money from their side.</summary>
    public async Task<List<ExportSheet>> OrdersAsync(IQueryable<Order> orders, string? sellerId = null)
    {
        var list = await orders.AsNoTracking()
            .Include(o => o.Buyer).Include(o => o.Payment)
            .Include(o => o.Items).ThenInclude(i => i.Seller)
            .Include(o => o.Items).ThenInclude(i => i.Returns)
            .Include(o => o.Items).ThenInclude(i => i.Payout)
            .OrderBy(o => o.CreatedAtUtc).Take(MaxRows).AsSplitQuery().ToListAsync();

        var orderRows = new List<object?[]>();
        var lineRows = new List<object?[]>();
        foreach (var o in list)
        {
            var items = o.Items.Where(i => sellerId is null || i.SellerId == sellerId).ToList();
            if (sellerId is null)
                orderRows.Add([o.OrderNumber, Local(o.CreatedAtUtc), o.Status.Localized(L), o.Buyer?.FullName, o.Buyer?.Email, o.RecipientName, o.Phone,
                    o.Province is null ? null : L[o.Province].Value, o.ShippingAddress, o.DeliverySlot.Localized(L), o.Payment?.PaymentMethod.Localized(L), o.Payment?.Status.Localized(L),
                    Local(o.Payment?.PaidAtUtc), o.Subtotal, o.DiscountAmount, o.DeliveryFee, o.TotalAmount, o.Payment?.RefundDue ?? 0m, o.Payment?.RefundedAmount ?? 0m,
                    items.Count(i => i.FulfilmentStatus != FulfilmentStatus.Cancelled), o.CancellationReason]);
            foreach (var i in items)
            {
                var refunded = i.Returns.Where(r => r.Status == ReturnStatus.Refunded).ToList();
                var payout = i.Payout is null ? L["Not yet"].Value : i.Payout.Status == PayoutStatus.Paid ? L["Paid out"].Value : L["Requested"].Value;
                lineRows.Add([o.OrderNumber, Local(o.CreatedAtUtc), i.Seller?.StoreName, i.ProductName, i.VariantName, i.Quantity, i.UnitPrice, i.LineTotal,
                    i.PlatformDiscount, i.StoreDiscount, i.ManualDiscount, i.NetTotal, i.CommissionRate, i.CommissionAmount, i.DeliveryShare, i.DriverFee, i.SellerEarning,
                    i.FulfilmentStatus.Localized(L), Local(i.ShippedAtUtc), Local(i.DeliveredAtUtc), i.CourierName ?? i.DriverName, i.TrackingNumber,
                    refunded.Sum(r => r.Quantity), refunded.Sum(r => r.RefundAmount), o.Payment?.Status.Localized(L), payout]);
            }
        }
        var lineHeaders = new[] { L["Order"].Value, L["Date"].Value, L["Store"].Value, L["Product"].Value, L["Option"].Value, L["Quantity"].Value, L["Unit price"].Value,
            L["Line total"].Value, L["Marketplace coupon"].Value, L["Store coupon"].Value, L["Seller discount"].Value, L["Buyer paid"].Value, L["Commission %"].Value,
            L["Commission"].Value, L["Delivery share"].Value, L["Driver fee"].Value, L["Seller earning"].Value, L["Status"].Value, L["Shipped"].Value, L["Delivered"].Value,
            L["Delivery company"].Value, L["Tracking #"].Value, L["Returned quantity"].Value, L["Refunded"].Value, L["Payment"].Value, L["Payout"].Value };
        var lines = new ExportSheet(L["Order lines"], lineHeaders, lineRows);
        if (sellerId is not null) return [lines];
        var orderHeaders = new[] { L["Order"].Value, L["Date"].Value, L["Status"].Value, L["Buyer"].Value, L["Email"].Value, L["Recipient"].Value, L["Phone"].Value,
            L["Province / City"].Value, L["Address"].Value, L["Delivery time"].Value, L["Payment method"].Value, L["Payment status"].Value, L["Paid at"].Value, L["Subtotal"].Value, L["Discount"].Value,
            L["Delivery"].Value, L["Total"].Value, L["Refund due"].Value, L["Refunded"].Value, L["Items"].Value, L["Cancellation reason"].Value };
        return [new ExportSheet(L["Orders"], orderHeaders, orderRows), lines];
    }

    public async Task<ExportSheet> PayoutsAsync(IQueryable<SellerPayout> payouts)
    {
        var list = await payouts.AsNoTracking().Include(p => p.Seller).OrderBy(p => p.RequestedAtUtc).Take(MaxRows).ToListAsync();
        var rows = list.Select(p => new object?[] {
            p.PayoutId, Local(p.RequestedAtUtc), p.Seller?.StoreName ?? p.Seller?.FullName, p.Seller?.StoreName is null ? L["Driver"].Value : L["Seller"].Value,
            p.Amount, p.Status.Localized(L), p.BankName, p.AccountName, p.AccountNumber, Local(p.ProcessedAtUtc), p.ProcessedBy, p.Note }).ToList();
        return new ExportSheet(L["Payouts"], [L["Payout"], L["Requested"], L["Name"], L["Type"], L["Amount"], L["Status"], L["Bank"], L["Account name"],
            L["Account number"], L["Processed"], L["By"], L["Note"]], rows);
    }

    public async Task<ExportSheet> ReturnsAsync(IQueryable<ReturnRequest> returns)
    {
        var list = await returns.AsNoTracking().Include(r => r.Buyer).Include(r => r.Seller).Include(r => r.OrderItem).ThenInclude(i => i!.Order)
            .OrderBy(r => r.CreatedAtUtc).Take(MaxRows).ToListAsync();
        var rows = list.Select(r => new object?[] {
            r.ReturnNumber, Local(r.CreatedAtUtc), r.OrderItem?.Order?.OrderNumber, r.Seller?.StoreName, r.Buyer?.FullName, r.OrderItem?.ProductName, r.Quantity,
            r.Reason.Localized(L), r.Status.Localized(L), r.KeepItem, r.RefundAmount, r.SellerDeduction, r.CommissionReturned, r.Restocked, Local(r.ClosedAtUtc) }).ToList();
        return new ExportSheet(L["Returns"], [L["Return"], L["Date"], L["Order"], L["Store"], L["Buyer"], L["Product"], L["Quantity"], L["Reason"], L["Status"],
            L["Buyer keeps the item"], L["Refunded"], L["Taken from seller"], L["Commission returned"], L["Back in stock"], L["Closed"]], rows);
    }

    /// <summary>Per store, for items ordered in the period (cancelled items left out).</summary>
    public async Task<ExportSheet> SalesByStoreAsync(DateTime fromUtc, DateTime toUtc)
    {
        var lines = await db.OrderItems.AsNoTracking()
            .Where(i => i.Order!.CreatedAtUtc >= fromUtc && i.Order.CreatedAtUtc < toUtc && i.FulfilmentStatus != FulfilmentStatus.Cancelled)
            .Select(i => new { i.SellerId, Store = i.Seller!.StoreName, i.OrderId, i.Quantity, Gross = i.UnitPrice * i.Quantity, i.StoreDiscount, i.ManualDiscount,
                i.PlatformDiscount, i.CommissionAmount, i.SellerEarning, Delivered = i.FulfilmentStatus == FulfilmentStatus.Delivered,
                Refunded = i.Returns.Where(r => r.Status == ReturnStatus.Refunded).Sum(r => (decimal?)r.RefundAmount) ?? 0 })
            .ToListAsync();
        var rows = lines.GroupBy(l => new { l.SellerId, l.Store }).OrderByDescending(g => g.Sum(x => x.Gross))
            .Select(g => new object?[] { g.Key.Store, g.Select(x => x.OrderId).Distinct().Count(), g.Sum(x => x.Quantity), g.Sum(x => x.Gross),
                g.Sum(x => x.StoreDiscount + x.ManualDiscount), g.Sum(x => x.PlatformDiscount), g.Sum(x => x.CommissionAmount), g.Sum(x => x.SellerEarning),
                g.Sum(x => x.Refunded), g.Where(x => x.Delivered).Sum(x => x.Gross) }).ToList();
        return new ExportSheet(L["Sales by store"], [L["Store"], L["Orders"], L["Items sold"], L["Sales"], L["Store discounts"], L["Marketplace coupons"],
            L["Commission"], L["Seller earnings"], L["Refunded"], L["Delivered sales"]], rows);
    }
}

public static class ExportRange
{
    /// <summary>Dates from the form (whole days, as on the order filters). No dates = the last 31 days (or everything when allowAll).</summary>
    public static (DateTime From, DateTime To) Of(DateOnly? from, DateOnly? to, bool allowAll = false)
    {
        var end = (to ?? DateOnly.FromDateTime(DateTime.UtcNow)).AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var start = from?.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc) ?? (allowAll ? DateTime.MinValue : end.AddDays(-31));
        return start > end ? (end, start) : (start, end);
    }
}
