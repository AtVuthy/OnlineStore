using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using OnlineStore.Data;
using OnlineStore.Helpers;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Areas.Admin.Controllers;

public class CharityFormModel
{
    public int? CharityCampaignId { get; set; }
    public string Title { get; set; } = "";
    public string? Summary { get; set; }
    public string? Story { get; set; }
    public decimal? GoalAmount { get; set; }
    public string? NeededSupplies { get; set; }
    public DateOnly? StartsOn { get; set; }
    public DateOnly? EndsOn { get; set; }
    public bool IsActive { get; set; } = true;
}

public record CharityRow(CharityCampaign Campaign, CharityTotals Totals, int Pending);

/// <summary>Charity: the administrator makes the campaigns, confirms the money and the supplies that arrived, and sees every participant.</summary>
[Area("Admin"), Authorize(Roles = Roles.Admin)]
[Authorize(Policy = StaffPolicies.Finance)]
public class CharityController(ApplicationDbContext db, ICharityService charity, UserManager<ApplicationUser> userManager, IStringLocalizer<SharedResource> L) : Controller
{
    private string Admin => userManager.GetUserName(User) ?? "admin";

    public async Task<IActionResult> Index()
    {
        var all = await db.CharityCampaigns.AsNoTracking().OrderByDescending(c => c.CreatedAtUtc).ToListAsync();
        var rows = new List<CharityRow>();
        foreach (var c in all)
            rows.Add(new CharityRow(c, await charity.TotalsAsync(c.CharityCampaignId), await db.CharityDonations.CountAsync(d => d.CharityCampaignId == c.CharityCampaignId && d.Status == DonationStatus.Pending)));
        return View(rows);
    }

    public IActionResult Create() => View("Form", new CharityFormModel());

    [HttpPost]
    public async Task<IActionResult> Create(CharityFormModel input)
    {
        var c = new CharityCampaign();
        return await SaveAsync(c, input, isNew: true);
    }

    public async Task<IActionResult> Edit(int id)
    {
        var c = await db.CharityCampaigns.AsNoTracking().FirstOrDefaultAsync(x => x.CharityCampaignId == id);
        if (c is null) return NotFound();
        return View("Form", new CharityFormModel { CharityCampaignId = id, Title = c.Title, Summary = c.Summary, Story = c.Story, GoalAmount = c.GoalAmount, NeededSupplies = c.NeededSupplies, StartsOn = c.StartsOn, EndsOn = c.EndsOn, IsActive = c.IsActive });
    }

    [HttpPost]
    public async Task<IActionResult> Edit(int id, CharityFormModel input)
    {
        var c = await db.CharityCampaigns.FirstOrDefaultAsync(x => x.CharityCampaignId == id);
        if (c is null) return NotFound();
        input.CharityCampaignId = id;
        return await SaveAsync(c, input, isNew: false);
    }

    [HttpPost]
    public async Task<IActionResult> Toggle(int id)
    {
        var c = await db.CharityCampaigns.FirstOrDefaultAsync(x => x.CharityCampaignId == id);
        if (c is null) return NotFound();
        c.IsActive = !c.IsActive;
        await db.SaveChangesAsync();
        TempData["Success"] = (string)(c.IsActive ? L["\"{0}\" is published.", c.Title] : L["\"{0}\" is hidden.", c.Title]);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Delete(int id)
    {
        var c = await db.CharityCampaigns.FirstOrDefaultAsync(x => x.CharityCampaignId == id);
        if (c is null) return NotFound();
        if (await db.CharityDonations.AnyAsync(d => d.CharityCampaignId == id))
        {
            TempData["Error"] = (string)L["This campaign has gifts, so it can't be deleted. Hide it instead."];
            return RedirectToAction(nameof(Index));
        }
        db.CharityCampaigns.Remove(c);
        await db.SaveChangesAsync();
        TempData["Success"] = (string)L["\"{0}\" was deleted.", c.Title];
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> AddUpdate(int id, string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) { TempData["Error"] = (string)L["Please write the update."]; return RedirectToAction(nameof(Donations), new { id }); }
        if (!await db.CharityCampaigns.AnyAsync(c => c.CharityCampaignId == id)) return NotFound();
        db.CharityUpdates.Add(new CharityUpdate { CharityCampaignId = id, Text = text.Trim().Length <= 1000 ? text.Trim() : text.Trim()[..1000] });
        await db.SaveChangesAsync();
        TempData["Success"] = (string)L["The update is on the campaign page."];
        return RedirectToAction(nameof(Donations), new { id });
    }

    /// <summary>Everyone who took part in a campaign, with their contact details (the administrator always sees who it is).</summary>
    public async Task<IActionResult> Donations(int id, DonationStatus? status, DonationKind? kind, string? q, int page = 1)
    {
        var c = await db.CharityCampaigns.AsNoTracking().FirstOrDefaultAsync(x => x.CharityCampaignId == id);
        if (c is null) return NotFound();
        var query = Filter(id, status, kind, q);
        ViewData["Campaign"] = c; ViewData["Totals"] = await charity.TotalsAsync(id);
        ViewData["Status"] = status; ViewData["Kind"] = kind; ViewData["Q"] = q;
        return View(await PaginatedList<CharityDonation>.CreateAsync(query.OrderBy(d => d.Status == DonationStatus.Pending ? 0 : 1).ThenByDescending(d => d.CreatedAtUtc), page, 20));
    }

    private IQueryable<CharityDonation> Filter(int id, DonationStatus? status, DonationKind? kind, string? q)
    {
        var query = db.CharityDonations.AsNoTracking().Include(d => d.Donor).Where(d => d.CharityCampaignId == id);
        if (status is not null) query = query.Where(d => d.Status == status);
        if (kind is not null) query = query.Where(d => d.Kind == kind);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var t = q.Trim();
            query = query.Where(d => d.Donor!.FullName.Contains(t) || (d.Donor.Email != null && d.Donor.Email.Contains(t)) || (d.Phone != null && d.Phone.Contains(t))
                || (d.TransferReference != null && d.TransferReference.Contains(t)) || (d.Supplies != null && d.Supplies.Contains(t)));
        }
        return query;
    }

