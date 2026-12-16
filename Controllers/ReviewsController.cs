using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Controllers;

/// <summary>Buyers rate products they received.</summary>
[Authorize(Roles = Roles.Buyer)]
public class ReviewsController(IReviewService reviews, UserManager<ApplicationUser> userManager, IStringLocalizer<SharedResource> L) : Controller
{
    [HttpPost, Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(OnlineStore.Services.RequestLimits.Forms)]
    public async Task<IActionResult> Save(int productId, int rating, string? comment)
    {
        var r = await reviews.SaveAsync(productId, userManager.GetUserId(User)!, rating, comment);
        TempData[r.Succeeded ? "Success" : "Error"] = r.Succeeded ? L["Thank you for your review!"].Value : r.Error;
        return Redirect(Url.Action("Details", "Products", new { id = productId }) + "#reviews");
    }

    [HttpPost]
    public async Task<IActionResult> Delete(int id, int productId)
    {
        var r = await reviews.DeleteAsync(id, userManager.GetUserId(User)!);
        TempData[r.Succeeded ? "Success" : "Error"] = r.Succeeded ? L["Your review was deleted."].Value : r.Error;
        return Redirect(Url.Action("Details", "Products", new { id = productId }) + "#reviews");
    }
}
