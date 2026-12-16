using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Controllers;

/// <summary>Buyers report a fake, wrong or forbidden product to the marketplace.</summary>
[Authorize(Roles = Roles.Buyer)]
public class ReportsController(IProductReportService reports, UserManager<ApplicationUser> users, IStringLocalizer<SharedResource> L) : Controller
{
    [HttpPost, Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(OnlineStore.Services.RequestLimits.Forms)]
    public async Task<IActionResult> Create(int productId, ReportReason reason, string? details)
    {
        var r = await reports.ReportAsync(users.GetUserId(User)!, productId, reason, details);
        if (r.Succeeded) TempData["Success"] = (string)L["Thank you. Our team will check this product."];
        else TempData["Error"] = r.Error;
        return RedirectToAction("Details", "Products", new { id = productId });
    }
}
