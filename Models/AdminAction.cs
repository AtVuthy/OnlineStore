using System.ComponentModel.DataAnnotations;

namespace OnlineStore.Models;

/// <summary>
/// One line of the activity log (Admin → Activity log): who changed what in the admin pages, and when.
/// Written automatically for every change made in the admin area (see ActivityLogFilter).
/// </summary>
public class AdminAction
{
    public long Id { get; set; }

    [StringLength(450)]
    public string? UserId { get; set; }

    /// <summary>Name and e-mail at the time (kept even if the account is removed later).</summary>
    [StringLength(200)]
    public string UserName { get; set; } = "";

    public DateTime AtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>The admin page, e.g. "Returns", "Settings", "Team".</summary>
    [StringLength(60)]
    public string Section { get; set; } = "";

    /// <summary>The button pressed, e.g. "Refund", "Save", "Remove".</summary>
    [StringLength(60)]
    public string Action { get; set; } = "";

    /// <summary>Which record (order, product, person …) when the page names one.</summary>
    [StringLength(100)]
    public string? EntityId { get; set; }

    /// <summary>The message the admin saw after the change (e.g. "Refund sent.").</summary>
    [StringLength(500)]
    public string? Summary { get; set; }

    /// <summary>The values that were sent (passwords and other secrets are never stored).</summary>
    [StringLength(1000)]
    public string? Details { get; set; }

    /// <summary>False when the change was refused (an error message was shown).</summary>
    public bool Succeeded { get; set; } = true;

    [StringLength(64)]
    public string? IpAddress { get; set; }
}
