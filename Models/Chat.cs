using System.ComponentModel.DataAnnotations;

namespace OnlineStore.Models;

/// <summary>One chat thread between a buyer and a seller (one per pair; messages can point at a product or an order).</summary>
public class Conversation
{
    public int ConversationId { get; set; }

    public string BuyerId { get; set; } = "";
    public ApplicationUser? Buyer { get; set; }

    public string SellerId { get; set; } = "";
    public ApplicationUser? Seller { get; set; }

    /// <summary>
    /// A chat between the marketplace (any admin) and one seller or driver. Then BuyerId = SellerId = that member,
    /// SellerReadAtUtc is the member's read time and BuyerReadAtUtc the admins' (shared by all admins).
    /// </summary>
    public bool IsSupport { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime LastMessageAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>Messages newer than these are unread for that side.</summary>
    public DateTime BuyerReadAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime SellerReadAtUtc { get; set; } = DateTime.UtcNow;

    public List<ChatMessage> Messages { get; set; } = [];

    public bool IsParticipant(string userId) => userId == BuyerId || userId == SellerId;
    public string OtherId(string userId) => userId == BuyerId ? SellerId : BuyerId;
    /// <summary>The seller or driver of a support chat.</summary>
    public string MemberId => SellerId;
}

public class ChatMessage
{
    public long ChatMessageId { get; set; }
    public int ConversationId { get; set; }
    public Conversation? Conversation { get; set; }

    public string SenderId { get; set; } = "";
    public ApplicationUser? Sender { get; set; }

    /// <summary>The text; empty for a voice message.</summary>
    [StringLength(2000)]
    public string Body { get; set; } = "";

    /// <summary>Voice message: file name in App_Data\voice (null = text message).</summary>
    [StringLength(100)]
    public string? AudioFile { get; set; }

    /// <summary>Length of the voice message in seconds.</summary>
    public int? AudioSeconds { get; set; }

    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public bool IsVoice => AudioFile is not null;

    /// <summary>Optional context: the product or order the message is about.</summary>
    public int? ProductId { get; set; }
    public Product? Product { get; set; }
    public int? OrderId { get; set; }
    public Order? Order { get; set; }

    public DateTime SentAtUtc { get; set; } = DateTime.UtcNow;
}
