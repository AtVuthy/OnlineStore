using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Data;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Areas.Admin.Controllers;

/// <summary>The monthly VAT report of every VAT-registered store (what each one sold and the VAT inside), with a CSV export.</summary>
[Area("Admin"), Authorize(Roles = Roles.Admin)]
[Authorize(Policy = StaffPolicies.Finance)]
public class VatController(ApplicationDbContext db) : Controller
{
    public async Task<IActionResult> Index(string? month)
    {
        var m = VatReport.ParseMonth(month);
        ViewData["Month"] = m;
        ViewData["Setting"] = await db.MarketplaceSettings.AsNoTracking().FirstOrDefaultAsync() ?? new MarketplaceSetting();
        ViewData["Registered"] = await db.Users.CountAsync(u => u.VatRegistered);
        return View(await VatReport.BuildAsync(db, m));
    }

    public async Task<IActionResult> Export(string? month)
    {
        var m = VatReport.ParseMonth(month);
        var csv = VatReport.Csv(await VatReport.BuildAsync(db, m), m);
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray(), "text/csv; charset=utf-8", $"vat-{m:yyyy-MM}.csv");
    }
}
