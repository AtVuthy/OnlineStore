using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OnlineStore.Data;
using OnlineStore.Models;
using OnlineStore.Models.ViewModels;

namespace OnlineStore.Services;

public interface IReferralRewardService
{
    /// <summary>Gives the invite bonus to invited sellers / drivers whose first sale or delivery is payable, and to whoever invited them.</summary>
    Task SweepAsync(CancellationToken ct = default);
    /// <summary>The numbers and links for the "Invite a seller or a driver" card. registerUrl is the sign-up page address.</summary>
    Task<InviteCardModel> CardAsync(string userId, string registerUrl);
}

/// <summary>
/// Invite a seller or a driver: when the new partner's FIRST SALE (at least "smallest first order") or FIRST DELIVERY is already payable
/// (delivered, paid, past the holding period, no open return, cash handed in, and not bought/ordered by the inviter themself),
/// the partner and the inviter both get the bonus once. Sellers/drivers who invited receive money in their payout;
/// a buyer who invited gets points instead (buyers have no payouts).
/// </summary>
public class ReferralRewardService(ApplicationDbContext db, IMarketplaceSettings settings, ILoyaltyService loyalty, IOptions<StoreSettings> store, INotifier notifier, ILogger<ReferralRewardService> logger) : IReferralRewardService
{
    public async Task<InviteCardModel> CardAsync(string userId, string registerUrl)
    {
        var s = await settings.GetAsync();
        var code = await loyalty.ReferralCodeAsync(userId);
        var joined = db.Users.Where(u => u.ReferredById == userId && (u.SellerStatus != SellerStatus.None || u.DriverStatus != DriverStatus.None));
        return new InviteCardModel
        {
            SellerUrl = $"{registerUrl}?seller=true&ref={code}",
            DriverUrl = $"{registerUrl}?driver=true&ref={code}",
            SellerBonus = s.SellerReferralBonus, DriverBonus = s.DriverReferralBonus, MinOrder = s.ReferralMinOrder,
            Joined = await joined.CountAsync(),
            Rewarded = await joined.CountAsync(u => u.ReferralRewarded),
            Earned = await db.ReferralRewards.Where(r => r.UserId == userId && r.ForInviter).SumAsync(r => (decimal?)r.Amount) ?? 0
        };
    }

    public async Task SweepAsync(CancellationToken ct = default)
    {
        var s = await settings.GetAsync();
        var cutoff = DateTime.UtcNow.AddDays(-store.Value.PayoutHoldDays);
        var candidates = await db.Users
            .Where(u => u.ReferredById != null && !u.ReferralRewarded && (u.SellerStatus == SellerStatus.Approved || u.DriverStatus == DriverStatus.Approved))
            .Take(200).ToListAsync(ct);
        var told = new List<(string UserId, decimal Amount, bool Inviter)>();
        var points = new List<(string UserId, int Points)>();
        foreach (var u in candidates)
        {
            var inviterId = u.ReferredById!;
            decimal bonus;
            bool earned;
            if (u.SellerStatus == SellerStatus.Approved)
            {
                bonus = s.SellerReferralBonus;
                if (bonus <= 0) continue;
                var sold = await db.OrderItems.Where(i => i.SellerId == u.Id && i.FulfilmentStatus == FulfilmentStatus.Delivered && i.DeliveredAtUtc <= cutoff
                        && i.Order!.Payment!.Status == PaymentStatus.Paid && i.Order.BuyerId != u.Id && i.Order.BuyerId != inviterId
                        && !i.Returns.Any(r => r.Status == ReturnStatus.Requested || r.Status == ReturnStatus.Approved || r.Status == ReturnStatus.Rejected || r.Status == ReturnStatus.Disputed))
                    .SumAsync(i => (decimal?)(i.UnitPrice * i.Quantity - i.DiscountAmount), ct) ?? 0;
                earned = sold >= s.ReferralMinOrder && sold > 0;
            }
            else
            {
                bonus = s.DriverReferralBonus;
                if (bonus <= 0) continue;
                earned = await db.DeliveryJobs.AnyAsync(j => j.DriverId == u.Id && j.Status == JobStatus.Delivered && j.Fee > 0 && j.DeliveredAtUtc <= cutoff
                        && (j.CashCollected == 0 || j.CashSettledAtUtc != null) && j.Order!.BuyerId != u.Id && j.Order.BuyerId != inviterId, ct);
            }
            if (!earned) continue;

            u.ReferralRewarded = true;
            db.ReferralRewards.Add(new ReferralReward { UserId = u.Id, FriendId = u.Id, ForInviter = false, Amount = bonus, Note = "Joined with an invite" });
            told.Add((u.Id, bonus, false));
            var inviter = await db.Users.FirstOrDefaultAsync(x => x.Id == inviterId, ct);
            if (inviter is null) continue;
            if (inviter.SellerStatus == SellerStatus.Approved || inviter.DriverStatus == DriverStatus.Approved)
            {
                db.ReferralRewards.Add(new ReferralReward { UserId = inviter.Id, FriendId = u.Id, ForInviter = true, Amount = bonus, Note = u.StoreName ?? u.FullName });
                told.Add((inviter.Id, bonus, true));
            }
            else if (s.LoyaltyEnabled && s.ReferralBonusPoints > 0)
            {
                // A buyer invited a partner: buyers cannot be paid out, so they get invite points.
                db.PointsTransactions.Add(new PointsTransaction { UserId = inviter.Id, Points = s.ReferralBonusPoints, Reason = PointsReason.ReferralBonus, Note = u.StoreName ?? u.FullName });
                points.Add((inviter.Id, s.ReferralBonusPoints));
            }
        }
        if (told.Count == 0 && points.Count == 0) return;
        await db.SaveChangesAsync(ct);
        foreach (var (userId, amount, inviter) in told)
        {
            try { await notifier.ReferralMoneyAsync(userId, amount, inviter); }
            catch (Exception ex) { logger.LogWarning(ex, "Invite bonus e-mail failed"); }
        }
        foreach (var (userId, p) in points)
        {
            try { await notifier.ReferralBonusAsync(userId, p, inviter: true); }
            catch (Exception ex) { logger.LogWarning(ex, "Invite bonus e-mail failed"); }
        }
    }
}
