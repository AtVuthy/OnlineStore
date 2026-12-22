using System.ComponentModel.DataAnnotations;

namespace OnlineStore.Models;

/// <summary>
/// One browser or phone that agreed to get notifications ("Notifications on this device"). The endpoint is an address at the browser maker's
/// push service (Google, Mozilla, Apple, Microsoft) and the two keys let only this device read what we send. A person can have several devices.
/// </summary>
public class PushDevice
{
    public int PushDeviceId { get; set; }

    [Required, StringLength(450)]
    public string UserId { get; set; } = "";
    public ApplicationUser? User { get; set; }

    /// <summary>SHA-256 of <see cref="Endpoint"/> in hex. The endpoint itself is too long for a unique index.</summary>
    [Required, StringLength(64)]
    public string EndpointHash { get; set; } = "";

    [Required, StringLength(2048)]
    public string Endpoint { get; set; } = "";

    /// <summary>The device's public key (base64url) and the shared secret it made for us (base64url): both are needed to encrypt a message for it.</summary>
    [Required, StringLength(200)]
    public string P256dh { get; set; } = "";
    [Required, StringLength(100)]
    public string Auth { get; set; } = "";

    [StringLength(300)]
    public string? UserAgent { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    /// <summary>When the device last told us it is still subscribed (it does so each time the page is opened).</summary>
    public DateTime LastSeenAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastSentAtUtc { get; set; }
    /// <summary>Failed sends in a row. A device that keeps failing is removed.</summary>
    public int FailureCount { get; set; }
}
