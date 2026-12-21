using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace OnlineStore.Services;

/// <summary>
/// The "Proxy" section: use it when the site is behind Cloudflare, a load balancer or another reverse proxy.
/// Without it every visitor looks like the proxy: the request limits (log-in tries, sign-ups, SMS codes) would count everyone together,
/// the activity log would show the proxy's address, and the site would not know a visitor came in over HTTPS.
/// Forwarded addresses are only trusted when the request really comes from one of YOUR proxies. Trusting them from anyone would let
/// a visitor write any address in a header and slip past the request limits.
/// </summary>
public class ProxySettings
{
    /// <summary>Off by default (the site is reached directly).</summary>
    public bool Enabled { get; set; }

    /// <summary><c>Cloudflare</c> trusts Cloudflare's published addresses and reads the visitor from the <c>CF-Connecting-IP</c> header. Empty = none.</summary>
    public string Preset { get; set; } = "";

    /// <summary>Addresses of your own proxies, e.g. <c>["10.0.0.5"]</c>.</summary>
    public string[] KnownProxies { get; set; } = [];

    /// <summary>Address ranges of your proxies in CIDR form, e.g. <c>["10.0.0.0/24"]</c>.</summary>
    public string[] KnownNetworks { get; set; } = [];

    /// <summary>Header that holds the visitor's address when it is not <c>X-Forwarded-For</c>. The Cloudflare preset sets <c>CF-Connecting-IP</c>.</summary>
    public string ForwardedForHeader { get; set; } = "";

    /// <summary>How many proxies in a row the request came through (the number of addresses read from the header).</summary>
    public int ForwardLimit { get; set; } = 1;

    public bool IsCloudflare => Preset.Equals("Cloudflare", StringComparison.OrdinalIgnoreCase);
}

public static class ForwardedHeadersSetup
{
    /// <summary>Cloudflare's published ranges (https://www.cloudflare.com/ips/). They change rarely; check the page now and then and add new ones in Proxy:KnownNetworks.</summary>
    public static readonly string[] CloudflareNetworks =
    [
        "173.245.48.0/20", "103.21.244.0/22", "103.22.200.0/22", "103.31.4.0/22", "141.101.64.0/18", "108.162.192.0/18", "190.93.240.0/20",
        "188.114.96.0/20", "197.234.240.0/22", "198.41.128.0/17", "162.158.0.0/15", "104.16.0.0/13", "104.24.0.0/14", "172.64.0.0/13", "131.0.72.0/22",
        "2400:cb00::/32", "2606:4700::/32", "2803:f800::/32", "2405:b500::/32", "2405:8100::/32", "2a06:98c0::/29", "2c0f:f248::/32"
    ];

    /// <summary>Fills the framework's options from the settings. A mistyped entry is reported through <paramref name="warn"/> and skipped, so a typo cannot stop the site.</summary>
    public static void Configure(ForwardedHeadersOptions options, ProxySettings s, Action<string> warn)
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = Math.Clamp(s.ForwardLimit, 1, 5);
        // The framework trusts only the computer itself (loopback) until told otherwise. Our own list replaces that when it is not empty.
        var hasOwn = s.IsCloudflare || s.KnownProxies.Length > 0 || s.KnownNetworks.Length > 0;
        if (hasOwn) { options.KnownProxies.Clear(); options.KnownNetworks.Clear(); }

        foreach (var text in s.KnownProxies.Where(x => !string.IsNullOrWhiteSpace(x)))
        {
            if (IPAddress.TryParse(text.Trim(), out var ip)) options.KnownProxies.Add(ip);
            else warn($"Proxy:KnownProxies entry \"{text}\" is not an IP address and was ignored.");
        }
        var networks = s.KnownNetworks.Concat(s.IsCloudflare ? CloudflareNetworks : []);
        foreach (var text in networks.Where(x => !string.IsNullOrWhiteSpace(x)))
        {
            if (TryParseNetwork(text.Trim(), out var network)) options.KnownNetworks.Add(network);
            else warn($"Proxy:KnownNetworks entry \"{text}\" is not a range like 10.0.0.0/24 and was ignored.");
        }
        if (!string.IsNullOrWhiteSpace(s.Preset) && !s.IsCloudflare) warn($"Proxy:Preset \"{s.Preset}\" is not known (use \"Cloudflare\") and was ignored.");

        var header = !string.IsNullOrWhiteSpace(s.ForwardedForHeader) ? s.ForwardedForHeader.Trim() : s.IsCloudflare ? "CF-Connecting-IP" : null;
        if (header is not null) options.ForwardedForHeaderName = header;
    }

    private static bool TryParseNetwork(string text, out Microsoft.AspNetCore.HttpOverrides.IPNetwork network)
    {
        network = default!;
        var parts = text.Split('/');
        if (parts.Length != 2 || !IPAddress.TryParse(parts[0], out var prefix) || !int.TryParse(parts[1], out var length)) return false;
        if (length < 0 || length > (prefix.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork ? 32 : 128)) return false;
        network = new Microsoft.AspNetCore.HttpOverrides.IPNetwork(prefix, length);
        return true;
    }
}
