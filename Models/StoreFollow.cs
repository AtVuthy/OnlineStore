namespace OnlineStore.Models;

/// <summary>A buyer follows a store: they get an e-mail (at most once a day) when it adds products or starts a sale.</summary>
public class StoreFollow
{
    public int StoreFollowId { get; set; }

    public string BuyerId { get; set; } = "";
    public ApplicationUser? Buyer { get; set; }

    public string SellerId { get; set; } = "";
    public ApplicationUser? Seller { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>When the last "news from this store" e-mail was sent; news after this time goes in the next one.</summary>
    public DateTime? LastNotifiedAtUtc { get; set; }
}
