using Microsoft.AspNetCore.Http;

namespace OnlineStore.Helpers;

/// <summary>
/// "You looked at these": the last products a visitor opened, newest first, kept in a cookie in their own browser
/// (works for guests too, nothing is stored on the server).
/// </summary>
public static class RecentlyViewed
{
    public const string Cookie = "recently-viewed";
    public const int Keep = 20;

    public static List<int> Read(HttpRequest request) =>
        (request.Cookies[Cookie] ?? "").Split('.', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => int.TryParse(x, out var id) ? id : 0).Where(id => id > 0).Distinct().Take(Keep).ToList();

    public static void Add(HttpContext http, int productId)
    {
        var ids = Read(http.Request);
        ids.Remove(productId);
        ids.Insert(0, productId);
        http.Response.Cookies.Append(Cookie, string.Join('.', ids.Take(Keep)), Options(http));
    }

    public static void Clear(HttpContext http) => http.Response.Cookies.Delete(Cookie, Options(http));

    private static CookieOptions Options(HttpContext http) => new()
    {
        MaxAge = TimeSpan.FromDays(30), HttpOnly = true, IsEssential = true, SameSite = SameSiteMode.Lax, Secure = http.Request.IsHttps, Path = "/"
    };
}
