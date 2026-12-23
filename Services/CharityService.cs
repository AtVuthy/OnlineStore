using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using OnlineStore.Data;
using OnlineStore.Helpers;
using OnlineStore.Localization;
using OnlineStore.Models;

namespace OnlineStore.Services;

public record CharityTotals(decimal Raised, int People, int SuppliesGifts);

/// <summary>A name on the public thank-you list.</summary>
public record CharityThanks(string Name, DonationKind Kind, decimal Amount, string? Supplies, string? Message, DateTime AtUtc);

public interface ICharityService
{
    Task<ServiceResult<CharityDonation>> GiveMoneyAsync(string donorId, int campaignId, decimal amount, string? transferReference, string? message, bool anonymous);
    Task<ServiceResult<CharityDonation>> GiveSuppliesAsync(string donorId, int campaignId, string? supplies, HandOver? handOver, string? address, string? phone, string? message, bool anonymous);
    /// <summary>One form: money, supplies or both (saved together as separate gifts, or not at all).</summary>
    Task<ServiceResult<List<CharityDonation>>> GiveAsync(string donorId, int campaignId, decimal? amount, string? transferReference,
        string? supplies, HandOver? handOver, string? address, string? phone, string? message, bool anonymous);
    /// <param name="receivedAmount">Money: what really arrived (default: what the donor said).</param>
    Task<ServiceResult> ConfirmAsync(int donationId, string admin, decimal? receivedAmount, string? note);
    Task<ServiceResult> DeclineAsync(int donationId, string admin, string? reason);
    Task<CharityTotals> TotalsAsync(int campaignId);
    Task<List<CharityThanks>> ThanksAsync(int campaignId, int take = 50);
}

public class CharityService(ApplicationDbContext db, INotifier notifier, IStringLocalizer<SharedResource> L, ILogger<CharityService> logger) : ICharityService
{
    public async Task<ServiceResult<CharityDonation>> GiveMoneyAsync(string donorId, int campaignId, decimal amount, string? transferReference, string? message, bool anonymous)
    {
        var (campaign, error) = await OpenCampaignAsync(campaignId, donorId, 1);
        if (campaign is null) return ServiceResult<CharityDonation>.Fail(error!);
        var (d, problem) = BuildMoney(donorId, campaignId, amount, transferReference, message, anonymous);
        if (d is null) return ServiceResult<CharityDonation>.Fail(problem!);
        db.CharityDonations.Add(d);
        await db.SaveChangesAsync();
        return ServiceResult<CharityDonation>.Ok(d);
    }

    public async Task<ServiceResult<CharityDonation>> GiveSuppliesAsync(string donorId, int campaignId, string? supplies, HandOver? handOver, string? address, string? phone, string? message, bool anonymous)
    {
        var (campaign, error) = await OpenCampaignAsync(campaignId, donorId, 1);
        if (campaign is null) return ServiceResult<CharityDonation>.Fail(error!);
        var (d, problem) = BuildSupplies(donorId, campaignId, supplies, handOver, address, phone, message, anonymous);
        if (d is null) return ServiceResult<CharityDonation>.Fail(problem!);
        db.CharityDonations.Add(d);
        await db.SaveChangesAsync();
        return ServiceResult<CharityDonation>.Ok(d);
    }

    /// <summary>
    /// One form, money and/or supplies. A part that is left empty is simply not given; at least one is needed. If either part has a problem
    /// nothing is saved. They are saved as two gifts, so the administrator confirms the money (when it reaches the bank) and the supplies
    /// (when they arrive) separately; the name, message and anonymity choice are shared.
    /// </summary>
    public async Task<ServiceResult<List<CharityDonation>>> GiveAsync(string donorId, int campaignId, decimal? amount, string? transferReference,
        string? supplies, HandOver? handOver, string? address, string? phone, string? message, bool anonymous)
    {
        var money = amount is > 0;
        var goods = !string.IsNullOrWhiteSpace(supplies);
        if (!money && !goods) return ServiceResult<List<CharityDonation>>.Fail(L["Please give money, supplies or both."]);
        var (campaign, error) = await OpenCampaignAsync(campaignId, donorId, (money ? 1 : 0) + (goods ? 1 : 0));
        if (campaign is null) return ServiceResult<List<CharityDonation>>.Fail(error!);
        var gifts = new List<CharityDonation>();
        if (money)
        {
            var (d, problem) = BuildMoney(donorId, campaignId, amount!.Value, transferReference, message, anonymous);
            if (d is null) return ServiceResult<List<CharityDonation>>.Fail(problem!);
            gifts.Add(d);
        }
        if (goods)
        {
            var (d, problem) = BuildSupplies(donorId, campaignId, supplies, handOver, address, phone, message, anonymous);
            if (d is null) return ServiceResult<List<CharityDonation>>.Fail(problem!);
            gifts.Add(d);
        }
        db.CharityDonations.AddRange(gifts);
        await db.SaveChangesAsync();   // one save: both gifts or none
        return ServiceResult<List<CharityDonation>>.Ok(gifts);
    }

    private (CharityDonation?, string?) BuildMoney(string donorId, int campaignId, decimal amount, string? transferReference, string? message, bool anonymous)
    {
        amount = Math.Round(amount, 2);
        if (amount < CharityCampaign.MinDonation || amount > CharityCampaign.MaxDonation)
            return (null, L["A gift is between {0} and {1}.", CharityCampaign.MinDonation.Money(), CharityCampaign.MaxDonation.Money()]);
        if (Clean(transferReference, 100) is not { } reference) return (null, L["Please enter the reference number of your bank transfer."]);
        return (new CharityDonation { CharityCampaignId = campaignId, DonorId = donorId, Kind = DonationKind.Money, Amount = amount, TransferReference = reference, Message = Clean(message, 300), IsAnonymous = anonymous }, null);
    }

