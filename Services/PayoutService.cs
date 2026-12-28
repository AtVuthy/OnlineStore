using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using OnlineStore.Data;
using OnlineStore.Helpers;
using OnlineStore.Localization;
using OnlineStore.Models;

namespace OnlineStore.Services;

public class EarningsSummary
{
    /// <summary>Delivered, paid, past the holding period and not yet requested.</summary>
    public decimal Available { get; set; }
    /// <summary>Sold but not payable yet (not delivered, not paid, or still in the holding period).</summary>
    public decimal Pending { get; set; }
    public decimal Requested { get; set; }
    public decimal PaidOut { get; set; }
    public decimal CommissionPaid { get; set; }
    /// <summary>Invite bonuses waiting to be paid (already included in Available).</summary>
    public decimal ReferralBonus { get; set; }
    /// <summary>Banner fees waiting to be taken off (already subtracted from Available).</summary>
    public decimal BannerFees { get; set; }
    public List<OrderItem> AvailableLines { get; set; } = [];
    public List<OrderItem> PendingLines { get; set; } = [];
    public List<SellerPayout> Payouts { get; set; } = [];
}

public class DriverEarnings
{
    /// <summary>Delivery fees that can be paid out now (delivered, cash handed in, past the holding period).</summary>
    public decimal Available { get; set; }
    public decimal Pending { get; set; }
    public decimal Requested { get; set; }
    public decimal PaidOut { get; set; }
    /// <summary>Cash on delivery collected and not handed in yet.</summary>
    public decimal CashHeld { get; set; }
    /// <summary>Invite bonuses waiting to be paid (already included in Available).</summary>
    public decimal ReferralBonus { get; set; }
    public List<DeliveryJob> AvailableJobs { get; set; } = [];
    public List<DeliveryJob> PendingJobs { get; set; } = [];
    public List<SellerPayout> Payouts { get; set; } = [];
}

public interface IPayoutService
{
    Task<EarningsSummary> SummaryAsync(string sellerId);
    Task<DriverEarnings> DriverSummaryAsync(string driverId);
    Task<ServiceResult<SellerPayout>> RequestAsync(string sellerId);
    Task<ServiceResult> MarkPaidAsync(int payoutId, string adminUser, string? reference);
    Task<ServiceResult> RejectAsync(int payoutId, string adminUser, string? reason);
}

/// <summary>
/// The marketplace collects every payment and pays sellers their earnings (line total − seller-funded discount − commission)
/// for lines that are delivered, paid and older than PayoutHoldDays.
/// </summary>
public class PayoutService(ApplicationDbContext db, IOptions<StoreSettings> options, INotifier notifier, IStringLocalizer<SharedResource> L, ILogger<PayoutService> logger) : IPayoutService
{
    private StoreSettings S => options.Value;

    /// <summary>Driver: delivered jobs past the holding period whose cash (if any) was handed in.</summary>
    private IQueryable<DeliveryJob> EligibleJobs(string driverId)
    {
        var cutoff = DateTime.UtcNow.AddDays(-S.PayoutHoldDays);
        return db.DeliveryJobs.Where(j => j.DriverId == driverId && j.PayoutId == null && j.Status == JobStatus.Delivered && j.Fee > 0
                                          && j.DeliveredAtUtc <= cutoff && (j.CashCollected == 0 || j.CashSettledAtUtc != null));
    }

    public async Task<DriverEarnings> DriverSummaryAsync(string driverId)
    {
        var available = await EligibleJobs(driverId).AsNoTracking().Include(j => j.Order).Include(j => j.Seller).OrderBy(j => j.DeliveredAtUtc).ToListAsync();
        var ids = available.Select(j => j.DeliveryJobId).ToHashSet();
        var pending = (await db.DeliveryJobs.AsNoTracking().Include(j => j.Order).Include(j => j.Seller)
                .Where(j => j.DriverId == driverId && j.PayoutId == null && j.Status != JobStatus.Cancelled && j.Fee > 0)
                .OrderByDescending(j => j.CreatedAtUtc).ToListAsync())
            .Where(j => !ids.Contains(j.DeliveryJobId)).ToList();
        var payouts = await db.SellerPayouts.AsNoTracking().Where(p => p.SellerId == driverId).OrderByDescending(p => p.RequestedAtUtc).ToListAsync();
        var bonus = await db.ReferralRewards.Where(r => r.UserId == driverId && r.PayoutId == null).SumAsync(r => (decimal?)r.Amount) ?? 0;
        return new DriverEarnings
        {
            ReferralBonus = bonus,
            Available = available.Sum(j => j.Fee) + bonus, AvailableJobs = available,
            Pending = pending.Sum(j => j.Fee), PendingJobs = pending,
            Requested = payouts.Where(p => p.Status == PayoutStatus.Requested).Sum(p => p.Amount),
            PaidOut = payouts.Where(p => p.Status == PayoutStatus.Paid).Sum(p => p.Amount),
            CashHeld = await db.DeliveryJobs.Where(j => j.DriverId == driverId && j.Status == JobStatus.Delivered && j.CashSettledAtUtc == null).SumAsync(j => (decimal?)j.CashCollected) ?? 0,
            Payouts = payouts
        };
    }

