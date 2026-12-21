using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Net.Http.Headers;

namespace OnlineStore.Helpers;

/// <summary>
/// How long browsers may keep the files in wwwroot. Without this they ask the server about every file on every visit.
/// A file whose address ends in <c>?v=…</c> (the pages add it with asp-append-version: it changes whenever the file changes)
/// can be kept for a year. Other files get a time that fits how often they change.
/// </summary>
public static class StaticFileCache
{
    public const string Forever = "public, max-age=31536000, immutable";
    public const string Revalidate = "no-cache";                       // keep a copy, but ask first (answered 304 when unchanged)

    /// <summary>The Cache-Control for a file, or null to leave it alone.</summary>
    public static string? For(PathString path, bool hasVersion)
    {
        var p = path.Value?.ToLowerInvariant() ?? "";
        // The service worker and the offline page must always be checked, or a new version would never reach the phones.
        if (p == "/sw.js" || p == "/offline.html") return Revalidate;
        if (hasVersion && (p.StartsWith("/css/") || p.StartsWith("/js/") || p.StartsWith("/lib/"))) return Forever;
        if (p.StartsWith("/lib/")) return "public, max-age=604800";                  // jQuery, Bootstrap … (7 days)
        if (p.StartsWith("/uploads/")) return "public, max-age=2592000";            // product photos have random names: a new photo is a new address (30 days)
        if (p.StartsWith("/img/") || p == "/favicon.ico") return "public, max-age=86400";   // logo, icons (1 day)
        if (p.StartsWith("/guides/")) return "public, max-age=3600";                // the admin can replace a guide video under the same name (1 hour)
        if (p.StartsWith("/css/") || p.StartsWith("/js/")) return Revalidate;       // our own files opened without ?v=
        return null;
    }

    public static void Apply(StaticFileResponseContext context)
    {
        var headers = context.Context.Response.GetTypedHeaders();
        if (headers.CacheControl is not null || context.Context.Response.Headers.ContainsKey(HeaderNames.CacheControl)) return;
        if (For(context.Context.Request.Path, context.Context.Request.Query.ContainsKey("v")) is { } value)
            context.Context.Response.Headers[HeaderNames.CacheControl] = value;
    }
}
