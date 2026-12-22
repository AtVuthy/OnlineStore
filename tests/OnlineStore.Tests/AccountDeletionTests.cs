using System.IO.Compression;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using OnlineStore.Controllers;
using OnlineStore.Models;
using OnlineStore.Services;
using OnlineStore.Tests.Support;

namespace OnlineStore.Tests;

/// <summary>"Delete my account" (erase personal data, keep the money records) and "Download my data".</summary>
public class AccountDeletionTests
{
    private sealed class Clock : TimeProvider { public override DateTimeOffset GetUtcNow() => new(2026, 12, 21, 9, 0, 0, TimeSpan.Zero); }

    private sealed class Rig : IDisposable
    {
        public readonly Shop Env = new();
        public readonly IPayoutService Payouts = Substitute.For<IPayoutService>();
        public readonly IDriverDocuments IdDocuments = Substitute.For<IDriverDocuments>();
        public readonly IVoiceStorage Voice = Substitute.For<IVoiceStorage>();
        public readonly IReturnPhotos Photos = Substitute.For<IReturnPhotos>();
        public readonly INotifier Notifier = Substitute.For<INotifier>();
        public int OrderId, OrderItemId;

        public Rig()
        {
            Payouts.SummaryAsync(Arg.Any<string>()).Returns(new EarningsSummary());
            Payouts.DriverSummaryAsync(Arg.Any<string>()).Returns(new DriverEarnings());
            var buyer = Env.Db.Users.Find(Shop.Buyer)!;
            (buyer.Email, buyer.NormalizedEmail, buyer.PhoneNumber, buyer.Address, buyer.Province, buyer.FullName) = ("dara@mail.test", "DARA@MAIL.TEST", "012 345 678", "House 1, Street 2", "Phnom Penh", "Sok Dara");
            buyer.TelegramChatId = 555; buyer.PreferredLanguage = "km";
            Env.Db.Roles.AddRange(new IdentityRole { Id = "r-buyer", Name = Roles.Buyer, NormalizedName = "BUYER" }, new IdentityRole { Id = "r-admin", Name = Roles.Admin, NormalizedName = "ADMIN" });
            Env.Db.UserRoles.Add(new IdentityUserRole<string> { UserId = Shop.Buyer, RoleId = "r-buyer" });
            Env.Db.UserLogins.Add(new IdentityUserLogin<string> { UserId = Shop.Buyer, LoginProvider = "Google", ProviderKey = "g-1" });
            Env.Db.UserTokens.Add(new IdentityUserToken<string> { UserId = Shop.Buyer, LoginProvider = "[AspNetUserStore]", Name = "AuthenticatorKey", Value = "secret" });
            Env.Db.SaveChanges();
        }

        public PersonalDataService Service => new(Env.Db, Payouts, IdDocuments, Voice, Photos, Notifier, Env.L, new Clock(), NullLogger<PersonalDataService>.Instance);

        /// <summary>A buyer's life in the shop: a delivered order, a closed return, a chat, a review, a wishlist …</summary>
        public void GiveTheBuyerAHistory()
        {
            var db = Env.Db;
            var order = new Order { OrderNumber = "OS-1", BuyerId = Shop.Buyer, RecipientName = "Sok Dara", Phone = "012 345 678", ShippingAddress = "House 1, Street 2", Province = "Phnom Penh",
                Notes = "Gate code 4411", Latitude = 11.55m, Longitude = 104.92m, Status = OrderStatus.Delivered, Subtotal = 12m, TotalAmount = 14m, DeliveryFee = 2m };
            order.Items.Add(new OrderItem { ProductId = Env.Charger, ProductName = "Charger", SellerId = Shop.TechHub, Quantity = 1, UnitPrice = 12m, FulfilmentStatus = FulfilmentStatus.Delivered });
            db.Orders.Add(order);
            db.SaveChanges();
            (OrderId, OrderItemId) = (order.OrderId, order.Items.Single().OrderItemId);
            db.Payments.Add(new Payment { OrderId = order.OrderId, PaymentMethod = PaymentMethod.CashOnDelivery, Status = PaymentStatus.Paid, Amount = 14m });
            db.SavedAddresses.Add(new SavedAddress { UserId = Shop.Buyer, Label = "Home", RecipientName = "Sok Dara", Phone = "012 345 678", ShippingAddress = "House 1, Street 2", Province = "Phnom Penh" });
            db.WishlistItems.Add(new WishlistItem { UserId = Shop.Buyer, ProductId = Env.Backpack, PriceWhenAdded = 25m });
            db.StockAlerts.Add(new StockAlert { UserId = Shop.Buyer, ProductId = Env.Rice });
            db.StoreFollows.Add(new StoreFollow { BuyerId = Shop.Buyer, SellerId = Shop.TechHub });
            var cart = new Cart { BuyerId = Shop.Buyer };
            cart.Items.Add(new CartItem { ProductId = Env.Rice, Quantity = 2, UnitPriceAtAdd = 8m });
            db.Carts.Add(cart);
            db.PointsTransactions.Add(new PointsTransaction { UserId = Shop.Buyer, Points = 14, Reason = PointsReason.Earned });
            db.Reviews.Add(new Review { ProductId = Env.Charger, BuyerId = Shop.Buyer, Rating = 5, Comment = "Great, my wife loves it" });
            db.ProductQuestions.Add(new ProductQuestion { ProductId = Env.Charger, AskerId = Shop.Buyer, Question = "Does it fit Samsung?" });
            db.ProductReports.Add(new ProductReport { ProductId = Env.Rice, ReporterId = Shop.Buyer, Reason = ReportReason.Other, Details = "fake?" });
            db.Coupons.Add(new Coupon { Code = "WIN-DARA", Type = CouponType.Fixed, Value = 5m, OnlyForUserId = Shop.Buyer });
            var chat = new Conversation { BuyerId = Shop.Buyer, SellerId = Shop.TechHub };
            chat.Messages.Add(new ChatMessage { SenderId = Shop.Buyer, Body = "Is it in stock? Call me on 012 345 678" });
            chat.Messages.Add(new ChatMessage { SenderId = Shop.Buyer, Body = "", AudioFile = "voice-1.webm", AudioSeconds = 12 });
            chat.Messages.Add(new ChatMessage { SenderId = Shop.TechHub, Body = "Yes, we have it" });
            db.Conversations.Add(chat);
            db.ReturnRequests.Add(new ReturnRequest { ReturnNumber = "R-1", OrderItemId = OrderItemId, BuyerId = Shop.Buyer, SellerId = Shop.TechHub, Quantity = 1, Reason = ReturnReason.Damaged,
                Description = "Cracked on arrival, see photos", Photos = "p1.jpg;p2.jpg", Status = ReturnStatus.Closed });
            db.SaveChanges();
        }