    /// <summary>Approved banner requests whose fee is not taken off a payout yet.</summary>
    private IQueryable<BannerRequest> UnpaidFees(string sellerId) =>
        db.BannerRequests.Where(r => r.SellerId == sellerId && r.Status == BannerRequestStatus.Approved && r.FeePayoutId == null && r.FeeCharged > 0);

    private IQueryable<OrderItem> Eligible(string sellerId)
    {
        var cutoff = DateTime.UtcNow.AddDays(-S.PayoutHoldDays);
        // Lines with a return still being decided wait until it is finished.
        return db.OrderItems.Where(i => i.SellerId == sellerId && i.PayoutId == null && i.FulfilmentStatus == FulfilmentStatus.Delivered
                                        && i.DeliveredAtUtc <= cutoff && i.Order!.Payment!.Status == PaymentStatus.Paid
                                        && !i.Returns.Any(r => r.Status == ReturnStatus.Requested || r.Status == ReturnStatus.Approved
                                                               || r.Status == ReturnStatus.Rejected || r.Status == ReturnStatus.Disputed));
    }

    public async Task<EarningsSummary> SummaryAsync(string sellerId)
    {
        var available = await Eligible(sellerId).AsNoTracking().Include(i => i.Order).OrderBy(i => i.DeliveredAtUtc).ToListAsync();
        var availableIds = available.Select(i => i.OrderItemId).ToHashSet();
        var pending = (await db.OrderItems.AsNoTracking().Include(i => i.Order!).ThenInclude(o => o.Payment)
                .Where(i => i.SellerId == sellerId && i.PayoutId == null && i.FulfilmentStatus != FulfilmentStatus.Cancelled && i.Order!.Status != OrderStatus.Cancelled)
                .OrderByDescending(i => i.Order!.CreatedAtUtc).ToListAsync())
            .Where(i => !availableIds.Contains(i.OrderItemId)).ToList();
        var payouts = await db.SellerPayouts.AsNoTracking().Where(p => p.SellerId == sellerId).OrderByDescending(p => p.RequestedAtUtc).ToListAsync();
        var bonus = await db.ReferralRewards.Where(r => r.UserId == sellerId && r.PayoutId == null).SumAsync(r => (decimal?)r.Amount) ?? 0;
        var fees = await UnpaidFees(sellerId).SumAsync(r => r.FeeCharged) ?? 0;
        return new EarningsSummary
        {
            ReferralBonus = bonus, BannerFees = fees,
            Available = Math.Max(0, available.Sum(i => i.SellerEarning) + bonus - fees),
            AvailableLines = available,
            Pending = pending.Sum(i => i.SellerEarning),
            PendingLines = pending,
            Requested = payouts.Where(p => p.Status == PayoutStatus.Requested).Sum(p => p.Amount),
            PaidOut = payouts.Where(p => p.Status == PayoutStatus.Paid).Sum(p => p.Amount),
            CommissionPaid = await db.OrderItems.Where(i => i.SellerId == sellerId && i.Payout!.Status == PayoutStatus.Paid).SumAsync(i => (decimal?)i.CommissionAmount) ?? 0,
            Payouts = payouts
        };
    }

