using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using OnlineStore.Data;
using OnlineStore.Helpers;
using OnlineStore.Hubs;
using OnlineStore.Localization;
using OnlineStore.Models;

namespace OnlineStore.Services;

/// <summary>Marketplace delivery jobs: a seller asks for a driver, an approved driver accepts, picks up and delivers with the buyer's code.</summary>
public interface IJobService
{
    Task<ServiceResult<DeliveryJob>> RequestAsync(int orderId, string sellerId, string? preferredDriverId);
    Task<ServiceResult> CancelBySellerAsync(int jobId, string sellerId);
    Task<List<DeliveryJob>> OpenJobsForAsync(ApplicationUser driver);
    Task<ServiceResult> AcceptAsync(int jobId, string driverId);
    Task<ServiceResult> ReleaseAsync(int jobId, string driverId);
    Task<ServiceResult> PickUpAsync(int jobId, string driverId);
    Task<ServiceResult> DeliverAsync(int jobId, string driverId, string? code);
    /// <summary>Cash on delivery the driver collected and has not handed in yet.</summary>
    Task<decimal> CashHeldAsync(string driverId);
    Task<int> SettleCashAsync(string driverId, string adminUser);
    /// <summary>Approved drivers who deliver in a province (online ones first), for the seller's "favourite driver" choice.</summary>
    Task<List<ApplicationUser>> DriversForAsync(string province);
    /// <summary>The buyer rates the driver of a delivered job (1–5 stars, once).</summary>
    Task<ServiceResult> RateDriverAsync(int jobId, string buyerId, int rating, string? comment);
    /// <summary>Average stars and number of ratings of a driver.</summary>
    Task<DriverRating> RatingOfAsync(string driverId);
}

public record DriverRating(decimal Average, int Count);

