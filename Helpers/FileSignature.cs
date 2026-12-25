namespace OnlineStore.Helpers;

/// <summary>
/// Checks what an uploaded file REALLY is by its first bytes, not by the name or the type the browser claims
/// (both can be set to anything by whoever uploads). Only the kinds the shop accepts are known.
/// </summary>
public static class FileSignature
{
    public const int HeaderBytes = 16;

    /// <summary>True when the first bytes fit the kind of file the extension says (".jpg", ".png", ".webp", ".pdf").</summary>
    public static bool Matches(string extension, ReadOnlySpan<byte> head) => extension.ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => head.Length >= 3 && head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF,
        ".png" => head.Length >= 8 && head[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }),
        ".webp" => head.Length >= 12 && head[..4].SequenceEqual("RIFF"u8) && head[8..12].SequenceEqual("WEBP"u8),
        ".pdf" => head.Length >= 5 && head[..5].SequenceEqual("%PDF-"u8),
        _ => false
    };

    /// <summary>Reads the first bytes of an upload (the stream is rewound for the caller).</summary>
    public static async Task<byte[]> ReadHeadAsync(Microsoft.AspNetCore.Http.IFormFile file)
    {
        await using var s = file.OpenReadStream();
        var buffer = new byte[HeaderBytes];
        var n = 0;
        while (n < buffer.Length) { var r = await s.ReadAsync(buffer.AsMemory(n)); if (r == 0) break; n += r; }
        return buffer[..n];
    }
}
