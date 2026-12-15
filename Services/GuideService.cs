using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Data;
using OnlineStore.Models;

namespace OnlineStore.Services;

/// <summary>Where one user stands with one role's guide video.</summary>
public record GuideStatus(string Role, bool Required, int Version, int WatchedVersion, DateTime? WatchedAtUtc)
{
    public bool Watched => WatchedVersion >= Version;
    public bool MustWatch => Required && !Watched;
}

/// <summary>
/// Guide videos (one per role and language). Sellers and drivers must watch theirs to the end before they can
/// work, buyers only when the admin turns it on (Admin → Settings). Asking everyone to watch again raises the version.
/// Default videos: wwwroot/guides/{role}-{lang}.mp4. A video the admin uploads (wwwroot/uploads/guides) replaces the default.
/// </summary>
public interface IGuideService
{
    Task<GuideStatus> StatusForAsync(ApplicationUser user, string role);
    Task<GuideStatus?> MustWatchAsync(string userId, string role);
    Task MarkWatchedAsync(string userId, string role);
    /// <summary>The video for a role in the page's language (falls back to English).</summary>
    string VideoUrl(string role, string? lang = null);
    bool HasUpload(string role, string lang);
    Task<string?> SaveUploadAsync(string role, string lang, IFormFile file);
    void DeleteUpload(string role, string lang);
}

public class GuideService(ApplicationDbContext db, IMarketplaceSettings settings, IWebHostEnvironment env) : IGuideService
{
    public static readonly string[] GuideRoles = [Roles.Seller, Roles.Driver, Roles.Buyer];
    public static readonly string[] Languages = ["en", "km", "zh"];
    public const long MaxUploadBytes = 100L * 1024 * 1024;

    public static bool IsGuideRole(string? role) => role is not null && GuideRoles.Contains(role);

    public static string LangOf(CultureInfo culture) => culture.Name.StartsWith("km") ? "km" : culture.Name.StartsWith("zh") ? "zh" : "en";

    private static (bool Required, int Version) Rule(MarketplaceSetting s, string role) => role switch
    {
        Roles.Seller => (s.SellerGuideRequired, s.SellerGuideVersion),
        Roles.Driver => (s.DriverGuideRequired, s.DriverGuideVersion),
        _ => (s.BuyerGuideRequired, s.BuyerGuideVersion)
    };

    private static int Watched(ApplicationUser u, string role) => role switch
    {
        Roles.Seller => u.SellerGuideWatched,
        Roles.Driver => u.DriverGuideWatched,
        _ => u.BuyerGuideWatched
    };

    public async Task<GuideStatus> StatusForAsync(ApplicationUser user, string role)
    {
        var (required, version) = Rule(await settings.GetAsync(), role);
        return new GuideStatus(role, required, version, Watched(user, role), user.GuideWatchedAtUtc);
    }

    public async Task<GuideStatus?> MustWatchAsync(string userId, string role)
    {
        var s = await settings.GetAsync();
        var (required, version) = Rule(s, role);
        if (!required) return null;
        var watched = await db.Users.Where(u => u.Id == userId)
            .Select(u => role == Roles.Seller ? u.SellerGuideWatched : role == Roles.Driver ? u.DriverGuideWatched : u.BuyerGuideWatched)
            .FirstOrDefaultAsync();
        return watched >= version ? null : new GuideStatus(role, true, version, watched, null);
    }

    public async Task MarkWatchedAsync(string userId, string role)
    {
        var (_, version) = Rule(await settings.GetAsync(), role);
        var now = DateTime.UtcNow;
        var users = db.Users.Where(u => u.Id == userId);
        _ = role switch
        {
            Roles.Seller => await users.ExecuteUpdateAsync(u => u.SetProperty(x => x.SellerGuideWatched, version).SetProperty(x => x.GuideWatchedAtUtc, now)),
            Roles.Driver => await users.ExecuteUpdateAsync(u => u.SetProperty(x => x.DriverGuideWatched, version).SetProperty(x => x.GuideWatchedAtUtc, now)),
            _ => await users.ExecuteUpdateAsync(u => u.SetProperty(x => x.BuyerGuideWatched, version).SetProperty(x => x.GuideWatchedAtUtc, now))
        };
    }

