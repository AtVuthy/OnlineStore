using OnlineStore.Localization;
using Microsoft.Extensions.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Data;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Controllers;

/// <summary>Buyer order history, details and cancellation.</summary>
[Authorize(Roles = Roles.Buyer)]
public class OrdersController(ApplicationDbContext db, IOrderService orders, UserManager<ApplicationUser> userManager,
    Microsoft.Extensions.Options.IOptions<PaymentSettings> paymentSettings, IStringLocalizer<SharedResource> L) : Controller
{
    private string UserId => userManager.GetUserId(User)!;

    public async Task<IActionResult> Index(OrderStatus? status)
    {
        var query = db.Orders.AsNoTracking().Include(o => o.Items).Include(o => o.Payment).Where(o => o.BuyerId == UserId);
        if (status.HasValue) query = query.Where(o => o.Status == status);
        ViewData["Status"] = status;
        return View(await query.OrderByDescending(o => o.CreatedAtUtc).ToListAsync());
    }

    public async Task<IActionResult> Details(int id)
    {
        var order = await db.Orders.AsNoTracking()
            .Include(o => o.Items).ThenInclude(i => i.Seller)
            .Include(o => o.Items).ThenInclude(i => i.Product)
            .Include(o => o.Payment)
            .Include(o => o.Transactions)
            .Include(o => o.Coupons).Include(o => o.SellerDiscounts)
            .Include(o => o.Jobs).ThenInclude(j => j.Driver)
            .Include(o => o.Items).ThenInclude(i => i.Courier)
            .Include(o => o.Items).ThenInclude(i => i.Returns)
            .AsSplitQuery()
            .FirstOrDefaultAsync(o => o.OrderId == id && o.BuyerId == UserId);
        if (order is null) return NotFound();
        // Delivered products can be reviewed; show which ones the buyer already rated.
        var delivered = order.Items.Where(i => i.FulfilmentStatus == FulfilmentStatus.Delivered).Select(i => i.ProductId).Distinct().ToList();
        ViewData["Reviewable"] = delivered;
        ViewData["Reviewed"] = await db.Reviews.Where(r => r.BuyerId == UserId && delivered.Contains(r.ProductId)).Select(r => r.ProductId).ToListAsync();
        ViewData["PayDeadline"] = order.CreatedAtUtc.AddMinutes(paymentSettings.Value.PaymentTimeoutMinutes);
        return View(order);
    }

    /// <summary>Where the driver is now (JSON), for the map on the buyer's order page. Only the buyer of the order, only deliveries on the way.</summary>
    [HttpGet]
    public async Task<IActionResult> DriverLocation(int id, [FromServices] IDriverLocationService tracking)
    {
        Response.Headers.CacheControl = "no-store";
        return Json(new { jobs = await tracking.ForOrderAsync(id, UserId) });
    }

    public async Task<IActionResult> Invoice(int id, [FromServices] Microsoft.Extensions.Options.IOptions<StoreSettings> store)
    {
        var order = await OnlineStore.Models.ViewModels.InvoiceViewModel.LoadAsync(db, id);
        if (order is null || order.BuyerId != UserId) return NotFound();
        return View("Invoice", new OnlineStore.Models.ViewModels.InvoiceViewModel { Order = order, Settings = store.Value, BackUrl = Url.Action(nameof(Details), new { id }) });
    }

    /// <summary>"Buy again": the items of this order go back in the cart.</summary>
    [HttpPost]
    public async Task<IActionResult> BuyAgain(int id, [FromServices] ICartService cart)
    {
        var r = await cart.BuyAgainAsync(UserId, id);
        if (r is null) return NotFound();
        var number = await db.Orders.Where(o => o.OrderId == id).Select(o => o.OrderNumber).FirstAsync();
        if (r.Added > 0) TempData["Success"] = L["{0} item(s) from order {1} are in your cart.", r.Added, number].Value;
        var notes = r.Fewer.Select(f => L["{0}: only {1} in stock, so {1} added", f.Name, f.Quantity].Value)
            .Concat(r.Skipped.Select(s => $"{s.Name}: {s.Reason}")).ToList();
        if (notes.Count > 0) TempData[r.Added > 0 ? "Warning" : "Error"] = (r.Added > 0 ? L["Not everything could be added."] : L["Nothing could be added to your cart."]).Value + " " + string.Join(" · ", notes);
        return RedirectToAction("Index", "Cart");
    }

    /// <summary>The buyer rates the marketplace driver who delivered (1–5 stars, once).</summary>
    [HttpPost]
    public async Task<IActionResult> RateDriver(int id, int jobId, int rating, string? comment, [FromServices] IJobService jobs)
    {
        var r = await jobs.RateDriverAsync(jobId, UserId, rating, comment);
        TempData[r.Succeeded ? "Success" : "Error"] = r.Succeeded ? L["Thank you for rating your driver."].Value : r.Error;
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> Cancel(int id, string? reason)
    {
        var result = await orders.CancelByBuyerAsync(id, UserId, reason);
        TempData[result.Succeeded ? "Success" : "Error"] = result.Succeeded ? L["Your order has been cancelled."].Value : result.Error ?? "";
        return RedirectToAction(nameof(Details), new { id });
    }
}