        public void Dispose() => Env.Dispose();
    }

    // ------------------------------------------------------------------ what is erased and what stays

    [Fact]
    public async Task Deleting_a_buyer_erases_everything_personal_and_keeps_the_money_records()
    {
        using var r = new Rig();
        r.GiveTheBuyerAHistory();
        var result = await r.Service.DeleteAsync(Shop.Buyer, "self");
        Assert.True(result.Succeeded, result.Error);
        var db = r.Env.Db; db.ChangeTracker.Clear();

        // the account: nothing personal, nobody can log in
        var u = await db.Users.AsNoTracking().SingleAsync(x => x.Id == Shop.Buyer);
        Assert.Equal(PersonalDataService.DeletedName, u.FullName);
        Assert.Null(u.Email); Assert.Null(u.NormalizedEmail); Assert.Null(u.PhoneNumber); Assert.Null(u.LoginPhone); Assert.Null(u.Address); Assert.Null(u.Province);
        Assert.Null(u.TelegramChatId); Assert.Null(u.PasswordHash); Assert.False(u.TwoFactorEnabled); Assert.False(u.EmailConfirmed);
        Assert.Equal("deleted-" + Shop.Buyer, u.UserName);
        Assert.True(u.LockoutEnd > DateTimeOffset.UtcNow.AddYears(100));
        Assert.NotNull(u.DeletedAtUtc);
        Assert.True(u.IsDeleted);
        Assert.Empty(db.UserRoles.Where(x => x.UserId == Shop.Buyer));
        Assert.Empty(db.UserLogins.Where(x => x.UserId == Shop.Buyer));
        Assert.Empty(db.UserTokens.Where(x => x.UserId == Shop.Buyer));          // authenticator key

        // personal lists are gone
        Assert.Empty(db.SavedAddresses.Where(x => x.UserId == Shop.Buyer));
        Assert.Empty(db.WishlistItems.Where(x => x.UserId == Shop.Buyer));
        Assert.Empty(db.StockAlerts.Where(x => x.UserId == Shop.Buyer));
        Assert.Empty(db.StoreFollows.Where(x => x.BuyerId == Shop.Buyer));
        Assert.Empty(db.Carts.Where(x => x.BuyerId == Shop.Buyer));
        Assert.Empty(db.CartItems);
        Assert.Empty(db.PointsTransactions.Where(x => x.UserId == Shop.Buyer));
        Assert.Empty(db.ProductQuestions.Where(x => x.AskerId == Shop.Buyer));
        Assert.Empty(db.ProductReports.Where(x => x.ReporterId == Shop.Buyer));
        Assert.Empty(db.Coupons.Where(x => x.OnlyForUserId == Shop.Buyer));

        // words are erased, facts stay
        var review = await db.Reviews.AsNoTracking().SingleAsync();
        Assert.Equal(5, review.Rating); Assert.Null(review.Comment);
        var messages = await db.ChatMessages.AsNoTracking().OrderBy(m => m.ChatMessageId).ToListAsync();
        Assert.Equal(3, messages.Count);
        Assert.Equal([PersonalDataService.DeletedMessage, PersonalDataService.DeletedMessage], messages.Take(2).Select(m => m.Body));
        Assert.All(messages.Take(2), m => Assert.Null(m.AudioFile));
        Assert.Equal("Yes, we have it", messages[2].Body);                       // the seller's own words stay
        var ret = await db.ReturnRequests.AsNoTracking().SingleAsync();
        Assert.Equal(PersonalDataService.DeletedMessage, ret.Description); Assert.Null(ret.Photos);

        // the order stays (accounting) without the person's details
        var order = await db.Orders.AsNoTracking().SingleAsync();
        Assert.Equal(14m, order.TotalAmount); Assert.Equal("OS-1", order.OrderNumber); Assert.Equal(OrderStatus.Delivered, order.Status);
        Assert.Equal(PersonalDataService.DeletedName, order.RecipientName);
        Assert.Equal("", order.Phone); Assert.Equal("", order.ShippingAddress); Assert.Null(order.Notes); Assert.Null(order.Latitude); Assert.Null(order.Longitude);
        Assert.Equal(1, await db.OrderItems.CountAsync()); Assert.Equal(14m, (await db.Payments.SingleAsync()).Amount);

        // files, and the goodbye e-mail
        r.Voice.Received(1).Delete("voice-1.webm");
        r.Photos.Received(1).Delete("p1.jpg"); r.Photos.Received(1).Delete("p2.jpg");
        await r.Notifier.Received(1).AccountDeletedAsync("dara@mail.test", "Sok Dara", "km");
    }

