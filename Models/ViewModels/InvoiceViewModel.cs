using Microsoft.EntityFrameworkCore;
using OnlineStore.Data;
using OnlineStore.Helpers;
using OnlineStore.Services;

namespace OnlineStore.Models.ViewModels;

/// <summary>
/// A printable invoice / receipt. Buyers and admins see the whole order; a seller sees only their own items
/// (it doubles as a packing slip). It is an HTML page made for A4: the browser's "Save as PDF" keeps Khmer and
/// Chinese text exactly as on screen.
/// </summary>
public class InvoiceViewModel
{
    public required Order Order { get; init; }
    public required StoreSettings Settings { get; init; }
    public string? SellerId { get; init; }
    public string? BackUrl { get; init; }

    public string Number => "INV-" + Order.OrderNumber;
    public bool ForSeller => SellerId is not null;
    public List<OrderItem> Items => Order.Items.Where(i => SellerId is null || i.SellerId == SellerId).OrderBy(i => i.Seller?.StoreName).ThenBy(i => i.OrderItemId).ToList();
    public List<OrderItem> Live => Items.Where(i => i.FulfilmentStatus != FulfilmentStatus.Cancelled).ToList();
    public string? SellerStore => ForSeller ? Order.Items.FirstOrDefault(i => i.SellerId == SellerId)?.Seller?.StoreName : null;

    public decimal Subtotal => ForSeller ? Live.Sum(i => i.LineTotal) : Order.Subtotal;
    public decimal Delivery => ForSeller ? Live.Sum(i => i.DeliveryShare) : Order.DeliveryFee;
    public List<DiscountRow> Discounts
    {
        get
        {
            if (!ForSeller) return OrderMoney.Discounts(Order);
            var rows = new List<DiscountRow>();
            var store = Live.Sum(i => i.StoreDiscount); if (store > 0) rows.Add(new DiscountRow("store", Order.Coupons.FirstOrDefault(c => c.SellerId == SellerId)?.Code, SellerStore, null, store));
            var manual = Live.Sum(i => i.ManualDiscount); if (manual > 0) rows.Add(new DiscountRow("seller", null, SellerStore, Order.SellerDiscounts.FirstOrDefault(d => d.SellerId == SellerId)?.Reason, manual));
            var market = Live.Sum(i => i.PlatformDiscount); if (market > 0) rows.Add(new DiscountRow("marketplace", Order.Coupons.FirstOrDefault(c => c.SellerId == null)?.Code, null, null, market));
            return rows;
        }
    }
    public decimal Total => ForSeller ? Subtotal - Discounts.Sum(d => d.Amount) + Delivery : Order.TotalAmount;
    public List<ReturnRequest> Refunds => Items.SelectMany(i => i.Returns).Where(r => r.Status == ReturnStatus.Refunded).OrderBy(r => r.ClosedAtUtc).ToList();
    /// <summary>The VAT inside the live lines (prices include it), and the stores it belongs to with their VAT numbers.</summary>
    public decimal VatTotal => Live.Sum(i => i.VatAmount);
    public List<(string Store, string? VatNumber, decimal Rate, decimal Amount)> VatByStore => Live.Where(i => i.VatRate > 0).GroupBy(i => (i.SellerId, i.VatRate))
        .Select(g => (g.First().Seller?.StoreName ?? "", g.First().Seller?.VatNumber, g.Key.VatRate, g.Sum(i => i.VatAmount))).ToList();
    public bool Paid => Order.Payment?.Status == PaymentStatus.Paid;

    public static Task<Order?> LoadAsync(ApplicationDbContext db, int id) => db.Orders.AsNoTracking()
        .Include(o => o.Buyer).Include(o => o.Payment).Include(o => o.Coupons).Include(o => o.SellerDiscounts)
        .Include(o => o.Items).ThenInclude(i => i.Seller)
        .Include(o => o.Items).ThenInclude(i => i.Returns)
        .AsSplitQuery().FirstOrDefaultAsync(o => o.OrderId == id);
}
