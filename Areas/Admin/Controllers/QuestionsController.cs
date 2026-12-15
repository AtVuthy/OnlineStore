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

/// <summary>Admin → Product questions: read buyers' questions and stores' answers, hide rude or off-topic ones.</summary>
[Area("Admin"), Authorize(Roles = Roles.Admin)]
[Authorize(Policy = StaffPolicies.Moderation)]
public class QuestionsController(ApplicationDbContext db, IQuestionService questions, IStringLocalizer<SharedResource> L) : Controller
{
    public async Task<IActionResult> Index(string? q, bool hidden = false, int page = 1)
    {
        var query = db.ProductQuestions.AsNoTracking().Include(x => x.Product).ThenInclude(p => p!.Seller).Include(x => x.Asker)
            .Where(x => x.IsHidden == hidden);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var t = q.Trim();
            query = query.Where(x => x.Question.Contains(t) || (x.Answer != null && x.Answer.Contains(t)) || x.Product!.ProductName.Contains(t));
        }
        ViewData["Q"] = q; ViewData["Hidden"] = hidden;
        return View(await PaginatedList<ProductQuestion>.CreateAsync(query.OrderByDescending(x => x.CreatedAtUtc), page, 30));
    }

    [HttpPost]
    public async Task<IActionResult> SetHidden(int id, bool hidden)
    {
        var r = await questions.SetHiddenAsync(id, hidden);
        if (r.Succeeded) TempData["Success"] = hidden ? L["The question is hidden from the product page."].Value : L["The question is shown again."].Value;
        else TempData["Error"] = r.Error;
        return RedirectToAction(nameof(Index), new { hidden = !hidden });
    }
}
