using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using OnlineStore.Data;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Controllers;

public class ChatPageViewModel
{
    public string Me { get; set; } = "";
    public List<ConversationRow> Rows { get; set; } = [];
    public Conversation? Current { get; set; }
    public ApplicationUser? Other { get; set; }
    public List<ChatMessage> Messages { get; set; } = [];
    public Product? ContextProduct { get; set; }
    public Order? ContextOrder { get; set; }
    public bool ReadOnly { get; set; }

    /// <summary>Buyers see the store name, sellers see the customer's name.</summary>
    public static string NameOf(ApplicationUser? u) =>
        u is null ? "" : u.SellerStatus != SellerStatus.None && !string.IsNullOrEmpty(u.StoreName) ? u.StoreName! : u.FullName;
}

/// <summary>
/// Live chat between buyers and sellers, and the support chat of sellers and drivers with the marketplace.
/// New messages arrive through SignalR (see wwwroot/js/chat.js).
/// </summary>
[Authorize(Roles = Roles.Buyer + "," + Roles.Seller + "," + Roles.Driver)]
public class MessagesController(ApplicationDbContext db, IChatService chat, UserManager<ApplicationUser> userManager, IStringLocalizer<SharedResource> L) : Controller
{
    private string Me => userManager.GetUserId(User)!;

    public async Task<IActionResult> Index(int? id, int? productId, int? orderId)
    {
        var model = new ChatPageViewModel { Me = Me, Rows = await chat.ListAsync(Me) };
        if (id is { } cid)
        {
            var c = await chat.LoadAsync(cid, Me);
            if (c is null) return NotFound();
            model.Current = c;
            model.Other = c.SellerId == Me ? c.Buyer : c.Seller;
            model.Messages = (await db.ChatMessages.AsNoTracking().Include(m => m.Sender).Include(m => m.Product).Include(m => m.Order)
                .Where(m => m.ConversationId == cid).OrderByDescending(m => m.SentAtUtc).Take(100).ToListAsync()).AsEnumerable().Reverse().ToList();
            if (productId is { } pid) model.ContextProduct = await db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.ProductId == pid && p.SellerId == c.SellerId);
            if (orderId is { } oid) model.ContextOrder = c.IsSupport
                ? await db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.OrderId == oid && (o.Items.Any(i => i.SellerId == Me) || db.DeliveryJobs.Any(j => j.OrderId == oid && j.DriverId == Me)))
                : await db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.OrderId == oid && o.BuyerId == c.BuyerId && o.Items.Any(i => i.SellerId == c.SellerId));
            await chat.MarkReadAsync(cid, Me);
            var row = model.Rows.FirstOrDefault(r => r.Conversation.ConversationId == cid);
            if (row is not null) model.Rows[model.Rows.IndexOf(row)] = row with { Unread = false };
        }
        return View(model);
    }

    /// <summary>Sellers and drivers: the chat with the marketplace team (optionally about an order or product).</summary>
    [Authorize(Roles = Roles.Seller + "," + Roles.Driver)]
    public async Task<IActionResult> Support(int? productId, int? orderId)
    {
        var r = await chat.SupportForAsync(Me);
        if (!r.Succeeded)
        {
            TempData["Error"] = r.Error;
            return RedirectToAction(nameof(Index));
        }
        return RedirectToAction(nameof(Index), new { id = r.Value!.ConversationId, productId, orderId });
    }

    /// <summary>Opens (or creates) the chat with a store or customer, optionally about a product or order.</summary>
    public async Task<IActionResult> With(string id, int? productId, int? orderId)
    {
        var r = await chat.StartAsync(Me, id, User.IsInRole(Roles.Buyer));
        if (!r.Succeeded)
        {
            TempData["Error"] = r.Error;
            return RedirectToAction(nameof(Index));
        }
        return RedirectToAction(nameof(Index), new { id = r.Value!.ConversationId, productId, orderId });
    }

    [HttpPost, Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(OnlineStore.Services.RequestLimits.Forms)]
    public async Task<IActionResult> Send(int conversationId, string? body, int? productId, int? orderId)
    {
        var r = await chat.SendAsync(conversationId, Me, body, productId, orderId);
        if (Request.Headers.Accept.ToString().Contains("application/json"))
            return Json(new { ok = r.Succeeded, error = r.Error, message = r.Succeeded ? chat.ToDto(r.Value!) : null });
        if (!r.Succeeded) TempData["Error"] = r.Error;
        return RedirectToAction(nameof(Index), new { id = conversationId });
    }

    [HttpPost, Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(OnlineStore.Services.RequestLimits.Forms)]
    [RequestSizeLimit(VoiceStorage.MaxBytes + 64 * 1024)]
    public async Task<IActionResult> SendVoice(int conversationId, IFormFile? audio, int seconds, int? productId, int? orderId)
    {
        var r = await chat.SendVoiceAsync(conversationId, Me, audio, seconds, productId, orderId);
        return Json(new { ok = r.Succeeded, error = r.Error, message = r.Succeeded ? chat.ToDto(r.Value!) : null });
    }

    /// <summary>Plays a voice message: only for the two people of the conversation, or an admin.</summary>
    [HttpGet]
    public async Task<IActionResult> Voice(long id, [FromServices] IVoiceStorage voice)
    {
        var m = await db.ChatMessages.AsNoTracking().Include(x => x.Conversation).FirstOrDefaultAsync(x => x.ChatMessageId == id);
        if (m?.Conversation is null || !(m.Conversation.IsParticipant(Me) || User.IsInRole(Roles.Admin))) return NotFound();
        if (voice.Find(m.AudioFile) is not { } f) return NotFound();
        Response.Headers.CacheControl = "private, max-age=86400";
        return PhysicalFile(f.Path, f.ContentType, enableRangeProcessing: true);   // ranges: Safari needs them to play
    }

    [HttpPost]
    public async Task<IActionResult> Read(int conversationId)
    {
        await chat.MarkReadAsync(conversationId, Me);
        return Json(new { ok = true });
    }
}
