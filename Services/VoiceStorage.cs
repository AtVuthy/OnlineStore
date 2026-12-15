using Microsoft.Extensions.Localization;
using OnlineStore.Localization;

namespace OnlineStore.Services;

/// <summary>
/// Voice messages of the chat. Kept in App_Data\voice (never under wwwroot): only the two people of the
/// conversation (and admins) can play them, through /Messages/Voice/{id}.
/// </summary>
public interface IVoiceStorage
{
    Task<(string? Name, string? Error)> SaveAsync(IFormFile file);
    /// <summary>Full path and content type of a saved clip, or null.</summary>
    (string Path, string ContentType)? Find(string? name);
    void Delete(string? name);
}

public class VoiceStorage(IWebHostEnvironment env, IStringLocalizer<SharedResource> L) : IVoiceStorage
{
    public const int MaxBytes = 3 * 1024 * 1024;   // 2 minutes at the browsers' usual bit rates fit easily
    public const int MaxSeconds = 120;

    // What browsers record: Chrome/Edge/Firefox → WebM or Ogg (Opus), Safari/iPhone → MP4 (AAC).
    private static readonly Dictionary<string, string> Types = new()
    {
        [".webm"] = "audio/webm", [".ogg"] = "audio/ogg", [".m4a"] = "audio/mp4", [".mp3"] = "audio/mpeg", [".wav"] = "audio/wav"
    };
    private string Folder => System.IO.Path.Combine(env.ContentRootPath, "App_Data", "voice");

    public async Task<(string? Name, string? Error)> SaveAsync(IFormFile file)
    {
        if (file.Length == 0) return (null, L["The recording is empty."]);
        if (file.Length > MaxBytes) return (null, L["The recording is too long."]);
        var type = (file.ContentType ?? "").Split(';')[0].Trim().ToLowerInvariant();
        var ext = type switch
        {
            "audio/webm" or "video/webm" => ".webm",
            "audio/ogg" => ".ogg",
            "audio/mp4" or "audio/x-m4a" or "audio/aac" or "video/mp4" => ".m4a",
            "audio/mpeg" => ".mp3",
            "audio/wav" or "audio/x-wav" or "audio/wave" => ".wav",
            _ => null
        };
        if (ext is null) return (null, L["This kind of recording is not supported."]);
        Directory.CreateDirectory(Folder);
        var name = $"{Guid.NewGuid():N}{ext}";
        await using var stream = File.Create(System.IO.Path.Combine(Folder, name));
        await file.CopyToAsync(stream);
        return (name, null);
    }

    public (string Path, string ContentType)? Find(string? name)
    {
        if (string.IsNullOrEmpty(name) || name != System.IO.Path.GetFileName(name) || !Types.TryGetValue(System.IO.Path.GetExtension(name).ToLowerInvariant(), out var type)) return null;
        var path = System.IO.Path.Combine(Folder, name);
        return File.Exists(path) ? (path, type) : null;
    }

    public void Delete(string? name)
    {
        if (Find(name) is { } f) try { File.Delete(f.Path); } catch (IOException) { }
    }
}
