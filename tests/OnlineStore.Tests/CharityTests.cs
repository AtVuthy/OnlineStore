using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using OnlineStore.Areas.Admin.Controllers;
using OnlineStore.Models;
using OnlineStore.Services;
using OnlineStore.Tests.Support;

namespace OnlineStore.Tests;

/// <summary>Charity campaigns: gifts of money (bank transfer) and supplies that only count once the administrator has seen them.</summary>
public class CharityTests : IDisposable
{
    private readonly Shop shop = new();
    public void Dispose() => shop.Dispose();

    private ICharityService Service => new CharityService(shop.Db, shop.Notifier, shop.L, NullLogger<CharityService>.Instance);

    private async Task<CharityCampaign> CampaignAsync(Action<CharityCampaign>? tweak = null)
    {
        var c = new CharityCampaign { Title = "Flood relief", GoalAmount = 1000m };
        tweak?.Invoke(c);
        shop.Db.CharityCampaigns.Add(c);
        await shop.Db.SaveChangesAsync();
        return c;
    }

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

    // ------------------------------------------------------------------ giving money

    [Fact]
    public async Task A_money_gift_is_waiting_and_does_not_count_until_the_administrator_sees_the_money()
    {
        var c = await CampaignAsync();
        var r = await Service.GiveMoneyAsync(Shop.Buyer, c.CharityCampaignId, 25m, "TRF-1", "Stay strong", false);
        Assert.True(r.Succeeded, r.Error);
        Assert.Equal(DonationStatus.Pending, r.Value!.Status);
        Assert.Equal(0m, (await Service.TotalsAsync(c.CharityCampaignId)).Raised);
        Assert.Empty(await Service.ThanksAsync(c.CharityCampaignId));

        Assert.True((await Service.ConfirmAsync(r.Value.CharityDonationId, "admin", null, null)).Succeeded);
        var t = await Service.TotalsAsync(c.CharityCampaignId);
        Assert.Equal(25m, t.Raised); Assert.Equal(1, t.People);
        await shop.Notifier.Received(1).CharityReceivedAsync(r.Value.CharityDonationId);
    }

    [Fact]
    public async Task What_really_arrived_is_what_counts()
    {
        var c = await CampaignAsync();
        var d = (await Service.GiveMoneyAsync(Shop.Buyer, c.CharityCampaignId, 50m, "TRF-2", null, false)).Value!;
        Assert.True((await Service.ConfirmAsync(d.CharityDonationId, "admin", 45.50m, "bank fee")).Succeeded);
        Assert.Equal(45.50m, (await Service.TotalsAsync(c.CharityCampaignId)).Raised);
        Assert.False((await Service.ConfirmAsync(d.CharityDonationId, "admin", 10m, null)).Succeeded);   // not twice
        Assert.Equal(45.50m, (await Service.TotalsAsync(c.CharityCampaignId)).Raised);
    }

    [Theory]
    [InlineData(0.5, "R")] [InlineData(10001, "R")] [InlineData(10, " ")] [InlineData(10, null)]
    public async Task Bad_money_gifts_are_refused(double amount, string? reference)
    {
        var c = await CampaignAsync();
        Assert.False((await Service.GiveMoneyAsync(Shop.Buyer, c.CharityCampaignId, (decimal)amount, reference, null, false)).Succeeded);
        Assert.Empty(await shop.Db.CharityDonations.ToListAsync());
    }

    [Fact]
    public async Task A_declined_gift_needs_a_reason_does_not_count_and_tells_the_donor()
    {
        var c = await CampaignAsync();
        var d = (await Service.GiveMoneyAsync(Shop.Buyer, c.CharityCampaignId, 20m, "TRF-3", null, false)).Value!;
        Assert.False((await Service.DeclineAsync(d.CharityDonationId, "admin", "  ")).Succeeded);
        Assert.True((await Service.DeclineAsync(d.CharityDonationId, "admin", "No transfer found")).Succeeded);
        Assert.Equal(0m, (await Service.TotalsAsync(c.CharityCampaignId)).Raised);
        await shop.Notifier.Received(1).CharityDeclinedAsync(d.CharityDonationId);
        Assert.False((await Service.ConfirmAsync(d.CharityDonationId, "admin", null, null)).Succeeded);   // a declined gift can't be accepted later
    }

    // ------------------------------------------------------------------ giving supplies

