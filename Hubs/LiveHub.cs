using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Data;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Hubs;

/// <summary>
/// One real-time connection per open page (WebSockets, with fallbacks). The server only pushes:
/// dashboard updates and chat messages. Nothing the browser sends here changes data.
/// </summary>
[Authorize]
public class LiveHub(ApplicationDbContext db, Microsoft.Extensions.Options.IOptions<AccountSettings> account) : Hub
{
    public static string UserGroup(string userId) => "user:" + userId;
    public static string DriverGroup(string province) => "drivers:" + province;
    public const string AdminGroup = "admins";

    public override async Task OnConnectedAsync()
    {
        var id = Context.UserIdentifier;
        if (id is not null) await Groups.AddToGroupAsync(Context.ConnectionId, UserGroup(id));
        // Admin live data needs two-step login when the site requires it for admins.
        if (Context.User?.IsInRole(Roles.Admin) == true
            && (!account.Value.TwoFactorRoles.Contains(Roles.Admin) || Context.User.HasClaim(AccountSecurity.TwoFactorClaim, "1"))) await Groups.AddToGroupAsync(Context.ConnectionId, AdminGroup);
        // Approved drivers hear about new jobs in their provinces.
        if (id is not null && Context.User?.IsInRole(Roles.Driver) == true)
        {
            var provinces = await db.Users.Where(u => u.Id == id && u.DriverStatus == DriverStatus.Approved).Select(u => u.DriverProvinces).FirstOrDefaultAsync();
            foreach (var p in (provinces ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
                await Groups.AddToGroupAsync(Context.ConnectionId, DriverGroup(p));
        }
        await base.OnConnectedAsync();
    }
}

public interface ILiveEvents
{
    /// <summary>Something that changes the dashboards happened (order placed, paid, shipped …).</summary>
    Task OrderChangedAsync(int orderId, string kind);
    Task PayoutChangedAsync(string sellerId);
    /// <summary>Delivery jobs changed in a province: drivers' job lists refresh (and one driver, e.g. the one who was offered or holds the job).</summary>
    Task JobsChangedAsync(string province, string? driverId);
    /// <summary>The driver of a delivery on the way moved: the buyer's open order page updates its map.</summary>
    Task DriverLocationAsync(string buyerId, object position);
    Task ChatAsync(IEnumerable<string> userIds, object message);
    Task UnreadAsync(string userId, int count);
    /// <summary>Support chat: the message goes to every admin's open pages.</summary>
    Task AdminChatAsync(object message);
    Task SupportUnreadAsync(int count);
}

public class LiveEvents(IHubContext<LiveHub> hub, ApplicationDbContext db, ILogger<LiveEvents> logger) : ILiveEvents
{
    public async Task OrderChangedAsync(int orderId, string kind)
    {
        try
        {
            var o = await db.Orders.AsNoTracking().Where(x => x.OrderId == orderId)
                .Select(x => new { x.OrderNumber, x.TotalAmount, x.BuyerId, Sellers = x.Items.Select(i => i.SellerId).Distinct().ToList() }).FirstOrDefaultAsync();
            if (o is null) return;
            var payload = new { kind, order = o.OrderNumber, orderId, total = o.TotalAmount };
            await hub.Clients.Group(LiveHub.AdminGroup).SendAsync("dashboard", payload);
            // Sellers and the buyer see their pages refresh too (order lists, order details).
            await hub.Clients.Groups(o.Sellers.Append(o.BuyerId).Distinct().Select(LiveHub.UserGroup).ToList()).SendAsync("dashboard", payload);
        }
        catch (Exception ex) { logger.LogWarning(ex, "Live dashboard update failed"); } // live updates are best-effort
    }

    public async Task PayoutChangedAsync(string sellerId)
    {
        try
        {
            var payload = new { kind = "payout" };
            await hub.Clients.Group(LiveHub.AdminGroup).SendAsync("dashboard", payload);
            await hub.Clients.Group(LiveHub.UserGroup(sellerId)).SendAsync("dashboard", payload);
        }
        catch (Exception ex) { logger.LogWarning(ex, "Live payout update failed"); }
    }

    public async Task JobsChangedAsync(string province, string? driverId)
    {
        try
        {
            var payload = new { kind = "job", province };
            await hub.Clients.Group(LiveHub.DriverGroup(province)).SendAsync("dashboard", payload);
            if (driverId is not null) await hub.Clients.Group(LiveHub.UserGroup(driverId)).SendAsync("dashboard", payload);
        }
        catch (Exception ex) { logger.LogWarning(ex, "Live job update failed"); }
    }

    public async Task DriverLocationAsync(string buyerId, object position)
    {
        try { await hub.Clients.Group(LiveHub.UserGroup(buyerId)).SendAsync("driverLocation", position); }
        catch (Exception ex) { logger.LogWarning(ex, "Live driver location push failed"); }
    }

    public async Task ChatAsync(IEnumerable<string> userIds, object message)
    {
        try { await hub.Clients.Groups(userIds.Select(LiveHub.UserGroup).ToList()).SendAsync("chat", message); }
        catch (Exception ex) { logger.LogWarning(ex, "Live chat push failed"); }
    }

    public async Task AdminChatAsync(object message)
    {
        try { await hub.Clients.Group(LiveHub.AdminGroup).SendAsync("chat", message); }
        catch (Exception ex) { logger.LogWarning(ex, "Live support chat push failed"); }
    }

    public async Task SupportUnreadAsync(int count)
    {
        try { await hub.Clients.Group(LiveHub.AdminGroup).SendAsync("supportUnread", count); }
        catch (Exception ex) { logger.LogWarning(ex, "Live support unread push failed"); }
    }

    public async Task UnreadAsync(string userId, int count)
    {
        try { await hub.Clients.Group(LiveHub.UserGroup(userId)).SendAsync("unread", count); }
        catch (Exception ex) { logger.LogWarning(ex, "Live unread push failed"); }
    }
}

/// <summary>Sends every notification as before (e-mail) and also refreshes the open dashboards in real time.</summary>
public class LiveNotifier(Notifier mail, ILiveEvents live) : INotifier
{
    public async Task OrderPlacedAsync(int orderId) { await mail.OrderPlacedAsync(orderId); await live.OrderChangedAsync(orderId, "placed"); }
    public async Task PaymentReceivedAsync(int orderId) { await mail.PaymentReceivedAsync(orderId); await live.OrderChangedAsync(orderId, "paid"); }
    public async Task RefundSentAsync(int orderId, decimal amount) { await mail.RefundSentAsync(orderId, amount); await live.OrderChangedAsync(orderId, "refunded"); }
    public async Task ItemShippedAsync(int orderItemId) { await mail.ItemShippedAsync(orderItemId); await ForItem(orderItemId, "shipped"); }
    public async Task OrderDeliveredAsync(int orderId) { await mail.OrderDeliveredAsync(orderId); await live.OrderChangedAsync(orderId, "delivered"); }
    public async Task OrderCancelledAsync(int orderId) { await mail.OrderCancelledAsync(orderId); await live.OrderChangedAsync(orderId, "cancelled"); }
    public async Task ItemCancelledAsync(int orderItemId) { await mail.ItemCancelledAsync(orderItemId); await ForItem(orderItemId, "item-cancelled"); }
    public Task SellerStatusChangedAsync(string sellerId) => mail.SellerStatusChangedAsync(sellerId);
    public async Task PayoutProcessedAsync(int payoutId) { await mail.PayoutProcessedAsync(payoutId); }
    public Task GiftCardIssuedAsync(int giftCardId) => mail.GiftCardIssuedAsync(giftCardId);
    public Task GiftCardPurchaseDeclinedAsync(int purchaseId) => mail.GiftCardPurchaseDeclinedAsync(purchaseId);
    public Task CharityReceivedAsync(int donationId) => mail.CharityReceivedAsync(donationId);
    public Task CharityDeclinedAsync(int donationId) => mail.CharityDeclinedAsync(donationId);
    public Task NewReviewAsync(int reviewId) => mail.NewReviewAsync(reviewId);
    public Task DriverStatusChangedAsync(string driverId) => mail.DriverStatusChangedAsync(driverId);
    public Task JobPickedUpAsync(int jobId) => mail.JobPickedUpAsync(jobId);
    public Task PasswordResetAsync(string userId, string resetPath) => mail.PasswordResetAsync(userId, resetPath);
    public Task ConfirmEmailAsync(string userId, string confirmPath) => mail.ConfirmEmailAsync(userId, confirmPath);
    public Task ReturnUpdatedAsync(int returnId) => mail.ReturnUpdatedAsync(returnId);
    public Task SecurityNoticeAsync(string userId, SecurityEvent what, string? provider = null) => mail.SecurityNoticeAsync(userId, what, provider);
    public Task AccountDeletedAsync(string email, string fullName, string? language) => mail.AccountDeletedAsync(email, fullName, language);
    public Task ChatMessageAsync(long messageId) => mail.ChatMessageAsync(messageId);
    public Task JobOpenedAsync(int jobId) => mail.JobOpenedAsync(jobId);
    public Task SupportMessageAsync(long messageId) => mail.SupportMessageAsync(messageId);
    public Task BackInStockAsync(string userId, List<int> productIds) => mail.BackInStockAsync(userId, productIds);
    public Task ProductHiddenAsync(int productId) => mail.ProductHiddenAsync(productId);
    public Task FlashSaleAnnouncedAsync(int flashSaleId) => mail.FlashSaleAnnouncedAsync(flashSaleId);
    public Task ReferralBonusAsync(string userId, int points, bool inviter) => mail.ReferralBonusAsync(userId, points, inviter);
    public Task ReferralMoneyAsync(string userId, decimal amount, bool inviter) => mail.ReferralMoneyAsync(userId, amount, inviter);
    public Task GiveawaySubmittedAsync(int giveawayId) => mail.GiveawaySubmittedAsync(giveawayId);
    public Task GiveawayReviewedAsync(int giveawayId) => mail.GiveawayReviewedAsync(giveawayId);
    public Task BannerRequestSubmittedAsync(int requestId) => mail.BannerRequestSubmittedAsync(requestId);
    public Task BannerRequestReviewedAsync(int requestId) => mail.BannerRequestReviewedAsync(requestId);
    public Task ProductCheckedAsync(int productId) => mail.ProductCheckedAsync(productId);
    public Task QuestionAskedAsync(int questionId) => mail.QuestionAskedAsync(questionId);
    public Task QuestionAnsweredAsync(int questionId) => mail.QuestionAnsweredAsync(questionId);
    public Task StoreNewsAsync(int followId, IReadOnlyList<int> newProductIds, IReadOnlyList<int> saleProductIds) => mail.StoreNewsAsync(followId, newProductIds, saleProductIds);
    public Task PriceDropAsync(string buyerId, IReadOnlyList<(int ProductId, string Name, decimal Was, decimal Now)> drops) => mail.PriceDropAsync(buyerId, drops);
    public Task CartReminderAsync(int cartId, IReadOnlyList<(string Store, string Code, int Percent, DateTime EndsAtUtc)> coupons) => mail.CartReminderAsync(cartId, coupons);
    public Task GiveawayEntryAsync(long entryId) => mail.GiveawayEntryAsync(entryId);
    public Task PrizeWonAsync(long entryId) => mail.PrizeWonAsync(entryId);
    public Task GiveawayDrawnAsync(int giveawayId) => mail.GiveawayDrawnAsync(giveawayId);
    public Task StaffInviteAsync(string userId, string resetPath) => mail.StaffInviteAsync(userId, resetPath);
    public async Task SellerDiscountAsync(int orderId, string sellerId) { await mail.SellerDiscountAsync(orderId, sellerId); await live.OrderChangedAsync(orderId, "discount"); }

    private async Task ForItem(int orderItemId, string kind)
    {
        // Deliveries of single items also change the dashboards.
        await live.OrderChangedAsync(await mail.OrderIdOfItemAsync(orderItemId), kind);
    }
}