public class JobService(ApplicationDbContext db, IOptions<StoreSettings> options, INotifier notifier, ILiveEvents live, IDeliveryService delivery,
    IStringLocalizer<SharedResource> L, ILogger<JobService> logger) : IJobService
{
    private StoreSettings S => options.Value;

    public async Task<ServiceResult<DeliveryJob>> RequestAsync(int orderId, string sellerId, string? preferredDriverId)
    {
        var order = await db.Orders.Include(o => o.Items).Include(o => o.Payment).Include(o => o.Jobs)
            .FirstOrDefaultAsync(o => o.OrderId == orderId && o.Items.Any(i => i.SellerId == sellerId));
        if (order?.Payment is null) return ServiceResult<DeliveryJob>.Fail(L["Order not found."]);
        if (order.Status == OrderStatus.Cancelled) return ServiceResult<DeliveryJob>.Fail(L["This order is cancelled."]);
        if (order.Payment is { IsOnline: true, Status: not PaymentStatus.Paid })
            return ServiceResult<DeliveryJob>.Fail(L["This order is waiting for the buyer's online payment. Ship it once it is paid."]);
        if (order.Province is null)
            return ServiceResult<DeliveryJob>.Fail(L["This order has no province, so a marketplace driver can't be used. Please choose a delivery company."]);
        if (order.Jobs.Any(j => j.SellerId == sellerId && j.IsActive))
            return ServiceResult<DeliveryJob>.Fail(L["A driver has already been requested for this order."]);
        var items = order.Items.Where(i => i.SellerId == sellerId && i.FulfilmentStatus == FulfilmentStatus.Pending).ToList();
        if (items.Count == 0) return ServiceResult<DeliveryJob>.Fail(L["There is nothing left to send in this order."]);
        if (items.FirstOrDefault(i => i.IsWaitingForRelease) is { } early)
            return ServiceResult<DeliveryJob>.Fail(L["\"{0}\" is a pre-order. Ask for a driver from {1}.", early.ProductName, early.ShipFrom!.Value.ToDate()]);

        var seller = await db.Users.FirstAsync(u => u.Id == sellerId);
        if (string.IsNullOrWhiteSpace(seller.Address))
            return ServiceResult<DeliveryJob>.Fail(L["Please add your store's pickup address in My Profile first, so the driver knows where to go."]);

        ApplicationUser? favourite = null;
        if (!string.IsNullOrEmpty(preferredDriverId))
        {
            favourite = (await DriversForAsync(order.Province)).FirstOrDefault(d => d.Id == preferredDriverId);
            if (favourite is null) return ServiceResult<DeliveryJob>.Fail(L["That driver doesn't deliver in {0} right now.", L[order.Province]]);
        }

        // The driver earns what the buyer paid for this seller's delivery, and at least the seller's usual price for the
        // province: when the seller gave free delivery, the seller pays the driver. It comes out of the seller's earning.
        var profile = await delivery.SellerProfileAsync(sellerId) ?? await delivery.MarketplaceAsync();
        var fee = Math.Max(items.Sum(i => i.DeliveryShare), DeliveryService.NormalFee(profile, order.Province));
        DeliveryService.Spread(items, fee, (i, s) => i.SetDriverFee(s));
        var job = new DeliveryJob
        {
            OrderId = order.OrderId, SellerId = sellerId, Province = order.Province, Fee = fee, Items = items,
            PickupAddress = $"{seller.StoreName} · {seller.Address}" + (seller.PhoneNumber is { } ph ? $" · {ph}" : ""),
            PickupLatitude = seller.StoreLatitude, PickupLongitude = seller.StoreLongitude,
            Code = RandomNumberGenerator.GetInt32(0, 10_000).ToString("D4"),
            OfferedToDriverId = favourite?.Id,
            OfferExpiresAtUtc = favourite is null ? null : DateTime.UtcNow.AddMinutes(S.DriverOfferMinutes)
        };
        db.DeliveryJobs.Add(job);
        await db.SaveChangesAsync();
        logger.LogInformation("Seller {Seller} requested a driver for order {Order} ({Province}, fee {Fee})", sellerId, order.OrderNumber, job.Province, fee);
        await live.JobsChangedAsync(job.Province, favourite?.Id);
        await live.OrderChangedAsync(order.OrderId, "job");
        await Try(() => notifier.JobOpenedAsync(job.DeliveryJobId));   // drivers who are online get it on their phone
        return ServiceResult<DeliveryJob>.Ok(job);
    }

    public async Task<ServiceResult> CancelBySellerAsync(int jobId, string sellerId)
    {
        var job = await db.DeliveryJobs.Include(j => j.Items).FirstOrDefaultAsync(j => j.DeliveryJobId == jobId && j.SellerId == sellerId);
        if (job is null) return ServiceResult.Fail(L["Delivery not found."]);
        if (job.Status is not (JobStatus.Open or JobStatus.Accepted)) return ServiceResult.Fail(L["The driver already has the parcel, so the delivery can't be cancelled."]);
        var driver = job.DriverId;
        job.Status = JobStatus.Cancelled;
        job.CancelledAtUtc = DateTime.UtcNow;
        foreach (var i in job.Items) i.SetDriverFee(0);   // the seller ships again and keeps the delivery fee
        foreach (var i in job.Items) i.DeliveryJobId = null;
        job.Items.Clear();
        return await Save(job, driver);
    }

    private IQueryable<DeliveryJob> VisibleTo(string driverId, string[] provinces)
    {
        var now = DateTime.UtcNow;
        return db.DeliveryJobs.Where(j => j.Status == JobStatus.Open && provinces.Contains(j.Province)
            && (j.OfferedToDriverId == null || j.OfferedToDriverId == driverId || j.OfferExpiresAtUtc < now));
    }

    public Task<List<DeliveryJob>> OpenJobsForAsync(ApplicationUser driver) =>
        VisibleTo(driver.Id, driver.DriverProvinceList).AsNoTracking()
            .Include(j => j.Order).Include(j => j.Items).Include(j => j.Seller)
            .OrderByDescending(j => j.OfferedToDriverId == driver.Id).ThenBy(j => j.CreatedAtUtc).Take(50).ToListAsync();

    public async Task<ServiceResult> AcceptAsync(int jobId, string driverId)
    {
        var driver = await db.Users.FirstAsync(u => u.Id == driverId);
        if (driver.DriverStatus != DriverStatus.Approved) return ServiceResult.Fail(L["Your driver account is not approved yet."]);
        if (!driver.DriverOnline) return ServiceResult.Fail(L["Go online to accept deliveries."]);
        var held = await CashHeldAsync(driverId);
        if (held >= S.DriverCashLimit)
            return ServiceResult.Fail(L["You are holding {0} in cash. Please hand it in before taking new deliveries.", held.Money()]);
        var job = await VisibleTo(driverId, driver.DriverProvinceList).FirstOrDefaultAsync(j => j.DeliveryJobId == jobId);
        if (job is null) return ServiceResult.Fail(L["This delivery is no longer available."]);
        job.DriverId = driverId;
        job.Status = JobStatus.Accepted;
        job.AcceptedAtUtc = DateTime.UtcNow;
        return await Save(job, null);   // RowVersion: if two drivers tap at once, only the first wins
    }

    public async Task<ServiceResult> ReleaseAsync(int jobId, string driverId)
    {
        var job = await db.DeliveryJobs.FirstOrDefaultAsync(j => j.DeliveryJobId == jobId && j.DriverId == driverId && j.Status == JobStatus.Accepted);
        if (job is null) return ServiceResult.Fail(L["Delivery not found."]);
        job.DriverId = null; job.Status = JobStatus.Open; job.AcceptedAtUtc = null; job.OfferedToDriverId = null;
        return await Save(job, null);
    }

    public async Task<ServiceResult> PickUpAsync(int jobId, string driverId)
    {
        var job = await LoadForDriver(jobId, driverId);
        if (job is null || job.Status != JobStatus.Accepted) return ServiceResult.Fail(L["Delivery not found."]);
        var driver = await db.Users.FirstAsync(u => u.Id == driverId);
        job.Status = JobStatus.PickedUp;
        job.PickedUpAtUtc = DateTime.UtcNow;
        foreach (var i in job.Items.Where(i => i.FulfilmentStatus == FulfilmentStatus.Pending))
        {
            i.FulfilmentStatus = FulfilmentStatus.Shipped;
            i.ShippedAtUtc = DateTime.UtcNow;
            i.CourierName = "Marketplace driver";
            i.DriverName = driver.FullName;
            i.DriverPhone = driver.PhoneNumber;
        }
        OrderService.Recalculate(job.Order!);
        var r = await Save(job, null);
        if (r.Succeeded) await Try(() => notifier.JobPickedUpAsync(job.DeliveryJobId));
        return r;
    }

    public async Task<ServiceResult> DeliverAsync(int jobId, string driverId, string? code)
    {
        var job = await LoadForDriver(jobId, driverId);
        if (job is null || job.Status != JobStatus.PickedUp) return ServiceResult.Fail(L["Delivery not found."]);
        if (job.WrongCodeAttempts >= 5) return ServiceResult.Fail(L["Too many wrong codes. Please call the buyer or the marketplace team."]);
        if (code?.Trim() != job.Code)
        {
            job.WrongCodeAttempts++;
            await db.SaveChangesAsync();
            return ServiceResult.Fail(L["Wrong code. Ask the buyer for the 4-digit code on their order page."]);
        }
        var order = job.Order!;
        var live = job.Items.Where(i => i.FulfilmentStatus != FulfilmentStatus.Cancelled).ToList();
        // Cash on delivery: the driver collects this seller's part plus the delivery fee.
        job.CashCollected = order.Payment is { PaymentMethod: PaymentMethod.CashOnDelivery, Status: PaymentStatus.Pending }
            ? live.Sum(i => i.NetTotal + i.DeliveryShare) : 0;   // what the buyer owes for these items
        foreach (var i in live)
        {
            i.FulfilmentStatus = FulfilmentStatus.Delivered;
            i.DeliveredAtUtc = DateTime.UtcNow;
        }
        job.Status = JobStatus.Delivered;
        job.DeliveredAtUtc = DateTime.UtcNow;
        OrderService.Recalculate(order);   // cash on delivery becomes Paid when the last item arrives
        var delivered = order.Status == OrderStatus.Delivered;
        var r = await Save(job, null);
        if (r.Succeeded && delivered) await Try(() => notifier.OrderDeliveredAsync(order.OrderId));
        return r;
    }

    public const int RatingDays = 14;   // how long after delivery the buyer can rate

    public async Task<ServiceResult> RateDriverAsync(int jobId, string buyerId, int rating, string? comment)
    {
        if (rating is < 1 or > 5) return ServiceResult.Fail(L["Please choose 1 to 5 stars."]);
        comment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
        if (comment?.Length > 500) return ServiceResult.Fail(L["The comment can be at most {0} characters.", 500]);
        var job = await db.DeliveryJobs.FirstOrDefaultAsync(j => j.DeliveryJobId == jobId && j.Order!.BuyerId == buyerId);
        if (job?.DriverId is null || job.Status != JobStatus.Delivered) return ServiceResult.Fail(L["You can rate the driver after the delivery."]);
        if (job.DriverRating is not null) return ServiceResult.Fail(L["You have already rated this delivery."]);
        if (job.DeliveredAtUtc < DateTime.UtcNow.AddDays(-RatingDays)) return ServiceResult.Fail(L["Deliveries can be rated for {0} days.", RatingDays]);
        job.DriverRating = rating;
        job.DriverRatingComment = comment;
        job.RatedAtUtc = DateTime.UtcNow;
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { return ServiceResult.Fail(L["You have already rated this delivery."]); }
        return ServiceResult.Ok();
    }

    public async Task<DriverRating> RatingOfAsync(string driverId)
    {
        var r = await db.DeliveryJobs.Where(j => j.DriverId == driverId && j.DriverRating != null)
            .GroupBy(j => 1).Select(g => new { Avg = g.Average(j => (decimal)j.DriverRating!.Value), N = g.Count() }).FirstOrDefaultAsync();
        return r is null ? new DriverRating(0, 0) : new DriverRating(Math.Round(r.Avg, 1), r.N);
    }

    public async Task<decimal> CashHeldAsync(string driverId) =>
        await db.DeliveryJobs.Where(j => j.DriverId == driverId && j.Status == JobStatus.Delivered && j.CashSettledAtUtc == null)
            .SumAsync(j => (decimal?)j.CashCollected) ?? 0;

    public async Task<int> SettleCashAsync(string driverId, string adminUser)
    {
        var n = await db.DeliveryJobs.Where(j => j.DriverId == driverId && j.Status == JobStatus.Delivered && j.CashSettledAtUtc == null && j.CashCollected > 0)
            .ExecuteUpdateAsync(u => u.SetProperty(j => j.CashSettledAtUtc, DateTime.UtcNow));
        logger.LogInformation("Cash from driver {Driver} received by {Admin} ({Jobs} deliveries)", driverId, adminUser, n);
        return n;
    }

    public Task<List<ApplicationUser>> DriversForAsync(string province) =>
        db.Users.AsNoTracking().Where(u => u.DriverStatus == DriverStatus.Approved && u.DriverProvinces != null && (";" + u.DriverProvinces + ";").Contains(";" + province + ";"))
            .OrderByDescending(u => u.DriverOnline).ThenBy(u => u.FullName).ToListAsync();

    private Task<DeliveryJob?> LoadForDriver(int jobId, string driverId) =>
        db.DeliveryJobs.Include(j => j.Items).Include(j => j.Order!).ThenInclude(o => o.Items).Include(j => j.Order!).ThenInclude(o => o.Payment)
            .FirstOrDefaultAsync(j => j.DeliveryJobId == jobId && j.DriverId == driverId);

    private async Task<ServiceResult> Save(DeliveryJob job, string? alsoTellDriver)
    {
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { return ServiceResult.Fail(L["Another driver already took this delivery."]); }
        await live.JobsChangedAsync(job.Province, alsoTellDriver ?? job.DriverId);
        await live.OrderChangedAsync(job.OrderId, "job");
        return ServiceResult.Ok();
    }

    private async Task Try(Func<Task> f)
    {
        try { await f(); } catch (Exception ex) { logger.LogError(ex, "Delivery notification failed"); }
    }
}