    [Fact]
    public async Task A_gift_of_supplies_is_checked_and_counted_when_received_with_what_really_came()
    {
        var c = await CampaignAsync();
        var r = await Service.GiveSuppliesAsync(Shop.Buyer, c.CharityCampaignId, "Rice, 20 kg", HandOver.Pickup, "House 5, Street 9", "012 345 678", null, false);
        Assert.True(r.Succeeded, r.Error);
        Assert.Equal(0, (await Service.TotalsAsync(c.CharityCampaignId)).SuppliesGifts);
        Assert.True((await Service.ConfirmAsync(r.Value!.CharityDonationId, "admin", null, "18 kg arrived")).Succeeded);
        var t = await Service.TotalsAsync(c.CharityCampaignId);
        Assert.Equal(1, t.SuppliesGifts); Assert.Equal(0m, t.Raised);                 // supplies are not money
        Assert.Equal("18 kg arrived", (await shop.Db.CharityDonations.AsNoTracking().SingleAsync()).AdminNote);
    }

    [Fact]
    public async Task Supplies_need_a_description_a_phone_and_for_collection_an_address()
    {
        var c = await CampaignAsync(); var id = c.CharityCampaignId;
        Assert.False((await Service.GiveSuppliesAsync(Shop.Buyer, id, " ", HandOver.DropOff, null, "012345678", null, false)).Succeeded);
        Assert.False((await Service.GiveSuppliesAsync(Shop.Buyer, id, "Rice", null, null, "012345678", null, false)).Succeeded);
        Assert.False((await Service.GiveSuppliesAsync(Shop.Buyer, id, "Rice", HandOver.DropOff, null, "12", null, false)).Succeeded);
        Assert.False((await Service.GiveSuppliesAsync(Shop.Buyer, id, "Rice", HandOver.Pickup, null, "012345678", null, false)).Succeeded);
        Assert.True((await Service.GiveSuppliesAsync(Shop.Buyer, id, "Rice", HandOver.DropOff, null, "012345678", null, false)).Succeeded);   // bringing them needs no address
    }

    // ------------------------------------------------------------------ one form: money and supplies together

    private Task<ServiceResult<List<CharityDonation>>> GiveAsync(int campaignId, decimal? amount = null, string? reference = null, string? supplies = null,
        HandOver? how = HandOver.DropOff, string? phone = "012345678", string? address = null, string? message = null, bool anonymous = false, string who = Shop.Buyer)
        => Service.GiveAsync(who, campaignId, amount, reference, supplies, how, address, phone, message, anonymous);

    [Fact]
    public async Task Money_and_supplies_in_one_form_become_two_gifts_that_share_the_message_and_the_name_choice()
    {
        var c = await CampaignAsync();
        var r = await GiveAsync(c.CharityCampaignId, 20m, "TRF-9", "Rice, 20 kg", message: "With love", anonymous: true);
        Assert.True(r.Succeeded, r.Error);
        var rows = await shop.Db.CharityDonations.AsNoTracking().OrderBy(d => d.CharityDonationId).ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.Contains(rows, d => d.Kind == DonationKind.Money && d.Amount == 20m && d.TransferReference == "TRF-9");
        Assert.Contains(rows, d => d.Kind == DonationKind.Supplies && d.Supplies == "Rice, 20 kg" && d.Phone == "012345678");
        Assert.All(rows, d => { Assert.Equal("With love", d.Message); Assert.True(d.IsAnonymous); Assert.Equal(DonationStatus.Pending, d.Status); });
    }

    [Fact]
    public async Task The_money_and_the_supplies_are_confirmed_separately_and_the_person_counts_once()
    {
        var c = await CampaignAsync();
        var gifts = (await GiveAsync(c.CharityCampaignId, 20m, "TRF-9", "Rice")).Value!;
        var money = gifts.Single(g => g.Kind == DonationKind.Money); var goods = gifts.Single(g => g.Kind == DonationKind.Supplies);
        Assert.True((await Service.ConfirmAsync(money.CharityDonationId, "admin", null, null)).Succeeded);
        var t = await Service.TotalsAsync(c.CharityCampaignId);
        Assert.Equal(20m, t.Raised); Assert.Equal(0, t.SuppliesGifts);                    // the supplies are still on their way
        Assert.True((await Service.DeclineAsync(goods.CharityDonationId, "admin", "Too far to collect")).Succeeded);   // and may be declined on their own
        t = await Service.TotalsAsync(c.CharityCampaignId);
        Assert.Equal(20m, t.Raised); Assert.Equal(1, t.People);
    }