    [Fact]
    public async Task Other_people_are_not_touched()
    {
        using var r = new Rig();
        r.GiveTheBuyerAHistory();
        r.Env.Db.Reviews.Add(new Review { ProductId = r.Env.Rice, BuyerId = "buyer-2", Rating = 4, Comment = "Fresh" });
        r.Env.Db.Users.Add(new ApplicationUser { Id = "buyer-2", UserName = "b2", Email = "b2@test", FullName = "Other Buyer" });
        r.Env.Db.SaveChanges();
        await r.Service.DeleteAsync(Shop.Buyer, "self");
        r.Env.Db.ChangeTracker.Clear();
        var other = await r.Env.Db.Users.FindAsync("buyer-2");
        Assert.Equal("Other Buyer", other!.FullName); Assert.Equal("b2@test", other.Email); Assert.Null(other.DeletedAtUtc);
        Assert.Equal("Fresh", (await r.Env.Db.Reviews.SingleAsync(x => x.BuyerId == "buyer-2")).Comment);
        Assert.Equal("TechHub", (await r.Env.Db.Users.FindAsync(Shop.TechHub))!.StoreName);
    }

    [Fact]
    public async Task The_e_mail_address_and_phone_can_be_used_again_for_a_new_account()
    {
        using var r = new Rig();
        await r.Service.DeleteAsync(Shop.Buyer, "self");
        r.Env.Db.Users.Add(new ApplicationUser { Id = "new", UserName = "dara@mail.test", NormalizedUserName = "DARA@MAIL.TEST", Email = "dara@mail.test", NormalizedEmail = "DARA@MAIL.TEST", FullName = "Sok Dara", LoginPhone = "+85512345678" });
        await r.Env.Db.SaveChangesAsync();                                      // would fail on the unique indexes if the old row kept them
        Assert.Equal("new", (await r.Env.Db.Users.SingleAsync(x => x.NormalizedEmail == "DARA@MAIL.TEST")).Id);
    }

