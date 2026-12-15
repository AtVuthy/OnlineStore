namespace OnlineStore.Models;

public class Cart
{
    public int CartId { get; set; }
    public string BuyerId { get; set; } = "";
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>When the "you left items in your cart" e-mail was sent (one per change of the cart).</summary>
    public DateTime? ReminderSentAtUtc { get; set; }

    /// <summary>Coupon codes the buyer applied (one per store + one marketplace); checked again when the order is placed.</summary>
    public ICollection<CartCoupon> Coupons { get; set; } = new List<CartCoupon>();
    public ICollection<CartItem> Items { get; set; } = new List<CartItem>();
}
