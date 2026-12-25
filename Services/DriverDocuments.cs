using Microsoft.Extensions.Localization;
using OnlineStore.Localization;

namespace OnlineStore.Services;

/// <summary>
/// Drivers' ID card / licence photos. Kept in App_Data (never under wwwroot), so they can't be downloaded by URL;
/// only admins open them through Admin → Drivers.
/// </summary>
public interface IDriverDocuments
{
    Task<(string? Name, string? Error)> SaveAsync(IFormFile file);
    (Stream Stream, string ContentType)? Open(string? name);
    /// <summary>Removes a saved file (when the driver deletes the account).</summary>
    void Delete(string? name);
}

public class DriverDocuments(IWebHostEnvironment env, IStringLocalizer<SharedResource> L) : IDriverDocuments
{
    private static readonly Dictionary<string, string> Types = new()
    {
        [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg", [".png"] = "image/png", [".webp"] = "image/webp", [".pdf"] = "application/pdf"
    };
    private string Folder => Path.Combine(env.ContentRootPath, "App_Data", "driver-documents");

    public async Task<(string? Name, string? Error)> SaveAsync(IFormFile file)
    {
        if (file.Length == 0) return (null, L["The uploaded file is empty."]);
        if (file.Length > 5 * 1024 * 1024) return (null, L["The file must be 5 MB or smaller."]);
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!Types.ContainsKey(ext) || !OnlineStore.Helpers.FileSignature.Matches(ext, await OnlineStore.Helpers.FileSignature.ReadHeadAsync(file))) return (null, L["Please upload a JPG, PNG, WEBP or PDF file."]);
        Directory.CreateDirectory(Folder);
        var name = $"{Guid.NewGuid():N}{ext}";
        await using var stream = File.Create(Path.Combine(Folder, name));
        await file.CopyToAsync(stream);
        return (name, null);
    }

    public (Stream Stream, string ContentType)? Open(string? name)
    {
        // Only our own generated names: no paths.
        if (string.IsNullOrEmpty(name) || name != Path.GetFileName(name) || !Types.TryGetValue(Path.GetExtension(name).ToLowerInvariant(), out var type)) return null;
        var path = Path.Combine(Folder, name);
        return File.Exists(path) ? (File.OpenRead(path), type) : null;
    }

    public void Delete(string? name)
    {
        if (string.IsNullOrEmpty(name) || name != Path.GetFileName(name)) return;
        var path = Path.Combine(Folder, name);
        try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { /* in use: the next clean-up can try again */ }
    }
}
