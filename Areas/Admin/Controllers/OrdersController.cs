using OnlineStore.Localization;
using Microsoft.Extensions.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Data;
using OnlineStore.Helpers;
using OnlineStore.Models;
using OnlineStore.Models.ViewModels;
using OnlineStore.Services;

namespace OnlineStore.Areas.Admin.Controllers;

[Area("Admin"), Authorize(Roles = Roles.Admin)]
[Authorize(Policy = StaffPolicies.Finance)]
public class OrdersController(ApplicationDbContext db, IOrderService orders, IExportService export, OnlineStore.Services.Payments.IRefundService refunds, IStringLocalizer<SharedResource> L) : Controller
{
    /// <summary>The filters of the order list, shared by the page and the Excel/CSV export.</summary>
    public static IQueryable<Order> Filter(IQueryable<Order> query, OrderFilterViewModel f)
    {
        if (!string.IsNullOrWhiteSpace(f.Q))
        {
            var t = f.Q.Trim();
            query = query.Where(o => o.OrderNumber.Contains(t) || o.RecipientName.Contains(t) || o.Phone.Contains(t) ||
                                     (o.Buyer!.Email != null && o.Buyer.Email.Contains(t)) ||
                                     (o.Payment!.ProviderReference != null && o.Payment.ProviderReference.Contains(t)));
        }
        if (f.Status.HasValue) query = query.Where(o => o.Status == f.Status);
        if (f.Payment.HasValue) query = query.Where(o => o.Payment!.Status == f.Payment);
        if (f.RefundDue) query = query.Where(o => o.Payment!.RefundDue > 0);
        if (Provinces.IsValid(f.Province)) query = query.Where(o => o.Province == f.Province);
        if (f.CourierId is { } cid) query = query.Where(o => o.Items.Any(i => i.CourierId == cid));
        if (f.From.HasValue)
        {
            var from = f.From.Value.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            query = query.Where(o => o.CreatedAtUtc >= from);
        }
        if (f.To.HasValue)
        {
            var to = f.To.Value.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            query = query.Where(o => o.CreatedAtUtc < to);
        }
        return query;
    }

    /// <summary>Orders (one row each) and order lines (money per item) with the list's filters, as Excel or CSV.</summary>
    public async Task<IActionResult> Export([FromQuery] OrderFilterViewModel f, string? format)
    {
        if (f.From is null && f.To is null) f.From = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-30));   // today + 30 days back = 31 days
        var file = export.Build(await export.OrdersAsync(Filter(db.Orders, f)), format, "orders");
        return File(file.Content, file.ContentType, file.FileName);
    }

    /// <summary>Sales, discounts, commission and earnings per store for a period.</summary>
    public async Task<IActionResult> SalesExport(DateOnly? from, DateOnly? to, string? format)
    {
        var (start, end) = ExportRange.Of(from, to);
        var file = export.Build([await export.SalesByStoreAsync(start, end)], format, "sales-by-store");
        return File(file.Content, file.ContentType, file.FileName);
    }

    public async Task<IActionResult> Index([FromQuery] OrderFilterViewModel f)
    {
        var query = Filter(db.Orders.AsNoTracking().Include(o => o.Buyer).Include(o => o.Payment).Include(o => o.Items), f);
        ViewData["Couriers"] = await db.Couriers.AsNoTracking().OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ToListAsync();
        query = f.Sort switch
        {
            "oldest" => query.OrderBy(o => o.CreatedAtUtc),
            "total" => query.OrderByDescending(o => o.TotalAmount),
            _ => query.OrderByDescending(o => o.CreatedAtUtc)
        };
        f.Results = await PaginatedList<Order>.CreateAsync(query, f.Page, 20);
        return View(f);
    }

    public async Task<IActionResult> Details(int id)
    {
        var order = await db.Orders.AsNoTracking().Include(o => o.Buyer).Include(o => o.Payment).Include(o => o.Transactions)
            .Include(o => o.Coupons).Include(o => o.SellerDiscounts).Include(o => o.Items).ThenInclude(i => i.Courier)
            .Include(o => o.Jobs).ThenInclude(j => j.Driver)
            .Include(o => o.Items).ThenInclude(i => i.Seller).Include(o => o.Refunds)
            .FirstOrDefaultAsync(o => o.OrderId == id);
        if (order is null) return NotFound();
        ViewData["RefundGateway"] = await refunds.AutomaticGatewayAsync(id);
        return View(order);
    }

    public async Task<IActionResult> Invoice(int id, [FromServices] Microsoft.Extensions.Options.IOptions<StoreSettings> store)
    {
        var order = await InvoiceViewModel.LoadAsync(db, id);
        return order is null ? NotFound() : View("Invoice", new InvoiceViewModel { Order = order, Settings = store.Value, BackUrl = Url.Action(nameof(Details), new { id }) });
    }

    [HttpPost]
    public async Task<IActionResult> MarkPaid(int id)
    {
        var r = await orders.MarkPaidAsync(id, User.Identity?.Name ?? "admin");
        TempData[r.Succeeded ? "Success" : "Error"] = r.Succeeded ? L["Payment marked as received."].Value : r.Error ?? "";
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>Sends the refund due back through the card / KHQR gateway that took the payment.</summary>
    [HttpPost]
    public async Task<IActionResult> SendRefund(int id)
    {
        var r = await refunds.SendAsync(id, User.Identity?.Name ?? "admin");
        TempData[r.Succeeded ? "Success" : "Error"] = r.Succeeded ? L["Refund of {0} sent to the buyer.", r.Value!.Amount.Money()].Value : r.Error ?? "";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> MarkRefunded(int id)
    {
        var r = await orders.MarkRefundedAsync(id, User.Identity?.Name ?? "admin");
        TempData[r.Succeeded ? "Success" : "Error"] = r.Succeeded ? L["Refund marked as sent."].Value : r.Error ?? "";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> Cancel(int id, string? reason)
    {
        var r = await orders.CancelByAdminAsync(id, User.Identity?.Name ?? "admin", reason);
        TempData[r.Succeeded ? "Success" : "Error"] = r.Succeeded ? L["Order cancelled and stock restored."].Value : r.Error ?? "";
        return RedirectToAction(nameof(Details), new { id });
    }
}
