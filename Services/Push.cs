using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Lib.Net.Http.WebPush;
using Lib.Net.Http.WebPush.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OnlineStore.Data;
using OnlineStore.Models;

namespace OnlineStore.Services;

/// <summary>
/// The "Push" section: notifications that appear on the phone or computer even when the shop is not open (Web Push).
/// Nothing has to be set up: the keys that identify this shop to the push services are made the first time they are needed
/// and kept in App_Data\push-vapid.json (it is part of the backup). Do not delete that file: devices would have to turn notifications on again.
/// </summary>
public class PushSettings
{
    public bool Enabled { get; set; } = true;

    /// <summary>Who runs this shop, as push services want to know it: <c>mailto:you@example.com</c> or an https address. Empty: Store:ContactEmail, then Store:PublicBaseUrl.</summary>
    public string Subject { get; set; } = "";

    /// <summary>Your own keys (base64url). Leave empty to let the shop make and keep them.</summary>
    public string PublicKey { get; set; } = "";
    public string PrivateKey { get; set; } = "";

    /// <summary>More push service host names to accept, besides Google, Mozilla, Apple and Microsoft. A name also covers its sub-domains.</summary>
    public string[] AllowedHosts { get; set; } = [];

    /// <summary>Devices per person. Turning it on for an 11th device removes the one not seen for longest.</summary>
    public int MaxDevicesPerUser { get; set; } = 10;
}

/// <summary>One notification for one person (it goes to each of their devices).</summary>
public record PushNotice(string UserId, string Title, string Body, string Url, string? Tag = null, int TimeToLiveMinutes = 1440, bool Urgent = false);

public static class PushPayload
{
    public const int TitleMax = 80, BodyMax = 160;

    /// <summary>The page opened by a tap. Only an address on this shop (starting with a single "/") is allowed: a notice can never send a phone somewhere else.</summary>
    public static string SafeUrl(string? url) =>
        !string.IsNullOrEmpty(url) && url.Length <= 300 && url[0] == '/' && !url.StartsWith("//") && !url.StartsWith("/\\") && !url.Any(char.IsControl) ? url : "/";

    public static string Cut(string? text, int max)
    {
        // Line breaks, tabs and runs of spaces become one space: a notification is a few short lines.
        var t = System.Text.RegularExpressions.Regex.Replace(new string((text ?? "").Select(c => char.IsControl(c) ? ' ' : c).ToArray()), @"\s+", " ").Trim();
        return t.Length <= max ? t : t[..(max - 1)].TrimEnd() + "…";
    }

    /// <summary>The JSON the service worker (wwwroot/sw.js) receives. Small on purpose: push messages are limited to about 4 KB.</summary>
    public static string Json(PushNotice n) => JsonSerializer.Serialize(new
    {
        title = Cut(n.Title, TitleMax), body = Cut(n.Body, BodyMax), url = SafeUrl(n.Url), tag = string.IsNullOrWhiteSpace(n.Tag) ? null : Cut(n.Tag, 60)
    }, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });   // Khmer and Chinese stay readable
}

/// <summary>Notices wait here and are sent in the background, so a slow push service never slows down a page.</summary>
public class PushQueue
{
    private readonly Channel<PushNotice> channel = Channel.CreateBounded<PushNotice>(new BoundedChannelOptions(2000) { FullMode = BoundedChannelFullMode.DropOldest });
    public void Enqueue(PushNotice n) => channel.Writer.TryWrite(n);
    public IAsyncEnumerable<PushNotice> ReadAllAsync(CancellationToken ct) => channel.Reader.ReadAllAsync(ct);
}

public interface IPushNotifier
{
    bool Enabled { get; }
    /// <summary>Queues a notice for all the devices of the person. Cheap: nothing is looked up or sent here.</summary>
    void Notify(PushNotice notice);
}

public class PushNotifier(PushQueue queue, IOptions<PushSettings> options) : IPushNotifier
{
    public bool Enabled => options.Value.Enabled;