    private (CharityDonation?, string?) BuildSupplies(string donorId, int campaignId, string? supplies, HandOver? handOver, string? address, string? phone, string? message, bool anonymous)
    {
        if (Clean(supplies, 300) is not { } what) return (null, L["Please write what you would like to give (for example: rice, 20 kg)."]);
        if (handOver is null || !Enum.IsDefined(handOver.Value)) return (null, L["Please choose how we get the supplies."]);
        var tel = Clean(phone, 40);
        if (tel is null || tel.Count(char.IsDigit) < 6) return (null, L["Please enter a phone number we can call."]);
        var where = Clean(address, 300);
        if (handOver == Models.HandOver.Pickup && where is null) return (null, L["Please enter the address where we should collect the supplies."]);
        return (new CharityDonation
        {
            CharityCampaignId = campaignId, DonorId = donorId, Kind = DonationKind.Supplies, Supplies = what, HandOver = handOver,
            Address = where, Phone = tel, Message = Clean(message, 300), IsAnonymous = anonymous
        }, null);
    }

    public async Task<ServiceResult> ConfirmAsync(int donationId, string admin, decimal? receivedAmount, string? note)
    {
        var d = await db.CharityDonations.FirstOrDefaultAsync(x => x.CharityDonationId == donationId);
        if (d is null) return ServiceResult.Fail(L["Gift not found."]);
        if (d.Status != DonationStatus.Pending) return ServiceResult.Fail(L["This gift was already handled."]);
        if (d.Kind == DonationKind.Money && receivedAmount is { } got)
        {
            got = Math.Round(got, 2);
            if (got <= 0 || got > CharityCampaign.MaxDonation) return ServiceResult.Fail(L["Please enter the amount that arrived."]);
            d.Amount = got;   // what the administrator really saw arrive is what counts
        }
        d.Status = DonationStatus.Received;
        d.ProcessedAtUtc = DateTime.UtcNow;
        d.ProcessedBy = admin;
        d.AdminNote = Clean(note, 300);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { return ServiceResult.Fail(L["Someone else changed this at the same time. Please reload and try again."]); }
        await TryAsync(() => notifier.CharityReceivedAsync(d.CharityDonationId), d.CharityDonationId);
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> DeclineAsync(int donationId, string admin, string? reason)
    {
        var d = await db.CharityDonations.FirstOrDefaultAsync(x => x.CharityDonationId == donationId);
        if (d is null) return ServiceResult.Fail(L["Gift not found."]);
        if (d.Status != DonationStatus.Pending) return ServiceResult.Fail(L["This gift was already handled."]);
        if (Clean(reason, 300) is not { } why) return ServiceResult.Fail(L["Please write the reason for the donor."]);
        d.Status = DonationStatus.Declined;
        d.ProcessedAtUtc = DateTime.UtcNow;
        d.ProcessedBy = admin;
        d.AdminNote = why;
        await db.SaveChangesAsync();
        await TryAsync(() => notifier.CharityDeclinedAsync(d.CharityDonationId), d.CharityDonationId);
        return ServiceResult.Ok();
    }

    public async Task<CharityTotals> TotalsAsync(int campaignId)
    {
        var received = db.CharityDonations.AsNoTracking().Where(d => d.CharityCampaignId == campaignId && d.Status == DonationStatus.Received);
        return new CharityTotals(
            await received.Where(d => d.Kind == DonationKind.Money).SumAsync(d => (decimal?)d.Amount) ?? 0,
            await received.Select(d => d.DonorId).Distinct().CountAsync(),
            await received.CountAsync(d => d.Kind == DonationKind.Supplies));
    }

    public async Task<List<CharityThanks>> ThanksAsync(int campaignId, int take = 50)
    {
        var rows = await db.CharityDonations.AsNoTracking().Include(d => d.Donor)
            .Where(d => d.CharityCampaignId == campaignId && d.Status == DonationStatus.Received)
            .OrderByDescending(d => d.ProcessedAtUtc).Take(take).ToListAsync();
        // Anonymous gifts show no name, no message and no amount of supplies detail that could identify the person.
        return rows.Select(d => d.IsAnonymous
            ? new CharityThanks(L["Anonymous"], d.Kind, d.Amount, d.Supplies, null, d.ProcessedAtUtc ?? d.CreatedAtUtc)
            : new CharityThanks(d.Donor?.FullName ?? L["Anonymous"], d.Kind, d.Amount, d.Supplies, d.Message, d.ProcessedAtUtc ?? d.CreatedAtUtc)).ToList();
    }

    private async Task<(CharityCampaign?, string?)> OpenCampaignAsync(int campaignId, string donorId, int gifts)
    {
        var c = await db.CharityCampaigns.AsNoTracking().FirstOrDefaultAsync(x => x.CharityCampaignId == campaignId);
        if (c is null || !c.IsActive) return (null, L["This campaign was not found."]);
        if (!c.IsOpen) return (null, L["This campaign is not open for gifts right now."]);
        if (await db.CharityDonations.CountAsync(d => d.DonorId == donorId && d.Status == DonationStatus.Pending) + gifts > CharityCampaign.MaxPendingPerPerson)
            return (null, L["You already have {0} gifts waiting. Please wait until we have checked them.", CharityCampaign.MaxPendingPerPerson]);
        return (c, null);
    }

    private async Task TryAsync(Func<Task> send, int id)
    {
        try { await send(); } catch (Exception ex) { logger.LogWarning(ex, "Could not notify the donor of gift {Id}", id); }
    }

    private static string? Clean(string? s, int max) => string.IsNullOrWhiteSpace(s) ? null : s.Trim() is { } t ? (t.Length <= max ? t : t[..max]) : null;
}
