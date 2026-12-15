using System.ComponentModel.DataAnnotations;

namespace OnlineStore.Models;

/// <summary>A buyer's question on a product page, answered by the store. Everyone sees answered questions.</summary>
public class ProductQuestion
{
    public const int MaxPerDay = 5;

    public int ProductQuestionId { get; set; }

    public int ProductId { get; set; }
    public Product? Product { get; set; }

    [Required, StringLength(450)]
    public string AskerId { get; set; } = "";
    public ApplicationUser? Asker { get; set; }

    [Required, StringLength(500)]
    public string Question { get; set; } = "";

    [StringLength(1000)]
    public string? Answer { get; set; }
    public DateTime? AnsweredAtUtc { get; set; }

    /// <summary>Hidden by the marketplace (rude or off-topic). Hidden questions are not shown on the product page.</summary>
    public bool IsHidden { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
