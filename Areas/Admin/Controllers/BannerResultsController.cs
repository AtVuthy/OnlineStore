using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OnlineStore.Data;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Areas.Admin.Controllers;

/// <summary>Admin → Banner results: how often each banner and picture was seen and clicked.</summary>
[Area("Admin"), Authorize(Roles = Roles.Admin)]
[Authorize(Policy = StaffPolicies.Catalogue)]
public class BannerResultsController(ApplicationDbContext db) : Controller
{
    public async Task<IActionResult> Index(int days = 30)
    {
        days = days is 7 or 30 or 90 ? days : 30;
        ViewData["Days"] = days;
        var banners = await BannerReports.BannersAsync(db, days);
        ViewData["Stores"] = BannerReports.Stores(banners.SelectMany(b => b.Pictures), []);
        return View(banners);
    }
}
