using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using OnlineStore.Data;
using OnlineStore.Helpers;
using OnlineStore.Localization;
using OnlineStore.Models;

namespace OnlineStore.Services;

/// <summary>E-mail notifications for buyers and sellers. Each e-mail is written in the recipient's language.</summary>
public interface INotifier
{
    Task OrderPlacedAsync(int orderId);
    Task PaymentReceivedAsync(int orderId);
    /// <summary>Money was sent back to the buyer's card or account through the payment gateway.</summary>
    Task RefundSentAsync(int orderId, decimal amount);
    Task ItemShippedAsync(int orderItemId);
    Task OrderDeliveredAsync(int orderId);
    Task OrderCancelledAsync(int orderId);
    Task ItemCancelledAsync(int orderItemId);
    Task SellerStatusChangedAsync(string sellerId);
    Task PayoutProcessedAsync(int payoutId);
    /// <summary>A gift card was made: the code goes to the person it is for (or the buyer).</summary>
    Task GiftCardIssuedAsync(int giftCardId);
    Task GiftCardPurchaseDeclinedAsync(int purchaseId);
    /// <summary>A charity gift was received: the donor's thank-you and receipt.</summary>
    Task CharityReceivedAsync(int donationId);
    Task CharityDeclinedAsync(int donationId);
    Task NewReviewAsync(int reviewId);
    Task SellerDiscountAsync(int orderId, string sellerId);
    Task DriverStatusChangedAsync(string driverId);
    /// <summary>A marketplace driver picked up the parcel: the buyer gets the driver's details and the delivery code.</summary>
    Task JobPickedUpAsync(int jobId);
    /// <summary>E-mails a link to choose a new password (never sent anywhere else).</summary>
    Task PasswordResetAsync(string userId, string resetPath);
    /// <summary>A new team member: link to choose a password.</summary>
    Task StaffInviteAsync(string userId, string resetPath);
    Task ConfirmEmailAsync(string userId, string confirmPath);
    /// <summary>Return request created or changed: tells whoever has to act next.</summary>
    Task ReturnUpdatedAsync(int returnId);
    /// <summary>Security notice: two-step login was turned on/off, or a Google/Facebook login was connected.</summary>
    Task SecurityNoticeAsync(string userId, SecurityEvent what, string? provider = null);
    /// <summary>Tells a person their account was deleted. The address is passed in because the account no longer has one.</summary>
    Task AccountDeletedAsync(string email, string fullName, string? language);
    /// <summary>A chat message between a buyer and a store: a push notification for the person who got it (no e-mail).</summary>
    Task ChatMessageAsync(long messageId);
    /// <summary>A delivery job is waiting: a push notification for the drivers who can take it (no e-mail).</summary>
    Task JobOpenedAsync(int jobId);
    /// <summary>Support chat: a seller or driver wrote to the marketplace (to admins), or the marketplace answered (to the member).</summary>
    Task SupportMessageAsync(long messageId);
    /// <summary>Products the buyer was waiting for can be bought again.</summary>
    Task BackInStockAsync(string userId, List<int> productIds);
    /// <summary>Tells the seller that the marketplace hid one of their products (with the reason).</summary>
    Task ProductHiddenAsync(int productId);
    /// <summary>Tells every approved store about a new marketplace flash sale they can join.</summary>
    Task FlashSaleAnnouncedAsync(int flashSaleId);
    /// <summary>Tells a buyer they received invite-bonus points.</summary>
    Task ReferralBonusAsync(string userId, int points, bool inviter);
    /// <summary>Tells a seller or driver they received an invite bonus in money (added to their payout).</summary>
    Task ReferralMoneyAsync(string userId, decimal amount, bool inviter);
    /// <summary>Store games: a store sent a game for approval (to Catalogue admins).</summary>
    Task GiveawaySubmittedAsync(int giveawayId);
    /// <summary>Store games: the marketplace approved, rejected or stopped the store's game (to the store).</summary>
    Task GiveawayReviewedAsync(int giveawayId);
    /// <summary>A seller asked for a banner place (to the admins), and the answer (to the seller).</summary>
    Task BannerRequestSubmittedAsync(int requestId);
    Task BannerRequestReviewedAsync(int requestId);
    Task ProductCheckedAsync(int productId);
    Task QuestionAskedAsync(int questionId);
    Task QuestionAnsweredAsync(int questionId);
    Task CartReminderAsync(int cartId, IReadOnlyList<(string Store, string Code, int Percent, DateTime EndsAtUtc)> coupons);
    /// <summary>A store the buyer follows added products or started sales.</summary>
    Task StoreNewsAsync(int followId, IReadOnlyList<int> newProductIds, IReadOnlyList<int> saleProductIds);
    /// <summary>Products in the buyer's wishlist got cheaper.</summary>
    Task PriceDropAsync(string buyerId, IReadOnlyList<(int ProductId, string Name, decimal Was, decimal Now)> drops);
    /// <summary>Store games: a delivered order gave the buyer a draw entry or a spin.</summary>
    Task GiveawayEntryAsync(long entryId);
    /// <summary>Store games: the buyer won a prize.</summary>
    Task PrizeWonAsync(long entryId);
    /// <summary>Store games: the lucky draw winners were picked (to the store).</summary>
    Task GiveawayDrawnAsync(int giveawayId);
}

public enum SecurityEvent { TwoFactorOn, TwoFactorOff, TwoFactorOffByAdmin, LoginAdded, LoginRemoved }