    public async Task<ServiceResult<SellerPayout>> RequestAsync(string sellerId)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var seller = await db.Users.FirstOrDefaultAsync(u => u.Id == sellerId);
        if (seller is null) return ServiceResult<SellerPayout>.Fail(L["Seller not found."]);
        if (string.IsNullOrWhiteSpace(seller.PayoutBankName) || string.IsNullOrWhiteSpace(seller.PayoutAccountName) || string.IsNullOrWhiteSpace(seller.PayoutAccountNumber))
            return ServiceResult<SellerPayout>.Fail(L["Please save your bank account for payouts first."]);
        if (await db.SellerPayouts.AnyAsync(p => p.SellerId == sellerId && p.Status == PayoutStatus.Requested))
            return ServiceResult<SellerPayout>.Fail(L["You already have a payout request waiting. Please wait until it is processed."]);
        // Drivers are paid their delivery fees; sellers their sales.
        var isDriver = seller.DriverStatus != DriverStatus.None;
        var lines = isDriver ? [] : await Eligible(sellerId).ToListAsync();
        var jobs = isDriver ? await EligibleJobs(sellerId).ToListAsync() : [];
        var rewards = await db.ReferralRewards.Where(r => r.UserId == sellerId && r.PayoutId == null).ToListAsync();
        var fees = isDriver ? [] : await UnpaidFees(sellerId).ToListAsync();
        var amount = (isDriver ? jobs.Sum(j => j.Fee) : lines.Sum(i => i.SellerEarning)) + rewards.Sum(r => r.Amount) - fees.Sum(f => f.FeeCharged ?? 0);
        if (amount < S.MinimumPayout || amount <= 0)
            return ServiceResult<SellerPayout>.Fail(L["You need at least {0} available to request a payout.", S.MinimumPayout.Money()]);
        var payout = new SellerPayout
        {
            SellerId = sellerId, Amount = amount, Items = lines, Jobs = jobs, Rewards = rewards, BannerFees = fees,
            BankName = seller.PayoutBankName!, AccountName = seller.PayoutAccountName!, AccountNumber = seller.PayoutAccountNumber!
        };
        db.SellerPayouts.Add(payout);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        logger.LogInformation("Payout {Id} of {Amount} requested by seller {Seller}", payout.PayoutId, amount, sellerId);
        return ServiceResult<SellerPayout>.Ok(payout);
    }

    public async Task<ServiceResult> MarkPaidAsync(int payoutId, string adminUser, string? reference)
    {
        if (string.IsNullOrWhiteSpace(reference)) return ServiceResult.Fail(L["Please enter the bank transfer reference."]);
        var p = await db.SellerPayouts.FirstOrDefaultAsync(x => x.PayoutId == payoutId);
        if (p is null) return ServiceResult.Fail(L["Payout not found."]);
        if (p.Status != PayoutStatus.Requested) return ServiceResult.Fail(L["This payout was already processed."]);
        p.Status = PayoutStatus.Paid;
        p.ProcessedAtUtc = DateTime.UtcNow;
        p.ProcessedBy = adminUser;
        p.Note = reference.Trim();
        await db.SaveChangesAsync();
        await Notify(payoutId);
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> RejectAsync(int payoutId, string adminUser, string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) return ServiceResult.Fail(L["Please write the reason."]);
        var p = await db.SellerPayouts.Include(x => x.Items).Include(x => x.Jobs).Include(x => x.Rewards).Include(x => x.BannerFees).FirstOrDefaultAsync(x => x.PayoutId == payoutId);
        if (p is null) return ServiceResult.Fail(L["Payout not found."]);
        if (p.Status != PayoutStatus.Requested) return ServiceResult.Fail(L["This payout was already processed."]);
        p.Status = PayoutStatus.Rejected;
        p.ProcessedAtUtc = DateTime.UtcNow;
        p.ProcessedBy = adminUser;
        p.Note = reason.Trim();
        foreach (var i in p.Items) i.PayoutId = null; // the money is available again
        foreach (var j in p.Jobs) j.PayoutId = null;
        foreach (var r in p.Rewards) r.PayoutId = null;
        foreach (var f in p.BannerFees) f.FeePayoutId = null;   // the fee waits for the next payout
        await db.SaveChangesAsync();
        await Notify(payoutId);
        return ServiceResult.Ok();
    }

    private async Task Notify(int payoutId)
    {
        try { await notifier.PayoutProcessedAsync(payoutId); } catch (Exception ex) { logger.LogError(ex, "Payout notification failed"); }
    }
}
