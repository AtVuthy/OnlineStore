using OnlineStore.Localization;
using Microsoft.Extensions.Localization;
namespace OnlineStore.Services;

public interface IImageStorage
{
    Task<(string? Url, string? Error)> SaveProductImageAsync(IFormFile file);
    void Delete(string? url);
    /// <summary>Makes a separate copy of an uploaded picture (so removing one use never deletes the other). Null when there is nothing to copy.</summary>
    string? Copy(string? url);
}

/// <summary>Stores uploaded product photos under wwwroot/uploads/products.</summary>
public class LocalImageStorage(IWebHostEnvironment env, IStringLocalizer<SharedResource> L) : IImageStorage
{
    private static readonly string[] AllowedExtensions = [".jpg", ".jpeg", ".png", ".webp"];
    private const long MaxBytes = 5 * 1024 * 1024;
    private const string Folder = "uploads/products";

    public async Task<(string? Url, string? Error)> SaveProductImageAsync(IFormFile file)
    {
        if (file.Length == 0) return (null, L["The uploaded file is empty."]);
        if (file.Length > MaxBytes) return (null, L["Image must be 5 MB or smaller."]);
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!AllowedExtensions.Contains(ext)) return (null, L["Only JPG, PNG or WEBP images are allowed."]);
        if (!file.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) return (null, L["The file is not an image."]);

        if (!OnlineStore.Helpers.FileSignature.Matches(ext, await OnlineStore.Helpers.FileSignature.ReadHeadAsync(file))) return (null, L["The file is not an image."]);

        var dir = Path.Combine(env.WebRootPath, Folder);
        Directory.CreateDirectory(dir);
        var name = $"{Guid.NewGuid():N}{ext}";
        await using (var stream = File.Create(Path.Combine(dir, name)))
        {
            await file.CopyToAsync(stream);
        }
        return ($"/{Folder}/{name}", null);
    }

    public void Delete(string? url)
    {
        if (string.IsNullOrEmpty(url) || !url.StartsWith($"/{Folder}/")) return;
        var path = Path.Combine(env.WebRootPath, url.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
        if (File.Exists(path)) File.Delete(path);
    }

    public string? Copy(string? url)
    {
        if (string.IsNullOrEmpty(url) || !url.StartsWith($"/{Folder}/") || url.Contains("..")) return null;
        var from = Path.Combine(env.WebRootPath, url.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(from)) return null;
        var name = $"{Guid.NewGuid():N}{Path.GetExtension(from)}";
        File.Copy(from, Path.Combine(env.WebRootPath, Folder, name));
        return $"/{Folder}/{name}";
    }
}
