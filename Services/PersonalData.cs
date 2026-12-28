using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using OnlineStore.Data;
using OnlineStore.Helpers;
using OnlineStore.Localization;
using OnlineStore.Models;

namespace OnlineStore.Services;

/// <summary>
/// "Download my data" and "Delete my account".
/// A marketplace cannot simply delete a person: orders, payments, payouts and refunds must be kept for accounting, and other people's chats
/// and orders point to them. So deleting means ERASING everything personal (name, e-mail, phone, address, map pins, bank details, ID photo,
/// messages, photos, reviews' comments, wishlist, saved addresses …) while the account row and the money records stay, now as "Deleted user".
/// It is refused while money or deliveries are still open (see <see cref="BlockersAsync"/>).
/// </summary>
public interface IPersonalDataService
{
    /// <summary>Why this account cannot be deleted yet, in words. Empty = it can be deleted.</summary>
    Task<List<string>> BlockersAsync(string userId);
    /// <summary>Erases the account. <paramref name="performedBy"/> is "self" or the admin's name (for the log).</summary>
    Task<ServiceResult> DeleteAsync(string userId, string performedBy);
    /// <summary>A ZIP with the person's data as JSON (my-data.json) and their own files (return photos, voice messages, ID photo).</summary>
    Task WriteExportAsync(string userId, Stream output);
}

