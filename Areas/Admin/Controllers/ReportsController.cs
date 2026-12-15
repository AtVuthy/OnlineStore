using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Areas.Admin.Controllers;

/// <summary>Products reported by buyers: hide the product or dismiss the reports.</summary>
[Area("Admin"), Authorize(Roles = Roles.Admin)]
[Authorize(Policy = StaffPolicies.Moderation)]
public class ReportsController(IProductReportService reports, UserManager<ApplicationUser> users, IStringLocalizer<SharedResource> L) : Controller
{
    public async Task<IActionResult> Index(bool handled = false)
    {
        ViewData["Handled"] = handled;
        if (handled) ViewData["HandledList"] = await reports.HandledAsync();
        return View(handled ? [] : await reports.OpenAsync());
    }

    [HttpPost]
    public async Task<IActionResult> Hide(int productId, string? note)
    {
        var r = await reports.HideAsync(productId, users.GetUserId(User)!, note);
        if (r.Succeeded) TempData["Success"] = (string)L["The product is hidden and the store was told."]; else TempData["Error"] = r.Error;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Dismiss(int productId, string? note)
    {
        var r = await reports.DismissAsync(productId, users.GetUserId(User)!, note);
        if (r.Succeeded) TempData["Success"] = (string)L["Reports dismissed. The product stays listed."]; else TempData["Error"] = r.Error;
        return RedirectToAction(nameof(Index));
    }
}
