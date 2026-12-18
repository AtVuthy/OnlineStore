using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using OnlineStore.Data;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Areas.Driver.Controllers;

public class DriverJobsViewModel
{
    public ApplicationUser Driver { get; set; } = null!;
    public List<DeliveryJob> Mine { get; set; } = [];
    public List<DeliveryJob> Available { get; set; } = [];
    public decimal CashHeld { get; set; }
    public decimal CashLimit { get; set; }
    public DriverRating Rating { get; set; } = new(0, 0);

    /// <summary>What the driver collects from the buyer for a job (cash on delivery), or 0 if already paid.</summary>
    public static decimal CashToCollect(DeliveryJob j) =>
        j.Order?.Payment is { PaymentMethod: PaymentMethod.CashOnDelivery, Status: PaymentStatus.Pending }
            ? j.Items.Where(i => i.FulfilmentStatus != FulfilmentStatus.Cancelled).Sum(i => i.NetTotal + i.DeliveryShare) : 0;
}

/// <summary>Driver home: go online, see jobs in your provinces, accept, pick up and deliver with the buyer's code.</summary>
[Area("Driver"), Authorize(Roles = Roles.Driver)]
public class JobsController(ApplicationDbContext db, IJobService jobs, UserManager<ApplicationUser> userManager, IOptions<StoreSettings> store,
    IDriverLocationService tracking, IStringLocalizer<SharedResource> L) : Controller
{
    private string Me => userManager.GetUserId(User)!;

    public async Task<IActionResult> Index()
    {
        ViewData["Tracking"] = tracking.Enabled;
        var driver = await db.Users.AsNoTracking().FirstAsync(u => u.Id == Me);
        var model = new DriverJobsViewModel
        {
            Driver = driver, CashHeld = await jobs.CashHeldAsync(Me), CashLimit = store.Value.DriverCashLimit, Rating = await jobs.RatingOfAsync(Me),
            Mine = await db.DeliveryJobs.AsNoTracking().Include(j => j.Order!).ThenInclude(o => o.Payment).Include(j => j.Items).Include(j => j.Seller)
                .Where(j => j.DriverId == Me && (j.Status == JobStatus.Accepted || j.Status == JobStatus.PickedUp)).OrderBy(j => j.AcceptedAtUtc).ToListAsync()
        };
        if (driver.DriverStatus == DriverStatus.Approved && driver.DriverOnline)
        {
            model.Available = await jobs.OpenJobsForAsync(driver);
            var ids = model.Available.Select(j => j.OrderId).ToList();
            var payments = await db.Payments.AsNoTracking().Where(p => ids.Contains(p.OrderId)).ToDictionaryAsync(p => p.OrderId);
            foreach (var j in model.Available) j.Order!.Payment = payments.GetValueOrDefault(j.OrderId);
        }
        return View(model);
    }

    public async Task<IActionResult> History() =>
        View(await db.DeliveryJobs.AsNoTracking().Include(j => j.Order).Include(j => j.Seller)
            .Where(j => j.DriverId == Me && (j.Status == JobStatus.Delivered || j.Status == JobStatus.Cancelled))
            .OrderByDescending(j => j.DeliveredAtUtc ?? j.CancelledAtUtc).Take(100).ToListAsync());

    /// <summary>
    /// The driver's phone reports where it is (every few seconds, while the driver chose to share). It only reaches the buyers of
    /// deliveries that are on the way, and only the latest position is kept (in memory). Answers how many such deliveries there are.
    /// </summary>
    [HttpPost, Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(RequestLimits.Forms)]
    public async Task<IActionResult> Location(double lat, double lng, double? accuracy)
    {
        if (!tracking.Enabled) return NotFound();
        if (!DriverTracking.IsPlausible(lat, lng)) return BadRequest(new { error = "position" });
        var driver = await db.Users.AsNoTracking().Where(u => u.Id == Me).Select(u => u.DriverStatus).FirstAsync();
        if (driver != DriverStatus.Approved) return Forbid();
        return Json(new { jobs = await tracking.ShareAsync(Me, lat, lng, accuracy) });
    }

    [HttpPost]
    public async Task<IActionResult> SetOnline(bool online)
    {
        var d = await db.Users.FirstAsync(u => u.Id == Me);
        if (d.DriverStatus != DriverStatus.Approved) { TempData["Error"] = L["Your driver account is not approved yet."].Value; return RedirectToAction(nameof(Index)); }
        d.DriverOnline = online;
        await db.SaveChangesAsync();
        TempData["Success"] = (online ? L["You are online. New deliveries in your provinces appear here."] : L["You are offline."]).Value;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost] public async Task<IActionResult> Accept(int id) => Done(await jobs.AcceptAsync(id, Me), L["Delivery accepted. Go to the store to pick it up."]);
    [HttpPost] public async Task<IActionResult> Release(int id) => Done(await jobs.ReleaseAsync(id, Me), L["The delivery was given back to other drivers."]);
    [HttpPost] public async Task<IActionResult> PickUp(int id) => Done(await jobs.PickUpAsync(id, Me), L["Picked up. The buyer was told you are on the way."]);
    [HttpPost] public async Task<IActionResult> Deliver(int id, string? code) => Done(await jobs.DeliverAsync(id, Me, code), L["Delivered. Thank you!"]);

    private IActionResult Done(ServiceResult r, string ok)
    {
        TempData[r.Succeeded ? "Success" : "Error"] = r.Succeeded ? ok : r.Error;
        return RedirectToAction(nameof(Index));
    }
}
