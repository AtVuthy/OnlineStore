using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using OnlineStore.Data;
using OnlineStore.Helpers;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Areas.Admin.Controllers;

/// <summary>Moderation: hide reviews that break the rules (hidden reviews don't count in the rating).</summary>
[Area("Admin"), Authorize(Roles = Roles.Admin)]
[Authorize(Policy = StaffPolicies.Catalogue)]
public class ReviewsController(ApplicationDbContext db, IReviewService reviews, IStringLocalizer<SharedResource> L) : Controller
{
    public async Task<IActionResult> Index(int? rating, bool hidden = false, int page = 1)
    {
        var q = db.Reviews.AsNoTracking().Include(r => r.Product!).ThenInclude(p => p.Seller).Include(r => r.Buyer).Where(r => r.IsHidden == hidden);
        if (rating is >= 1 and <= 5) q = q.Where(r => r.Rating == rating);
        ViewData["Rating"] = rating; ViewData["Hidden"] = hidden;
        return View(await PaginatedList<Review>.CreateAsync(q.OrderByDescending(r => r.UpdatedAtUtc), page, 25));
    }

    [HttpPost]
    public async Task<IActionResult> SetHidden(int id, bool hidden)
    {
        var r = await reviews.SetHiddenAsync(id, hidden);
        TempData[r.Succeeded ? "Success" : "Error"] = r.Succeeded ? (hidden ? L["Review hidden."] : L["Review shown again."]).Value : r.Error;
        return RedirectToAction(nameof(Index), new { hidden = !hidden });
    }
}
