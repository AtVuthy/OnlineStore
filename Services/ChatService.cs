using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using OnlineStore.Data;
using OnlineStore.Hubs;
using OnlineStore.Localization;
using OnlineStore.Models;

namespace OnlineStore.Services;

public record ConversationRow(Conversation Conversation, ApplicationUser Other, ChatMessage? Last, bool Unread);

public interface IChatService
{
    /// <summary>Finds or opens the chat between the signed-in user and another user (buyer ↔ seller only).</summary>
    Task<ServiceResult<Conversation>> StartAsync(string userId, string otherUserId, bool userIsBuyer);
    Task<List<ConversationRow>> ListAsync(string userId);
    Task<Conversation?> LoadAsync(int conversationId, string userId, bool asAdmin = false);
    /// <param name="asSupport">An admin writing in a support chat (any admin can answer for the marketplace).</param>
    Task<ServiceResult<ChatMessage>> SendAsync(int conversationId, string senderId, string? body, int? productId, int? orderId, bool asSupport = false);
    /// <summary>Sends a recorded voice message (up to 2 minutes).</summary>
    Task<ServiceResult<ChatMessage>> SendVoiceAsync(int conversationId, string senderId, IFormFile? audio, int seconds, int? productId, int? orderId, bool asSupport = false);
    Task MarkReadAsync(int conversationId, string userId);
    Task<int> UnreadCountAsync(string userId);
    object ToDto(ChatMessage m);

    // ---- Support chat: the marketplace (admins) ↔ one seller or driver
    /// <summary>The member's support chat, created on first use. Only for sellers and drivers.</summary>
    Task<ServiceResult<Conversation>> SupportForAsync(string memberId);
    /// <summary>Admin inbox. kind: "sellers", "drivers" or null for all.</summary>
    Task<List<ConversationRow>> SupportListAsync(string? kind);
    Task MarkSupportReadAsync(int conversationId);
    /// <summary>Support chats with messages from the member that no admin has read yet.</summary>
    Task<int> SupportUnreadCountAsync();
}

public class ChatService(ApplicationDbContext db, ILiveEvents live, IVoiceStorage voice, INotifier notifier, IStringLocalizer<SharedResource> L) : IChatService
{
    public const int MaxLength = 2000;
    public const int MaxPerMinute = 20;

    public async Task<ServiceResult<Conversation>> StartAsync(string userId, string otherUserId, bool userIsBuyer)
    {
        if (userId == otherUserId) return ServiceResult<Conversation>.Fail(L["You cannot chat with yourself."]);
        var other = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == otherUserId);
        if (other is null) return ServiceResult<Conversation>.Fail(L["User not found."]);

        string buyerId, sellerId;
        if (userIsBuyer && other.SellerStatus == SellerStatus.Approved)
        {
            buyerId = userId; sellerId = otherUserId;          // a buyer contacts a store
        }
        else if (await db.OrderItems.AnyAsync(i => i.SellerId == userId && i.Order!.BuyerId == otherUserId))
        {
            buyerId = otherUserId; sellerId = userId;          // a seller contacts a customer who bought from them
        }
        else return ServiceResult<Conversation>.Fail(L["You can only chat with a store, or with customers who ordered from your store."]);

