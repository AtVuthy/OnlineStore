using OnlineStore.Localization;
using Microsoft.Extensions.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Data;
using OnlineStore.Helpers;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Areas.Seller.Controllers;

/// <summary>Orders that contain this seller's products. A seller only ever sees and updates their own lines.</summary>
[Area("Seller"), Authorize(Roles = Roles.Seller)]
public class OrdersController(ApplicationDbContext db, IOrderService orders, IJobService jobs, IExportService export, UserManager<ApplicationUser> userManager,
    Microsoft.Extensions.Options.IOptions<StoreSettings> settings, IStringLocalizer<SharedResource> L) : Controller
{
    private string SellerId => userManager.GetUserId(User)!;

    public async Task<IActionResult> Index(FulfilmentStatus? status, string? q, int page = 1)
    {
        var sellerId = SellerId;
        var query = db.Orders.AsNoTracking()
            .Where(o => o.Items.Any(i => i.SellerId == sellerId && (status == null || i.FulfilmentStatus == status)));
        if (!string.IsNullOrWhiteSpace(q))
            query = query.Where(o => o.OrderNumber.Contains(q.Trim()) || o.RecipientName.Contains(q.Trim()));
        query = query.Include(o => o.Items.Where(i => i.SellerId == sellerId)).Include(o => o.Payment).OrderByDescending(o => o.CreatedAtUtc);
        ViewData["Status"] = status; ViewData["Q"] = q;
        return View(await PaginatedList<Order>.CreateAsync(query, page, 20));
    }

    /// <summary>The seller's own order lines (price, discounts, commission, earning, payout) as Excel or CSV.</summary>
    public async Task<IActionResult> Export(FulfilmentStatus? status, DateOnly? from, DateOnly? to, string? format)
    {
        var sellerId = SellerId;
        var (start, end) = ExportRange.Of(from, to);
        var q = db.Orders.Where(o => o.CreatedAtUtc >= start && o.CreatedAtUtc < end && o.Items.Any(i => i.SellerId == sellerId && (status == null || i.FulfilmentStatus == status)));
        var file = export.Build(await export.OrdersAsync(q, sellerId), format, "my-sales");
        return File(file.Content, file.ContentType, file.FileName);
    }

    public async Task<IActionResult> Details(int id)
    {
        var sellerId = SellerId;
        var order = await db.Orders.AsNoTracking()
            .Include(o => o.Items.Where(i => i.SellerId == sellerId)).ThenInclude(i => i.Product)
            .Include(o => o.Items.Where(i => i.SellerId == sellerId)).ThenInclude(i => i.Courier)
            .Include(o => o.Payment)
            .Include(o => o.SellerDiscounts.Where(d => d.SellerId == sellerId))
            .Include(o => o.Jobs.Where(j => j.SellerId == sellerId)).ThenInclude(j => j.Driver)
            .FirstOrDefaultAsync(o => o.OrderId == id && o.Items.Any(i => i.SellerId == sellerId));
        if (order is null) return NotFound();
        // The seller's own courier list (default first), or every active courier if they haven't chosen any.
        var mine = await db.SellerCouriers.AsNoTracking().Include(c => c.Courier).Where(c => c.SellerId == sellerId && c.Courier!.IsActive)
            .OrderByDescending(c => c.IsDefault).ThenBy(c => c.Courier!.SortOrder).ToListAsync();
        ViewData["Couriers"] = mine.Count > 0 ? mine.Select(c => c.Courier!).ToList()
            : await db.Couriers.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ToListAsync();
        ViewData["DefaultCourier"] = mine.FirstOrDefault(c => c.IsDefault)?.CourierId;
        ViewData["MaxDiscountPercent"] = settings.Value.MaxSellerDiscountPercent;
        ViewData["Drivers"] = order.Province is null ? new List<ApplicationUser>() : await jobs.DriversForAsync(order.Province);
        return View(order);
    }

    /// <summary>Invoice with only this seller's items; also works as a packing slip to put in the parcel.</summary>
    public async Task<IActionResult> Invoice(int id)
    {
        var order = await OnlineStore.Models.ViewModels.InvoiceViewModel.LoadAsync(db, id);
        if (order is null || !order.Items.Any(i => i.SellerId == SellerId)) return NotFound();
        return View("Invoice", new OnlineStore.Models.ViewModels.InvoiceViewModel { Order = order, Settings = settings.Value, SellerId = SellerId, BackUrl = Url.Action(nameof(Details), new { id }) });
    }

    [HttpPost]
    public async Task<IActionResult> Ship(int itemId, int orderId, string? trackingNumber, int? courierId, string? driverName, string? driverPhone)
    {
        Flash(await orders.ShipItemAsync(itemId, SellerId, trackingNumber, courierId, driverName, driverPhone), L["Item marked as shipped."]);
        return RedirectToAction(nameof(Details), new { id = orderId });
    }

    /// <summary>Discount on the seller's own items before delivery (amount or percent, with a reason).</summary>
    [HttpPost]
    public async Task<IActionResult> Discount(int orderId, string? mode, decimal? value, string? reason)
    {
        var r = mode == "percent"
            ? await orders.SetSellerDiscountAsync(orderId, SellerId, null, value, reason)
            : await orders.SetSellerDiscountAsync(orderId, SellerId, value, null, reason);
        Flash(r, L["The discount was saved and the buyer was told."]);
        return RedirectToAction(nameof(Details), new { id = orderId });
    }

    /// <summary>Ask a marketplace driver (any driver in the province, or a favourite one) to deliver the pending items.</summary>
    [HttpPost]
    public async Task<IActionResult> RequestDriver(int orderId, string? driverId)
    {
        var r = await jobs.RequestAsync(orderId, SellerId, string.IsNullOrEmpty(driverId) ? null : driverId);
        TempData[r.Succeeded ? "Success" : "Error"] = r.Succeeded ? L["Drivers in {0} can now accept this delivery.", L[r.Value!.Province]].Value : r.Error;
        return RedirectToAction(nameof(Details), new { id = orderId });
    }

    [HttpPost]
    public async Task<IActionResult> CancelDriver(int jobId, int orderId)
    {
        Flash(await jobs.CancelBySellerAsync(jobId, SellerId), L["The driver request was cancelled."]);
        return RedirectToAction(nameof(Details), new { id = orderId });
    }

    [HttpPost]
    public async Task<IActionResult> Deliver(int itemId, int orderId)
    {
        Flash(await orders.DeliverItemAsync(itemId, SellerId), L["Item marked as delivered."]);
        return RedirectToAction(nameof(Details), new { id = orderId });
    }

    [HttpPost]
    public async Task<IActionResult> CancelItem(int itemId, int orderId)
    {
        Flash(await orders.CancelItemBySellerAsync(itemId, SellerId), L["Item cancelled and returned to stock."]);
        return RedirectToAction(nameof(Details), new { id = orderId });
    }

    private void Flash(ServiceResult r, string ok) => TempData[r.Succeeded ? "Success" : "Error"] = r.Succeeded ? ok : r.Error;
}
