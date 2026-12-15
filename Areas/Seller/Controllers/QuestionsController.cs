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

/// <summary>Seller Center → Questions: buyers' questions about the store's products, answered for everyone to see.</summary>
[Area("Seller"), Authorize(Roles = Roles.Seller)]
public class QuestionsController(ApplicationDbContext db, IQuestionService questions, UserManager<ApplicationUser> users, IStringLocalizer<SharedResource> L) : Controller
{
    private string SellerId => users.GetUserId(User)!;

    public async Task<IActionResult> Index(bool answered = false, int page = 1)
    {
        var q = db.ProductQuestions.AsNoTracking().Include(x => x.Product).Include(x => x.Asker)
            .Where(x => x.Product!.SellerId == SellerId && !x.IsHidden && (answered ? x.AnsweredAtUtc != null : x.AnsweredAtUtc == null));
        ViewData["Answered"] = answered;
        ViewData["OpenCount"] = await questions.UnansweredCountAsync(SellerId);
        return View(await PaginatedList<ProductQuestion>.CreateAsync(answered ? q.OrderByDescending(x => x.AnsweredAtUtc) : q.OrderBy(x => x.CreatedAtUtc), page, 20));
    }

    [HttpPost]
    public async Task<IActionResult> Answer(int id, string? answer, bool answered = false)
    {
        var r = await questions.AnswerAsync(SellerId, id, answer);
        if (r.Succeeded) TempData["Success"] = L["Your answer is now shown on the product page."].Value;
        else TempData["Error"] = r.Error;
        return RedirectToAction(nameof(Index), new { answered });
    }
}
