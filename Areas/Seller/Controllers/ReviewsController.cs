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

namespace OnlineStore.Areas.Seller.Controllers;

/// <summary>Reviews of the seller's products, with a public reply.</summary>
[Area("Seller"), Authorize(Roles = Roles.Seller)]
public class ReviewsController(ApplicationDbContext db, IReviewService reviews, UserManager<ApplicationUser> userManager, IStringLocalizer<SharedResource> L) : Controller
{
    public async Task<IActionResult> Index(bool unanswered = false, int page = 1)
    {
        var sellerId = userManager.GetUserId(User)!;
        var q = db.Reviews.AsNoTracking().Include(r => r.Product).Include(r => r.Buyer).Where(r => r.Product!.SellerId == sellerId);
        if (unanswered) q = q.Where(r => r.SellerReply == null);
        ViewData["Unanswered"] = unanswered;
        return View(await PaginatedList<Review>.CreateAsync(q.OrderByDescending(r => r.UpdatedAtUtc), page, 20));
    }

    [HttpPost]
    public async Task<IActionResult> Reply(int id, string? reply)
    {
        var r = await reviews.ReplyAsync(id, userManager.GetUserId(User)!, reply);
        TempData[r.Succeeded ? "Success" : "Error"] = r.Succeeded ? L["Your reply was saved."].Value : r.Error;
        return RedirectToAction(nameof(Index));
    }
}
