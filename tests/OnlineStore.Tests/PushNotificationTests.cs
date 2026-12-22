using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using OnlineStore.Controllers;
using OnlineStore.Models;
using OnlineStore.Services;
using OnlineStore.Tests.Support;

namespace OnlineStore.Tests;

/// <summary>Push notifications: who may subscribe, what is sent to whom, and that a real phone could read it.</summary>
public class PushNotificationTests
{
    private static readonly PushSettings Defaults = new();

    // A device as a browser makes it: its own key pair and a 16-byte secret. Used to subscribe, and to decrypt what we send.
    private sealed class FakeBrowser
    {
        public readonly ECDiffieHellman Key = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        public readonly byte[] AuthSecret = RandomNumberGenerator.GetBytes(16);
        public string Endpoint = "https://fcm.googleapis.com/fcm/send/abc123";
        public byte[] PublicPoint { get { var p = Key.ExportParameters(false); return [0x04, .. p.Q.X!, .. p.Q.Y!]; } }
        public string P256dh => VapidKeys.B64(PublicPoint);
        public string Auth => VapidKeys.B64(AuthSecret);
        public PushDevice ToDevice(string userId) => new() { UserId = userId, Endpoint = Endpoint, EndpointHash = PushDeviceService.HashOf(Endpoint), P256dh = P256dh, Auth = Auth };

