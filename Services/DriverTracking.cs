using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OnlineStore.Data;
using OnlineStore.Hubs;
using OnlineStore.Models;

namespace OnlineStore.Services;

/// <summary>One position of a driver. Only the latest one is kept, in memory, never in the database.</summary>
public record DriverFix(double Latitude, double Longitude, double? AccuracyMeters, DateTimeOffset At);

/// <summary>The latest position of the driver of each delivery job that is on the way.</summary>
public interface IDriverTracking
{
    /// <summary>Stores a position. False when it is refused: not a real place in Cambodia, or the last one was only a moment ago.</summary>
    bool Update(int jobId, double latitude, double longitude, double? accuracyMeters);
    /// <summary>The latest position, or null when there is none or it is too old to trust.</summary>
    DriverFix? Get(int jobId);
    void Clear(int jobId);
}

public class DriverTracking(TimeProvider clock) : IDriverTracking
{
    /// <summary>A position older than this is not shown (the driver's phone went offline or sharing stopped).</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(2);
    /// <summary>Positions that come faster than this are ignored (the buyer's map does not need them).</summary>
    public static readonly TimeSpan MinGap = TimeSpan.FromSeconds(3);

    private readonly ConcurrentDictionary<int, DriverFix> fixes = new();

    public static bool IsPlausible(double lat, double lng) =>
        double.IsFinite(lat) && double.IsFinite(lng) && lat is >= 9.5 and <= 14.8 && lng is >= 102.2 and <= 107.8;   // Cambodia and its borders

    public bool Update(int jobId, double latitude, double longitude, double? accuracyMeters)
    {
        if (!IsPlausible(latitude, longitude)) return false;
        var now = clock.GetUtcNow();
        if (fixes.TryGetValue(jobId, out var last) && now - last.At < MinGap) return false;
        var accuracy = accuracyMeters is { } a && double.IsFinite(a) && a >= 0 ? Math.Min(a, 100_000) : (double?)null;
        fixes[jobId] = new DriverFix(Math.Round(latitude, 6), Math.Round(longitude, 6), accuracy, now);
        if (fixes.Count > 200)   // keep the list small: drop the ones nobody will show any more
            foreach (var old in fixes.Where(kv => now - kv.Value.At > StaleAfter).Select(kv => kv.Key).ToList()) fixes.TryRemove(old, out _);
        return true;
    }

    public DriverFix? Get(int jobId)
    {
        if (!fixes.TryGetValue(jobId, out var fix)) return null;
        if (clock.GetUtcNow() - fix.At <= StaleAfter) return fix;
        fixes.TryRemove(jobId, out _);
        return null;
    }

    public void Clear(int jobId) => fixes.TryRemove(jobId, out _);
}

/// <summary>A delivery on the way, as the buyer's map needs it.</summary>
public record TrackedJob(int JobId, string Store, string DriverName, double Latitude, double Longitude, double? AccuracyMeters, int AgeSeconds);

public interface IDriverLocationService
{
    bool Enabled { get; }
    /// <summary>The driver's phone reports its position: it goes to the buyers of the driver's deliveries that are on the way. Returns how many such deliveries there are.</summary>
    Task<int> ShareAsync(string driverId, double latitude, double longitude, double? accuracyMeters);
    /// <summary>Where the drivers of this buyer's order are now (only deliveries on the way, only fresh positions).</summary>
    Task<List<TrackedJob>> ForOrderAsync(int orderId, string buyerId);
}

public class DriverLocationService(ApplicationDbContext db, IDriverTracking tracking, ILiveEvents live, IOptions<StoreSettings> store, TimeProvider clock) : IDriverLocationService
{
    public bool Enabled => store.Value.DriverTracking;

    public async Task<int> ShareAsync(string driverId, double latitude, double longitude, double? accuracyMeters)
    {
        if (!Enabled) return 0;
        // Only while the driver carries the parcel to the buyer (not while going to the store, and not after delivery).
        var jobs = await db.DeliveryJobs.AsNoTracking().Where(j => j.DriverId == driverId && j.Status == JobStatus.PickedUp)
            .Select(j => new { j.DeliveryJobId, j.OrderId, j.Order!.BuyerId }).ToListAsync();
        foreach (var j in jobs)
        {
            if (!tracking.Update(j.DeliveryJobId, latitude, longitude, accuracyMeters)) continue;
            var fix = tracking.Get(j.DeliveryJobId);
            if (fix is not null) await live.DriverLocationAsync(j.BuyerId, new { orderId = j.OrderId, jobId = j.DeliveryJobId, lat = fix.Latitude, lng = fix.Longitude, accuracy = fix.AccuracyMeters, ageSeconds = 0 });
        }
        return jobs.Count;
    }

    public async Task<List<TrackedJob>> ForOrderAsync(int orderId, string buyerId)
    {
        if (!Enabled) return [];
        var jobs = await db.DeliveryJobs.AsNoTracking().Where(j => j.OrderId == orderId && j.Order!.BuyerId == buyerId && j.Status == JobStatus.PickedUp)
            .Select(j => new { j.DeliveryJobId, Store = j.Seller!.StoreName, Driver = j.Driver!.FullName }).ToListAsync();
        var now = clock.GetUtcNow();
        var result = new List<TrackedJob>();
        foreach (var j in jobs)
            if (tracking.Get(j.DeliveryJobId) is { } f)
                result.Add(new TrackedJob(j.DeliveryJobId, j.Store ?? "", j.Driver ?? "", f.Latitude, f.Longitude, f.AccuracyMeters, (int)Math.Max(0, (now - f.At).TotalSeconds)));
        return result;
    }
}