public class Notifier(ApplicationDbContext db, EmailQueue queue, TelegramQueue telegram, IStringLocalizer<SharedResource> L, IOptions<StoreSettings> store,
    IOptions<PaymentSettings> payments, IHttpContextAccessor http, ILogger<Notifier> logger, SmsQueue sms, IOptions<SmsSettings> smsSettings,
    IUnsubscribeService unsubscribe, IPushNotifier push) : INotifier
{
    private string BaseUrl
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(store.Value.PublicBaseUrl)) return store.Value.PublicBaseUrl.TrimEnd('/');
            var r = http.HttpContext?.Request;
            return r is null ? "" : $"{r.Scheme}://{r.Host}{r.PathBase}";
        }
    }

    public async Task OrderPlacedAsync(int orderId)
    {
        using var _ = SmsAllowed();
        var order = await LoadOrder(orderId);
        if (order is null) return;
        Send(order.Buyer, () =>
        {
            var b = Start(L["Order {0} received", order.OrderNumber], L["Hi {0},", order.Buyer!.FullName], L["Thank you for your order. Here is a summary."]);
            Items(b, order.Items, showSeller: true);
            Totals(b, order);
            b.Line($"{L["Payment"]}: {order.Payment?.PaymentMethod.Localized(L)}");
            if (order.Payment is { IsOnline: true, Status: PaymentStatus.Pending })
                b.Note(L["Please complete the payment within {0} minutes, otherwise the order is cancelled automatically.", payments.Value.PaymentTimeoutMinutes]);
            return b.Button(L["View your order"], $"/Orders/Details/{order.OrderId}");
        });
        // Sellers hear about card/KHQR orders only once they are paid.
        if (order.Payment is not { IsOnline: true }) NotifySellersOfNewOrder(order);
    }

    public async Task PaymentReceivedAsync(int orderId)
    {
        using var _ = SmsAllowed();
        var order = await LoadOrder(orderId);
        if (order?.Payment is null) return;
        Send(order.Buyer, () =>
        {
            var b = Start(L["Payment received for order {0}", order.OrderNumber], L["Hi {0},", order.Buyer!.FullName],
                L["We received your payment of {0} by {1}.", order.Payment.Amount.Money(), order.Payment.PaymentMethod.Localized(L)]);
            if (!string.IsNullOrEmpty(order.Payment.ProviderReference)) b.Line($"{L["Reference"]}: {order.Payment.ProviderReference}");
            b.Line(L["The seller(s) will now prepare your items."]);
            return b.Button(L["View your order"], $"/Orders/Details/{order.OrderId}");
        });
        if (order.Payment.IsOnline) NotifySellersOfNewOrder(order);
    }

    public async Task RefundSentAsync(int orderId, decimal amount)
    {
        using var _ = SmsAllowed();
        var order = await LoadOrder(orderId);
        if (order?.Payment is null) return;
        Send(order.Buyer, () =>
        {
            var b = Start(L["Refund sent for order {0}", order.OrderNumber], L["Hi {0},", order.Buyer!.FullName],
                L["We sent {0} back to you by {1}.", amount.Money(), order.Payment.PaymentMethod.Localized(L)]);
            b.Line(L["Your bank may take a few days to show it in your account."]);
            return b.Button(L["View your order"], $"/Orders/Details/{order.OrderId}");
        });
    }

    public async Task ItemShippedAsync(int orderItemId)
    {
        using var _ = SmsAllowed();
        var item = await db.OrderItems.AsNoTracking().Include(i => i.Order!).ThenInclude(o => o.Buyer).Include(i => i.Seller).Include(i => i.Courier)
            .FirstOrDefaultAsync(i => i.OrderItemId == orderItemId);
        if (item is null) return;
        Send(item.Order!.Buyer, () =>
        {
            var b = Start(L["Your item from order {0} has shipped", item.Order.OrderNumber], L["Hi {0},", item.Order.Buyer!.FullName],
                L["{0} (× {1}) from {2} is on its way.", item.ProductName, item.Quantity, item.Seller?.StoreName ?? ""]);
            if (item.CourierName is not null) b.Line($"{L["Delivery company"]}: {L[item.CourierName]}" + (item.Courier?.Phone is { } cp ? $" · {cp}" : ""));
            if (item.DriverName is not null || item.DriverPhone is not null) b.Line($"{L["Driver"]}: {item.DriverName} {item.DriverPhone}".Trim());
            if (!string.IsNullOrEmpty(item.TrackingNumber)) b.Line($"{L["Tracking number"]}: {item.TrackingNumber}");
            if (item.Courier?.TrackingLink(item.TrackingNumber) is { } link) b.Raw($"<p style=\"margin:0 0 12px\"><a href=\"{System.Net.WebUtility.HtmlEncode(link)}\">{System.Net.WebUtility.HtmlEncode(L["Track parcel"])}</a></p>");
            return b.Button(L["View your order"], $"/Orders/Details/{item.OrderId}");
        });
    }

    public async Task OrderDeliveredAsync(int orderId)
    {
        using var _ = SmsAllowed();
        var order = await LoadOrder(orderId);
        if (order is null) return;
        Send(order.Buyer, () =>
        {
            var b = Start(L["Order {0} delivered", order.OrderNumber], L["Hi {0},", order.Buyer!.FullName],
                L["All items of your order were delivered. Enjoying them? Please rate the products to help other buyers."]);
            return b.Button(L["Write a review"], $"/Orders/Details/{order.OrderId}");
        });
    }

    public async Task OrderCancelledAsync(int orderId)
    {
        using var _ = SmsAllowed();
        var order = await LoadOrder(orderId);
        if (order is null) return;
        Send(order.Buyer, () =>
        {
            var b = Start(L["Order {0} was cancelled", order.OrderNumber], L["Hi {0},", order.Buyer!.FullName], L["Your order was cancelled."]);
            if (!string.IsNullOrEmpty(order.CancellationReason)) b.Line($"{L["Reason"]}: {L[order.CancellationReason]}");
            if (order.Payment is { RefundDue: > 0 }) b.Note(L["A refund of {0} will be sent to you.", order.Payment.RefundDue.Money()]);
            return b.Button(L["View your order"], $"/Orders/Details/{order.OrderId}");
        });
        // Sellers only knew about the order if it was not an unpaid card/KHQR order.
        if (order.Payment is { IsOnline: true } && order.Payment.PaidAtUtc is null) return;
        foreach (var group in order.Items.GroupBy(i => i.SellerId))
        {
            var seller = group.First().Seller;
            Send(seller, () =>
            {
                var b = Start(L["Order {0} was cancelled", order.OrderNumber], L["Hi {0},", seller!.FullName], L["Please do not ship these items:"]);
                Items(b, group, showSeller: false);
                return b.Button(L["Open the order"], $"/Seller/Orders/Details/{order.OrderId}");
            });
        }
    }

    public async Task ItemCancelledAsync(int orderItemId)
    {
        using var _ = SmsAllowed();
        var item = await db.OrderItems.AsNoTracking().Include(i => i.Order!).ThenInclude(o => o.Buyer).Include(i => i.Order!).ThenInclude(o => o.Payment)
            .FirstOrDefaultAsync(i => i.OrderItemId == orderItemId);
        if (item is null || item.Order!.Status == OrderStatus.Cancelled) return; // whole order cancelled: OrderCancelledAsync covers it
        Send(item.Order.Buyer, () =>
        {
            var b = Start(L["An item in order {0} was cancelled", item.Order.OrderNumber], L["Hi {0},", item.Order.Buyer!.FullName],
                L["The seller could not supply {0} (× {1}), so it was removed from your order. New total: {2}.", item.ProductName, item.Quantity, item.Order.TotalAmount.Money()]);
            if (item.Order.Payment is { RefundDue: > 0 }) b.Note(L["A refund of {0} will be sent to you.", item.Order.Payment.RefundDue.Money()]);
            return b.Button(L["View your order"], $"/Orders/Details/{item.OrderId}");
        });
    }

    public async Task SellerStatusChangedAsync(string sellerId)
    {
        var seller = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == sellerId);
        if (seller is null || seller.SellerStatus is not (SellerStatus.Approved or SellerStatus.Suspended)) return;
        Send(seller, () => seller.SellerStatus == SellerStatus.Approved
            ? Start(L["Your store {0} is approved", seller.StoreName ?? ""], L["Hi {0},", seller.FullName], L["Buyers can now see and buy your products."])
                .Button(L["Open Seller Center"], "/Seller")
            : Start(L["Your store {0} was suspended", seller.StoreName ?? ""], L["Hi {0},", seller.FullName], L["Your products are hidden from buyers. Please contact the marketplace team."])
                .Done());
    }

    public async Task PayoutProcessedAsync(int payoutId)
    {
        var p = await db.SellerPayouts.AsNoTracking().Include(x => x.Seller).FirstOrDefaultAsync(x => x.PayoutId == payoutId);
        if (p is null || p.Status == PayoutStatus.Requested) return;
        Send(p.Seller, () => p.Status == PayoutStatus.Paid
            ? Start(L["Payout of {0} sent", p.Amount.Money()], L["Hi {0},", p.Seller!.FullName],
                    L["We sent {0} to {1} · {2}.", p.Amount.Money(), p.BankName, p.AccountNumber])
                .Line($"{L["Reference"]}: {p.Note}").Button(L["View your earnings"], "/Seller/Earnings")
            : Start(L["Payout request rejected"], L["Hi {0},", p.Seller!.FullName], L["Your payout request of {0} was rejected.", p.Amount.Money()])
                .Line($"{L["Reason"]}: {p.Note}").Line(L["The amount is available again in your balance."]).Button(L["View your earnings"], "/Seller/Earnings"));
    }

    public async Task GiftCardIssuedAsync(int giftCardId)
    {
        var c = await db.GiftCards.AsNoTracking().FirstOrDefaultAsync(x => x.GiftCardId == giftCardId);
        if (c is null) return;
        var buyer = c.BuyerId is null ? null : await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == c.BuyerId);
        // To the person it is for; a card the buyer keeps for themselves (no e-mail given) goes to the buyer.
        var to = c.RecipientEmail is not null ? new ApplicationUser { Email = c.RecipientEmail, FullName = c.RecipientName ?? c.RecipientEmail } : buyer;
        Send(to, () =>
        {
            var m = Start(L["Your gift card: {0}", c.InitialAmount.Money()], L["Hi {0},", to!.FullName],
                buyer is not null && c.RecipientEmail is not null
                    ? L["{0} sent you a gift card for {1}.", buyer.FullName, store.Value.StoreName]
                    : L["Here is your gift card for {0}.", store.Value.StoreName]);
            if (!string.IsNullOrWhiteSpace(c.Message)) m.Quote(c.Message);
            m.Raw($"<p style=\"margin:12px 0;padding:14px;text-align:center;font-size:20px;letter-spacing:1px;background:#f1f8e9;border-radius:8px\"><strong>{WebUtility.HtmlEncode(c.Code)}</strong><br><span style=\"font-size:14px\">{c.InitialAmount.Money()}</span></p>", $"{L["Gift card code"]}: {c.Code} ({c.InitialAmount.Money()})");
            m.Line(L["Enter the code at checkout to pay for any order in any store. What you don't use stays on the card. Valid until {0}.", c.ExpiresAtUtc.ToLocalTime().ToDate()]);
            return m.Button(L["Start shopping"], "/");
        }, emailOnly: true);
        // The buyer also gets the code when the card was sent to someone else, so they can pass it on if the e-mail is lost.
        if (buyer is not null && c.RecipientEmail is not null)
            Send(buyer, () => Start(L["Your gift card was sent"], L["Hi {0},", buyer.FullName],
                    L["Your gift card of {0} was sent to {1}.", c.InitialAmount.Money(), c.RecipientEmail]).Line($"{L["Gift card code"]}: {c.Code}"), emailOnly: true);
    }

    public async Task GiftCardPurchaseDeclinedAsync(int purchaseId)
    {
        var p = await db.GiftCardPurchases.AsNoTracking().Include(x => x.Buyer).FirstOrDefaultAsync(x => x.GiftCardPurchaseId == purchaseId);
        if (p is null) return;
        Send(p.Buyer, () => Start(L["Your gift card purchase was not accepted"], L["Hi {0},", p.Buyer!.FullName],
            L["We could not accept your gift card purchase of {0} (transfer {1}).", p.Amount.Money(), p.TransferReference])
            .Line($"{L["Reason"]}: {p.Note}").Button(L["Gift cards"], "/GiftCards"));
    }

    public async Task CharityReceivedAsync(int donationId)
    {
        var d = await db.CharityDonations.AsNoTracking().Include(x => x.Donor).Include(x => x.Campaign).FirstOrDefaultAsync(x => x.CharityDonationId == donationId);
        if (d is null || d.Status != DonationStatus.Received) return;
        Send(d.Donor, () =>
        {
            var m = Start(L["Thank you for your gift to {0}", d.Campaign!.Title], L["Hi {0},", d.Donor!.FullName],
                d.Kind == DonationKind.Money
                    ? L["We received your gift of {0} for \"{1}\". Thank you for your kindness.", d.Amount.Money(), d.Campaign.Title]
                    : L["We received your supplies for \"{0}\". Thank you for your kindness.", d.Campaign.Title]);
            m.Line($"{L["Receipt"]} #{d.CharityDonationId} · {(d.ProcessedAtUtc ?? d.CreatedAtUtc).ToLocalTime().ToDate()}");
            if (d.Kind == DonationKind.Supplies) m.Line($"{L["Supplies"]}: {d.AdminNote ?? d.Supplies}");
            else if (!string.IsNullOrWhiteSpace(d.TransferReference)) m.Line($"{L["Transfer reference"]}: {d.TransferReference}");
            return m.Button(L["See the campaign"], "/Charity/Details/" + d.CharityCampaignId);
        });
    }

    public async Task CharityDeclinedAsync(int donationId)
    {
        var d = await db.CharityDonations.AsNoTracking().Include(x => x.Donor).Include(x => x.Campaign).FirstOrDefaultAsync(x => x.CharityDonationId == donationId);
        if (d is null || d.Status != DonationStatus.Declined) return;
        Send(d.Donor, () => Start(L["We could not accept your gift"], L["Hi {0},", d.Donor!.FullName],
            L["We could not accept your gift to \"{0}\".", d.Campaign!.Title]).Line($"{L["Reason"]}: {d.AdminNote}").Button(L["Charity"], "/Charity"));
    }

    public async Task NewReviewAsync(int reviewId)
    {
        var r = await db.Reviews.AsNoTracking().Include(x => x.Product!).ThenInclude(p => p.Seller).FirstOrDefaultAsync(x => x.ReviewId == reviewId);
        if (r?.Product?.Seller is null) return;
        Send(r.Product.Seller, () =>
        {
            var b = Start(L["New {0}-star review for {1}", r.Rating, r.Product.ProductName], L["Hi {0},", r.Product.Seller.FullName],
                $"{new string('★', r.Rating)}{new string('☆', 5 - r.Rating)}");
            if (!string.IsNullOrEmpty(r.Comment)) b.Quote(r.Comment);
            return b.Button(L["Reply to the review"], "/Seller/Reviews");
        });
    }

    public async Task DriverStatusChangedAsync(string driverId)
    {
        var d = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == driverId);
        if (d is null || d.DriverStatus is not (DriverStatus.Approved or DriverStatus.Suspended)) return;
        Send(d, () => d.DriverStatus == DriverStatus.Approved
            ? Start(L["Your driver account is approved"], L["Hi {0},", d.FullName], L["You can now go online and accept deliveries in your provinces."]).Button(L["See delivery jobs"], "/Driver")
            : Start(L["Your driver account was suspended"], L["Hi {0},", d.FullName], L["You can't take deliveries for now. Please contact the marketplace team."]).Done());
    }

    public async Task JobPickedUpAsync(int jobId)
    {
        using var _ = SmsAllowed();
        var j = await db.DeliveryJobs.AsNoTracking().Include(x => x.Order!).ThenInclude(o => o.Buyer).Include(x => x.Driver).Include(x => x.Seller)
            .FirstOrDefaultAsync(x => x.DeliveryJobId == jobId);
        if (j?.Order?.Buyer is null || j.Driver is null) return;
        Send(j.Order.Buyer, () => Start(L["Your parcel from {0} is on the way", j.Seller?.StoreName ?? ""], L["Hi {0},", j.Order.Buyer.FullName],
                L["{0} is bringing your parcel ({1} {2}, {3}).", j.Driver.FullName, j.Driver.VehicleType?.Localized(L) ?? "", j.Driver.VehiclePlate ?? "", j.Driver.PhoneNumber ?? ""])
            .Note(L["Your delivery code is {0}. Give it to the driver only when you have your parcel.", j.Code])
            .Button(L["View your order"], $"/Orders/Details/{j.OrderId}"));
    }

    public async Task SellerDiscountAsync(int orderId, string sellerId)
    {
        using var _ = SmsAllowed();
        var order = await LoadOrder(orderId);
        if (order is null) return;
        var d = await db.OrderSellerDiscounts.AsNoTracking().FirstOrDefaultAsync(x => x.OrderId == orderId && x.SellerId == sellerId);
        var store = order.Items.FirstOrDefault(i => i.SellerId == sellerId)?.Seller?.StoreName ?? "";
        Send(order.Buyer, () =>
        {
            var b = d is null
                ? Start(L["Order {0}: discount from {1} changed", order.OrderNumber, store], L["Hi {0},", order.Buyer!.FullName], L["{0} removed its discount on your order.", store])
                : Start(L["{0} gave you a discount on order {1}", store, order.OrderNumber], L["Hi {0},", order.Buyer!.FullName], L["{0} took {1} off your items.", store, d.Amount.Money()]).Quote(d.Reason);
            b.Line($"{L["New total"]}: {order.TotalAmount.Money()}");
            if (order.Payment is { RefundDue: > 0 }) b.Note(L["A refund of {0} will be sent to you.", order.Payment.RefundDue.Money()]);
            return b.Button(L["View your order"], $"/Orders/Details/{order.OrderId}");
        });
    }

    // ------------------------------------------------------------------ helpers

    public async Task PasswordResetAsync(string userId, string resetPath)
    {
        var u = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId);
        Send(u, () => Start(L["Choose a new password"], L["Hi {0},", u!.FullName],
                L["Someone asked to reset the password of your account. Click the button to choose a new one. The link works for 2 hours."])
            .Note(L["If it wasn't you, ignore this e-mail. Your password stays the same."])
            .Button(L["Choose a new password"], resetPath), emailOnly: true);
    }

    public async Task StaffInviteAsync(string userId, string resetPath)
    {
        var u = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId);
        Send(u, () => Start(L["You were added to the {0} team", store.Value.StoreName], L["Hi {0},", u!.FullName],
                L["An administrator gave you access to the admin area. Click the button to choose your password. The link works for 2 hours."])
            .Note(L["After logging in, you will set up two-step login with an app on your phone."])
            .Button(L["Choose a password"], resetPath), emailOnly: true);
    }

    public async Task ConfirmEmailAsync(string userId, string confirmPath)
    {
        var u = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId);
        Send(u, () => Start(L["Confirm your e-mail address"], L["Hi {0},", u!.FullName],
                L["Thank you for creating an account at {0}. Click the button to confirm your e-mail address. The link works for 3 days.", store.Value.StoreName])
            .Note(L["If you did not create this account, ignore this e-mail."])
            .Button(L["Confirm my e-mail"], confirmPath), emailOnly: true);
    }

    public async Task ReturnUpdatedAsync(int returnId)
    {
        using var _ = SmsAllowed();
        var r = await db.ReturnRequests.AsNoTracking().Include(x => x.Buyer).Include(x => x.Seller)
            .Include(x => x.OrderItem).ThenInclude(i => i!.Order).FirstOrDefaultAsync(x => x.ReturnRequestId == returnId);
        if (r is null) return;
        var product = r.OrderItem!.ProductName;
        var order = r.OrderItem.Order!.OrderNumber;
        var buyerLink = $"/Returns/Details/{r.ReturnRequestId}";
        var sellerLink = $"/Seller/Returns/Details/{r.ReturnRequestId}";
        string Head(string what) => $"{what} · {r.ReturnNumber}";
        MailBuilder Facts(MailBuilder b) => b.Line($"{L["Product"]}: {product} × {r.Quantity}").Line($"{L["Order"]}: {order}").Line($"{L["Reason"]}: {r.Reason.Localized(L)}");

        switch (r.Status)
        {
            case ReturnStatus.Requested:
                Send(r.Seller, () => Facts(Start(Head(L["Return request"]), L["Hi {0},", r.Seller!.FullName], L["A buyer asked to return an item. Please answer within {0} days; after that the buyer can ask us to decide.", store.Value.ReturnAnswerDays]))
                    .Quote(r.Description).Button(L["Answer the request"], sellerLink));
                break;
            case ReturnStatus.Approved:
                Send(r.Buyer, () => Facts(Start(Head(L["Your return was accepted"]), L["Hi {0},", r.Buyer!.FullName], L["Please send the item back as described below. You get your refund when the store receives it."]))
                    .Quote(r.AdminNote ?? r.SellerNote ?? "").Button(L["Open the return"], buyerLink));
                if (r.AdminNote is not null)
                    Send(r.Seller, () => Facts(Start(Head(L["We accepted a return"]), L["Hi {0},", r.Seller!.FullName], L["The marketplace team decided that the buyer may return this item. Confirm when you receive it."]))
                        .Quote(r.AdminNote).Button(L["Open the return"], sellerLink));
                break;
            case ReturnStatus.Rejected:
                Send(r.Buyer, () => Facts(Start(Head(L["The store refused your return"]), L["Hi {0},", r.Buyer!.FullName], L["If you don't agree, you can ask the marketplace team to decide."]))
                    .Quote(r.SellerNote ?? "").Button(L["Open the return"], buyerLink));
                break;
            case ReturnStatus.Disputed:
                var admins = await db.AdminsFor(StaffArea.Support).AsNoTracking().ToListAsync();
                foreach (var a in admins)
                    Send(a, () => Facts(Start(Head(L["A return needs your decision"]), L["Hi {0},", a.FullName], L["The buyer asked the marketplace to decide about this return."]))
                        .Quote(r.Description).Button(L["Decide"], $"/Admin/Returns/Details/{r.ReturnRequestId}"));
                Send(r.Seller, () => Facts(Start(Head(L["The buyer asked us to decide"]), L["Hi {0},", r.Seller!.FullName], L["Our team will look at this return and decide. You can add information by messaging the buyer."]))
                    .Button(L["Open the return"], sellerLink));
                break;
            case ReturnStatus.Refunded:
                Send(r.Buyer, () => Facts(Start(Head(L["Refund on its way"]), L["Hi {0},", r.Buyer!.FullName], L["Your return is accepted. A refund of {0} will be sent to you.", r.RefundAmount.Money()]))
                    .Button(L["Open the return"], buyerLink));
                Send(r.Seller, () => Facts(Start(Head(L["Return refunded"]), L["Hi {0},", r.Seller!.FullName], L["The buyer gets {0} back. {1} is taken from your earnings for this item.", r.RefundAmount.Money(), r.SellerDeduction.Money()]))
                    .Button(L["Open the return"], sellerLink));
                break;
            case ReturnStatus.Closed:
                foreach (var (u, link) in new[] { (r.Buyer, buyerLink), (r.Seller, sellerLink) })
                    Send(u, () => Facts(Start(Head(L["Return closed"]), L["Hi {0},", u!.FullName], L["The marketplace team decided not to accept this return."]))
                        .Quote(r.AdminNote ?? "").Button(L["Open the return"], link));
                break;
            case ReturnStatus.Cancelled:
                Send(r.Seller, () => Facts(Start(Head(L["Return withdrawn"]), L["Hi {0},", r.Seller!.FullName], L["The buyer withdrew this return request. Nothing more to do."])));
                break;
        }
    }

    public Task AccountDeletedAsync(string email, string fullName, string? language)
    {
        // The account is already erased, so a throw-away user carries the address and the language for this one e-mail.
        var who = new ApplicationUser { Id = "deleted-account", FullName = fullName, Email = email, PreferredLanguage = language };
        Send(who, () => Start(L["Your account was deleted"], L["Hi {0},", fullName],
                L["As you asked, we deleted your account and erased your personal information: name, e-mail, phone, addresses, messages and photos. Orders and payments are kept without your name, because accounting rules require it."])
            .Note(L["If you did not ask for this, please contact the marketplace right away."]), emailOnly: true);
        return Task.CompletedTask;
    }

    /// <summary>Runs <paramref name="build"/> in the person's own language, then goes back to the language of the current request.</summary>
    private void InLanguageOf(ApplicationUser user, Action build)
    {
        var (ui, culture) = (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture);
        try
        {
            var lang = Languages.All.Any(l => l.Culture == user.PreferredLanguage) ? user.PreferredLanguage! : Languages.Default;
            CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture = new CultureInfo(lang);
            build();
        }
        catch (Exception ex) { logger.LogError(ex, "Could not compose a push notification for user {UserId}", user.Id); }
        finally { CultureInfo.CurrentUICulture = ui; CultureInfo.CurrentCulture = culture; }
    }

    public async Task ChatMessageAsync(long messageId)
    {
        var m = await db.ChatMessages.AsNoTracking().Include(x => x.Sender).Include(x => x.Conversation!).ThenInclude(c => c.Buyer).Include(x => x.Conversation!).ThenInclude(c => c.Seller)
            .FirstOrDefaultAsync(x => x.ChatMessageId == messageId);
        if (m?.Conversation is not { IsSupport: false } c || m.Sender is null) return;
        var to = c.OtherId(m.SenderId) == c.BuyerId ? c.Buyer : c.Seller;
        if (to is null) return;
        var fromStore = m.SenderId == c.SellerId;
        var who = fromStore && !string.IsNullOrWhiteSpace(c.Seller?.StoreName) ? c.Seller!.StoreName! : m.Sender.FullName;
        var path = $"/Messages/Index/{c.ConversationId}";
        InLanguageOf(to, () => push.Notify(new PushNotice(to.Id, L["{0} sent you a message", who], m.IsVoice ? L["Voice message"] : m.Body, path, $"chat-{c.ConversationId}", 1440, Urgent: true)));
    }

    public async Task JobOpenedAsync(int jobId)
    {
        var job = await db.DeliveryJobs.AsNoTracking().FirstOrDefaultAsync(j => j.DeliveryJobId == jobId);
        if (job is null || job.Status != JobStatus.Open) return;
        // The seller's favourite driver first (only they may take it for a while); otherwise every approved driver who is online in that province.
        var query = db.Users.AsNoTracking().Where(u => u.DriverStatus == DriverStatus.Approved && u.DeletedAtUtc == null);
        var drivers = job.OfferedToDriverId is { } fav
            ? await query.Where(u => u.Id == fav).ToListAsync()
            : (await query.Where(u => u.DriverOnline && u.DriverProvinces != null).ToListAsync()).Where(u => u.DriverProvinceList.Contains(job.Province)).ToList();
        foreach (var d in drivers)
            InLanguageOf(d, () => push.Notify(new PushNotice(d.Id, L["New delivery in {0}", L[job.Province]], L["Delivery fee {0}. Open to accept it.", job.Fee.Money()], "/Driver/Jobs",
                $"job-{job.DeliveryJobId}", TimeToLiveMinutes: job.OfferedToDriverId is not null ? Math.Max(5, store.Value.DriverOfferMinutes) : 30, Urgent: true)));
    }


    public async Task SecurityNoticeAsync(string userId, SecurityEvent what, string? provider = null)
    {
        using var _ = SmsAllowed();
        var u = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId);
        Send(u, () => Start(L["Security notice for your account"], L["Hi {0},", u!.FullName], what switch
            {
                SecurityEvent.TwoFactorOn => L["Two-step login was turned on for your account. From now on you need a code from your authenticator app to log in."],
                SecurityEvent.TwoFactorOff => L["Two-step login was turned off for your account."],
                SecurityEvent.TwoFactorOffByAdmin => L["An administrator turned off two-step login for your account, for example because you lost your phone. Set it up again in My Profile."],
                SecurityEvent.LoginAdded => L["You can now log in to your account with {0}.", provider ?? ""],
                _ => L["Logging in with {0} was removed from your account.", provider ?? ""]
            })
            .Note(L["If it wasn't you, reset your password now and contact us."])
            .Button(L["Open my account"], "/Account/Profile"));
    }

    public async Task SupportMessageAsync(long messageId)
    {
        var m = await db.ChatMessages.AsNoTracking().Include(x => x.Conversation!).ThenInclude(c => c.Seller).FirstOrDefaultAsync(x => x.ChatMessageId == messageId);
        if (m?.Conversation is not { IsSupport: true } c || c.Seller is null) return;
        var member = c.Seller;
        var preview = m.IsVoice ? "🎤" : m.Body.Length > 300 ? m.Body[..300] + "…" : m.Body;
        if (m.SenderId == member.Id)
        {
            var who = !string.IsNullOrEmpty(member.StoreName) && member.SellerStatus != SellerStatus.None ? member.StoreName! : member.FullName;
            var admins = await db.AdminsFor(StaffArea.Support).AsNoTracking().ToListAsync();
            foreach (var a in admins)
                Send(a, () => Start(L["New support message from {0}", who], L["Hi {0},", a.FullName], L["{0} wrote to the marketplace:", who])
                    .Quote(preview).Button(L["Answer"], $"/Admin/Support/Index/{c.ConversationId}"));
        }
        else
        {
            Send(member, () => Start(L["New message from the marketplace"], L["Hi {0},", member.FullName], L["The marketplace team wrote to you:"])
                .Quote(preview).Button(L["Open the chat"], "/Messages/Support"));
        }
    }

    public async Task ProductHiddenAsync(int productId)
    {
        var p = await db.Products.AsNoTracking().Include(x => x.Seller).FirstOrDefaultAsync(x => x.ProductId == productId);
        if (p?.Seller is null) return;
        Send(p.Seller, () =>
        {
            var b = Start(L["Your product was hidden: {0}", p.ProductName], L["Hi {0},", p.Seller.FullName],
                L["The marketplace hid \"{0}\" from buyers after checking reports about it.", p.ProductName]);
            if (!string.IsNullOrEmpty(p.HiddenReason)) b.Line($"{L["Reason"]}: {p.HiddenReason}");
            b.Note(L["If you think this is a mistake, or after you have fixed the product, chat with the marketplace to have it listed again."]);
            return b.Button(L["Chat with the marketplace"], "/Messages/Support");
        });
    }

    public async Task FlashSaleAnnouncedAsync(int flashSaleId)
    {
        var f = await db.FlashSales.AsNoTracking().FirstOrDefaultAsync(x => x.FlashSaleId == flashSaleId);
        if (f is null) return;
        var sellers = await db.Users.AsNoTracking().Where(u => u.SellerStatus == SellerStatus.Approved && (u.LockoutEnd == null || u.LockoutEnd < DateTimeOffset.UtcNow)).ToListAsync();
        foreach (var s in sellers)
            Send(s, () =>
            {
                var b = Start(L["New flash sale: {0}", f.Name], L["Hi {0},", s.FullName],
                    L["The marketplace is running \"{0}\": {1}% off from {2} to {3}.", f.Name, f.DiscountPercent, f.StartsAtUtc.ToLocalTime().ToDateTime(), f.EndsAtUtc.ToLocalTime().ToDateTime()]);
                if (!string.IsNullOrEmpty(f.Description)) b.Quote(f.Description);
                b.Note(L["Choose which of your products join. Buyers see them on the flash sale page with a countdown."]);
                return b.Button(L["Choose products"], "/Seller/FlashSales");
            });
    }

    public async Task ReferralMoneyAsync(string userId, decimal amount, bool inviter)
    {
        var u = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId);
        var isDriver = u is not null && u.DriverStatus != DriverStatus.None;
        Send(u, () => Start(L["You received an invite bonus of {0}", amount.Money()], L["Hi {0},", u!.FullName],
                inviter ? L["Someone you invited is now earning on the marketplace, so you both get {0}.", amount.Money()]
                        : L["Thank you for starting! You and the person who invited you both get {0}.", amount.Money()])
            .Note(L["The bonus is added to your earnings and paid with your next payout."])
            .Button(L["Earnings"], isDriver ? "/Driver/Earnings" : "/Seller/Earnings"));
    }

    public async Task ReferralBonusAsync(string userId, int points, bool inviter)
    {
        var u = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId);
        Send(u, () => Start(L["You received {0} points", points], L["Hi {0},", u!.FullName],
                inviter ? L["A friend you invited received their first order, so you both get {0} points.", points]
                        : L["Thank you for your first order! You and the friend who invited you both get {0} points.", points])
            .Note(L["Use your points for a discount at checkout."])
            .Button(L["My points"], "/Points"));
    }

    public async Task GiveawaySubmittedAsync(int giveawayId)
    {
        var g = await db.Giveaways.AsNoTracking().Include(x => x.Seller).FirstOrDefaultAsync(x => x.GiveawayId == giveawayId);
        if (g is null) return;
        foreach (var a in await db.AdminsFor(StaffArea.Catalogue).AsNoTracking().ToListAsync())
            Send(a, () => Start(L["Store game to approve: {0}", g.Title], L["Hi {0},", a.FullName],
                    L["{0} wants to run \"{1}\" ({2}). Please check the prizes and dates, then approve or reject it.", g.Seller?.StoreName ?? "", g.Title, g.Kind.Localized(L)])
                .Button(L["Check the game"], $"/Admin/Giveaways/Details/{g.GiveawayId}"));
    }

    public async Task BannerRequestSubmittedAsync(int requestId)
    {
        var r = await db.BannerRequests.AsNoTracking().Include(x => x.Seller).Include(x => x.Items).ThenInclude(i => i.Product).FirstOrDefaultAsync(x => x.BannerRequestId == requestId);
        if (r is null) return;
        var names = string.Join(", ", r.Items.Select(i => i.Product?.ProductName));
        foreach (var a in await db.AdminsFor(StaffArea.Catalogue).AsNoTracking().ToListAsync())
            Send(a, () => Start(L["Banner request to check: {0}", names], L["Hi {0},", a.FullName],
                    L["{0} would like \"{1}\" to be shown in a home page banner. Please approve it into a banner, or reject it with a reason.", r.Seller?.StoreName ?? "", names])
                .Button(L["Check the request"], "/Admin/BannerRequests"));
    }

    public async Task BannerRequestReviewedAsync(int requestId)
    {
        var r = await db.BannerRequests.AsNoTracking().Include(x => x.Seller).Include(x => x.Items).ThenInclude(i => i.Product).Include(x => x.Banner).FirstOrDefaultAsync(x => x.BannerRequestId == requestId);
        if (r?.Seller is null) return;
        Send(r.Seller, () =>
        {
            var name = string.Join(", ", r.Items.Select(i => i.Product?.ProductName));
            var b = r.Status == BannerRequestStatus.Approved
                ? Start(L["Your product is in a banner: {0}", name], L["Hi {0},", r.Seller.FullName],
                    L["The marketplace approved \"{0}\". It is now part of the banner \"{1}\" on the home page.", name, r.Banner?.Title ?? ""])
                : Start(L["Your banner request was not approved: {0}", name], L["Hi {0},", r.Seller.FullName],
                    L["The marketplace did not approve \"{0}\" for a banner. You can send a new request.", name]);
            if (!string.IsNullOrEmpty(r.AdminNote)) b.Quote(r.AdminNote);
            return b.Button(L["Open my banner requests"], "/Seller/Promotions");
        });
    }

    public async Task QuestionAskedAsync(int questionId)
    {
        var q = await db.ProductQuestions.AsNoTracking().Include(x => x.Product).ThenInclude(p => p!.Seller).FirstOrDefaultAsync(x => x.ProductQuestionId == questionId);
        var seller = q?.Product?.Seller;
        if (seller is null) return;
        Send(seller, () => Start(L["New question about {0}", q!.Product!.ProductName], L["Hi {0},", seller.FullName],
                L["A buyer asked a question about \"{0}\". Your answer is shown on the product page for everyone.", q.Product.ProductName])
            .Quote(q.Question)
            .Button(L["Answer it"], "/Seller/Questions"));
    }

    public async Task QuestionAnsweredAsync(int questionId)
    {
        var q = await db.ProductQuestions.AsNoTracking().Include(x => x.Asker).Include(x => x.Product).ThenInclude(p => p!.Seller).FirstOrDefaultAsync(x => x.ProductQuestionId == questionId);
        if (q?.Asker is null || q.Product is null) return;
        var store = q.Product.Seller?.StoreName ?? "";
        Send(q.Asker, () => Start(L["{0} answered your question", store], L["Hi {0},", q.Asker.FullName],
                L["Your question about \"{0}\":", q.Product.ProductName])
            .Quote(q.Question)
            .Line(L["Answer from {0}:", store])
            .Quote(q.Answer ?? "")
            .Button(L["See the product"], $"/Products/Details/{q.ProductId}#questions"));
    }

    public async Task StoreNewsAsync(int followId, IReadOnlyList<int> newProductIds, IReadOnlyList<int> saleProductIds)
    {
        var f = await db.StoreFollows.AsNoTracking().Include(x => x.Buyer).Include(x => x.Seller).FirstOrDefaultAsync(x => x.StoreFollowId == followId);
        if (f?.Buyer is null || f.Seller is null) return;
        var ids = newProductIds.Concat(saleProductIds).ToList();
        var products = await db.Products.AsNoTracking().Where(p => ids.Contains(p.ProductId)).ToDictionaryAsync(p => p.ProductId);
        var store = f.Seller.StoreName ?? f.Seller.FullName;
        Send(f.Buyer, () =>
        {
            var b = Start(L["News from {0}", store], L["Hi {0},", f.Buyer.FullName], L["{0}, a store you follow, has something new for you.", store]);
            void List(string title, IReadOnlyList<int> list, bool sale)
            {
                if (list.Count == 0) return;
                b.Line(title);
                foreach (var id in list.Take(ShopperAlertService.MaxListed))
                    if (products.TryGetValue(id, out var p))
                        b.Line(sale ? $"• {p.ProductName} – {L["now {0} (was {1})", p.CurrentPrice.Money(), p.Price.Money()]}" : $"• {p.ProductName} – {p.CurrentPrice.Money()}");
                if (list.Count > ShopperAlertService.MaxListed) b.Line(L["… and {0} more.", list.Count - ShopperAlertService.MaxListed]);
            }
            List(L["New products:"], newProductIds, false);
            List(L["On sale now:"], saleProductIds, true);
            b.Line(L["You get this e-mail because you follow {0}. To stop, open the store page and click \"Following\".", store]);
            return b.Button(L["Visit {0}", store], $"/Products?sellerId={f.SellerId}");
        }, marketing: new Unsub(UnsubscribeKind.StoreNews, f.SellerId));
    }

    public async Task PriceDropAsync(string buyerId, IReadOnlyList<(int ProductId, string Name, decimal Was, decimal Now)> drops)
    {
        var buyer = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == buyerId);
        if (buyer is null || drops.Count == 0) return;
        Send(buyer, () =>
        {
            var b = Start(drops.Count == 1 ? L["Price dropped: {0}", drops[0].Name] : L["{0} items in your wishlist are cheaper now", drops.Count],
                L["Hi {0},", buyer.FullName], L["Good news: prices in your wishlist went down."]);
            foreach (var d in drops.Take(10))
                b.Line($"• {d.Name}: {L["now {0} (was {1})", d.Now.Money(), d.Was.Money()]}");
            if (drops.Count > 10) b.Line(L["… and {0} more.", drops.Count - 10]);
            b.Line(L["Sale prices can end soon. You can switch these e-mails off in My Profile."]);
            return drops.Count == 1 ? b.Button(L["See the product"], $"/Products/Details/{drops[0].ProductId}") : b.Button(L["See my wishlist"], "/Wishlist");
        }, marketing: new Unsub(UnsubscribeKind.PriceAlerts));
    }

    public async Task CartReminderAsync(int cartId, IReadOnlyList<(string Store, string Code, int Percent, DateTime EndsAtUtc)> coupons)
    {
        var cart = await db.Carts.AsNoTracking().Include(c => c.Items).ThenInclude(i => i.Product).FirstOrDefaultAsync(c => c.CartId == cartId);
        if (cart is null || cart.Items.Count == 0) return;
        var buyer = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == cart.BuyerId);
        if (buyer is null) return;
        Send(buyer, () =>
        {
            var b = Start(L["You left items in your cart"], L["Hi {0},", buyer.FullName],
                L["You still have {0} item(s) in your cart. They are waiting for you:", cart.Items.Sum(i => i.Quantity)]);
            foreach (var i in cart.Items.Take(5))
                b.Line($"• {i.Product?.ProductName} × {i.Quantity} – {i.UnitPriceAtAdd.Money()}");
            if (cart.Items.Count > 5) b.Line(L["… and {0} more.", cart.Items.Count - 5]);
            foreach (var c in coupons)
                b.Note(L["{0} gives you {1}% off their items with the code {2} (only for you, until {3}).", c.Store, c.Percent, c.Code, c.EndsAtUtc.ToLocalTime().ToDateTime()]);
            b.Line(L["Prices and stock can change, so don't wait too long. You can switch these e-mails off in My Profile."]);
            return b.Button(L["Finish my order"], "/Cart");
        }, marketing: new Unsub(UnsubscribeKind.CartReminders));
    }

    public async Task ProductCheckedAsync(int productId)
    {
        var p = await db.Products.AsNoTracking().Include(x => x.Seller).FirstOrDefaultAsync(x => x.ProductId == productId);
        if (p?.Seller is null) return;
        Send(p.Seller, () =>
        {
            if (p.Approval == ProductApproval.Approved)
                return Start(L["Your product is approved: {0}", p.ProductName], L["Hi {0},", p.Seller.FullName],
                        L["The marketplace approved \"{0}\". Buyers can see and order it now (when it is listed and in stock).", p.ProductName])
                    .Button(L["See it in the shop"], $"/Products/Details/{p.ProductId}");
            var b = Start(L["Your product was not approved: {0}", p.ProductName], L["Hi {0},", p.Seller.FullName],
                L["The marketplace did not approve \"{0}\". Please fix it and save it again; it is then checked again.", p.ProductName]);
            if (!string.IsNullOrEmpty(p.ApprovalNote)) b.Quote(p.ApprovalNote);
            return b.Button(L["Fix the product"], $"/Seller/Products/Edit/{p.ProductId}");
        });
    }

    public async Task GiveawayReviewedAsync(int giveawayId)
    {
        var g = await db.Giveaways.AsNoTracking().Include(x => x.Seller).FirstOrDefaultAsync(x => x.GiveawayId == giveawayId);
        if (g?.Seller is null) return;
        Send(g.Seller, () =>
        {
            var b = g.Status switch
            {
                GiveawayStatus.Approved => Start(L["Your game was approved: {0}", g.Title], L["Hi {0},", g.Seller.FullName],
                    L["The marketplace approved \"{0}\". It runs from {1} to {2}; buyers get entries for orders delivered in that time.", g.Title, g.StartsAtUtc.ToLocalTime().ToDate(), g.EndsAtUtc.ToLocalTime().AddDays(-1).ToDate()]),
                GiveawayStatus.Stopped => Start(L["Your game was stopped: {0}", g.Title], L["Hi {0},", g.Seller.FullName],
                    L["The marketplace stopped \"{0}\". No more entries or spins are given.", g.Title]),
                _ => Start(L["Your game was not approved: {0}", g.Title], L["Hi {0},", g.Seller.FullName],
                    L["The marketplace did not approve \"{0}\". You can change it and send it again.", g.Title])
            };
            if (!string.IsNullOrEmpty(g.ReviewNote)) b.Quote(g.ReviewNote);
            return b.Button(L["Open my games"], $"/Seller/Giveaways/Details/{g.GiveawayId}");
        });
    }

    public async Task GiveawayEntryAsync(long entryId)
    {
        var e = await db.GiveawayEntries.AsNoTracking().Include(x => x.Buyer).Include(x => x.Order).Include(x => x.Giveaway!).ThenInclude(g => g.Seller)
            .FirstOrDefaultAsync(x => x.GiveawayEntryId == entryId);
        if (e?.Giveaway is not { } g) return;
        var store = g.Seller?.StoreName ?? "";
        Send(e.Buyer, () => g.Kind == GiveawayKind.SpinWheel
            ? Start(L["You have a free spin from {0}", store], L["Hi {0},", e.Buyer!.FullName],
                    L["Thank you for order {0}! Spin the prize wheel of \"{1}\" for a chance to win.", e.Order?.OrderNumber ?? "", g.Title])
                .Note(L["Use it by {0}.", g.EndsAtUtc.AddDays(Giveaway.SpinDaysAfterEnd).ToLocalTime().AddDays(-1).ToDate()])
                .Button(L["Spin now"], "/Games")
            : Start(L["You are in the lucky draw of {0}", store], L["Hi {0},", e.Buyer!.FullName],
                    L["Thank you for order {0}! It gave you one entry in \"{1}\". The winners are picked on {2}.", e.Order?.OrderNumber ?? "", g.Title, g.EndsAtUtc.ToLocalTime().ToDateTime()])
                .Button(L["My games"], "/Games"));
    }

    public async Task PrizeWonAsync(long entryId)
    {
        using var _ = SmsAllowed();
        var e = await db.GiveawayEntries.AsNoTracking().Include(x => x.Buyer).Include(x => x.Prize!).ThenInclude(p => p.Product)
            .Include(x => x.Giveaway!).ThenInclude(g => g.Seller).FirstOrDefaultAsync(x => x.GiveawayEntryId == entryId);
        if (e?.Prize is not { } p || e.Giveaway is not { } g) return;
        var label = p.Type switch
        {
            PrizeType.CouponPercent => L["{0}% off coupon", p.Value.ToString("0.##")].Value,
            PrizeType.CouponAmount => L["{0} off coupon", p.Value.Money()].Value,
            PrizeType.FreeDelivery => L["Free delivery (up to {0})", p.Value.Money()].Value,
            PrizeType.Points => L["{0} points", (int)p.Value].Value,
            _ => L["Free: {0}", p.Product?.ProductName ?? ""].Value
        };
        Send(e.Buyer, () =>
        {
            var b = Start(L["You won: {0}", label], L["Hi {0},", e.Buyer!.FullName],
                L["Congratulations! You won {0} in \"{1}\" from {2}.", label, g.Title, g.Seller?.StoreName ?? ""]);
            if (e.CouponCode is not null) b.Line(L["Your coupon code: {0} (for {1}, valid 30 days).", e.CouponCode, g.Seller?.StoreName ?? ""]);
            if (e.PrizeOrderId is not null) b.Line(L["The store will send it to the address of your order, free of charge."]);
            if (p.Type == PrizeType.Points) b.Line(L["The points are already in your account."]);
            return b.Button(L["My games"], "/Games");
        });
    }

    public async Task GiveawayDrawnAsync(int giveawayId)
    {
        var g = await db.Giveaways.AsNoTracking().Include(x => x.Seller).FirstOrDefaultAsync(x => x.GiveawayId == giveawayId);
        if (g?.Seller is null) return;
        var winners = await db.GiveawayEntries.AsNoTracking().CountAsync(x => x.GiveawayId == giveawayId && x.PrizeId != null);
        Send(g.Seller, () => Start(L["Winners picked: {0}", g.Title], L["Hi {0},", g.Seller.FullName],
                winners > 0 ? L["The lucky draw is done: {0} winner(s) were picked and told. Free products appear in your orders to send.", winners]
                            : L["The lucky draw is done, but nobody had an entry, so there are no winners."])
            .Button(L["See the winners"], $"/Seller/Giveaways/Details/{g.GiveawayId}"));
    }

    public async Task BackInStockAsync(string userId, List<int> productIds)
    {
        using var _ = SmsAllowed();
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId);
        var products = await db.Products.AsNoTracking().Include(p => p.Seller).Where(p => productIds.Contains(p.ProductId)).OrderBy(p => p.ProductName).ToListAsync();
        if (user is null || products.Count == 0) return;
        Send(user, () =>
        {
            var b = Start(products.Count == 1 ? L["Back in stock: {0}", products[0].ProductName] : L["{0} products you wanted are back in stock", products.Count],
                L["Hi {0},", user.FullName], L["Good news! You can buy these again:"]);
            foreach (var p in products) b.Line($"• {p.ProductName} — {p.CurrentPrice.Money()} ({p.Seller?.StoreName})");
            b.Note(L["Stock can run out quickly."]);
            return b.Button(L["Buy now"], $"/Products/Details/{products[0].ProductId}");
        });
    }

    public Task<int> OrderIdOfItemAsync(int orderItemId) => db.OrderItems.Where(i => i.OrderItemId == orderItemId).Select(i => i.OrderId).FirstOrDefaultAsync();

    private void NotifySellersOfNewOrder(Order order)
    {
        foreach (var group in order.Items.Where(i => i.FulfilmentStatus != FulfilmentStatus.Cancelled).GroupBy(i => i.SellerId))
        {
            var seller = group.First().Seller;
            Send(seller, () =>
            {
                var b = Start(L["New order {0}", order.OrderNumber], L["Hi {0},", seller!.FullName], L["You have a new order to ship:"]);
                Items(b, group, showSeller: false);
                b.Line($"{L["Ship to"]}: {order.RecipientName} · {order.Phone} · {order.ShippingAddress}");
                if (order.DeliverySlot != DeliverySlot.Any) b.Line($"{L["Delivery time"]}: {order.DeliverySlot.Localized(L)}");
                return b.Button(L["Open the order"], $"/Seller/Orders/Details/{order.OrderId}");
            });
        }
    }

    private Task<Order?> LoadOrder(int id) => db.Orders.AsNoTracking()
        .Include(o => o.Buyer).Include(o => o.Payment).Include(o => o.Items).ThenInclude(i => i.Seller)
        .Include(o => o.Coupons).Include(o => o.SellerDiscounts)
        .FirstOrDefaultAsync(o => o.OrderId == id);

    /// <summary>Builds the e-mail in the recipient's language, then queues it.</summary>
    /// <summary>Only order, payment, delivery, return and security messages may go out by SMS (each SMS costs money), never news or reminders.</summary>
    private bool smsAllowed;
    private SmsScope SmsAllowed() { smsAllowed = true; return new SmsScope(this); }
    private readonly struct SmsScope(Notifier n) : IDisposable { public void Dispose() => n.smsAllowed = false; }

    /// <summary>Marketing e-mails (reminders, price drops, store news) carry an unsubscribe link and the List-Unsubscribe headers.</summary>
    private record Unsub(UnsubscribeKind Kind, string? StoreId = null);

    private void Send(ApplicationUser? to, Func<MailBuilder> compose, bool emailOnly = false, Unsub? marketing = null)
    {
        if (to is null) return;
        // Accounts made with a phone number have no e-mail: they get the subject line by SMS instead (not password links).
        var bySms = smsAllowed && to.Email is null && !emailOnly && to.LoginPhone is not null && smsSettings.Value.OrderUpdates;
        if (to.Email is null && !bySms && to.TelegramChatId is null) return;
        var (ui, culture) = (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture);
        try
        {
            var lang = Languages.All.Any(l => l.Culture == to.PreferredLanguage) ? to.PreferredLanguage! : Languages.Default;
            CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture = new CultureInfo(lang);
            var mail = compose();
            if (to.Email is not null)
            {
                var baseUrl = BaseUrl;
                var unsubUrl = marketing is not null && baseUrl.Length > 0 ? $"{baseUrl}/unsubscribe/{unsubscribe.CreateToken(to.Id, marketing.Kind, marketing.StoreId)}" : null;
                queue.Enqueue(new EmailMessage(to.Email, to.FullName, mail.Subject,
                    mail.Html(store.Value.StoreName, baseUrl, L["You receive this e-mail because you have an account at {0}.", store.Value.StoreName], unsubUrl, L["Unsubscribe from these e-mails"]), unsubUrl));
            }
            if (bySms) sms.Enqueue(new SmsMessage(to.LoginPhone!, mail.Sms(store.Value.StoreName, BaseUrl)));
            // The same notification on Telegram, when the user connected it (never for password links).
            if (!emailOnly && to.TelegramChatId is { } chat) telegram.Enqueue(mail.Telegram(chat, BaseUrl));
            // And on the person's phones and browsers that turned notifications on. Not for marketing (reminders, price drops, store news) and never for password links.
            if (!emailOnly && marketing is null) push.Notify(new PushNotice(to.Id, mail.Subject, mail.PushBody(), mail.ButtonPath ?? "/", $"n-{mail.Subject.GetHashCode():x}"));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not compose a notification for user {UserId}", to.Id);
        }
        finally
        {
            CultureInfo.CurrentUICulture = ui; CultureInfo.CurrentCulture = culture;
        }
    }

    private static MailBuilder Start(string subject, string greeting, string intro) => new MailBuilder(subject).Line(greeting).Line(intro);

    private void Items(MailBuilder b, IEnumerable<OrderItem> items, bool showSeller)
    {
        var sb = new StringBuilder("<table style=\"width:100%;border-collapse:collapse;margin:12px 0;font-size:14px\">");
        foreach (var i in items)
        {
            var name = WebUtility.HtmlEncode(i.ProductName) + (showSeller && i.Seller?.StoreName is { } s ? $"<br><span style=\"color:#6c757d;font-size:12px\">{WebUtility.HtmlEncode(s)}</span>" : "");
            var style = i.FulfilmentStatus == FulfilmentStatus.Cancelled ? "text-decoration:line-through;color:#6c757d;" : "";
            sb.Append($"<tr style=\"{style}\"><td style=\"padding:6px 0;border-bottom:1px solid #eee\">{name}</td><td style=\"padding:6px;border-bottom:1px solid #eee;text-align:center\">× {i.Quantity}</td><td style=\"padding:6px 0;border-bottom:1px solid #eee;text-align:right\">{i.LineTotal.Money()}</td></tr>");
        }
        b.Raw(sb.Append("</table>").ToString(), string.Join("\n", items.Select(i =>
            $"{(i.FulfilmentStatus == FulfilmentStatus.Cancelled ? "✖ " : "• ")}{i.ProductName} × {i.Quantity} — {i.LineTotal.Money()}")));
    }

    private void Totals(MailBuilder b, Order o)
    {
        var rows = new List<(string, string)> { (L["Subtotal"], o.Subtotal.Money()) };
        foreach (var d in OrderMoney.Discounts(o))
            rows.Add((System.Net.WebUtility.HtmlEncode(OrderMoney.Label(d, L)), "−" + d.Amount.Money()));
        var perStore = o.Province is null ? [] : o.Items.Where(i => i.FulfilmentStatus != FulfilmentStatus.Cancelled)
            .GroupBy(i => i.SellerId).Select(g => (Store: g.First().Seller?.StoreName ?? "", Fee: g.Sum(i => i.DeliveryShare))).ToList();
        var where = o.Province is null ? "" : $" ({L[o.Province]})";
        if (perStore.Count > 1)
            foreach (var (store, fee) in perStore) rows.Add(($"{L["Delivery"]} · {System.Net.WebUtility.HtmlEncode(store)}{where}", fee == 0 ? L["Free"] : fee.Money()));
        else rows.Add((L["Delivery"] + where, o.DeliveryFee == 0 ? L["Free"] : o.DeliveryFee.Money()));
        rows.Add(($"<strong>{L["Total"]}</strong>", $"<strong>{o.TotalAmount.Money()}</strong>"));
        if (o.VatAmount > 0) rows.Add((L["Prices include VAT"], o.VatAmount.Money()));
        if (o.GiftCardAmount > 0)
        {
            rows.Add((L["Paid with gift card"], "−" + o.GiftCardOutstanding.Money()));
            rows.Add((L["Left to pay"], o.CashDue.Money()));
        }
        b.Raw("<table style=\"width:100%;font-size:14px\">" + string.Concat(rows.Select(r => $"<tr><td>{r.Item1}</td><td style=\"text-align:right\">{r.Item2}</td></tr>")) + "</table>",
            $"{L["Total"]}: {o.TotalAmount.Money()}");
    }
}

