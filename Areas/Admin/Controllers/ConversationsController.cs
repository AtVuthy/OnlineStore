using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Controllers;
using OnlineStore.Data;
using OnlineStore.Helpers;
using OnlineStore.Models;

namespace OnlineStore.Areas.Admin.Controllers;

/// <summary>Read-only access to buyer–seller chats, for disputes and abuse reports.</summary>
[Area("Admin"), Authorize(Roles = Roles.Admin)]
[Authorize(Policy = StaffPolicies.Support)]
public class ConversationsController(ApplicationDbContext db) : Controller
{
    public async Task<IActionResult> Index(string? q, int page = 1)
    {
        var query = db.Conversations.AsNoTracking().Include(c => c.Buyer).Include(c => c.Seller).Where(c => !c.IsSupport);   // support chats: Admin → Support chat
        if (!string.IsNullOrWhiteSpace(q))
        {
            var t = q.Trim();
            query = query.Where(c => c.Buyer!.FullName.Contains(t) || c.Buyer.Email!.Contains(t) || (c.Seller!.StoreName != null && c.Seller.StoreName.Contains(t)));
        }
        ViewData["Q"] = q;
        ViewData["Counts"] = await db.ChatMessages.GroupBy(m => m.ConversationId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        return View(await PaginatedList<Conversation>.CreateAsync(query.OrderByDescending(c => c.LastMessageAtUtc), page, 25));
    }

    public async Task<IActionResult> Details(int id)
    {
        var c = await db.Conversations.AsNoTracking().Include(x => x.Buyer).Include(x => x.Seller).FirstOrDefaultAsync(x => x.ConversationId == id);
        if (c is null) return NotFound();
        var messages = await db.ChatMessages.AsNoTracking().Include(m => m.Sender).Include(m => m.Product).Include(m => m.Order)
            .Where(m => m.ConversationId == id).OrderBy(m => m.SentAtUtc).ToListAsync();
        return View(new ChatPageViewModel { Current = c, Messages = messages, ReadOnly = true, Me = "" });
    }

    /// <summary>Plays a voice message of any conversation (admins only).</summary>
    public async Task<IActionResult> Voice(long id, [FromServices] OnlineStore.Services.IVoiceStorage voice)
    {
        var file = await db.ChatMessages.AsNoTracking().Where(m => m.ChatMessageId == id).Select(m => m.AudioFile).FirstOrDefaultAsync();
        if (voice.Find(file) is not { } f) return NotFound();
        return PhysicalFile(f.Path, f.ContentType, enableRangeProcessing: true);
    }
}
