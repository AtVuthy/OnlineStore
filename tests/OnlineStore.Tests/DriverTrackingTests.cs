using Microsoft.Extensions.Options;
using NSubstitute;
using OnlineStore.Hubs;
using OnlineStore.Models;
using OnlineStore.Services;
using OnlineStore.Tests.Support;

namespace OnlineStore.Tests;

/// <summary>Live driver location: what is kept, who may see it, and when it is dropped.</summary>
public class DriverTrackingTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 12, 18, 9, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public void Pass(TimeSpan t) => Now += t;
    }

    private const double Lat = 11.5564, Lng = 104.9282;     // Phnom Penh

    // ------------------------------------------------------------------ the in-memory store

    [Fact]
    public void The_latest_position_is_kept_and_rounded()
    {
        var t = new DriverTracking(new Clock());
        Assert.True(t.Update(1, 11.55641234567, 104.92821234567, 12.4));
        var fix = t.Get(1)!;
        Assert.Equal(11.556412, fix.Latitude);
        Assert.Equal(104.928212, fix.Longitude);
        Assert.Equal(12.4, fix.AccuracyMeters);
        Assert.Null(t.Get(2));                                     // nothing for another job
    }

    [Theory]
    [InlineData(0, 0)]                  // "null island": a phone with no real fix
    [InlineData(48.85, 2.35)]           // Paris
    [InlineData(double.NaN, 104.9)]
    [InlineData(11.5, double.PositiveInfinity)]
    public void Positions_outside_Cambodia_or_not_numbers_are_refused(double lat, double lng)
    {
        var t = new DriverTracking(new Clock());
        Assert.False(t.Update(1, lat, lng, 5));
        Assert.Null(t.Get(1));
    }

    [Fact]
    public void Positions_that_come_too_fast_are_ignored()
    {
        var clock = new Clock();
        var t = new DriverTracking(clock);
        Assert.True(t.Update(1, Lat, Lng, 5));
        clock.Pass(TimeSpan.FromSeconds(1));
        Assert.False(t.Update(1, Lat + 0.001, Lng, 5));
        Assert.Equal(Lat, t.Get(1)!.Latitude);                     // the first one stays
        clock.Pass(DriverTracking.MinGap);
        Assert.True(t.Update(1, Lat + 0.001, Lng, 5));
        Assert.Equal(Lat + 0.001, t.Get(1)!.Latitude);
    }

    [Fact]
    public void An_old_position_is_not_shown_any_more()
    {
        var clock = new Clock();
        var t = new DriverTracking(clock);
        t.Update(1, Lat, Lng, 5);
        clock.Pass(DriverTracking.StaleAfter - TimeSpan.FromSeconds(1));
        Assert.NotNull(t.Get(1));
        clock.Pass(TimeSpan.FromSeconds(2));
        Assert.Null(t.Get(1));
    }

    [Fact]
    public void A_nonsense_accuracy_is_dropped_and_clear_removes_the_position()
    {
        var t = new DriverTracking(new Clock());
        t.Update(1, Lat, Lng, -5);
        Assert.Null(t.Get(1)!.AccuracyMeters);
        t.Clear(1);
        Assert.Null(t.Get(1));
    }

    // ------------------------------------------------------------------ the service: database + live push

    private sealed class Rig : IDisposable
    {
        public readonly Shop Env = new();
        public readonly Clock Clock = new();
        public readonly DriverTracking Tracking;
        public readonly ILiveEvents Live = Substitute.For<ILiveEvents>();
        public readonly StoreSettings Settings = new();
        public const string Driver = "driver-1", OtherBuyer = "buyer-2";
        public int OrderId, JobId;

        public Rig(JobStatus status = JobStatus.PickedUp)
        {
            Tracking = new DriverTracking(Clock);
            Env.Db.Users.AddRange(
                new ApplicationUser { Id = Driver, UserName = "driver@test", Email = "driver@test", FullName = "Vannak", DriverStatus = DriverStatus.Approved },
                new ApplicationUser { Id = OtherBuyer, UserName = "b2@test", Email = "b2@test", FullName = "Other" });
            var order = new Order { OrderNumber = "T1", BuyerId = Shop.Buyer, RecipientName = "A", Phone = "012", ShippingAddress = "x" };
            Env.Db.Orders.Add(order);
            Env.Db.SaveChanges();
            var job = new DeliveryJob { OrderId = order.OrderId, SellerId = Shop.TechHub, DriverId = Driver, Status = status, Province = "Phnom Penh", PickupAddress = "Store", Code = "1234" };
            Env.Db.DeliveryJobs.Add(job);
            Env.Db.SaveChanges();
            (OrderId, JobId) = (order.OrderId, job.DeliveryJobId);
        }

        public DriverLocationService Service => new(Env.Db, Tracking, Live, Options.Create(Settings), Clock);
        public void Dispose() => Env.Dispose();
    }

    [Fact]
    public async Task A_driver_on_the_way_shares_the_position_with_the_buyer_of_that_order()
    {
        using var r = new Rig();
        Assert.Equal(1, await r.Service.ShareAsync(Rig.Driver, Lat, Lng, 8));
        await r.Live.Received(1).DriverLocationAsync(Shop.Buyer, Arg.Any<object>());
        var shown = await r.Service.ForOrderAsync(r.OrderId, Shop.Buyer);
        var job = Assert.Single(shown);
        Assert.Equal(r.JobId, job.JobId);
        Assert.Equal("Vannak", job.DriverName);
        Assert.Equal("TechHub", job.Store);
        Assert.Equal(Lat, job.Latitude);
        Assert.Equal(0, job.AgeSeconds);
    }

    [Fact]
    public async Task Only_the_buyer_of_the_order_can_see_the_driver()
    {
        using var r = new Rig();
        await r.Service.ShareAsync(Rig.Driver, Lat, Lng, 8);
        Assert.Empty(await r.Service.ForOrderAsync(r.OrderId, Rig.OtherBuyer));
        Assert.Empty(await r.Service.ForOrderAsync(r.OrderId + 99, Shop.Buyer));
    }

    [Theory]
    [InlineData(JobStatus.Open)]
    [InlineData(JobStatus.Accepted)]          // still going to the store: not shared
    [InlineData(JobStatus.Delivered)]         // delivered: sharing ends
    [InlineData(JobStatus.Cancelled)]
    public async Task Nothing_is_shared_unless_the_parcel_is_on_the_way_to_the_buyer(JobStatus status)
    {
        using var r = new Rig(status);
        Assert.Equal(0, await r.Service.ShareAsync(Rig.Driver, Lat, Lng, 8));
        await r.Live.DidNotReceiveWithAnyArgs().DriverLocationAsync(default!, default!);
        Assert.Empty(await r.Service.ForOrderAsync(r.OrderId, Shop.Buyer));
    }

    [Fact]
    public async Task Another_driver_cannot_move_a_job_that_is_not_theirs()
    {
        using var r = new Rig();
        Assert.Equal(0, await r.Service.ShareAsync("someone-else", Lat, Lng, 8));
        Assert.Empty(await r.Service.ForOrderAsync(r.OrderId, Shop.Buyer));
    }

    [Fact]
    public async Task A_position_that_is_too_soon_or_not_in_Cambodia_is_not_pushed()
    {
        using var r = new Rig();
        await r.Service.ShareAsync(Rig.Driver, Lat, Lng, 8);
        await r.Service.ShareAsync(Rig.Driver, Lat + 0.01, Lng, 8);       // 0 seconds later
        await r.Service.ShareAsync(Rig.Driver, 48.85, 2.35, 8);           // Paris
        await r.Live.Received(1).DriverLocationAsync(Arg.Any<string>(), Arg.Any<object>());
    }

    [Fact]
    public async Task The_buyer_stops_seeing_the_driver_when_the_phone_goes_quiet_or_the_job_is_delivered()
    {
        using var r = new Rig();
        await r.Service.ShareAsync(Rig.Driver, Lat, Lng, 8);
        r.Clock.Pass(TimeSpan.FromSeconds(30));
        Assert.Equal(30, Assert.Single(await r.Service.ForOrderAsync(r.OrderId, Shop.Buyer)).AgeSeconds);

        (await r.Env.Db.DeliveryJobs.FindAsync(r.JobId))!.Status = JobStatus.Delivered;
        await r.Env.Db.SaveChangesAsync();
        Assert.Empty(await r.Service.ForOrderAsync(r.OrderId, Shop.Buyer));       // delivered, though the old position is still in memory

        (await r.Env.Db.DeliveryJobs.FindAsync(r.JobId))!.Status = JobStatus.PickedUp;
        await r.Env.Db.SaveChangesAsync();
        r.Clock.Pass(TimeSpan.FromMinutes(3));
        Assert.Empty(await r.Service.ForOrderAsync(r.OrderId, Shop.Buyer));       // too old
    }

    [Fact]
    public async Task The_shop_can_switch_tracking_off()
    {
        using var r = new Rig();
        r.Settings.DriverTracking = false;
        Assert.False(r.Service.Enabled);
        Assert.Equal(0, await r.Service.ShareAsync(Rig.Driver, Lat, Lng, 8));
        Assert.Empty(await r.Service.ForOrderAsync(r.OrderId, Shop.Buyer));
    }
}