    [Fact]
    public async Task Either_part_alone_works_and_the_empty_part_is_just_not_given()
    {
        var c = await CampaignAsync(); var id = c.CharityCampaignId;
        var onlyMoney = await GiveAsync(id, 10m, "R1", supplies: "  ", phone: null, how: null);
        Assert.True(onlyMoney.Succeeded, onlyMoney.Error);
        Assert.Equal(DonationKind.Money, onlyMoney.Value!.Single().Kind);
        var onlyGoods = await GiveAsync(id, amount: null, reference: "typed but no amount", supplies: "Blankets");
        Assert.True(onlyGoods.Succeeded, onlyGoods.Error);
        Assert.Equal(DonationKind.Supplies, onlyGoods.Value!.Single().Kind);
        var zero = await GiveAsync(id, 0m, supplies: "Soap");
        Assert.Equal(DonationKind.Supplies, zero.Value!.Single().Kind);                 // an amount of 0 means no money
    }

    [Fact]
    public async Task Giving_nothing_is_refused()
    {
        var c = await CampaignAsync();
        Assert.False((await GiveAsync(c.CharityCampaignId)).Succeeded);
        Assert.False((await GiveAsync(c.CharityCampaignId, null, null, " ")).Succeeded);
        Assert.Empty(await shop.Db.CharityDonations.ToListAsync());
    }

    [Fact]
    public async Task If_one_part_has_a_problem_nothing_at_all_is_saved()
    {
        var c = await CampaignAsync(); var id = c.CharityCampaignId;
        Assert.False((await GiveAsync(id, 20m, reference: " ", supplies: "Rice")).Succeeded);                    // money without a reference
        Assert.False((await GiveAsync(id, 20m, "R", "Rice", phone: "12")).Succeeded);                           // supplies without a phone
        Assert.False((await GiveAsync(id, 20m, "R", "Rice", how: HandOver.Pickup, address: null)).Succeeded);   // collection without an address
        Assert.False((await GiveAsync(id, 99999m, "R", "Rice")).Succeeded);                                      // too much money
        Assert.False((await GiveAsync(id, 20m, "R", "Rice", how: null)).Succeeded);                              // no way to get them
        Assert.Empty(await shop.Db.CharityDonations.ToListAsync());                                              // not even the good half
    }

    [Fact]
    public async Task Two_gifts_need_room_for_two_waiting_gifts()
    {
        var c = await CampaignAsync(); var id = c.CharityCampaignId;
        for (var i = 0; i < CharityCampaign.MaxPendingPerPerson - 1; i++) Assert.True((await GiveAsync(id, 5m, "R" + i)).Succeeded);   // 9 waiting
        Assert.False((await GiveAsync(id, 5m, "RA", "Rice")).Succeeded);                         // would make 11
        Assert.Equal(CharityCampaign.MaxPendingPerPerson - 1, await shop.Db.CharityDonations.CountAsync());
        Assert.True((await GiveAsync(id, 5m, "RB")).Succeeded);                                   // the 10th is fine
        Assert.False((await GiveAsync(id, supplies: "Rice")).Succeeded);                          // the 11th is not
    }

    [Fact]
    public async Task A_closed_campaign_takes_no_combined_gift()
    {
        var c = await CampaignAsync(x => x.EndsOn = Today.AddDays(-1));
        Assert.False((await GiveAsync(c.CharityCampaignId, 5m, "R", "Rice")).Succeeded);
        Assert.Empty(await shop.Db.CharityDonations.ToListAsync());
    }

    // ------------------------------------------------------------------ campaigns

    [Fact]
    public async Task A_campaign_that_is_hidden_not_started_or_over_takes_no_gifts()
    {
        var hidden = await CampaignAsync(c => c.IsActive = false);
        var future = await CampaignAsync(c => c.StartsOn = Today.AddDays(2));
        var over = await CampaignAsync(c => c.EndsOn = Today.AddDays(-1));
        var lastDay = await CampaignAsync(c => c.EndsOn = Today);
        foreach (var c in new[] { hidden, future, over })
            Assert.False((await Service.GiveMoneyAsync(Shop.Buyer, c.CharityCampaignId, 5m, "R", null, false)).Succeeded);
        Assert.True((await Service.GiveMoneyAsync(Shop.Buyer, lastDay.CharityCampaignId, 5m, "R", null, false)).Succeeded);   // the last day still counts
        Assert.False((await Service.GiveMoneyAsync(Shop.Buyer, 99999, 5m, "R", null, false)).Succeeded);
    }

    [Fact]
    public async Task One_person_cannot_leave_a_pile_of_waiting_gifts()
    {
        var c = await CampaignAsync();
        for (var i = 0; i < CharityCampaign.MaxPendingPerPerson; i++) Assert.True((await Service.GiveMoneyAsync(Shop.Buyer, c.CharityCampaignId, 5m, "R" + i, null, false)).Succeeded);
        Assert.False((await Service.GiveMoneyAsync(Shop.Buyer, c.CharityCampaignId, 5m, "RX", null, false)).Succeeded);
        Assert.True((await Service.GiveMoneyAsync(Shop.TechHub, c.CharityCampaignId, 5m, "RY", null, false)).Succeeded);       // other people are not affected
    }