    public void Notify(PushNotice n)
    {
        if (!Enabled || string.IsNullOrEmpty(n.UserId)) return;
        queue.Enqueue(n with { Title = PushPayload.Cut(n.Title, PushPayload.TitleMax), Body = PushPayload.Cut(n.Body, PushPayload.BodyMax), Url = PushPayload.SafeUrl(n.Url) });
    }
}

// ---------------------------------------------------------------------------------------------- the shop's keys (VAPID)

public record VapidKeyPair(string PublicKey, string PrivateKey);

public interface IVapidKeys
{
    VapidKeyPair Get();
}

public class VapidKeys(IOptions<PushSettings> options, IWebHostEnvironment env, ILogger<VapidKeys> logger) : IVapidKeys
{
    private readonly object gate = new();
    private VapidKeyPair? cached;

    public static string B64(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static byte[]? FromB64(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var s = text.Trim().Replace('-', '+').Replace('_', '/');
        s = s.PadRight(s.Length + (4 - s.Length % 4) % 4, '=');
        try { return Convert.FromBase64String(s); } catch (FormatException) { return null; }
    }

    /// <summary>A new P-256 key pair: public = the 65-byte uncompressed point, private = the 32-byte value, both base64url (what browsers and push services expect).</summary>
    public static VapidKeyPair Generate()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var p = ecdsa.ExportParameters(true);
        return new VapidKeyPair(B64([0x04, .. p.Q.X!, .. p.Q.Y!]), B64(p.D!));
    }

    public static bool IsValid(VapidKeyPair k) => FromB64(k.PublicKey) is { Length: 65 } pub && pub[0] == 0x04 && FromB64(k.PrivateKey) is { Length: 32 };