/// <summary>Very small HTML e-mail builder with inline styles (what e-mail clients understand).</summary>
public class MailBuilder(string subject)
{
    private readonly StringBuilder body = new();
    private readonly List<string> text = [];   // plain copy for Telegram
    private (string Text, string Path)? button;
    public string Subject { get; } = subject;

    public MailBuilder Line(string t) { body.Append($"<p style=\"margin:0 0 12px\">{WebUtility.HtmlEncode(t)}</p>"); text.Add(t); return this; }
    public MailBuilder Note(string t) { body.Append($"<p style=\"margin:0 0 12px;padding:10px 12px;background:#fff8e1;border-radius:6px\">{WebUtility.HtmlEncode(t)}</p>"); text.Add("💡 " + t); return this; }
    public MailBuilder Quote(string t) { if (string.IsNullOrWhiteSpace(t)) return this; body.Append($"<blockquote style=\"margin:0 0 12px;padding:8px 12px;border-left:3px solid #ffc107;color:#444\">{WebUtility.HtmlEncode(t)}</blockquote>"); text.Add("“" + t + "”"); return this; }
    /// <param name="plain">The same content as plain text, for Telegram (null = left out there).</param>
    public MailBuilder Raw(string html, string? plain = null) { body.Append(html); if (plain is not null) text.Add(plain); return this; }
    public MailBuilder Button(string text, string path) { button = (text, path); return this; }