    [Fact]
    public async Task Totals_count_only_received_gifts_and_each_person_once()
    {
        var c = await CampaignAsync();
        foreach (var (who, amount) in new[] { (Shop.Buyer, 10m), (Shop.Buyer, 15m), (Shop.TechHub, 5m) })
        {
            var d = (await Service.GiveMoneyAsync(who, c.CharityCampaignId, amount, "R", null, false)).Value!;
            Assert.True((await Service.ConfirmAsync(d.CharityDonationId, "admin", null, null)).Succeeded);
        }
        await Service.GiveMoneyAsync(Shop.Green, c.CharityCampaignId, 500m, "R", null, false);   // waiting: not counted
        var t = await Service.TotalsAsync(c.CharityCampaignId);
        Assert.Equal(30m, t.Raised); Assert.Equal(2, t.People);
        var other = await CampaignAsync(x => x.Title = "Other");
        Assert.Equal(0m, (await Service.TotalsAsync(other.CharityCampaignId)).Raised);   // campaigns are separate
    }

    // ------------------------------------------------------------------ privacy

    [Fact]
    public async Task The_public_thank_you_list_hides_anonymous_donors_completely()
    {
        var c = await CampaignAsync();
        var named = (await Service.GiveMoneyAsync(Shop.Buyer, c.CharityCampaignId, 10m, "R", "For the children", false)).Value!;
        var secret = (await Service.GiveMoneyAsync(Shop.TechHub, c.CharityCampaignId, 99m, "R", "private words", true)).Value!;
        await Service.ConfirmAsync(named.CharityDonationId, "admin", null, null);
        await Service.ConfirmAsync(secret.CharityDonationId, "admin", null, null);
        var list = await Service.ThanksAsync(c.CharityCampaignId);
        Assert.Equal(2, list.Count);
        var shown = string.Join("|", list.Select(t => $"{t.Name}{t.Message}"));
        Assert.Contains("Sok Dara", shown); Assert.Contains("For the children", shown);
        Assert.DoesNotContain("TechHub", shown); Assert.DoesNotContain("private words", shown);
        Assert.Contains(list, t => t.Name == "Anonymous" && t.Message is null);
    }

    // ------------------------------------------------------------------ the administrator's export

    [Fact]
    public void The_CSV_export_quotes_values_and_blocks_spreadsheet_formulas()
    {
        var rows = new[] { new CharityDonation { Kind = DonationKind.Supplies, Supplies = "=HYPERLINK(\"http://evil\")", Message = "He said \"hi\", ok", Donor = new ApplicationUser { FullName = "+cmd|' /C calc'!A0", Email = "a@b.c" }, Phone = "@x", Status = DonationStatus.Received } };
        var csv = CharityController.Csv(rows);
        Assert.StartsWith("Date,Name,", csv);
        Assert.Contains("\"'=HYPERLINK(\"\"http://evil\"\")\"", csv);       // a formula becomes plain text
        Assert.Contains("\"'+cmd|' /C calc'!A0\"", csv);
        Assert.Contains("\"'@x\"", csv);
        Assert.Contains("\"He said \"\"hi\"\", ok\"", csv);                 // quotes and commas stay inside the cell
        Assert.DoesNotContain(",=", csv);
    }

    // ------------------------------------------------------------------ who may do what

    [Fact]
    public void Only_administrators_can_manage_campaigns_and_only_signed_in_people_can_give()
    {
        var admin = typeof(CharityController);
        var roles = admin.GetCustomAttributes<AuthorizeAttribute>().Select(a => a.Roles).ToList();
        Assert.Contains("Admin", roles);
        Assert.Contains(admin.GetCustomAttributes<AuthorizeAttribute>(), a => a.Policy == StaffPolicies.Finance);

        var pub = typeof(OnlineStore.Controllers.CharityController);
        foreach (var give in new[] { "Give", "GiveMoney", "GiveSupplies", "Mine" })
            Assert.Contains(pub.GetMethods().Where(m => m.Name == give), m => m.GetCustomAttributes<AuthorizeAttribute>().Any());
        foreach (var read in new[] { "Index", "Details" })
            Assert.Contains(pub.GetMethod(read)!.GetCustomAttributes<AllowAnonymousAttribute>(), _ => true);
    }
}