    public VapidKeyPair Get()
    {
        lock (gate)
        {
            if (cached is not null) return cached;
            var s = options.Value;
            if (!string.IsNullOrWhiteSpace(s.PublicKey) || !string.IsNullOrWhiteSpace(s.PrivateKey))
            {
                var own = new VapidKeyPair(s.PublicKey.Trim(), s.PrivateKey.Trim());
                if (!IsValid(own)) throw new InvalidOperationException("Push:PublicKey / Push:PrivateKey are not a valid key pair (base64url, 65 and 32 bytes). Clear both to let the shop make its own.");
                return cached = own;
            }
            var file = Path.Combine(env.ContentRootPath, "App_Data", "push-vapid.json");
            if (File.Exists(file))
            {
                var stored = JsonSerializer.Deserialize<VapidKeyPair>(File.ReadAllText(file), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                // A damaged file is an error, not a reason to make new keys: that would silently switch off every device's notifications.
                if (stored is null || !IsValid(stored)) throw new InvalidOperationException($"{file} is damaged. Restore it from a backup (or delete it to start over: every device then has to turn notifications on again).");
                return cached = stored;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var fresh = Generate();
            try
            {
                using var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                JsonSerializer.Serialize(stream, new { publicKey = fresh.PublicKey, privateKey = fresh.PrivateKey, createdUtc = DateTime.UtcNow });
                logger.LogInformation("Made the push notification keys in {File}", file);
                return cached = fresh;
            }
            catch (IOException) when (File.Exists(file))      // another request made them a moment ago
            {
                return cached = JsonSerializer.Deserialize<VapidKeyPair>(File.ReadAllText(file), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
            }
        }
    }
}

// ---------------------------------------------------------------------------------------------- devices

public class PushDeviceService(ApplicationDbContext db, IOptions<PushSettings> options, TimeProvider clock)
{
    /// <summary>
    /// The server will POST to the address a device gives, so it must really be a push service: https, a known push service host, nothing else.
    /// Otherwise any user could make the server call an internal address (SSRF) or a stranger's website.
    /// </summary>
    public static readonly string[] KnownHosts = ["googleapis.com", "push.services.mozilla.com", "push.apple.com", "notify.windows.com"];

    public static bool IsAllowedEndpoint(string? endpoint, PushSettings s)
    {
        if (string.IsNullOrWhiteSpace(endpoint) || endpoint.Length > 2000 || endpoint.Any(char.IsControl)) return false;
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return false;
        if (!string.IsNullOrEmpty(uri.UserInfo) || !uri.IsDefaultPort) return false;
        var host = uri.IdnHost.ToLowerInvariant().TrimEnd('.');
        if (System.Net.IPAddress.TryParse(host.Trim('[', ']'), out _) || !host.Contains('.')) return false;      // no IP addresses, no one-word internal names
        return KnownHosts.Concat(s.AllowedHosts.Where(h => !string.IsNullOrWhiteSpace(h)).Select(h => h.Trim().ToLowerInvariant().TrimStart('.')))
            .Any(h => host == h || host.EndsWith("." + h, StringComparison.Ordinal));
    }

    public static string HashOf(string endpoint) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(endpoint))).ToLowerInvariant();

    public async Task<ServiceResult> SubscribeAsync(string userId, string? endpoint, string? p256dh, string? auth, string? userAgent)
    {
        var s = options.Value;
        if (!s.Enabled) return ServiceResult.Fail("Notifications are switched off.");
        if (!IsAllowedEndpoint(endpoint, s)) return ServiceResult.Fail("This device's push service is not accepted.");
        if (VapidKeys.FromB64(p256dh) is not { Length: 65 } key || key[0] != 0x04 || VapidKeys.FromB64(auth) is not { Length: 16 })
            return ServiceResult.Fail("The device keys are not valid.");

        var now = clock.GetUtcNow().UtcDateTime;
        var hash = HashOf(endpoint!);
        var device = await db.PushDevices.FirstOrDefaultAsync(d => d.EndpointHash == hash);
        if (device is null)
        {
            device = new PushDevice { EndpointHash = hash, CreatedAtUtc = now };
            db.PushDevices.Add(device);
        }
        // The same browser, now logged in as someone else: the device belongs to whoever is using it now.
        device.UserId = userId; device.Endpoint = endpoint!; device.P256dh = p256dh!.Trim(); device.Auth = auth!.Trim();
        device.UserAgent = PushPayload.Cut(userAgent, 300); device.LastSeenAtUtc = now; device.FailureCount = 0;
        await db.SaveChangesAsync();

        var max = Math.Clamp(s.MaxDevicesPerUser, 1, 50);
        var extra = await db.PushDevices.Where(d => d.UserId == userId).OrderByDescending(d => d.LastSeenAtUtc).Skip(max).ToListAsync();
        if (extra.Count > 0) { db.PushDevices.RemoveRange(extra); await db.SaveChangesAsync(); }
        return ServiceResult.Ok();
    }

    /// <summary>Turns notifications off for one device. Only the person it belongs to can do that.</summary>
    public async Task<bool> UnsubscribeAsync(string userId, string? endpoint)
    {
        if (string.IsNullOrWhiteSpace(endpoint)) return false;
        var hash = HashOf(endpoint);
        return await db.PushDevices.Where(d => d.UserId == userId && d.EndpointHash == hash).ExecuteDeleteAsync() > 0;
    }

    public Task<int> CountAsync(string userId) => db.PushDevices.CountAsync(d => d.UserId == userId);
    public Task<int> RemoveAllAsync(string userId) => db.PushDevices.Where(d => d.UserId == userId).ExecuteDeleteAsync();
}

// ---------------------------------------------------------------------------------------------- sending

public enum PushOutcome { Sent, Gone, Failed }

public interface IPushTransport
{
    Task<PushOutcome> SendAsync(PushDevice device, string payloadJson, int timeToLiveSeconds, bool urgent, CancellationToken ct);
}

/// <summary>Encrypts the message for the device (RFC 8291) and sends it to its push service with the shop's VAPID signature (RFC 8292).</summary>
public class WebPushTransport(IHttpClientFactory http, IVapidKeys keys, IOptions<PushSettings> options, IOptions<StoreSettings> store, ILogger<WebPushTransport> logger) : IPushTransport
{
    public string Subject()
    {
        var s = options.Value;
        if (!string.IsNullOrWhiteSpace(s.Subject)) return s.Subject.Trim();
        if (!string.IsNullOrWhiteSpace(store.Value.ContactEmail)) return "mailto:" + store.Value.ContactEmail.Trim();
        if (store.Value.PublicBaseUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return store.Value.PublicBaseUrl.TrimEnd('/');
        return "mailto:noreply@onlinestore.local";
    }

    public async Task<PushOutcome> SendAsync(PushDevice device, string payloadJson, int timeToLiveSeconds, bool urgent, CancellationToken ct)
    {
        var k = keys.Get();
        var subscription = new Lib.Net.Http.WebPush.PushSubscription { Endpoint = device.Endpoint };
        subscription.SetKey(PushEncryptionKeyName.P256DH, device.P256dh);
        subscription.SetKey(PushEncryptionKeyName.Auth, device.Auth);
        var message = new Lib.Net.Http.WebPush.PushMessage(payloadJson)
        {
            TimeToLive = Math.Clamp(timeToLiveSeconds, 60, 7 * 24 * 3600),
            Urgency = urgent ? PushMessageUrgency.High : PushMessageUrgency.Normal
        };
        using var vapid = new VapidAuthentication(k.PublicKey, k.PrivateKey) { Subject = Subject() };
        try
        {
            var client = new PushServiceClient(http.CreateClient("push"));
            await client.RequestPushMessageDeliveryAsync(subscription, message, vapid, ct);
            return PushOutcome.Sent;
        }
        catch (PushServiceClientException ex)
        {
            // 404 and 410: the person removed the device or cleared the browser's data. It will never work again.
            if (ex.StatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.Gone) return PushOutcome.Gone;
            logger.LogWarning("Push service answered {Status} for a device of {Host}", (int)ex.StatusCode, new Uri(device.Endpoint).Host);
            return PushOutcome.Failed;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogWarning("Push service not reachable ({Host}): {Message}", new Uri(device.Endpoint).Host, ex.Message);
            return PushOutcome.Failed;
        }
    }
}

public class PushSenderService(PushQueue queue, IServiceScopeFactory scopes, IPushTransport transport, TimeProvider clock, ILogger<PushSenderService> logger) : BackgroundService
{
    public const int RemoveAfterFailures = 10;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var notice in queue.ReadAllAsync(stoppingToken))
        {
            try { await ProcessAsync(notice, stoppingToken); }
            catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogWarning(ex, "A push notification could not be sent"); }
        }
    }

    /// <summary>Sends one notice to every device of the person and tidies the list of devices. Returns how many devices were reached.</summary>
    public async Task<int> ProcessAsync(PushNotice notice, CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var devices = await db.PushDevices.Where(d => d.UserId == notice.UserId).ToListAsync(ct);
        if (devices.Count == 0) return 0;

        var json = PushPayload.Json(notice);
        var results = await Task.WhenAll(devices.Select(async d => (Device: d, Outcome: await transport.SendAsync(d, json, notice.TimeToLiveMinutes * 60, notice.Urgent, ct))));
        var now = clock.GetUtcNow().UtcDateTime;
        foreach (var (device, outcome) in results)
        {
            switch (outcome)
            {
                case PushOutcome.Sent: device.LastSentAtUtc = now; device.FailureCount = 0; break;
                case PushOutcome.Gone: db.PushDevices.Remove(device); break;
                default: if (++device.FailureCount >= RemoveAfterFailures) db.PushDevices.Remove(device); break;
            }
        }
        await db.SaveChangesAsync(ct);
        return results.Count(r => r.Outcome == PushOutcome.Sent);
    }
}