    /// <summary>The page a tap on the notification opens (the button's address), or null.</summary>
    public string? ButtonPath => button?.Path;

    /// <summary>One line for a phone notification: the first line after the greeting.</summary>
    public string PushBody() => text.Skip(1).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t)) ?? "";
    public MailBuilder Done() => this;

    /// <summary>The notification as a Telegram message: bold title, the lines, and the button as a link.</summary>
    /// <summary>One short text: "OnlineStore: {subject} {link}". Kept short because every 70 Khmer characters is one more SMS.</summary>
    public string Sms(string storeName, string baseUrl) =>
        $"{storeName}: {Subject}" + (button is { } b && !string.IsNullOrEmpty(baseUrl) ? $" {baseUrl.TrimEnd('/')}{b.Path}" : "");

    public TelegramMessage Telegram(long chatId, string baseUrl)
    {
        var html = $"<b>{WebUtility.HtmlEncode(Subject)}</b>\n\n" + string.Join("\n\n", text.Select(WebUtility.HtmlEncode));
        string? url = button is { } b && !string.IsNullOrEmpty(baseUrl) ? baseUrl + b.Path : null;
        // Telegram shows a button only for public https addresses; otherwise the address is written out.
        if (url is not null && !(Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == "https" && !u.IsLoopback))
            html += $"\n\n{WebUtility.HtmlEncode(button!.Value.Text)}: {WebUtility.HtmlEncode(url)}";
        if (html.Length > 4000) html = html[..4000] + "…";   // Telegram's limit is 4096 characters
        return new TelegramMessage(chatId, html, button?.Text, url);
    }

    public string Html(string storeName, string baseUrl, string footer, string? unsubscribeUrl = null, string? unsubscribeText = null)
    {
        var unsub = unsubscribeUrl is not null && unsubscribeText is not null
            ? $"<p style=\"color:#6c757d;font-size:12px;text-align:center;margin-top:4px\"><a href=\"{WebUtility.HtmlEncode(unsubscribeUrl)}\" style=\"color:#6c757d\">{WebUtility.HtmlEncode(unsubscribeText)}</a></p>"
            : "";
        var btn = button is { } b && !string.IsNullOrEmpty(baseUrl)
            ? $"<p style=\"margin:20px 0\"><a href=\"{baseUrl}{b.Path}\" style=\"background:#F4B942;color:#253D30;padding:10px 18px;border-radius:6px;text-decoration:none;font-weight:600\">{WebUtility.HtmlEncode(b.Text)}</a></p>"
            : "";
        return $"""
            <!doctype html><html><body style="margin:0;background:#f4f5f7;font-family:'Noto Sans','Noto Sans Khmer','Noto Sans SC',Arial,sans-serif;color:#212529">
            <div style="max-width:560px;margin:0 auto;padding:24px 12px">
              <div style="background:#253D30;color:#fff;padding:14px 20px;border-radius:8px 8px 0 0;font-weight:700;font-size:18px">🛍 {WebUtility.HtmlEncode(storeName)}</div>
              <div style="background:#fff;padding:20px;border-radius:0 0 8px 8px;font-size:15px;line-height:1.5">
                <h1 style="font-size:18px;margin:0 0 14px">{WebUtility.HtmlEncode(Subject)}</h1>
                {body}{btn}
              </div>
              <p style="color:#6c757d;font-size:12px;text-align:center;margin-top:12px">{WebUtility.HtmlEncode(footer)}</p>
              {unsub}
            </div></body></html>
            """;
    }
}