        /// <summary>RFC 8291 (aes128gcm): what the browser does with the body it receives.</summary>
        public string Decrypt(byte[] body)
        {
            var salt = body[..16];
            var idLength = body[20];
            var senderPublic = body[21..(21 + idLength)];
            var cipher = body[(21 + idLength)..];
            using var sender = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = senderPublic[1..33], Y = senderPublic[33..65] } });
            var secret = Key.DeriveRawSecretAgreement(sender.PublicKey);
            var prkKey = HKDF.Extract(HashAlgorithmName.SHA256, secret, AuthSecret);
            var ikm = HKDF.Expand(HashAlgorithmName.SHA256, prkKey, 32, [.. Encoding.ASCII.GetBytes("WebPush: info\0"), .. PublicPoint, .. senderPublic]);
            var prk = HKDF.Extract(HashAlgorithmName.SHA256, ikm, salt);
            var cek = HKDF.Expand(HashAlgorithmName.SHA256, prk, 16, Encoding.ASCII.GetBytes("Content-Encoding: aes128gcm\0"));
            var nonce = HKDF.Expand(HashAlgorithmName.SHA256, prk, 12, Encoding.ASCII.GetBytes("Content-Encoding: nonce\0"));
            var plain = new byte[cipher.Length - 16];
            using var aes = new AesGcm(cek, 16);
            aes.Decrypt(nonce, cipher[..^16], cipher[^16..], plain);
            var end = plain.Length - 1;
            while (end >= 0 && plain[end] == 0) end--;               // padding
            Assert.Equal(0x02, plain[end]);                          // the delimiter of the last (only) record
            return Encoding.UTF8.GetString(plain, 0, end);
        }
    }

    // ------------------------------------------------------------------ payload and addresses

    [Theory]
    [InlineData("/Orders/Details/5", "/Orders/Details/5")]
    [InlineData("/Messages/Index/9?x=1", "/Messages/Index/9?x=1")]
    [InlineData("/", "/")]
    [InlineData("https://evil.example/phish", "/")]
    [InlineData("//evil.example", "/")]
    [InlineData("/\\evil.example", "/")]
    [InlineData("javascript:alert(1)", "/")]
    [InlineData("Orders/5", "/")]
    [InlineData("", "/")]
    [InlineData(null, "/")]
    public void A_notification_can_only_open_a_page_of_this_shop(string? url, string expected) => Assert.Equal(expected, PushPayload.SafeUrl(url));

    [Fact]
    public void The_text_is_cut_cleaned_and_keeps_Khmer_and_Chinese_readable()
    {
        var long_ = PushPayload.Cut(new string('x', 500), PushPayload.BodyMax);
        Assert.Equal(PushPayload.BodyMax, long_.Length);
        Assert.EndsWith("…", long_);
        Assert.Equal("a b", PushPayload.Cut("a\r\nb", 50));
        var json = PushPayload.Json(new PushNotice("u", "ការបញ្ជាទិញ 订单", "សួស្តី", "/x", "t"));
        Assert.Contains("ការបញ្ជាទិញ 订单", json);                  // not \u1780 ...
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("/x", doc.RootElement.GetProperty("url").GetString());
        Assert.Equal("t", doc.RootElement.GetProperty("tag").GetString());
    }

    [Theory]
    [InlineData("https://fcm.googleapis.com/fcm/send/abc", true)]
    [InlineData("https://updates.push.services.mozilla.com/wpush/v2/abc", true)]
    [InlineData("https://web.push.apple.com/QWxs", true)]
    [InlineData("https://wns2-par02p.notify.windows.com/w/?token=abc", true)]
    [InlineData("http://fcm.googleapis.com/fcm/send/abc", false)]                  // not https
    [InlineData("https://evil.example/fcm.googleapis.com", false)]                  // the name is only in the path
    [InlineData("https://fcm.googleapis.com.evil.example/x", false)]                // a look-alike
    [InlineData("https://evilgoogleapis.com/x", false)]                             // a suffix trick
    [InlineData("https://127.0.0.1/x", false)]                                      // internal addresses (SSRF)
    [InlineData("https://localhost/x", false)]
    [InlineData("https://169.254.169.254/latest/meta-data", false)]
    [InlineData("https://[::1]/x", false)]
    [InlineData("https://intranet/x", false)]
    [InlineData("https://user:pw@fcm.googleapis.com/x", false)]
    [InlineData("https://fcm.googleapis.com:8443/x", false)]
    [InlineData("ftp://fcm.googleapis.com/x", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_real_push_services_are_accepted_as_a_device_address(string? endpoint, bool allowed) => Assert.Equal(allowed, PushDeviceService.IsAllowedEndpoint(endpoint, Defaults));

    [Fact]
    public void More_push_services_can_be_allowed_in_the_settings_and_the_address_length_is_limited()
    {
        var s = new PushSettings { AllowedHosts = ["push.example.org"] };
        Assert.True(PushDeviceService.IsAllowedEndpoint("https://push.example.org/a", s));
        Assert.True(PushDeviceService.IsAllowedEndpoint("https://eu.push.example.org/a", s));
        Assert.False(PushDeviceService.IsAllowedEndpoint("https://push.example.org/a", Defaults));
        Assert.False(PushDeviceService.IsAllowedEndpoint("https://fcm.googleapis.com/" + new string('a', 2100), Defaults));
    }

    // ------------------------------------------------------------------ the shop's keys

    private static IWebHostEnvironment Env(string root) { var e = Substitute.For<IWebHostEnvironment>(); e.ContentRootPath.Returns(root); return e; }
    private static string TempRoot() { var r = Path.Combine(Path.GetTempPath(), "os-push-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(r); return r; }

    [Fact]
    public void Generated_keys_have_the_size_browsers_expect_and_are_different_each_time()
    {
        var a = VapidKeys.Generate(); var b = VapidKeys.Generate();
        Assert.True(VapidKeys.IsValid(a));
        Assert.Equal(65, VapidKeys.FromB64(a.PublicKey)!.Length);
        Assert.Equal(0x04, VapidKeys.FromB64(a.PublicKey)![0]);
        Assert.Equal(32, VapidKeys.FromB64(a.PrivateKey)!.Length);
        Assert.NotEqual(a.PublicKey, b.PublicKey);
        Assert.DoesNotContain("=", a.PublicKey); Assert.DoesNotContain("+", a.PublicKey); Assert.DoesNotContain("/", a.PublicKey);   // base64url
    }

    [Fact]
    public void The_shop_makes_its_keys_once_keeps_them_in_App_Data_and_never_replaces_a_damaged_file()
    {
        var root = TempRoot();
        try
        {
            var first = new VapidKeys(Options.Create(new PushSettings()), Env(root), NullLogger<VapidKeys>.Instance).Get();
            Assert.True(File.Exists(Path.Combine(root, "App_Data", "push-vapid.json")));
            var again = new VapidKeys(Options.Create(new PushSettings()), Env(root), NullLogger<VapidKeys>.Instance).Get();      // e.g. after a restart
            Assert.Equal(first, again);

            File.WriteAllText(Path.Combine(root, "App_Data", "push-vapid.json"), "{ damaged");
            Assert.Throws<JsonException>(() => new VapidKeys(Options.Create(new PushSettings()), Env(root), NullLogger<VapidKeys>.Instance).Get());   // new keys would silently end every device's notifications
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Own_keys_in_the_settings_win_and_wrong_ones_are_refused_clearly()
    {
        var root = TempRoot();
        try
        {
            var own = VapidKeys.Generate();
            var got = new VapidKeys(Options.Create(new PushSettings { PublicKey = own.PublicKey, PrivateKey = own.PrivateKey }), Env(root), NullLogger<VapidKeys>.Instance).Get();
            Assert.Equal(own, got);
            Assert.False(File.Exists(Path.Combine(root, "App_Data", "push-vapid.json")));
            var ex = Assert.Throws<InvalidOperationException>(() => new VapidKeys(Options.Create(new PushSettings { PublicKey = "nope", PrivateKey = "nope" }), Env(root), NullLogger<VapidKeys>.Instance).Get());
            Assert.Contains("Push:PublicKey", ex.Message);
        }
        finally { Directory.Delete(root, true); }
    }

    // ------------------------------------------------------------------ devices

    private static PushDeviceService Devices(Shop shop, PushSettings? s = null) => new(shop.Db, Options.Create(s ?? new PushSettings()), TimeProvider.System);

    [Fact]
    public async Task A_device_can_turn_notifications_on_and_the_same_device_is_not_listed_twice()
    {
        using var shop = new Shop(); var b = new FakeBrowser(); var svc = Devices(shop);
        Assert.True((await svc.SubscribeAsync(Shop.Buyer, b.Endpoint, b.P256dh, b.Auth, "Chrome")).Succeeded);
        Assert.True((await svc.SubscribeAsync(Shop.Buyer, b.Endpoint, b.P256dh, b.Auth, "Chrome 2")).Succeeded);    // it reports in each time the page opens
        Assert.Equal(1, await svc.CountAsync(Shop.Buyer));
        Assert.Equal("Chrome 2", (await shop.Db.PushDevices.AsNoTracking().SingleAsync()).UserAgent);
    }

    [Fact]
    public async Task Bad_addresses_and_bad_keys_are_refused_and_nothing_is_saved()
    {
        using var shop = new Shop(); var b = new FakeBrowser(); var svc = Devices(shop);
        Assert.False((await svc.SubscribeAsync(Shop.Buyer, "https://169.254.169.254/x", b.P256dh, b.Auth, null)).Succeeded);
        Assert.False((await svc.SubscribeAsync(Shop.Buyer, b.Endpoint, "short", b.Auth, null)).Succeeded);
        Assert.False((await svc.SubscribeAsync(Shop.Buyer, b.Endpoint, b.P256dh, VapidKeys.B64(new byte[8]), null)).Succeeded);       // the secret must be 16 bytes
        Assert.False((await svc.SubscribeAsync(Shop.Buyer, b.Endpoint, VapidKeys.B64(new byte[65]), b.Auth, null)).Succeeded);       // a public key starts with 0x04
        Assert.False((await Devices(shop, new PushSettings { Enabled = false }).SubscribeAsync(Shop.Buyer, b.Endpoint, b.P256dh, b.Auth, null)).Succeeded);
        Assert.Equal(0, await svc.CountAsync(Shop.Buyer));
    }

    [Fact]
    public async Task A_browser_that_logs_in_as_someone_else_belongs_to_that_person_now()
    {
        using var shop = new Shop(); var b = new FakeBrowser(); var svc = Devices(shop);
        await svc.SubscribeAsync(Shop.Buyer, b.Endpoint, b.P256dh, b.Auth, null);
        await svc.SubscribeAsync(Shop.TechHub, b.Endpoint, b.P256dh, b.Auth, null);
        Assert.Equal(0, await svc.CountAsync(Shop.Buyer));       // the first person no longer gets the second person's notifications
        Assert.Equal(1, await svc.CountAsync(Shop.TechHub));
    }

    [Fact]
    public async Task Only_the_owner_can_turn_a_device_off_and_the_oldest_device_goes_when_there_are_too_many()
    {
        using var shop = new Shop(); var svc = Devices(shop, new PushSettings { MaxDevicesPerUser = 2 });
        var devices = Enumerable.Range(1, 3).Select(i => new FakeBrowser { Endpoint = $"https://fcm.googleapis.com/fcm/send/d{i}" }).ToList();
        foreach (var d in devices) { await svc.SubscribeAsync(Shop.Buyer, d.Endpoint, d.P256dh, d.Auth, null); await Task.Delay(20); }
        Assert.Equal(2, await svc.CountAsync(Shop.Buyer));
        Assert.DoesNotContain(await shop.Db.PushDevices.Select(d => d.Endpoint).ToListAsync(), e => e.EndsWith("d1"));      // the one not seen for longest

        Assert.False(await svc.UnsubscribeAsync(Shop.TechHub, devices[2].Endpoint));       // someone else cannot
        Assert.Equal(2, await svc.CountAsync(Shop.Buyer));
        Assert.True(await svc.UnsubscribeAsync(Shop.Buyer, devices[2].Endpoint));
        Assert.Equal(1, await svc.CountAsync(Shop.Buyer));
        Assert.Equal(1, await svc.RemoveAllAsync(Shop.Buyer));
    }

    // ------------------------------------------------------------------ sending

    private sealed class FakeTransport(Func<PushDevice, PushOutcome> outcome) : IPushTransport
    {
        public readonly List<(PushDevice Device, string Json, int Ttl, bool Urgent)> Sent = [];
        public Task<PushOutcome> SendAsync(PushDevice device, string json, int ttl, bool urgent, CancellationToken ct) { lock (Sent) Sent.Add((device, json, ttl, urgent)); return Task.FromResult(outcome(device)); }
    }

    private static (PushSenderService Sender, FakeTransport Transport) Sender(Shop shop, Func<PushDevice, PushOutcome> outcome)
    {
        // The test's own database connection, registered as an instance so that the scope does not dispose it after each notice.
        var services = new ServiceCollection().AddSingleton<OnlineStore.Data.ApplicationDbContext>(shop.Db).BuildServiceProvider();
        var transport = new FakeTransport(outcome);
        return (new PushSenderService(new PushQueue(), services.GetRequiredService<IServiceScopeFactory>(), transport, TimeProvider.System, NullLogger<PushSenderService>.Instance), transport);
    }

    private static async Task<PushDevice> AddDevice(Shop shop, string userId, string name)
    {
        var b = new FakeBrowser { Endpoint = $"https://fcm.googleapis.com/fcm/send/{name}" };
        shop.Db.PushDevices.Add(b.ToDevice(userId)); await shop.Db.SaveChangesAsync();
        return shop.Db.PushDevices.Local.Last();
    }

    [Fact]
    public async Task A_notice_goes_to_every_device_of_that_person_and_nobody_else()
    {
        using var shop = new Shop();
        await AddDevice(shop, Shop.Buyer, "phone"); await AddDevice(shop, Shop.Buyer, "laptop"); await AddDevice(shop, Shop.TechHub, "other-person");
        var (sender, transport) = Sender(shop, _ => PushOutcome.Sent);
        Assert.Equal(2, await sender.ProcessAsync(new PushNotice(Shop.Buyer, "Order shipped", "On its way", "/Orders/Details/1", "n1", 90, Urgent: true)));
        Assert.Equal(2, transport.Sent.Count);
        Assert.All(transport.Sent, s => { Assert.Equal(Shop.Buyer, s.Device.UserId); Assert.Equal(90 * 60, s.Ttl); Assert.True(s.Urgent); });
        Assert.Contains("Order shipped", transport.Sent[0].Json);
        Assert.NotNull((await shop.Db.PushDevices.AsNoTracking().FirstAsync(d => d.UserId == Shop.Buyer)).LastSentAtUtc);
    }

    [Fact]
    public async Task A_person_with_no_device_costs_nothing()
    {
        using var shop = new Shop();
        var (sender, transport) = Sender(shop, _ => PushOutcome.Sent);
        Assert.Equal(0, await sender.ProcessAsync(new PushNotice(Shop.Buyer, "t", "b", "/")));
        Assert.Empty(transport.Sent);
    }

    [Fact]
    public async Task A_device_that_is_gone_is_removed_one_that_fails_is_kept_until_it_keeps_failing()
    {
        using var shop = new Shop();
        await AddDevice(shop, Shop.Buyer, "gone"); await AddDevice(shop, Shop.Buyer, "slow"); await AddDevice(shop, Shop.Buyer, "fine");
        var (sender, _) = Sender(shop, d => d.Endpoint.EndsWith("gone") ? PushOutcome.Gone : d.Endpoint.EndsWith("slow") ? PushOutcome.Failed : PushOutcome.Sent);
        Assert.Equal(1, await sender.ProcessAsync(new PushNotice(Shop.Buyer, "t", "b", "/")));
        shop.Db.ChangeTracker.Clear();
        var left = await shop.Db.PushDevices.AsNoTracking().OrderBy(d => d.Endpoint).ToListAsync();
        Assert.Equal(2, left.Count);
        Assert.DoesNotContain(left, d => d.Endpoint.EndsWith("gone"));                     // 404 / 410: removed at once
        Assert.Equal(1, left.Single(d => d.Endpoint.EndsWith("slow")).FailureCount);       // one failure: kept
        for (var i = 1; i < PushSenderService.RemoveAfterFailures; i++) await sender.ProcessAsync(new PushNotice(Shop.Buyer, "t", "b", "/"));
        shop.Db.ChangeTracker.Clear();
        Assert.DoesNotContain(await shop.Db.PushDevices.AsNoTracking().ToListAsync(), d => d.Endpoint.EndsWith("slow"));   // 10 in a row: removed
        Assert.Single(await shop.Db.PushDevices.AsNoTracking().ToListAsync());
    }

    [Fact]
    public void Turning_push_off_in_the_settings_queues_nothing_and_addresses_are_made_safe_when_queued()
    {
        var queue = new PushQueue();
        new PushNotifier(queue, Options.Create(new PushSettings { Enabled = false })).Notify(new PushNotice("u", "t", "b", "/"));
        Assert.Empty(Drain(queue));
        new PushNotifier(queue, Options.Create(new PushSettings())).Notify(new PushNotice("u", "t", "b", "https://evil.example"));
        new PushNotifier(queue, Options.Create(new PushSettings())).Notify(new PushNotice("", "t", "b", "/"));       // no person: dropped
        var queued = Assert.Single(Drain(queue));
        Assert.Equal("/", queued.Url);
    }

    private static List<PushNotice> Drain(PushQueue q)
    {
        var list = new List<PushNotice>();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
        try { foreach (var n in q.ReadAllAsync(cts.Token).ToBlockingEnumerable(cts.Token)) list.Add(n); } catch (OperationCanceledException) { }
        return list;
    }

    // ------------------------------------------------------------------ the real thing: encrypted and signed so that a phone accepts it

    private sealed class Recorder(int status = 201) : HttpMessageHandler
    {
        public HttpRequestMessage? Request; public byte[]? Body;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Request = request; Body = request.Content is null ? null : await request.Content.ReadAsByteArrayAsync(ct);
            return new HttpResponseMessage((System.Net.HttpStatusCode)status);
        }
    }

    private static (WebPushTransport Transport, VapidKeyPair Keys) Real(HttpMessageHandler handler, string contact = "shop@example.com")
    {
        var keys = VapidKeys.Generate();
        var factory = Substitute.For<IHttpClientFactory>(); factory.CreateClient("push").Returns(_ => new HttpClient(handler, disposeHandler: false));
        var vapid = Substitute.For<IVapidKeys>(); vapid.Get().Returns(keys);
        return (new WebPushTransport(factory, vapid, Options.Create(new PushSettings()), Options.Create(new StoreSettings { ContactEmail = contact }), NullLogger<WebPushTransport>.Instance), keys);
    }

    [Fact]
    public async Task What_is_sent_is_encrypted_so_only_that_device_can_read_it_and_signed_by_the_shop()
    {
        var browser = new FakeBrowser(); var recorder = new Recorder();
        var (transport, keys) = Real(recorder);
        var json = PushPayload.Json(new PushNotice("u", "Order OS-7 shipped", "ទំនិញរបស់អ្នកកំពុងមក 你的订单已发货", "/Orders/Details/7", "n-7"));

        Assert.Equal(PushOutcome.Sent, await transport.SendAsync(browser.ToDevice("u"), json, 3600, urgent: true, CancellationToken.None));

        var request = recorder.Request!;
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal(browser.Endpoint, request.RequestUri!.ToString());
        Assert.Equal("aes128gcm", string.Join(",", request.Content!.Headers.ContentEncoding));
        Assert.Equal("3600", request.Headers.GetValues("TTL").Single());
        Assert.Equal("high", request.Headers.GetValues("Urgency").Single());

        // 1. Only the device can read it: its own private key and secret turn the body back into exactly what we meant to send.
        var plain = browser.Decrypt(recorder.Body!);
        Assert.Equal(json, plain);
        Assert.DoesNotContain("OS-7", Encoding.UTF8.GetString(recorder.Body!));          // not readable on the way (by the push service)

        // 2. The VAPID signature (RFC 8292) proves it comes from this shop, for this push service, and says who to contact.
        var authorization = request.Headers.Authorization!;
        Assert.Equal("vapid", authorization.Scheme, ignoreCase: true);
        var parts = authorization.Parameter!.Split(',').Select(p => p.Trim().Split('=', 2)).ToDictionary(p => p[0], p => p[1]);
        Assert.Equal(keys.PublicKey, parts["k"]);
        var jwt = parts["t"].Split('.');
        using var claims = JsonDocument.Parse(Convert.FromBase64String(Pad(jwt[1])));
        Assert.Equal("https://fcm.googleapis.com", claims.RootElement.GetProperty("aud").GetString());
        Assert.Equal("mailto:shop@example.com", claims.RootElement.GetProperty("sub").GetString());
        Assert.True(claims.RootElement.GetProperty("exp").GetInt64() > DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        var pub = VapidKeys.FromB64(keys.PublicKey)!;
        using var verifier = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = pub[1..33], Y = pub[33..65] } });
        Assert.True(verifier.VerifyData(Encoding.ASCII.GetBytes(jwt[0] + "." + jwt[1]), Convert.FromBase64String(Pad(jwt[2])), HashAlgorithmName.SHA256));
    }

    private static string Pad(string b64url) { var s = b64url.Replace('-', '+').Replace('_', '/'); return s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='); }

    [Theory]
    [InlineData(404, PushOutcome.Gone)]
    [InlineData(410, PushOutcome.Gone)]
    [InlineData(500, PushOutcome.Failed)]
    [InlineData(413, PushOutcome.Failed)]
    [InlineData(201, PushOutcome.Sent)]
    public async Task The_push_services_answer_decides_what_happens_to_the_device(int status, PushOutcome expected)
    {
        var (transport, _) = Real(new Recorder(status));
        Assert.Equal(expected, await transport.SendAsync(new FakeBrowser().ToDevice("u"), "{}", 60, false, CancellationToken.None));
    }

    [Fact]
    public void The_contact_given_to_push_services_comes_from_the_settings_then_the_contact_email_then_the_address()
    {
        var keys = Substitute.For<IVapidKeys>(); var factory = Substitute.For<IHttpClientFactory>();
        WebPushTransport T(PushSettings p, StoreSettings s) => new(factory, keys, Options.Create(p), Options.Create(s), NullLogger<WebPushTransport>.Instance);
        Assert.Equal("mailto:me@x.test", T(new PushSettings { Subject = "mailto:me@x.test" }, new StoreSettings { ContactEmail = "other@x.test" }).Subject());
        Assert.Equal("mailto:shop@x.test", T(new PushSettings(), new StoreSettings { ContactEmail = "shop@x.test" }).Subject());
        Assert.Equal("https://shop.test", T(new PushSettings(), new StoreSettings { PublicBaseUrl = "https://shop.test/" }).Subject());
        Assert.StartsWith("mailto:", T(new PushSettings(), new StoreSettings()).Subject());
    }

    // ------------------------------------------------------------------ what triggers a notification

    private static Notifier NewNotifier(Shop shop, PushQueue queue, string baseUrl = "https://shop.test") =>
        new(shop.Db, new EmailQueue(), new TelegramQueue(), shop.L, Options.Create(new StoreSettings { StoreName = "My Shop", PublicBaseUrl = baseUrl, DriverOfferMinutes = 10 }),
            Options.Create(new PaymentSettings()), new HttpContextAccessor(), NullLogger<Notifier>.Instance, new SmsQueue(), Options.Create(new SmsSettings()),
            Substitute.For<IUnsubscribeService>(), new PushNotifier(queue, Options.Create(new PushSettings())));

    [Fact]
    public async Task An_order_notice_also_goes_to_the_phone_but_reminders_price_drops_and_password_links_do_not()
    {
        using var shop = new Shop(); var queue = new PushQueue();
        shop.Db.Orders.Add(new Order { OrderNumber = "OS-9", BuyerId = Shop.Buyer, RecipientName = "A", Phone = "012", ShippingAddress = "x", Status = OrderStatus.Pending });
        await shop.Db.SaveChangesAsync();
        var n = NewNotifier(shop, queue);

        await n.OrderCancelledAsync(shop.Db.Orders.First().OrderId);
        var notice = Assert.Single(Drain(queue));
        Assert.Equal(Shop.Buyer, notice.UserId);
        Assert.Contains("OS-9", notice.Title);
        Assert.StartsWith("/Orders/Details/", notice.Url);
        Assert.False(string.IsNullOrWhiteSpace(notice.Body));
        Assert.DoesNotContain("Hi ", notice.Body);                                  // the line after the greeting, not the greeting

        await n.PriceDropAsync(Shop.Buyer, [(shop.Charger, "Charger", 15m, 12m)]);   // marketing: e-mail only
        await n.PasswordResetAsync(Shop.Buyer, "/Account/ResetPassword?x=1");        // a link that must not travel through a push service
        Assert.Empty(Drain(queue));
    }

    private static async Task<int> StartChat(Shop shop, string text = "Is it in stock?", string? audio = null)
    {
        var chat = new Conversation { BuyerId = Shop.Buyer, SellerId = Shop.TechHub };
        chat.Messages.Add(new ChatMessage { SenderId = Shop.Buyer, Body = text, AudioFile = audio });
        shop.Db.Conversations.Add(chat); await shop.Db.SaveChangesAsync();
        return chat.Messages.Single().ChatMessageId > 0 ? (int)chat.Messages.Single().ChatMessageId : 0;
    }

    [Fact]
    public async Task A_chat_message_notifies_only_the_other_person_and_opens_that_chat()
    {
        using var shop = new Shop(); var queue = new PushQueue();
        var id = await StartChat(shop, "Is it in stock?");
        await NewNotifier(shop, queue).ChatMessageAsync(id);
        var notice = Assert.Single(Drain(queue));
        Assert.Equal(Shop.TechHub, notice.UserId);                                   // the store, not the buyer who wrote it
        Assert.Contains("Sok Dara", notice.Title);
        Assert.Equal("Is it in stock?", notice.Body);
        Assert.Equal($"/Messages/Index/{shop.Db.Conversations.Single().ConversationId}", notice.Url);
        Assert.True(notice.Urgent);

        // the store answers: the buyer is told, and the title names the STORE
        shop.Db.ChatMessages.Add(new ChatMessage { ConversationId = shop.Db.Conversations.Single().ConversationId, SenderId = Shop.TechHub, Body = "Yes!" });
        await shop.Db.SaveChangesAsync();
        await NewNotifier(shop, queue).ChatMessageAsync(shop.Db.ChatMessages.OrderBy(m => m.ChatMessageId).Last().ChatMessageId);
        var reply = Assert.Single(Drain(queue));
        Assert.Equal(Shop.Buyer, reply.UserId);
        Assert.Contains("TechHub", reply.Title);
    }

    [Fact]
    public async Task A_voice_message_says_so_and_a_support_chat_is_left_to_the_support_flow()
    {
        using var shop = new Shop(); var queue = new PushQueue();
        var id = await StartChat(shop, "", "clip.webm");
        await NewNotifier(shop, queue).ChatMessageAsync(id);
        Assert.Equal("Voice message", Assert.Single(Drain(queue)).Body);

        shop.Db.Conversations.Single().IsSupport = true; await shop.Db.SaveChangesAsync();
        await NewNotifier(shop, queue).ChatMessageAsync(id);
        Assert.Empty(Drain(queue));
    }

    private static async Task<int> OpenJob(Shop shop, string province = "Phnom Penh", string? offeredTo = null)
    {
        var order = new Order { OrderNumber = "OS-J", BuyerId = Shop.Buyer, RecipientName = "A", Phone = "012", ShippingAddress = "x", Province = province };
        shop.Db.Orders.Add(order); await shop.Db.SaveChangesAsync();
        var job = new DeliveryJob { OrderId = order.OrderId, SellerId = Shop.TechHub, Province = province, Fee = 2.5m, PickupAddress = "S", Code = "1234", OfferedToDriverId = offeredTo, Status = JobStatus.Open };
        shop.Db.DeliveryJobs.Add(job); await shop.Db.SaveChangesAsync();
        return job.DeliveryJobId;
    }

    private static void AddDriver(Shop shop, string id, bool online, string provinces, DriverStatus status = DriverStatus.Approved) =>
        shop.Db.Users.Add(new ApplicationUser { Id = id, UserName = id, FullName = id, DriverStatus = status, DriverOnline = online, DriverProvinces = provinces });

    [Fact]
    public async Task A_new_job_notifies_the_drivers_who_are_online_in_that_province_and_nobody_else()
    {
        using var shop = new Shop(); var queue = new PushQueue();
        AddDriver(shop, "d-online", true, "Phnom Penh;Siem Reap");
        AddDriver(shop, "d-offline", false, "Phnom Penh");
        AddDriver(shop, "d-elsewhere", true, "Battambang");
        AddDriver(shop, "d-pending", true, "Phnom Penh", DriverStatus.Pending);
        await shop.Db.SaveChangesAsync();
        await NewNotifier(shop, queue).JobOpenedAsync(await OpenJob(shop));

        var notice = Assert.Single(Drain(queue));
        Assert.Equal("d-online", notice.UserId);
        Assert.Contains("Phnom Penh", notice.Title);
        Assert.Contains("2.50", notice.Body);
        Assert.Equal("/Driver/Jobs", notice.Url);
        Assert.True(notice.Urgent);
        Assert.Equal(30, notice.TimeToLiveMinutes);                                  // an open job is stale after a while
    }

    [Fact]
    public async Task A_job_offered_to_a_favourite_driver_goes_to_that_driver_only_for_as_long_as_the_offer_lasts()
    {
        using var shop = new Shop(); var queue = new PushQueue();
        AddDriver(shop, "fav", true, "Phnom Penh"); AddDriver(shop, "other", true, "Phnom Penh");
        await shop.Db.SaveChangesAsync();
        await NewNotifier(shop, queue).JobOpenedAsync(await OpenJob(shop, offeredTo: "fav"));
        var notice = Assert.Single(Drain(queue));
        Assert.Equal("fav", notice.UserId);
        Assert.Equal(10, notice.TimeToLiveMinutes);                                  // DriverOfferMinutes
    }

    [Fact]
    public async Task A_job_that_is_already_taken_notifies_nobody()
    {
        using var shop = new Shop(); var queue = new PushQueue();
        AddDriver(shop, "d1", true, "Phnom Penh"); await shop.Db.SaveChangesAsync();
        var id = await OpenJob(shop);
        shop.Db.DeliveryJobs.Single().Status = JobStatus.Accepted; await shop.Db.SaveChangesAsync();
        await NewNotifier(shop, queue).JobOpenedAsync(id);
        Assert.Empty(Drain(queue));
    }

    // ------------------------------------------------------------------ the web page and the person's data

    private sealed class ControllerRig : IDisposable
    {
        public readonly Shop Shop = new();
        public readonly IPushNotifier Push = Substitute.For<IPushNotifier>();
        public readonly PushController Controller;
        public readonly FakeBrowser Browser = new();

        public ControllerRig(bool enabled = true)
        {
            var users = Substitute.For<UserManager<ApplicationUser>>(Substitute.For<IUserStore<ApplicationUser>>(), null, null, null, null, null, null, null, null);
            users.GetUserId(Arg.Any<System.Security.Claims.ClaimsPrincipal>()).Returns(Shop.Buyer);
            var vapid = Substitute.For<IVapidKeys>(); vapid.Get().Returns(new VapidKeyPair("PUBLIC-KEY", "private-key"));
            var settings = new PushSettings { Enabled = enabled };
            Controller = new PushController(new PushDeviceService(Shop.Db, Options.Create(settings), TimeProvider.System), vapid, Push, Options.Create(settings), users, Shop.L)
            { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
            Controller.Request.Headers.UserAgent = "TestBrowser/1.0";
        }

        public PushSubscribeRequest Request(string? endpoint = null) => new() { Endpoint = endpoint ?? Browser.Endpoint, Keys = new PushKeysRequest { P256dh = Browser.P256dh, Auth = Browser.Auth } };
        public void Dispose() => Shop.Dispose();

        public static object? Value(IActionResult r) => r switch { JsonResult j => j.Value, ObjectResult o => o.Value, _ => null };
        public static string Json(IActionResult r) => JsonSerializer.Serialize(Value(r));
    }

    [Fact]
    public void The_page_gets_the_public_key_only_and_only_when_notifications_are_on()
    {
        using var on = new ControllerRig();
        var json = ControllerRig.Json(on.Controller.Config());
        Assert.Contains("\"enabled\":true", json); Assert.Contains("PUBLIC-KEY", json);
        Assert.DoesNotContain("private-key", json);
        using var off = new ControllerRig(enabled: false);
        Assert.DoesNotContain("PUBLIC-KEY", ControllerRig.Json(off.Controller.Config()));
    }

    [Fact]
    public async Task Subscribing_saves_the_device_and_a_bad_request_is_a_400_with_a_reason()
    {
        using var r = new ControllerRig();
        var ok = await r.Controller.Subscribe(r.Request());
        Assert.Contains("\"devices\":1", ControllerRig.Json(ok));
        Assert.Equal("TestBrowser/1.0", (await r.Shop.Db.PushDevices.AsNoTracking().SingleAsync()).UserAgent);

        var bad = await r.Controller.Subscribe(r.Request("https://169.254.169.254/latest"));
        Assert.Equal(400, Assert.IsType<BadRequestObjectResult>(bad).StatusCode);
        Assert.IsType<BadRequestObjectResult>(await r.Controller.Subscribe(new PushSubscribeRequest()));          // an empty body
        Assert.IsType<BadRequestObjectResult>(await r.Controller.Subscribe(null!));
        Assert.Equal(1, await r.Shop.Db.PushDevices.CountAsync());
    }

    [Fact]
    public async Task Unsubscribing_removes_only_this_persons_device_and_the_test_button_sends_one_notice()
    {
        using var r = new ControllerRig();
        await r.Controller.Subscribe(r.Request());
        var other = new FakeBrowser { Endpoint = "https://fcm.googleapis.com/fcm/send/other" };
        r.Shop.Db.PushDevices.Add(other.ToDevice(Shop.TechHub)); await r.Shop.Db.SaveChangesAsync();

        var test = await r.Controller.Test();
        Assert.Contains("\"devices\":1", ControllerRig.Json(test));
        r.Push.Received(1).Notify(Arg.Is<PushNotice>(n => n.UserId == Shop.Buyer && n.Tag == "test" && n.Url == "/"));

        Assert.Contains("\"removed\":false", ControllerRig.Json(await r.Controller.Unsubscribe(new PushSubscribeRequest { Endpoint = other.Endpoint })));   // not theirs
        Assert.Contains("\"removed\":true", ControllerRig.Json(await r.Controller.Unsubscribe(r.Request())));
        Assert.Equal(1, await r.Shop.Db.PushDevices.CountAsync());                                          // the other person's device is still there
        Assert.Contains("\"devices\":0", ControllerRig.Json(await r.Controller.Test()));
        r.Push.Received(1).Notify(Arg.Any<PushNotice>());                                                    // no second test: no devices
    }

    [Fact]
    public void Every_action_that_changes_something_needs_a_signed_in_person()
    {
        foreach (var name in new[] { nameof(PushController.Subscribe), nameof(PushController.Unsubscribe), nameof(PushController.Test) })
            Assert.NotEmpty(typeof(PushController).GetMethod(name)!.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), true));
        Assert.NotEmpty(typeof(PushController).GetMethod(nameof(PushController.Config))!.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute), true));
    }

    // ------------------------------------------------------------------ privacy: deleting an account and the data download

    [Fact]
    public async Task Deleting_an_account_removes_its_devices_and_the_download_lists_them_without_the_keys()
    {
        using var shop = new Shop();
        var b = new FakeBrowser();
        shop.Db.PushDevices.Add(b.ToDevice(Shop.Buyer));
        shop.Db.PushDevices.Add(new FakeBrowser { Endpoint = "https://fcm.googleapis.com/fcm/send/other" }.ToDevice(Shop.TechHub));
        await shop.Db.SaveChangesAsync();
        var payouts = Substitute.For<IPayoutService>();
        payouts.SummaryAsync(Arg.Any<string>()).Returns(new EarningsSummary()); payouts.DriverSummaryAsync(Arg.Any<string>()).Returns(new DriverEarnings());
        var service = new PersonalDataService(shop.Db, payouts, Substitute.For<IDriverDocuments>(), Substitute.For<IVoiceStorage>(), Substitute.For<IReturnPhotos>(), Substitute.For<INotifier>(),
            shop.L, TimeProvider.System, NullLogger<PersonalDataService>.Instance);

        var export = JsonSerializer.Serialize((await service.BuildExportAsync(Shop.Buyer)).Json["notificationDevices"]);
        Assert.Contains("fcm.googleapis.com", export);
        Assert.DoesNotContain(b.P256dh, export); Assert.DoesNotContain(b.Auth, export);                      // the keys that let us send are not handed out
        Assert.DoesNotContain("abc123", export);                                                              // nor the device's private address

        Assert.True((await service.DeleteAsync(Shop.Buyer, "self")).Succeeded);
        shop.Db.ChangeTracker.Clear();
        Assert.Equal(0, await shop.Db.PushDevices.CountAsync(d => d.UserId == Shop.Buyer));
        Assert.Equal(1, await shop.Db.PushDevices.CountAsync(d => d.UserId == Shop.TechHub));                 // someone else's device stays
    }
}