    [Fact]
    public async Task A_deleted_account_cannot_be_deleted_twice()
    {
        using var r = new Rig();
        Assert.True((await r.Service.DeleteAsync(Shop.Buyer, "self")).Succeeded);
        Assert.False((await r.Service.DeleteAsync(Shop.Buyer, "self")).Succeeded);
        Assert.False((await r.Service.DeleteAsync("no-such-user", "self")).Succeeded);
        await r.Notifier.Received(1).AccountDeletedAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string?>());
    }

    [Fact]
    public async Task A_store_is_closed_its_products_leave_the_shop_and_its_bank_details_are_erased()
    {
        using var r = new Rig();
        var seller = r.Env.Db.Users.Find(Shop.TechHub)!;
        (seller.PayoutBankName, seller.PayoutAccountName, seller.PayoutAccountNumber, seller.StoreDescription, seller.StoreLatitude, seller.Address) = ("ABA", "Chea Sophea", "000123456", "Best phones", 11.5m, "Store street 9");
        r.Env.Db.SellerPayouts.Add(new SellerPayout { SellerId = Shop.TechHub, Amount = 40m, Status = PayoutStatus.Paid, BankName = "ABA", AccountName = "Chea Sophea", AccountNumber = "000123456" });
        r.Env.Db.DeliveryProfiles.Add(new DeliveryProfile { SellerId = Shop.TechHub });
        r.Env.Db.Coupons.Add(new Coupon { Code = "TECH5", SellerId = Shop.TechHub, Type = CouponType.Fixed, Value = 5m });
        r.Env.Db.Bundles.Add(new Bundle { Name = "Kit", SellerId = Shop.TechHub, Price = 30m, Items = [new BundleItem { ProductId = r.Env.Charger }, new BundleItem { ProductId = r.Env.Backpack }] });
        r.Env.Db.Giveaways.Add(new Giveaway { SellerId = Shop.TechHub, Title = "Lucky draw", Status = GiveawayStatus.Approved, StartsAtUtc = DateTime.UtcNow, EndsAtUtc = DateTime.UtcNow.AddDays(3) });
        r.Env.Db.StoreFollows.Add(new StoreFollow { BuyerId = Shop.Buyer, SellerId = Shop.TechHub });
        r.Env.Db.SaveChanges();

        var result = await r.Service.DeleteAsync(Shop.TechHub, "self");
        Assert.True(result.Succeeded, result.Error);
        var db = r.Env.Db; db.ChangeTracker.Clear();
        var s = await db.Users.AsNoTracking().SingleAsync(x => x.Id == Shop.TechHub);
        Assert.Equal(PersonalDataService.DeletedStore, s.StoreName); Assert.Equal(SellerStatus.Suspended, s.SellerStatus);
        Assert.Null(s.PayoutBankName); Assert.Null(s.PayoutAccountNumber); Assert.Null(s.StoreDescription); Assert.Null(s.StoreLatitude); Assert.Null(s.Address);
        var payout = await db.SellerPayouts.AsNoTracking().SingleAsync();
        Assert.Equal(40m, payout.Amount); Assert.Equal(PayoutStatus.Paid, payout.Status);   // the money record stays
        Assert.Equal("", payout.AccountNumber); Assert.Equal("", payout.AccountName); Assert.Equal("", payout.BankName);
        Assert.All(await db.Products.AsNoTracking().Where(p => p.SellerId == Shop.TechHub).ToListAsync(), p => { Assert.False(p.IsActive); Assert.True(p.HiddenByAdmin); });
        Assert.NotEmpty(await db.Products.Where(p => p.SellerId == Shop.TechHub).ToListAsync());         // kept for old orders
        Assert.Equal(1, await db.Products.CountAsync(p => p.SellerId == Shop.Green && p.IsActive));      // another store: untouched
        Assert.Empty(db.DeliveryProfiles.Where(x => x.SellerId == Shop.TechHub));
        Assert.False((await db.Coupons.SingleAsync(c => c.Code == "TECH5")).IsActive);
        Assert.False((await db.Bundles.SingleAsync()).IsActive);                                           // a closed store's bundle is no longer offered
        Assert.Equal(GiveawayStatus.Cancelled, (await db.Giveaways.SingleAsync()).Status);
        Assert.Empty(db.StoreFollows.Where(x => x.SellerId == Shop.TechHub));
    }

    [Fact]
    public async Task A_driver_loses_the_ID_photo_and_their_name_on_delivered_orders()
    {
        using var r = new Rig();
        r.GiveTheBuyerAHistory();
        var driver = new ApplicationUser { Id = "driver-1", UserName = "d@test", Email = "d@test", FullName = "Vannak", DriverStatus = DriverStatus.Approved, VehiclePlate = "1A-2345", DriverDocument = "id-photo.jpg", DriverProvinces = "Phnom Penh", DriverOnline = true };
        r.Env.Db.Users.Add(driver);
        var job = new DeliveryJob { OrderId = r.OrderId, SellerId = Shop.TechHub, DriverId = "driver-1", Status = JobStatus.Delivered, Province = "Phnom Penh", PickupAddress = "Store", Code = "1234" };
        r.Env.Db.DeliveryJobs.Add(job);
        r.Env.Db.SaveChanges();
        var item = r.Env.Db.OrderItems.Single(); (item.DeliveryJobId, item.DriverName, item.DriverPhone) = (job.DeliveryJobId, "Vannak", "099 111 222");
        r.Env.Db.SaveChanges();

        Assert.True((await r.Service.DeleteAsync("driver-1", "self")).Succeeded);
        r.Env.Db.ChangeTracker.Clear();
        var d = await r.Env.Db.Users.AsNoTracking().SingleAsync(x => x.Id == "driver-1");
        Assert.Null(d.VehiclePlate); Assert.Null(d.DriverDocument); Assert.Null(d.DriverProvinces); Assert.False(d.DriverOnline); Assert.Equal(DriverStatus.Suspended, d.DriverStatus);
        r.IdDocuments.Received(1).Delete("id-photo.jpg");
        var oi = await r.Env.Db.OrderItems.AsNoTracking().SingleAsync();
        Assert.Equal(PersonalDataService.DeletedName, oi.DriverName); Assert.Null(oi.DriverPhone);          // copied onto the buyer's order
        Assert.Equal(JobStatus.Delivered, (await r.Env.Db.DeliveryJobs.SingleAsync()).Status);              // the delivery record stays
    }

    [Fact]
    public async Task Gift_cards_the_buyer_bought_lose_the_recipients_details_but_keep_their_money_records_and_are_in_the_download()
    {
        using var r = new Rig();
        r.GiveTheBuyerAHistory();
        r.Env.Db.GiftCardPurchases.Add(new GiftCardPurchase { BuyerId = Shop.Buyer, Amount = 30m, RecipientName = "Vanna", RecipientEmail = "vanna@mail.test", Message = "Happy birthday", TransferReference = "TRF-9" });
        r.Env.Db.GiftCards.Add(new GiftCard { Code = "GC-AAAA-BBBB-CCCC-DDDD", InitialAmount = 30m, Balance = 30m, ExpiresAtUtc = DateTime.UtcNow.AddMonths(6), BuyerId = Shop.Buyer, RecipientName = "Vanna", RecipientEmail = "vanna@mail.test", Message = "Happy birthday" });
        r.Env.Db.SaveChanges();

        var (_, _, raw) = await ExportAsync(r, Shop.Buyer);
        Assert.Contains("giftCardPurchases", raw);
        Assert.Contains("vanna@mail.test", raw);

        Assert.True((await r.Service.DeleteAsync(Shop.Buyer, "self")).Succeeded);
        var db = r.Env.Db; db.ChangeTracker.Clear();
        var card = await db.GiftCards.AsNoTracking().SingleAsync();
        Assert.Equal(30m, card.Balance);                                  // the card and its money stay
        Assert.Null(card.RecipientEmail); Assert.Null(card.RecipientName); Assert.Null(card.Message);
        var purchase = await db.GiftCardPurchases.AsNoTracking().SingleAsync();
        Assert.Equal(30m, purchase.Amount); Assert.Equal("TRF-9", purchase.TransferReference);
        Assert.Null(purchase.RecipientEmail); Assert.Null(purchase.Message);
    }

    [Fact]
    public async Task Charity_gifts_lose_the_contact_details_but_stay_in_the_totals_and_are_in_the_download()
    {
        using var r = new Rig();
        r.GiveTheBuyerAHistory();
        var c = new CharityCampaign { Title = "Flood relief" };
        r.Env.Db.CharityCampaigns.Add(c); r.Env.Db.SaveChanges();
        r.Env.Db.CharityDonations.Add(new CharityDonation { CharityCampaignId = c.CharityCampaignId, DonorId = Shop.Buyer, Kind = DonationKind.Supplies, Supplies = "Rice 20 kg", HandOver = HandOver.Pickup, Address = "House 5", Phone = "012 999 888", Message = "Be well", Status = DonationStatus.Received });
        r.Env.Db.SaveChanges();

        var (_, _, raw) = await ExportAsync(r, Shop.Buyer);
        Assert.Contains("charityGifts", raw); Assert.Contains("012 999 888", raw);

        Assert.True((await r.Service.DeleteAsync(Shop.Buyer, "self")).Succeeded);
        var db = r.Env.Db; db.ChangeTracker.Clear();
        var d = await db.CharityDonations.AsNoTracking().SingleAsync();
        Assert.Null(d.Phone); Assert.Null(d.Address); Assert.Null(d.Message);
        Assert.True(d.IsAnonymous);                                       // the public list can no longer show a name
        Assert.Equal("Rice 20 kg", d.Supplies); Assert.Equal(DonationStatus.Received, d.Status);
    }

    // ------------------------------------------------------------------ what blocks it

    [Fact]
    public async Task A_buyer_with_nothing_open_has_no_blockers()
    {
        using var r = new Rig();
        r.GiveTheBuyerAHistory();
        Assert.Empty(await r.Service.BlockersAsync(Shop.Buyer));
    }

    [Theory]
    [InlineData(OrderStatus.Pending)]
    [InlineData(OrderStatus.Processing)]
    [InlineData(OrderStatus.Shipped)]
    public async Task An_order_that_is_not_finished_blocks_the_deletion_and_nothing_is_erased(OrderStatus status)
    {
        using var r = new Rig();
        r.GiveTheBuyerAHistory();
        r.Env.Db.Orders.Single().Status = status;
        r.Env.Db.SaveChanges();
        var blockers = await r.Service.BlockersAsync(Shop.Buyer);
        Assert.Contains(blockers, b => b.Contains("1 order"));
        var result = await r.Service.DeleteAsync(Shop.Buyer, "self");
        Assert.False(result.Succeeded);
        r.Env.Db.ChangeTracker.Clear();
        Assert.Equal("Sok Dara", (await r.Env.Db.Users.FindAsync(Shop.Buyer))!.FullName);
        Assert.Equal("Sok Dara", (await r.Env.Db.Orders.SingleAsync()).RecipientName);
        await r.Notifier.DidNotReceiveWithAnyArgs().AccountDeletedAsync(default!, default!, default);
    }

    [Theory]
    [InlineData(ReturnStatus.Requested, true)]
    [InlineData(ReturnStatus.Approved, true)]
    [InlineData(ReturnStatus.Disputed, true)]
    [InlineData(ReturnStatus.Rejected, false)]
    [InlineData(ReturnStatus.Refunded, false)]
    [InlineData(ReturnStatus.Closed, false)]
    [InlineData(ReturnStatus.Cancelled, false)]
    public async Task Only_open_returns_block_the_deletion(ReturnStatus status, bool blocks)
    {
        using var r = new Rig();
        r.GiveTheBuyerAHistory();
        r.Env.Db.ReturnRequests.Single().Status = status;
        r.Env.Db.SaveChanges();
        Assert.Equal(blocks, (await r.Service.BlockersAsync(Shop.Buyer)).Any(b => b.Contains("return request")));
        Assert.Equal(blocks, (await r.Service.BlockersAsync(Shop.TechHub)).Any(b => b.Contains("return request")));      // the store too
    }

    [Fact]
    public async Task A_refund_that_has_not_been_sent_blocks_the_deletion()
    {
        using var r = new Rig();
        r.GiveTheBuyerAHistory();
        r.Env.Db.Payments.Single().RefundDue = 7.5m;
        r.Env.Db.SaveChanges();
        Assert.Contains(await r.Service.BlockersAsync(Shop.Buyer), b => b.Contains("refund") && b.Contains("7.50"));
    }

    [Fact]
    public async Task A_store_with_orders_to_ship_or_money_owed_cannot_close()
    {
        using var r = new Rig();
        r.GiveTheBuyerAHistory();
        r.Env.Db.OrderItems.Single().FulfilmentStatus = FulfilmentStatus.Shipped;
        r.Env.Db.SaveChanges();
        r.Payouts.SummaryAsync(Shop.TechHub).Returns(new EarningsSummary { Available = 10m, Pending = 5m, Requested = 2m });
        var blockers = await r.Service.BlockersAsync(Shop.TechHub);
        Assert.Contains(blockers, b => b.Contains("1 order item"));
        Assert.Contains(blockers, b => b.Contains("owed") && b.Contains("17.00"));
        Assert.False((await r.Service.DeleteAsync(Shop.TechHub, "self")).Succeeded);
    }

    [Fact]
    public async Task A_driver_with_a_delivery_in_progress_cash_or_fees_owed_cannot_leave()
    {
        using var r = new Rig();
        r.GiveTheBuyerAHistory();
        r.Env.Db.Users.Add(new ApplicationUser { Id = "driver-1", UserName = "d@test", FullName = "Vannak", DriverStatus = DriverStatus.Approved });
        r.Env.Db.DeliveryJobs.Add(new DeliveryJob { OrderId = r.OrderId, SellerId = Shop.TechHub, DriverId = "driver-1", Status = JobStatus.PickedUp, Province = "PP", PickupAddress = "S", Code = "1" });
        r.Env.Db.SaveChanges();
        r.Payouts.DriverSummaryAsync("driver-1").Returns(new DriverEarnings { CashHeld = 30m, Available = 4m });
        var blockers = await r.Service.BlockersAsync("driver-1");
        Assert.Contains(blockers, b => b.Contains("1 delivery job"));
        Assert.Contains(blockers, b => b.Contains("cash") && b.Contains("30.00"));
        Assert.Contains(blockers, b => b.Contains("delivery fees") && b.Contains("4.00"));
    }

    [Fact]
    public async Task An_administrator_cannot_be_deleted_this_way()
    {
        using var r = new Rig();
        r.Env.Db.Users.Add(new ApplicationUser { Id = "boss", UserName = "boss", Email = "boss@test", FullName = "Boss" });
        r.Env.Db.UserRoles.Add(new IdentityUserRole<string> { UserId = "boss", RoleId = "r-admin" });
        r.Env.Db.SaveChanges();
        Assert.Contains(await r.Service.BlockersAsync("boss"), b => b.Contains("Administrator"));
        Assert.False((await r.Service.DeleteAsync("boss", "self")).Succeeded);
        r.Env.Db.ChangeTracker.Clear();
        Assert.Equal("Boss", (await r.Env.Db.Users.FindAsync("boss"))!.FullName);
    }

    // ------------------------------------------------------------------ download my data

    private static async Task<(JsonElement Json, List<string> Files, string Raw)> ExportAsync(Rig r, string userId)
    {
        using var ms = new MemoryStream();
        await r.Service.WriteExportAsync(userId, ms);
        ms.Position = 0;
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        var raw = await new StreamReader(zip.GetEntry("my-data.json")!.Open()).ReadToEndAsync();
        return (JsonDocument.Parse(raw).RootElement.Clone(), zip.Entries.Select(e => e.FullName).ToList(), raw);
    }

    [Fact]
    public async Task The_download_has_the_persons_own_data_and_not_other_peoples()
    {
        using var r = new Rig();
        r.GiveTheBuyerAHistory();
        var (json, files, raw) = await ExportAsync(r, Shop.Buyer);

        Assert.Contains("my-data.json", files); Assert.Contains("README.txt", files);
        Assert.Equal("dara@mail.test", json.GetProperty("account").GetProperty("email").GetString());
        Assert.Equal("012 345 678", json.GetProperty("account").GetProperty("phone").GetString());
        Assert.Equal(["Google"], json.GetProperty("account").GetProperty("signInProviders").EnumerateArray().Select(x => x.GetString()));
        Assert.True(json.GetProperty("account").GetProperty("telegramLinked").GetBoolean());
        var order = json.GetProperty("orders").EnumerateArray().Single();
        Assert.Equal("OS-1", order.GetProperty("orderNumber").GetString());
        Assert.Equal("House 1, Street 2", order.GetProperty("shippingAddress").GetString());
        Assert.Equal("Charger", order.GetProperty("items")[0].GetProperty("productName").GetString());
        Assert.Equal("Home", json.GetProperty("savedAddresses")[0].GetProperty("label").GetString());
        Assert.Equal("Great, my wife loves it", json.GetProperty("reviews")[0].GetProperty("comment").GetString());
        Assert.Equal("Does it fit Samsung?", json.GetProperty("questionsAsked")[0].GetProperty("question").GetString());
        Assert.Equal(14, json.GetProperty("loyaltyPoints")[0].GetProperty("points").GetInt32());
        Assert.Equal("Cracked on arrival, see photos", json.GetProperty("returns")[0].GetProperty("description").GetString());

        // only the messages THIS person wrote; the store's answer belongs to the store
        var written = json.GetProperty("messagesYouWrote").EnumerateArray().Select(m => m.GetProperty("text").GetString()).ToList();
        Assert.Equal(2, written.Count);
        Assert.Contains("Is it in stock? Call me on 012 345 678", written);
        Assert.DoesNotContain("Yes, we have it", raw);
        Assert.False(json.TryGetProperty("store", out _));                     // not a seller
        Assert.False(json.TryGetProperty("driver", out _));
        Assert.DoesNotContain("secret", raw);                                  // the authenticator key is never exported
        Assert.DoesNotContain("PasswordHash", raw, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task The_download_includes_the_persons_own_files()
    {
        using var r = new Rig();
        r.GiveTheBuyerAHistory();
        var file = Path.Combine(Path.GetTempPath(), "os-voice-" + Guid.NewGuid().ToString("N") + ".webm");
        await File.WriteAllBytesAsync(file, [1, 2, 3]);
        try
        {
            r.Voice.Find("voice-1.webm").Returns((file, "audio/webm"));
            r.Photos.Open("p1.jpg").Returns((new MemoryStream([9, 9]), "image/jpeg"));
            var (_, files, _) = await ExportAsync(r, Shop.Buyer);
            Assert.Contains("files/voice-messages/voice-1.webm", files);
            Assert.Contains("files/return-photos/p1.jpg", files);
            Assert.DoesNotContain("files/return-photos/p2.jpg", files);        // not found: skipped, no crash
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public async Task A_store_and_a_driver_also_get_their_business_data()
    {
        using var r = new Rig();
        r.GiveTheBuyerAHistory();
        var seller = r.Env.Db.Users.Find(Shop.TechHub)!; (seller.PayoutBankName, seller.PayoutAccountNumber) = ("ABA", "000123456");
        r.Env.Db.SellerPayouts.Add(new SellerPayout { SellerId = Shop.TechHub, Amount = 40m, Status = PayoutStatus.Paid, BankName = "ABA", AccountName = "X", AccountNumber = "000123456" });
        r.Env.Db.SaveChanges();
        var (json, _, raw) = await ExportAsync(r, Shop.TechHub);
        Assert.Equal("TechHub", json.GetProperty("store").GetProperty("storeName").GetString());
        Assert.Equal(2, json.GetProperty("storeProducts").GetArrayLength());
        Assert.Equal("OS-1", json.GetProperty("storeSales")[0].GetProperty("order").GetString());
        Assert.Equal(40, json.GetProperty("payouts")[0].GetProperty("amount").GetInt32());
        Assert.Equal("A buyer", json.GetProperty("messagesYouWrote")[0].GetProperty("to").GetString());   // the chat shows who it went to, but not by name
        Assert.DoesNotContain("Sok Dara", raw);                                 // the store's data does not hand out the buyer's name or address
        Assert.DoesNotContain("House 1", raw);
    }

    // ------------------------------------------------------------------ the page: password, confirmation, sign out

    private sealed class ControllerRig
    {
        public readonly UserManager<ApplicationUser> Users = Substitute.For<UserManager<ApplicationUser>>(Substitute.For<IUserStore<ApplicationUser>>(), null, null, null, null, null, null, null, null);
        public readonly SignInManager<ApplicationUser> SignIn;
        public readonly IPersonalDataService Service = Substitute.For<IPersonalDataService>();
        public readonly PersonalDataController Controller;
        public readonly ApplicationUser Me = new() { Id = "me", FullName = "Me" };

        public ControllerRig(bool hasPassword = true, bool passwordRight = true)
        {
            SignIn = Substitute.For<SignInManager<ApplicationUser>>(Users, Substitute.For<IHttpContextAccessor>(), Substitute.For<IUserClaimsPrincipalFactory<ApplicationUser>>(), null, null, null, null);
            Users.GetUserAsync(Arg.Any<System.Security.Claims.ClaimsPrincipal>()).Returns(Me);
            Users.HasPasswordAsync(Me).Returns(hasPassword);
            Users.CheckPasswordAsync(Me, Arg.Any<string>()).Returns(passwordRight);
            Service.DeleteAsync("me", "self").Returns(ServiceResult.Ok());
            Service.BlockersAsync("me").Returns([]);
            Controller = new PersonalDataController(Users, SignIn, Service, new EnglishLocalizer())
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
                TempData = new TempDataDictionary(new DefaultHttpContext(), Substitute.For<ITempDataProvider>())
            };
        }
    }

    [Fact]
    public async Task Download_needs_the_right_password()
    {
        var c = new ControllerRig(passwordRight: false);
        var result = await c.Controller.Download("wrong");
        Assert.Equal(nameof(PersonalDataController.Index), ((RedirectToActionResult)result).ActionName);
        Assert.NotNull(c.Controller.TempData["Error"]);
        await c.Users.Received(1).AccessFailedAsync(c.Me);                       // a wrong guess counts towards the lock-out
        await c.Service.DidNotReceiveWithAnyArgs().WriteExportAsync(default!, default!);
    }

    [Fact]
    public async Task An_account_without_a_password_cannot_download_until_it_has_one()
    {
        var c = new ControllerRig(hasPassword: false);
        Assert.IsType<RedirectToActionResult>(await c.Controller.Download("anything"));
        await c.Service.DidNotReceiveWithAnyArgs().WriteExportAsync(default!, default!);
        Assert.IsType<RedirectToActionResult>(await c.Controller.Delete("anything", PersonalDataController.ConfirmWord, true));
        await c.Service.DidNotReceiveWithAnyArgs().DeleteAsync(default!, default!);
    }

    [Fact]
    public async Task With_the_right_password_the_download_is_a_zip_file()
    {
        var c = new ControllerRig();
        c.Service.When(s => s.WriteExportAsync("me", Arg.Any<Stream>())).Do(ci => ci.Arg<Stream>().Write([80, 75, 3, 4]));
        var file = Assert.IsType<FileStreamResult>(await c.Controller.Download("right"));
        Assert.Equal("application/zip", file.ContentType);
        Assert.StartsWith("my-data-", file.FileDownloadName);
        Assert.EndsWith(".zip", file.FileDownloadName);
        Assert.Equal("no-store", c.Controller.Response.Headers.CacheControl.ToString());
        Assert.Equal(0, file.FileStream.Position);
        await file.FileStream.DisposeAsync();
    }

    [Theory]
    [InlineData("DELETE", false)]          // the box is not ticked
    [InlineData("", true)]
    [InlineData("delete me", true)]
    [InlineData(null, true)]
    public async Task Deleting_needs_the_box_and_the_typed_word(string? word, bool understand)
    {
        var c = new ControllerRig();
        var result = await c.Controller.Delete("right", word, understand);
        Assert.Equal(nameof(PersonalDataController.Index), ((RedirectToActionResult)result).ActionName);
        await c.Service.DidNotReceiveWithAnyArgs().DeleteAsync(default!, default!);
        await c.SignIn.DidNotReceive().SignOutAsync();
    }

    [Fact]
    public async Task A_wrong_password_does_not_delete()
    {
        var c = new ControllerRig(passwordRight: false);
        await c.Controller.Delete("wrong", "delete", true);
        await c.Service.DidNotReceiveWithAnyArgs().DeleteAsync(default!, default!);
    }

    [Fact]
    public async Task A_confirmed_deletion_erases_signs_out_and_says_goodbye_in_any_letter_case()
    {
        var c = new ControllerRig();
        var result = await c.Controller.Delete("right", " delete ", true);
        await c.Service.Received(1).DeleteAsync("me", "self");
        await c.SignIn.Received(1).SignOutAsync();
        Assert.Equal(nameof(PersonalDataController.Deleted), ((RedirectToActionResult)result).ActionName);
    }

    [Fact]
    public async Task When_the_service_refuses_the_reason_is_shown_and_the_person_stays_logged_in()
    {
        var c = new ControllerRig();
        c.Service.DeleteAsync("me", "self").Returns(ServiceResult.Fail("You have 1 order(s) that are not delivered or cancelled yet."));
        var result = await c.Controller.Delete("right", "DELETE", true);
        Assert.Equal(nameof(PersonalDataController.Index), ((RedirectToActionResult)result).ActionName);
        Assert.Contains("1 order", (string)c.Controller.TempData["Error"]!);
        await c.SignIn.DidNotReceive().SignOutAsync();
    }
}