    [HttpPost]
    public async Task<IActionResult> Confirm(int donationId, int campaignId, decimal? receivedAmount, string? note)
    {
        var r = await charity.ConfirmAsync(donationId, Admin, receivedAmount, note);
        TempData[r.Succeeded ? "Success" : "Error"] = r.Succeeded ? L["Received. The donor was thanked by e-mail."].Value : r.Error ?? "";
        return RedirectToAction(nameof(Donations), new { id = campaignId });
    }

    [HttpPost]
    public async Task<IActionResult> Decline(int donationId, int campaignId, string? note)
    {
        var r = await charity.DeclineAsync(donationId, Admin, note);
        TempData[r.Succeeded ? "Success" : "Error"] = r.Succeeded ? L["The donor was told."].Value : r.Error ?? "";
        return RedirectToAction(nameof(Donations), new { id = campaignId });
    }

    public async Task<IActionResult> Export(int id, DonationStatus? status, DonationKind? kind, string? q)
    {
        var c = await db.CharityCampaigns.AsNoTracking().FirstOrDefaultAsync(x => x.CharityCampaignId == id);
        if (c is null) return NotFound();
        var rows = await Filter(id, status, kind, q).OrderBy(d => d.CreatedAtUtc).ToListAsync();
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(Csv(rows))).ToArray(), "text/csv; charset=utf-8", $"charity-{id}-{DateTime.Now:yyyyMMdd}.csv");
    }

    /// <summary>A spreadsheet-safe CSV: a cell that starts with = + - @ is taken as a formula by Excel, so it gets a leading quote.</summary>
    public static string Csv(IEnumerable<CharityDonation> rows)
    {
        static string Cell(string? v)
        {
            v ??= "";
            if (v.Length > 0 && "=+-@\t\r".Contains(v[0])) v = "'" + v;
            return "\"" + v.Replace("\"", "\"\"") + "\"";
        }
        var sb = new StringBuilder("Date,Name,E-mail,Phone,Type,Amount,Supplies,How,Address,Status,Anonymous,Transfer reference,Message,Note\r\n");
        foreach (var d in rows)
            sb.Append(string.Join(",", new[]
            {
                Cell(d.CreatedAtUtc.ToString("yyyy-MM-dd HH:mm")), Cell(d.Donor?.FullName), Cell(d.Donor?.Email), Cell(d.Phone),
                Cell(d.Kind.ToString()), Cell(d.Kind == DonationKind.Money ? d.Amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) : ""),
                Cell(d.Supplies), Cell(d.HandOver?.ToString()), Cell(d.Address), Cell(d.Status.ToString()), Cell(d.IsAnonymous ? "yes" : "no"),
                Cell(d.TransferReference), Cell(d.Message), Cell(d.AdminNote)
            })).Append("\r\n");
        return sb.ToString();
    }

    private async Task<IActionResult> SaveAsync(CharityCampaign c, CharityFormModel input, bool isNew)
    {
        var title = (input.Title ?? "").Trim();
        string? problem =
            title.Length is 0 or > 150 ? L["Please give the campaign a title (up to 150 letters)."] :
            input.GoalAmount is { } g && (g <= 0 || g > 100_000_000m) ? L["The goal must be more than zero."] :
            input.StartsOn is { } s && input.EndsOn is { } e && e < s ? L["The last day can't be before the first day."] : null;
        if (problem is not null) { ModelState.AddModelError("", problem); return View("Form", input); }
        c.Title = title;
        c.Summary = Trim(input.Summary, 300); c.Story = Trim(input.Story, 4000); c.NeededSupplies = Trim(input.NeededSupplies, 1000);
        c.GoalAmount = input.GoalAmount is { } goal ? Math.Round(goal, 2) : null;
        c.StartsOn = input.StartsOn; c.EndsOn = input.EndsOn; c.IsActive = input.IsActive;
        if (isNew) db.CharityCampaigns.Add(c);
        await db.SaveChangesAsync();
        TempData["Success"] = (string)L["\"{0}\" was saved.", c.Title];
        return RedirectToAction(nameof(Index));
    }

    private static string? Trim(string? s, int max) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().Length <= max ? s.Trim() : s.Trim()[..max];
}