public class PersonalDataService(ApplicationDbContext db, IPayoutService payouts, IDriverDocuments driverDocuments, IVoiceStorage voice, IReturnPhotos returnPhotos,
    INotifier notifier, IStringLocalizer<SharedResource> L, TimeProvider clock, ILogger<PersonalDataService> logger) : IPersonalDataService
{
    public const string DeletedName = "Deleted user";
    public const string DeletedStore = "Deleted store";
    public const string DeletedMessage = "[deleted]";

    // ------------------------------------------------------------------ what blocks a deletion

    public async Task<List<string>> BlockersAsync(string userId)
    {
        var list = new List<string>();
        var roleNames = await db.UserRoles.Where(r => r.UserId == userId).Join(db.Roles, r => r.RoleId, r => r.Id, (_, role) => role.Name).ToListAsync();
        if (roleNames.Contains(Roles.Admin))
            list.Add(L["Administrator accounts cannot be deleted here. Another administrator has to take away the administrator role first."]);

        // As a buyer
        var openOrders = await db.Orders.CountAsync(o => o.BuyerId == userId && (o.Status == OrderStatus.Pending || o.Status == OrderStatus.Processing || o.Status == OrderStatus.Shipped));
        if (openOrders > 0) list.Add(L["You have {0} order(s) that are not delivered or cancelled yet. Wait until they are finished, or cancel them first.", openOrders]);
        var refundDue = await db.Payments.Where(p => p.Order!.BuyerId == userId && p.RefundDue > 0).SumAsync(p => (decimal?)p.RefundDue) ?? 0;
        if (refundDue > 0) list.Add(L["A refund of {0} is still on its way to you. Please wait until it has been sent.", refundDue.Money()]);
        var openReturns = await db.ReturnRequests.CountAsync(r => (r.BuyerId == userId || r.SellerId == userId)
            && (r.Status == ReturnStatus.Requested || r.Status == ReturnStatus.Approved || r.Status == ReturnStatus.Disputed));
        if (openReturns > 0) list.Add(L["You have {0} return request(s) that are not finished yet.", openReturns]);

        // As a seller
        var openLines = await db.OrderItems.CountAsync(i => i.SellerId == userId && (i.FulfilmentStatus == FulfilmentStatus.Pending || i.FulfilmentStatus == FulfilmentStatus.Shipped));
        if (openLines > 0) list.Add(L["Your store has {0} order item(s) that are not delivered or cancelled yet.", openLines]);
        var earnings = await payouts.SummaryAsync(userId);
        var owed = earnings.Available + earnings.Pending + earnings.Requested;
        if (owed > 0) list.Add(L["Your store is still owed {0}. Request the payout and wait until it has been sent, or ask the marketplace.", owed.Money()]);

        // As a driver
        var activeJobs = await db.DeliveryJobs.CountAsync(j => j.DriverId == userId && (j.Status == JobStatus.Accepted || j.Status == JobStatus.PickedUp));
        if (activeJobs > 0) list.Add(L["You have {0} delivery job(s) in progress. Finish or give them back first.", activeJobs]);
        var driver = await payouts.DriverSummaryAsync(userId);
        if (driver.CashHeld > 0) list.Add(L["You still hold {0} in cash on delivery. Hand it in to the marketplace first.", driver.CashHeld.Money()]);
        var driverOwed = driver.Available + driver.Pending + driver.Requested;
        if (driverOwed > 0) list.Add(L["You are still owed {0} in delivery fees. Request the payout and wait until it has been sent.", driverOwed.Money()]);
        return list;
    }

    // ------------------------------------------------------------------ delete (erase)

    public async Task<ServiceResult> DeleteAsync(string userId, string performedBy)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId);
        if (user is null || user.IsDeleted) return ServiceResult.Fail(L["This account does not exist or was already deleted."]);
        var blockers = await BlockersAsync(userId);
        if (blockers.Count > 0) return ServiceResult.Fail(blockers[0]);

        var (email, name, language) = (user.Email, user.FullName, user.PreferredLanguage);
        var hadStore = user.SellerStatus != SellerStatus.None || user.StoreName is not null;
        var wasDriver = user.DriverStatus != DriverStatus.None;

        // Names of the files to remove after the database is changed (collected first: the rows are about to be wiped).
        var voiceFiles = await db.ChatMessages.Where(m => m.SenderId == userId && m.AudioFile != null).Select(m => m.AudioFile!).ToListAsync();
        var returnPhotoFiles = (await db.ReturnRequests.Where(r => r.BuyerId == userId && r.Photos != null).Select(r => r.Photos!).ToListAsync())
            .SelectMany(p => p.Split(';', StringSplitOptions.RemoveEmptyEntries)).ToList();
        var idPhoto = user.DriverDocument;

        await using var tx = await db.Database.BeginTransactionAsync();

        // 1. Personal lists and things that only matter to this person: removed.
        await db.SavedAddresses.Where(a => a.UserId == userId).ExecuteDeleteAsync();
        await db.WishlistItems.Where(w => w.UserId == userId).ExecuteDeleteAsync();
        await db.StockAlerts.Where(a => a.UserId == userId).ExecuteDeleteAsync();
        await db.PushDevices.Where(d => d.UserId == userId).ExecuteDeleteAsync();       // phones and browsers that got notifications
        await db.StoreFollows.Where(f => f.BuyerId == userId || f.SellerId == userId).ExecuteDeleteAsync();
        await db.Carts.Where(c => c.BuyerId == userId).ExecuteDeleteAsync();
        await db.PointsTransactions.Where(t => t.UserId == userId).ExecuteDeleteAsync();
        await db.GiveawayEntries.Where(e => e.BuyerId == userId).ExecuteDeleteAsync();
        await db.ProductQuestions.Where(q => q.AskerId == userId).ExecuteDeleteAsync();
        await db.ProductReports.Where(r => r.ReporterId == userId).ExecuteDeleteAsync();
        await db.Coupons.Where(c => c.OnlyForUserId == userId).ExecuteDeleteAsync();
        // Charity gifts: the record of what was given stays (the campaign's totals), the person's contact details and words go.
        await db.CharityDonations.Where(d => d.DonorId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Address, (string?)null).SetProperty(d => d.Phone, (string?)null).SetProperty(d => d.Message, (string?)null).SetProperty(d => d.IsAnonymous, true));
        // Gift cards they bought: the money records stay (a card still has its balance), the words and the recipient's details go.
        await db.GiftCardPurchases.Where(p => p.BuyerId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.RecipientName, (string?)null).SetProperty(p => p.RecipientEmail, (string?)null).SetProperty(p => p.Message, (string?)null));
        await db.GiftCards.Where(c => c.BuyerId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.RecipientName, (string?)null).SetProperty(c => c.RecipientEmail, (string?)null).SetProperty(c => c.Message, (string?)null));

        // 2. Content they wrote: the words go, the facts stay (a star rating still counts, a chat still has its shape).
        await db.Reviews.Where(r => r.BuyerId == userId).ExecuteUpdateAsync(s => s.SetProperty(r => r.Comment, (string?)null));
        await db.ChatMessages.Where(m => m.SenderId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.Body, DeletedMessage).SetProperty(m => m.AudioFile, (string?)null).SetProperty(m => m.AudioSeconds, (int?)null));
        await db.ReturnRequests.Where(r => r.BuyerId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Description, DeletedMessage).SetProperty(r => r.Photos, (string?)null));

        // 3. Money records stay (accounting), without the person's details.
        await db.Orders.Where(o => o.BuyerId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.RecipientName, DeletedName).SetProperty(o => o.Phone, "").SetProperty(o => o.ShippingAddress, "")
                .SetProperty(o => o.Notes, (string?)null).SetProperty(o => o.Latitude, (decimal?)null).SetProperty(o => o.Longitude, (decimal?)null));
        await db.SellerPayouts.Where(p => p.SellerId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.BankName, "").SetProperty(p => p.AccountName, "").SetProperty(p => p.AccountNumber, ""));

        // 4. A store: its products disappear from the shop (they stay in old orders), its games end, its delivery setup is removed.
        if (hadStore)
        {
            await db.Products.Where(p => p.SellerId == userId)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.IsActive, false).SetProperty(p => p.HiddenByAdmin, true)
                    .SetProperty(p => p.HiddenReason, "The store was closed.").SetProperty(p => p.FeaturedAtUtc, (DateTime?)null));
            await db.Coupons.Where(c => c.SellerId == userId).ExecuteUpdateAsync(s => s.SetProperty(c => c.IsActive, false));
            await db.Bundles.Where(b => b.SellerId == userId).ExecuteUpdateAsync(s => s.SetProperty(b => b.IsActive, false));
            await db.Giveaways.Where(g => g.SellerId == userId && g.Status == GiveawayStatus.Approved).ExecuteUpdateAsync(s => s.SetProperty(g => g.Status, GiveawayStatus.Cancelled));
            await db.BannerRequests.Where(r => r.SellerId == userId && r.Status == BannerRequestStatus.Pending).ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, BannerRequestStatus.Cancelled));
            await db.DeliveryProfiles.Where(d => d.SellerId == userId).ExecuteDeleteAsync();
            await db.SellerCouriers.Where(c => c.SellerId == userId).ExecuteDeleteAsync();
            await db.DeliveryJobs.Where(j => j.SellerId == userId)
                .ExecuteUpdateAsync(s => s.SetProperty(j => j.PickupAddress, "").SetProperty(j => j.PickupLatitude, (decimal?)null).SetProperty(j => j.PickupLongitude, (decimal?)null));
        }
        // 5. A driver: their name and phone are also copied onto the orders they delivered.
        if (wasDriver)
        {
            var jobIds = await db.DeliveryJobs.Where(j => j.DriverId == userId).Select(j => j.DeliveryJobId).ToListAsync();
            await db.OrderItems.Where(i => i.DeliveryJobId != null && jobIds.Contains(i.DeliveryJobId.Value))
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.DriverName, DeletedName).SetProperty(i => i.DriverPhone, (string?)null));
        }

        // 6. The account itself: nobody can log in, nothing personal is left.
        var stamp = Guid.NewGuid().ToString("N");
        user.FullName = DeletedName;
        user.StoreName = hadStore ? DeletedStore : null;
        user.StoreDescription = null; user.StoreLatitude = null; user.StoreLongitude = null;
        user.Address = null; user.Province = null; user.PreferredLanguage = null;
        user.UserName = "deleted-" + user.Id; user.NormalizedUserName = user.UserName.ToUpperInvariant();
        user.Email = null; user.NormalizedEmail = null; user.EmailConfirmed = false;
        user.PhoneNumber = null; user.PhoneNumberConfirmed = false; user.LoginPhone = null;
        user.PasswordHash = null; user.SecurityStamp = stamp; user.ConcurrencyStamp = stamp;
        user.TwoFactorEnabled = false; user.LockoutEnabled = true; user.LockoutEnd = DateTimeOffset.MaxValue; user.AccessFailedCount = 0;
        user.TelegramChatId = null; user.TelegramLinkCode = null; user.TelegramLinkExpiresAtUtc = null;
        user.PayoutBankName = null; user.PayoutAccountName = null; user.PayoutAccountNumber = null;
        user.VatRegistered = false; user.VatNumber = null;   // the VAT already worked out stays on old orders
        user.VehicleType = null; user.VehiclePlate = null; user.DriverProvinces = null; user.DriverDocument = null; user.DriverOnline = false;
        user.ReferralCode = null; user.ReferredById = null; user.HolidayMessage = null; user.HolidayFrom = null; user.HolidayUntil = null;
        if (hadStore) user.SellerStatus = SellerStatus.Suspended;
        if (wasDriver) user.DriverStatus = DriverStatus.Suspended;
        user.CartRemindersOff = true; user.PriceAlertsOff = true;
        user.DeletedAtUtc = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync();

        await db.UserRoles.Where(r => r.UserId == userId).ExecuteDeleteAsync();
        await db.UserLogins.Where(l => l.UserId == userId).ExecuteDeleteAsync();
        await db.UserTokens.Where(t => t.UserId == userId).ExecuteDeleteAsync();      // authenticator key and recovery codes
        await db.UserClaims.Where(c => c.UserId == userId).ExecuteDeleteAsync();
        await tx.CommitAsync();

        // Files go last. If one cannot be removed now, the account is still erased and the file is just an orphan.
        foreach (var f in voiceFiles) Try(() => voice.Delete(f));
        foreach (var f in returnPhotoFiles) Try(() => returnPhotos.Delete(f));
        Try(() => driverDocuments.Delete(idPhoto));
        logger.LogInformation("Account {UserId} was deleted ({By})", userId, performedBy);

        if (!string.IsNullOrWhiteSpace(email))
            try { await notifier.AccountDeletedAsync(email, name, language); } catch (Exception ex) { logger.LogWarning(ex, "Could not send the account deleted e-mail"); }
        return ServiceResult.Ok();
    }

    private void Try(Action action)
    {
        try { action(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { logger.LogWarning(ex, "A file of a deleted account could not be removed"); }
    }

    // ------------------------------------------------------------------ download my data

    public async Task WriteExportAsync(string userId, Stream output)
    {
        var data = await BuildExportAsync(userId);
        using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
        var json = JsonSerializer.Serialize(data.Json, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });   // Khmer and Chinese stay readable in the file
        await AddAsync(zip, "my-data.json", Encoding.UTF8.GetBytes(json));
        await AddAsync(zip, "README.txt", Encoding.UTF8.GetBytes(
            "This is a copy of the personal data the shop keeps about you.\r\n\r\nmy-data.json: your account, orders, messages you wrote, reviews and more, in a format other programs can read.\r\n" +
            "files/: photos and voice messages you sent, and (drivers) the photo of your ID.\r\nOther people's messages and details are not included.\r\n"));
        foreach (var name in data.VoiceFiles)
            if (voice.Find(name) is { } v) await AddFileAsync(zip, "files/voice-messages/" + name, v.Path);
        foreach (var name in data.ReturnPhotoFiles)
            if (returnPhotos.Open(name) is { } p) { await using var s = p.Stream; await AddAsync(zip, "files/return-photos/" + name, await ReadAsync(s)); }
        if (data.IdPhoto is not null && driverDocuments.Open(data.IdPhoto) is { } d) { await using var s = d.Stream; await AddAsync(zip, "files/driver-id/" + data.IdPhoto, await ReadAsync(s)); }
    }

    private static async Task<byte[]> ReadAsync(Stream s) { using var ms = new MemoryStream(); await s.CopyToAsync(ms); return ms.ToArray(); }
    private static async Task AddAsync(ZipArchive zip, string name, byte[] bytes) { var e = zip.CreateEntry(name, CompressionLevel.Optimal); await using var s = e.Open(); await s.WriteAsync(bytes); }
    private static async Task AddFileAsync(ZipArchive zip, string name, string path) { var e = zip.CreateEntry(name, CompressionLevel.Optimal); await using var s = e.Open(); await using var f = File.OpenRead(path); await f.CopyToAsync(s); }

    public record ExportData(Dictionary<string, object?> Json, List<string> VoiceFiles, List<string> ReturnPhotoFiles, string? IdPhoto);

    public async Task<ExportData> BuildExportAsync(string userId)
    {
        var u = await db.Users.AsNoTracking().FirstAsync(x => x.Id == userId);
        var roles = await db.UserRoles.Where(r => r.UserId == userId).Join(db.Roles, r => r.RoleId, r => r.Id, (_, role) => role.Name).ToListAsync();
        var logins = await db.UserLogins.Where(l => l.UserId == userId).Select(l => l.LoginProvider).ToListAsync();
        var j = new Dictionary<string, object?>
        {
            ["exportedAtUtc"] = clock.GetUtcNow().UtcDateTime,
            ["account"] = new
            {
                u.Id, u.FullName, u.Email, u.EmailConfirmed, phone = u.PhoneNumber, loginPhone = u.LoginPhone, u.Address, u.Province, language = u.PreferredLanguage,
                createdAtUtc = u.CreatedAtUtc, roles, signInProviders = logins, twoStepLogin = u.TwoFactorEnabled, telegramLinked = u.TelegramChatId != null,
                termsAcceptedAtUtc = u.TermsAcceptedAtUtc, termsVersion = u.TermsVersion, referralCode = u.ReferralCode,
                emailsOff = new { cartReminders = u.CartRemindersOff, priceAlerts = u.PriceAlertsOff }
            },
            ["savedAddresses"] = await db.SavedAddresses.AsNoTracking().Where(a => a.UserId == userId)
                .Select(a => new { a.Label, a.RecipientName, a.Phone, a.ShippingAddress, a.Province, a.Notes, a.IsDefault, a.CreatedAtUtc }).ToListAsync(),
            ["wishlist"] = await db.WishlistItems.AsNoTracking().Where(w => w.UserId == userId).Select(w => new { product = w.Product!.ProductName, w.PriceWhenAdded, w.CreatedAtUtc }).ToListAsync(),
            ["followedStores"] = await db.StoreFollows.AsNoTracking().Where(f => f.BuyerId == userId).Select(f => new { store = f.Seller!.StoreName ?? f.Seller.FullName, f.CreatedAtUtc }).ToListAsync(),
            // Which devices get notifications: only the push service's name and the dates. The keys that let us send to a device are not exported.
            ["notificationDevices"] = (await db.PushDevices.AsNoTracking().Where(d => d.UserId == userId).Select(d => new { d.Endpoint, d.UserAgent, d.CreatedAtUtc, d.LastSeenAtUtc }).ToListAsync())
                .Select(d => new { pushService = Uri.TryCreate(d.Endpoint, UriKind.Absolute, out var u) ? u.Host : "", browser = d.UserAgent, turnedOnAtUtc = d.CreatedAtUtc, lastSeenAtUtc = d.LastSeenAtUtc }).ToList(),
            ["stockAlerts"] = await db.StockAlerts.AsNoTracking().Where(a => a.UserId == userId).Select(a => new { product = a.Product!.ProductName, a.CreatedAtUtc, a.NotifiedAtUtc }).ToListAsync(),
            ["cart"] = await db.CartItems.AsNoTracking().Where(i => i.Cart!.BuyerId == userId).Select(i => new { product = i.Product!.ProductName, i.Quantity, i.UnitPriceAtAdd }).ToListAsync(),
            ["orders"] = await db.Orders.AsNoTracking().Where(o => o.BuyerId == userId).OrderByDescending(o => o.CreatedAtUtc).Select(o => new
            {
                o.OrderNumber, o.CreatedAtUtc, status = o.Status.ToString(), o.RecipientName, o.Phone, o.ShippingAddress, o.Province, o.Notes, deliverySlot = o.DeliverySlot.ToString(),
                o.Subtotal, o.DeliveryFee, o.DiscountAmount, o.PointsUsed, o.TotalAmount, o.CancelledAtUtc, o.CancellationReason,
                payment = o.Payment == null ? null : new { method = o.Payment.PaymentMethod.ToString(), status = o.Payment.Status.ToString(), o.Payment.Amount, o.Payment.PaidAtUtc },
                items = o.Items.Select(i => new { i.ProductName, i.VariantName, store = i.Seller!.StoreName ?? i.Seller.FullName, i.Quantity, i.UnitPrice, status = i.FulfilmentStatus.ToString(), i.TrackingNumber, i.DeliveredAtUtc })
            }).ToListAsync(),
            ["returns"] = await db.ReturnRequests.AsNoTracking().Where(r => r.BuyerId == userId).Select(r => new
                { r.ReturnNumber, reason = r.Reason.ToString(), r.Description, status = r.Status.ToString(), r.Quantity, r.RefundAmount, r.CreatedAtUtc, photos = r.Photos }).ToListAsync(),
            ["reviews"] = await db.Reviews.AsNoTracking().Where(r => r.BuyerId == userId).Select(r => new { product = r.Product!.ProductName, r.Rating, r.Comment, r.CreatedAtUtc }).ToListAsync(),
            ["questionsAsked"] = await db.ProductQuestions.AsNoTracking().Where(q => q.AskerId == userId).Select(q => new { product = q.Product!.ProductName, q.Question, q.Answer }).ToListAsync(),
            ["reportsSent"] = await db.ProductReports.AsNoTracking().Where(r => r.ReporterId == userId).Select(r => new { product = r.Product!.ProductName, reason = r.Reason.ToString(), r.Details, r.CreatedAtUtc }).ToListAsync(),
            ["messagesYouWrote"] = await db.ChatMessages.AsNoTracking().Where(m => m.SenderId == userId).OrderBy(m => m.SentAtUtc)
                .Select(m => new { m.SentAtUtc, // Who it went to: a store or the marketplace team by name, but never another person's name ("A buyer").
                    to = m.Conversation!.IsSupport ? "Marketplace support" : m.Conversation.BuyerId == userId ? (m.Conversation.Seller!.StoreName ?? m.Conversation.Seller.FullName) : "A buyer", text = m.Body, voiceMessage = m.AudioFile }).ToListAsync(),
            ["loyaltyPoints"] = await db.PointsTransactions.AsNoTracking().Where(t => t.UserId == userId).OrderBy(t => t.CreatedAtUtc).Select(t => new { t.CreatedAtUtc, t.Points, reason = t.Reason.ToString(), t.Note }).ToListAsync(),
            ["gameEntries"] = await db.GiveawayEntries.AsNoTracking().Where(e => e.BuyerId == userId).Select(e => new { e.CreatedAtUtc, e.CouponCode }).ToListAsync(),
            ["personalCoupons"] = await db.Coupons.AsNoTracking().Where(c => c.OnlyForUserId == userId).Select(c => new { c.Code, c.Description, c.IsActive }).ToListAsync(),
            ["charityGifts"] = await db.CharityDonations.AsNoTracking().Where(d => d.DonorId == userId).OrderBy(d => d.CreatedAtUtc)
                .Select(d => new { d.CreatedAtUtc, campaign = d.Campaign!.Title, kind = d.Kind.ToString(), d.Amount, d.Supplies, d.Phone, d.Address, d.Message, status = d.Status.ToString() }).ToListAsync(),
            ["giftCardPurchases"] = await db.GiftCardPurchases.AsNoTracking().Where(p => p.BuyerId == userId).OrderBy(p => p.CreatedAtUtc)
                .Select(p => new { p.CreatedAtUtc, p.Amount, status = p.Status.ToString(), p.RecipientName, p.RecipientEmail, p.Message }).ToListAsync()
        };
        if (u.SellerStatus != SellerStatus.None || u.StoreName is not null)
        {
            j["store"] = new
            {
                u.StoreName, u.StoreDescription, status = u.SellerStatus.ToString(), u.StoreLatitude, u.StoreLongitude, u.CommissionPercent, u.VatRegistered, u.VatNumber,
                payoutBank = new { bank = u.PayoutBankName, accountName = u.PayoutAccountName, accountNumber = u.PayoutAccountNumber }
            };
            j["storeProducts"] = await db.Products.AsNoTracking().Where(p => p.SellerId == userId).Select(p => new { p.ProductName, p.Price, p.Stock, listed = p.IsActive, p.CreatedAtUtc }).ToListAsync();
            j["storeSales"] = await db.OrderItems.AsNoTracking().Where(i => i.SellerId == userId).OrderByDescending(i => i.Order!.CreatedAtUtc)
                .Select(i => new { order = i.Order!.OrderNumber, date = i.Order.CreatedAtUtc, i.ProductName, i.Quantity, i.UnitPrice, status = i.FulfilmentStatus.ToString(), i.CommissionAmount, i.SellerEarning }).ToListAsync();
        }
        if (u.DriverStatus != DriverStatus.None)
        {
            j["driver"] = new { status = u.DriverStatus.ToString(), vehicle = u.VehicleType == null ? null : u.VehicleType.ToString(), u.VehiclePlate, provinces = u.DriverProvinces, idPhoto = u.DriverDocument };
            j["deliveries"] = await db.DeliveryJobs.AsNoTracking().Where(d => d.DriverId == userId).OrderByDescending(d => d.CreatedAtUtc)
                .Select(d => new { order = d.Order!.OrderNumber, status = d.Status.ToString(), d.Province, d.Fee, d.CashCollected, d.CreatedAtUtc, d.DeliveredAtUtc, d.DriverRating }).ToListAsync();
        }
        if (u.SellerStatus != SellerStatus.None || u.DriverStatus != DriverStatus.None)
            j["payouts"] = await db.SellerPayouts.AsNoTracking().Where(p => p.SellerId == userId).OrderByDescending(p => p.RequestedAtUtc)
                .Select(p => new { p.Amount, status = p.Status.ToString(), p.BankName, p.AccountName, p.AccountNumber, p.RequestedAtUtc, p.ProcessedAtUtc }).ToListAsync();

        var voiceFiles = await db.ChatMessages.AsNoTracking().Where(m => m.SenderId == userId && m.AudioFile != null).Select(m => m.AudioFile!).ToListAsync();
        var photoFiles = (await db.ReturnRequests.AsNoTracking().Where(r => r.BuyerId == userId && r.Photos != null).Select(r => r.Photos!).ToListAsync())
            .SelectMany(p => p.Split(';', StringSplitOptions.RemoveEmptyEntries)).ToList();
        return new ExportData(j, voiceFiles, photoFiles, u.DriverDocument);
    }
}
