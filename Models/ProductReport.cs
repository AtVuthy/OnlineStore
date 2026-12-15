using System.ComponentModel.DataAnnotations;

namespace OnlineStore.Models;

/// <summary>A buyer's report that a product is fake, wrong or not allowed. The admin dismisses it or hides the product.</summary>
public class ProductReport
{
    public int ProductReportId { get; set; }

    public int ProductId { get; set; }
    public Product? Product { get; set; }

    public string ReporterId { get; set; } = "";
    public ApplicationUser? Reporter { get; set; }

    [Display(Name = "Reason")]
    public ReportReason Reason { get; set; }

    [StringLength(1000), Display(Name = "Details")]
    public string? Details { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public ReportStatus Status { get; set; } = ReportStatus.Open;

    public string? HandledById { get; set; }
    public ApplicationUser? HandledBy { get; set; }
    public DateTime? HandledAtUtc { get; set; }

    [StringLength(500), Display(Name = "Note")]
    public string? AdminNote { get; set; }
}