    private static string FileName(string role, string lang) => $"{role.ToLowerInvariant()}-{lang}.mp4";
    private string UploadPath(string role, string lang) => Path.Combine(env.WebRootPath, "uploads", "guides", FileName(role, lang));
    private string DefaultPath(string role, string lang) => Path.Combine(env.WebRootPath, "guides", FileName(role, lang));

    public bool HasUpload(string role, string lang) => File.Exists(UploadPath(role, lang));

    public string VideoUrl(string role, string? lang = null)
    {
        lang ??= LangOf(CultureInfo.CurrentUICulture);
        foreach (var l in new[] { lang, "en" }.Distinct())
        {
            var up = UploadPath(role, l);
            if (File.Exists(up)) return $"/uploads/guides/{FileName(role, l)}?v={File.GetLastWriteTimeUtc(up).Ticks}";
            if (File.Exists(DefaultPath(role, l))) return $"/guides/{FileName(role, l)}";
        }
        return "";
    }

    public async Task<string?> SaveUploadAsync(string role, string lang, IFormFile file)
    {
        if (!IsGuideRole(role) || !Languages.Contains(lang)) return "Unknown video.";
        if (file.Length == 0) return "The file is empty.";
        if (file.Length > MaxUploadBytes) return "The video is too large (100 MB at most).";
        // MP4 files have "ftyp" at byte 4.
        var head = new byte[12];
        await using (var s = file.OpenReadStream()) { _ = await s.ReadAtLeastAsync(head, 12, throwOnEndOfStream: false); }
        if (System.Text.Encoding.ASCII.GetString(head, 4, 4) != "ftyp") return "Please upload an MP4 video.";
        var path = UploadPath(role, lang);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        await using (var o = File.Create(tmp)) await file.CopyToAsync(o);
        File.Move(tmp, path, overwrite: true);
        return null;
    }

    public void DeleteUpload(string role, string lang)
    {
        if (!IsGuideRole(role) || !Languages.Contains(lang)) return;
        var path = UploadPath(role, lang);
        if (File.Exists(path)) File.Delete(path);
    }
}

/// <summary>
/// Sends sellers (Seller Center) and drivers (Driver area) to their guide video until they have watched it,
/// and buyers at checkout when the admin requires the buyer guide.
/// </summary>
public class GuideGateFilter(IGuideService guides) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var user = context.HttpContext.User;
        var role = RoleFor(context, user);
        if (role is not null && user.FindFirstValue(ClaimTypes.NameIdentifier) is { } id && await guides.MustWatchAsync(id, role) is not null)
        {
            var req = context.HttpContext.Request;
            if (req.Headers.Accept.ToString().Contains("application/json") || req.Headers.XRequestedWith == "XMLHttpRequest")
            {
                context.Result = new StatusCodeResult(StatusCodes.Status403Forbidden);
                return;
            }
            // After a form post, come back to the page's start rather than to the post address.
            var back = HttpMethods.IsGet(req.Method) ? req.Path + req.QueryString
                : role == Roles.Seller ? "/Seller/Dashboard" : role == Roles.Driver ? "/Driver/Jobs" : "/Cart";
            context.Result = new RedirectToActionResult("Watch", "Guide", new { area = "", role, returnUrl = back.ToString() });
            return;
        }
        await next();
    }

    private static string? RoleFor(ActionExecutingContext c, ClaimsPrincipal user)
    {
        if (user.Identity?.IsAuthenticated != true) return null;
        var area = c.RouteData.Values["area"] as string;
        if (string.Equals(area, "Seller", StringComparison.OrdinalIgnoreCase) && user.IsInRole(Roles.Seller)) return Roles.Seller;
        if (string.Equals(area, "Driver", StringComparison.OrdinalIgnoreCase) && user.IsInRole(Roles.Driver)) return Roles.Driver;
        if (string.IsNullOrEmpty(area) && c.RouteData.Values["controller"] is "Checkout" && user.IsInRole(Roles.Buyer)) return Roles.Buyer;
        return null;
    }
}
