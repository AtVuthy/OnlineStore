using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Data;
using OnlineStore.Helpers;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Areas.Admin.Controllers;

public class ActivityFilter
{
    public string? Who { get; set; }
    public string? Section { get; set; }
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public string? Q { get; set; }
    public bool Refused { get; set; }
    public int Page { get; set; } = 1;
}

public class ActivityPageViewModel
{
    public ActivityFilter Filter { get; set; } = new();
    public PaginatedList<AdminAction> Results { get; set; } = null!;
    public List<(string Id, string Name)> People { get; set; } = [];
    public List<string> Sections { get; set; } = [];
}

/// <summary>Admin → Activity log: every change made in the admin pages (who, what, when). Full admins only.</summary>
[Area("Admin"), Authorize(Roles = Roles.Admin)]
[Authorize(Policy = StaffPolicies.FullAdmin)]
public class ActivityController(ApplicationDbContext db) : Controller
{
    private const int PageSize = 50;

    public async Task<IActionResult> Index([FromQuery] ActivityFilter f)
    {
        var q = db.AdminActions.AsNoTracking().AsQueryable();
        if (!string.IsNullOrEmpty(f.Who)) q = q.Where(a => a.UserId == f.Who);
        if (!string.IsNullOrEmpty(f.Section)) q = q.Where(a => a.Section == f.Section);
        if (f.From is { } from) { var u = from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local).ToUniversalTime(); q = q.Where(a => a.AtUtc >= u); }
        if (f.To is { } to) { var u = to.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Local).ToUniversalTime(); q = q.Where(a => a.AtUtc < u); }
        if (f.Refused) q = q.Where(a => !a.Succeeded);
        if (!string.IsNullOrWhiteSpace(f.Q))
        {
            var t = f.Q.Trim();
            q = q.Where(a => (a.Summary != null && a.Summary.Contains(t)) || (a.Details != null && a.Details.Contains(t)) ||
                             (a.EntityId != null && a.EntityId == t) || a.UserName.Contains(t) || a.Action.Contains(t));
        }
        var people = await db.AdminActions.AsNoTracking().Where(a => a.UserId != null)
            .GroupBy(a => a.UserId).Select(g => new { Id = g.Key!, Name = g.OrderByDescending(a => a.AtUtc).Select(a => a.UserName).First() })
            .ToListAsync();
        return View(new ActivityPageViewModel
        {
            Filter = f,
            Results = await PaginatedList<AdminAction>.CreateAsync(q.OrderByDescending(a => a.Id), f.Page, PageSize),
            People = people.OrderBy(p => p.Name).Select(p => (p.Id, p.Name)).ToList(),
            Sections = await db.AdminActions.AsNoTracking().Select(a => a.Section).Distinct().OrderBy(s => s).ToListAsync()
        });
    }
}