        var c = await db.Conversations.FirstOrDefaultAsync(x => x.BuyerId == buyerId && x.SellerId == sellerId && !x.IsSupport);
        if (c is null)
        {
            c = new Conversation { BuyerId = buyerId, SellerId = sellerId };
            db.Conversations.Add(c);
            try { await db.SaveChangesAsync(); }
            catch (DbUpdateException) // opened at the same moment from another tab
            {
                db.Entry(c).State = EntityState.Detached;
                c = await db.Conversations.FirstAsync(x => x.BuyerId == buyerId && x.SellerId == sellerId);
            }
        }
        return ServiceResult<Conversation>.Ok(c);
    }

    public async Task<ServiceResult<Conversation>> SupportForAsync(string memberId)
    {
        var member = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == memberId);
        if (member is null || (member.SellerStatus == SellerStatus.None && member.DriverStatus == DriverStatus.None))
            return ServiceResult<Conversation>.Fail(L["Support chat is for sellers and drivers."]);
        var c = await db.Conversations.FirstOrDefaultAsync(x => x.IsSupport && x.SellerId == memberId);
        if (c is null)
        {
            // BuyerId = SellerId = the member: one support chat per member (the unique index), never equal in a normal chat.
            c = new Conversation { IsSupport = true, BuyerId = memberId, SellerId = memberId };
            db.Conversations.Add(c);
            try { await db.SaveChangesAsync(); }
            catch (DbUpdateException)
            {
                db.Entry(c).State = EntityState.Detached;
                c = await db.Conversations.FirstAsync(x => x.IsSupport && x.SellerId == memberId);
            }
        }
        return ServiceResult<Conversation>.Ok(c);
    }

    public async Task<List<ConversationRow>> SupportListAsync(string? kind)
    {
        var q = db.Conversations.AsNoTracking().Where(c => c.IsSupport);
        if (kind == "sellers") q = q.Where(c => c.Seller!.SellerStatus != SellerStatus.None);
        else if (kind == "drivers") q = q.Where(c => c.Seller!.DriverStatus != DriverStatus.None);
        var rows = await q.OrderByDescending(c => c.LastMessageAtUtc)
            .Select(c => new
            {
                C = c,
                Other = c.Seller!,
                Last = c.Messages.OrderByDescending(m => m.SentAtUtc).FirstOrDefault(),
                Unread = c.Messages.Any(m => m.SenderId == c.SellerId && m.SentAtUtc > c.BuyerReadAtUtc)
            })
            .Take(300).ToListAsync();
        return rows.Select(r => new ConversationRow(r.C, r.Other, r.Last, r.Unread)).ToList();
    }

    public async Task MarkSupportReadAsync(int conversationId)
    {
        var now = DateTime.UtcNow;
        var n = await db.Conversations.Where(c => c.ConversationId == conversationId && c.IsSupport)
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.BuyerReadAtUtc, now));
        if (n > 0) await live.SupportUnreadAsync(await SupportUnreadCountAsync());
    }

    public Task<int> SupportUnreadCountAsync() => db.Conversations.CountAsync(c =>
        c.IsSupport && c.Messages.Any(m => m.SenderId == c.SellerId && m.SentAtUtc > c.BuyerReadAtUtc));

    public async Task<List<ConversationRow>> ListAsync(string userId)
    {
        var rows = await db.Conversations.AsNoTracking()
            .Where(c => c.BuyerId == userId || c.SellerId == userId)
            .OrderByDescending(c => c.LastMessageAtUtc)
            .Select(c => new
            {
                C = c,
                Other = c.SellerId == userId ? c.Buyer! : c.Seller!,
                Last = c.Messages.OrderByDescending(m => m.SentAtUtc).FirstOrDefault(),
                // In a support chat the member is the "seller" side (BuyerReadAtUtc belongs to the admins).
                Unread = c.Messages.Any(m => m.SenderId != userId && m.SentAtUtc > (c.SellerId == userId ? c.SellerReadAtUtc : c.BuyerReadAtUtc))
            })
            .Take(200).ToListAsync();
        return rows.Select(r => new ConversationRow(r.C, r.Other, r.Last, r.Unread)).ToList();
    }

    public Task<Conversation?> LoadAsync(int conversationId, string userId, bool asAdmin = false) =>
        db.Conversations.AsNoTracking().Include(c => c.Buyer).Include(c => c.Seller)
            .FirstOrDefaultAsync(c => c.ConversationId == conversationId && (asAdmin || c.BuyerId == userId || c.SellerId == userId));

    public async Task<ServiceResult<ChatMessage>> SendAsync(int conversationId, string senderId, string? body, int? productId, int? orderId, bool asSupport = false)
    {
        body = body?.Trim();
        if (string.IsNullOrEmpty(body)) return ServiceResult<ChatMessage>.Fail(L["Please write a message."]);
        if (body.Length > MaxLength) return ServiceResult<ChatMessage>.Fail(L["A message can be at most {0} characters.", MaxLength]);
        return await DeliverAsync(conversationId, senderId, new ChatMessage { Body = body }, productId, orderId, asSupport);
    }

    public async Task<ServiceResult<ChatMessage>> SendVoiceAsync(int conversationId, string senderId, IFormFile? audio, int seconds, int? productId, int? orderId, bool asSupport = false)
    {
        if (audio is null) return ServiceResult<ChatMessage>.Fail(L["The recording is empty."]);
        if (seconds > VoiceStorage.MaxSeconds + 2) return ServiceResult<ChatMessage>.Fail(L["The recording is too long."]);
        // Check the conversation before keeping the file.
        var c = await db.Conversations.AsNoTracking().FirstOrDefaultAsync(x => x.ConversationId == conversationId);
        if (c is null || !MaySend(c, senderId, asSupport)) return ServiceResult<ChatMessage>.Fail(L["Conversation not found."]);
        var (name, error) = await voice.SaveAsync(audio);
        if (error is not null) return ServiceResult<ChatMessage>.Fail(error);
        var r = await DeliverAsync(conversationId, senderId,
            new ChatMessage { Body = "", AudioFile = name, AudioSeconds = Math.Clamp(seconds, 1, VoiceStorage.MaxSeconds) }, productId, orderId, asSupport);
        if (!r.Succeeded) voice.Delete(name);
        return r;
    }

    /// <summary>Buyer ↔ seller chats: only the two people. Support chats: the member, or an admin writing for the marketplace.</summary>
    private static bool MaySend(Conversation c, string senderId, bool asSupport) =>
        c.IsSupport ? asSupport || senderId == c.MemberId : !asSupport && c.IsParticipant(senderId);

    /// <summary>Checks the sender and the rate limit, saves the message and pushes it live.</summary>
    private async Task<ServiceResult<ChatMessage>> DeliverAsync(int conversationId, string senderId, ChatMessage m, int? productId, int? orderId, bool asSupport)
    {
        var c = await db.Conversations.FirstOrDefaultAsync(x => x.ConversationId == conversationId);
        if (c is null || !MaySend(c, senderId, asSupport)) return ServiceResult<ChatMessage>.Fail(L["Conversation not found."]);
        var since = DateTime.UtcNow.AddMinutes(-1);
        if (await db.ChatMessages.CountAsync(m => m.SenderId == senderId && m.SentAtUtc > since) >= MaxPerMinute)
            return ServiceResult<ChatMessage>.Fail(L["You are sending messages too quickly. Please wait a moment."]);

        // A message may point at one of the seller's products or one of this buyer's orders with the seller.
        if (productId is { } pid && !await db.Products.AnyAsync(p => p.ProductId == pid && p.SellerId == c.SellerId)) productId = null;
        // In a support chat: one of the member's products, or an order the member sells in or delivers.
        if (orderId is { } oid && !(c.IsSupport
                ? await db.Orders.AnyAsync(o => o.OrderId == oid && (o.Items.Any(i => i.SellerId == c.SellerId) || db.DeliveryJobs.Any(j => j.OrderId == oid && j.DriverId == c.SellerId)))
                : await db.Orders.AnyAsync(o => o.OrderId == oid && o.BuyerId == c.BuyerId && o.Items.Any(i => i.SellerId == c.SellerId)))) orderId = null;
        // Notify by e-mail/Telegram only for the first message after a quiet spell (not for every line of a conversation).
        var fromTeam = c.IsSupport && asSupport;
        var quietSince = DateTime.UtcNow.AddMinutes(-10);
        var notify = c.IsSupport && !await db.ChatMessages.AnyAsync(x => x.ConversationId == c.ConversationId && x.SentAtUtc > quietSince
                         && (fromTeam ? x.SenderId != c.SellerId : x.SenderId == c.SellerId));

        m.ConversationId = c.ConversationId; m.SenderId = senderId; m.ProductId = productId; m.OrderId = orderId;
        db.ChatMessages.Add(m);
        c.LastMessageAtUtc = m.SentAtUtc;
        if (c.IsSupport) { if (fromTeam) c.BuyerReadAtUtc = m.SentAtUtc; else c.SellerReadAtUtc = m.SentAtUtc; }
        else if (senderId == c.BuyerId) c.BuyerReadAtUtc = m.SentAtUtc; else c.SellerReadAtUtc = m.SentAtUtc;
        await db.SaveChangesAsync();

        await db.Entry(m).Reference(x => x.Sender).LoadAsync();
        if (m.ProductId is not null) await db.Entry(m).Reference(x => x.Product).LoadAsync();
        if (m.OrderId is not null) await db.Entry(m).Reference(x => x.Order).LoadAsync();
        // Unread count first, then the message: if the recipient has the chat open, the "read" it sends back
        // afterwards resets the badge to 0, so it can never be left at 1.
        if (c.IsSupport)
        {
            if (fromTeam) await live.UnreadAsync(c.MemberId, await UnreadCountAsync(c.MemberId));
            await live.SupportUnreadAsync(await SupportUnreadCountAsync());
            var dto = ToDto(m);
            await live.ChatAsync([c.MemberId], dto);
            await live.AdminChatAsync(dto);
            if (notify) await notifier.SupportMessageAsync(m.ChatMessageId);
            return ServiceResult<ChatMessage>.Ok(m);
        }
        var recipient = c.OtherId(senderId);
        await live.UnreadAsync(recipient, await UnreadCountAsync(recipient));
        await live.ChatAsync([c.BuyerId, c.SellerId], ToDto(m));
        try { await notifier.ChatMessageAsync(m.ChatMessageId); }       // a notification on the other person's phone; a problem here must not lose the message
        catch (Exception) { /* the message is saved and shown live: that is what matters */ }
        return ServiceResult<ChatMessage>.Ok(m);
    }

    public async Task MarkReadAsync(int conversationId, string userId)
    {
        var now = DateTime.UtcNow;
        var n = await db.Conversations.Where(c => c.ConversationId == conversationId && c.BuyerId == userId && !c.IsSupport)
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.BuyerReadAtUtc, now));
        n += await db.Conversations.Where(c => c.ConversationId == conversationId && c.SellerId == userId)
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.SellerReadAtUtc, now));
        if (n > 0) await live.UnreadAsync(userId, await UnreadCountAsync(userId));
    }

    public Task<int> UnreadCountAsync(string userId) => db.Conversations.CountAsync(c =>
        (c.BuyerId == userId && !c.IsSupport && c.Messages.Any(m => m.SenderId != userId && m.SentAtUtc > c.BuyerReadAtUtc)) ||
        (c.SellerId == userId && c.Messages.Any(m => m.SenderId != userId && m.SentAtUtc > c.SellerReadAtUtc)));

    /// <summary>What the browser gets. Text is inserted with textContent, never as HTML.</summary>
    public object ToDto(ChatMessage m)
    {
        var support = m.Conversation?.IsSupport == true;
        var fromTeam = support && m.SenderId != m.Conversation!.MemberId;
        return new
        {
            id = m.ChatMessageId,
            conversationId = m.ConversationId,
            senderId = m.SenderId,
            support,
            fromSupport = fromTeam,
            senderName = fromTeam ? L["Marketplace"].Value
                : m.Sender?.StoreName is { Length: > 0 } store && m.Sender.SellerStatus != SellerStatus.None ? store : m.Sender?.FullName,
            teamMember = fromTeam ? m.Sender?.FullName : null,
        body = m.Body,
        audio = m.AudioFile is null ? null : new { url = $"/Messages/Voice/{m.ChatMessageId}", seconds = m.AudioSeconds ?? 0 },
        sentAt = DateTime.SpecifyKind(m.SentAtUtc, DateTimeKind.Utc).ToString("o"),
        product = m.Product is null ? null : new { id = m.Product.ProductId, name = m.Product.ProductName },
        order = m.Order is null ? null : new { id = m.Order.OrderId, number = m.Order.OrderNumber }
        };
    }
}
