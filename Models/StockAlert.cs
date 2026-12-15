namespace OnlineStore.Models;

/// <summary>"Tell me when it's back": a buyer waits for a sold-out product. Kept after the notice (NotifiedAtUtc set).</summary>
public class StockAlert
{
    public int StockAlertId { get; set; }

    public string UserId { get; set; } = "";
    public ApplicationUser? User { get; set; }

    public int ProductId { get; set; }
    public Product? Product { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>When the buyer was told the product is back (null = still waiting).</summary>
    public DateTime? NotifiedAtUtc { get; set; }
}
