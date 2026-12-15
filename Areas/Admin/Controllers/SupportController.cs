using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Controllers;
using OnlineStore.Data;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Areas.Admin.Controllers;

/// <summary>
/// Support chat: the marketplace team talks with sellers and drivers. One shared inbox; any admin can answer,
/// and the member sees the answers as coming from "Marketplace".
/// </summary>
[SkipActivityLog]   // chat messages are kept in the chat itself
[Area("Admin"), Authorize(Roles = Roles.Admin)]
[Authorize(Policy = StaffPolicies.Support)]
public class SupportController(ApplicationDbContext db, IChatService chat, UserManager<ApplicationUser> userManager) : Controller
{
    private string Me => userManager.GetUserId(User)!;

    public async Task<IActionResult> Index(int? id, string? kind)
    {
        var model = new ChatPageViewModel { Me = Me, Rows = await chat.SupportListAsync(kind) };
        ViewData["Kind"] = kind;
        if (id is { } cid)
        {
            var c = await db.Conversations.AsNoTracking().Include(x => x.Seller).FirstOrDefaultAsync(x => x.ConversationId == cid && x.IsSupport);
            if (c is null) return NotFound();
            model.Current = c;
            model.Other = c.Seller;
            model.Messages = (await db.ChatMessages.AsNoTracking().Include(m => m.Sender).Include(m => m.Product).Include(m => m.Order)
                .Where(m => m.ConversationId == cid).OrderByDescending(m => m.SentAtUtc).Take(100).ToListAsync()).AsEnumerable().Reverse().ToList();
            await chat.MarkSupportReadAsync(cid);
            var row = model.Rows.FirstOrDefault(r => r.Conversation.ConversationId == cid);
            if (row is not null) model.Rows[model.Rows.IndexOf(row)] = row with { Unread = false };
            else model.Rows.Insert(0, new ConversationRow(c, c.Seller!, null, false));   // new chat, or hidden by the filter
        }
        return View(model);
    }

    /// <summary>Opens (or creates) the support chat with a seller or driver, from their page.</summary>
    public async Task<IActionResult> Start(string id)
    {
        var r = await chat.SupportForAsync(id);
        if (!r.Succeeded) { TempData["Error"] = r.Error; return RedirectToAction(nameof(Index)); }
        return RedirectToAction(nameof(Index), new { id = r.Value!.ConversationId });
    }

    [HttpPost]
    public async Task<IActionResult> Send(int conversationId, string? body, int? productId, int? orderId)
    {
        var r = await chat.SendAsync(conversationId, Me, body, productId, orderId, asSupport: true);
        if (Request.Headers.Accept.ToString().Contains("application/json"))
            return Json(new { ok = r.Succeeded, error = r.Error, message = r.Succeeded ? chat.ToDto(r.Value!) : null });
        if (!r.Succeeded) TempData["Error"] = r.Error;
        return RedirectToAction(nameof(Index), new { id = conversationId });
    }

    [HttpPost]
    [RequestSizeLimit(VoiceStorage.MaxBytes + 64 * 1024)]
    public async Task<IActionResult> SendVoice(int conversationId, IFormFile? audio, int seconds)
    {
        var r = await chat.SendVoiceAsync(conversationId, Me, audio, seconds, null, null, asSupport: true);
        return Json(new { ok = r.Succeeded, error = r.Error, message = r.Succeeded ? chat.ToDto(r.Value!) : null });
    }

    [HttpPost]
    public async Task<IActionResult> Read(int conversationId)
    {
        await chat.MarkSupportReadAsync(conversationId);
        return Json(new { ok = true });
    }
}
