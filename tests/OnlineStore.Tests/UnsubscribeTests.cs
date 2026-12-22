using System.Net.Mail;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using OnlineStore.Models;
using OnlineStore.Services;
using OnlineStore.Tests.Support;

namespace OnlineStore.Tests;

/// <summary>The unsubscribe links in marketing e-mails and the List-Unsubscribe headers.</summary>
public class UnsubscribeTests
{
    private static UnsubscribeService Service(Shop shop, string key = "test-keys") => new(shop.Db, DataProtectionProvider.Create(key));

    // ------------------------------------------------------------------ tokens

    [Fact]
    public void A_token_names_the_person_the_kind_and_the_store_and_cannot_be_changed_or_forged()
    {
        using var shop = new Shop();
        var svc = Service(shop);
        var token = svc.CreateToken(Shop.Buyer, UnsubscribeKind.StoreNews, Shop.TechHub);
        Assert.Equal(new UnsubscribeTarget(Shop.Buyer, UnsubscribeKind.StoreNews, Shop.TechHub), svc.Read(token));
        Assert.Equal(new UnsubscribeTarget(Shop.Buyer, UnsubscribeKind.PriceAlerts, null), svc.Read(svc.CreateToken(Shop.Buyer, UnsubscribeKind.PriceAlerts)));

        Assert.Null(svc.Read(token[..^3] + "AAA"));                       // changed
        Assert.Null(svc.Read(token + "x"));
        Assert.Null(Service(shop, "another-site").Read(token));            // made with other keys
        Assert.Null(svc.Read("buyer-1|2|"));                               // plain text is no token
        Assert.Null(svc.Read(null));
        Assert.Null(svc.Read(new string('a', 5000)));
    }

    // ------------------------------------------------------------------ what it switches off

    [Fact]
    public async Task Cart_reminders_and_price_alerts_are_switched_off_only_for_that_person_and_it_can_be_repeated()
    {
        using var shop = new Shop();
        var svc = Service(shop);
        shop.Db.Users.Add(new ApplicationUser { Id = "other", UserName = "o@test", Email = "o@test", FullName = "Other" });
        await shop.Db.SaveChangesAsync();

        var done = await svc.ApplyAsync(svc.CreateToken(Shop.Buyer, UnsubscribeKind.CartReminders));
        Assert.Equal(UnsubscribeKind.CartReminders, done!.Kind);
        await svc.ApplyAsync(svc.CreateToken(Shop.Buyer, UnsubscribeKind.CartReminders));      // again: no harm
        await svc.ApplyAsync(svc.CreateToken(Shop.Buyer, UnsubscribeKind.PriceAlerts));

        shop.Db.ChangeTracker.Clear();
        var buyer = await shop.Db.Users.FindAsync(Shop.Buyer);
        Assert.True(buyer!.CartRemindersOff);
        Assert.True(buyer.PriceAlertsOff);
        var other = await shop.Db.Users.FindAsync("other");
        Assert.False(other!.CartRemindersOff);
        Assert.False(other.PriceAlertsOff);
    }

    [Fact]
    public async Task Store_news_unfollows_that_store_only()
    {
        using var shop = new Shop();
        shop.Db.StoreFollows.AddRange(new StoreFollow { BuyerId = Shop.Buyer, SellerId = Shop.TechHub }, new StoreFollow { BuyerId = Shop.Buyer, SellerId = Shop.Green });
        await shop.Db.SaveChangesAsync();
        var svc = Service(shop);

        var done = await svc.ApplyAsync(svc.CreateToken(Shop.Buyer, UnsubscribeKind.StoreNews, Shop.TechHub));
        Assert.Equal("TechHub", done!.StoreName);
        shop.Db.ChangeTracker.Clear();
        var left = shop.Db.StoreFollows.Select(f => f.SellerId).ToList();
        Assert.Equal([Shop.Green], left);
    }

    [Fact]
    public async Task Describing_a_link_changes_nothing_because_mail_scanners_open_links()
    {
        using var shop = new Shop();
        var svc = Service(shop);
        var what = await svc.DescribeAsync(svc.CreateToken(Shop.Buyer, UnsubscribeKind.PriceAlerts));
        Assert.Equal(UnsubscribeKind.PriceAlerts, what!.Kind);
        shop.Db.ChangeTracker.Clear();
        Assert.False((await shop.Db.Users.FindAsync(Shop.Buyer))!.PriceAlertsOff);
    }

    [Fact]
    public async Task A_link_for_a_person_who_no_longer_exists_or_a_bad_token_does_nothing()
    {
        using var shop = new Shop();
        var svc = Service(shop);
        Assert.Null(await svc.ApplyAsync(svc.CreateToken("nobody", UnsubscribeKind.PriceAlerts)));
        Assert.Null(await svc.ApplyAsync("garbage"));
        Assert.Null(await svc.DescribeAsync("garbage"));
    }

    // ------------------------------------------------------------------ the e-mails

    private static Notifier NewNotifier(Shop shop, EmailQueue queue, string publicBaseUrl = "https://shop.test") =>
        new(shop.Db, queue, new TelegramQueue(), shop.L, Options.Create(new StoreSettings { StoreName = "My Shop", PublicBaseUrl = publicBaseUrl }),
            Options.Create(new PaymentSettings()), new HttpContextAccessor(), NullLogger<Notifier>.Instance, new SmsQueue(), Options.Create(new SmsSettings()), Service(shop), Substitute.For<IPushNotifier>());

    private static List<EmailMessage> Drain(EmailQueue q)
    {
        var list = new List<EmailMessage>();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        try { foreach (var m in q.ReadAllAsync(cts.Token).ToBlockingEnumerable(cts.Token)) list.Add(m); } catch (OperationCanceledException) { }
        return list;
    }

    [Fact]
    public async Task A_price_drop_mail_has_an_unsubscribe_link_for_that_buyer_in_the_body_and_in_the_header_address()
    {
        using var shop = new Shop();
        var queue = new EmailQueue();
        await NewNotifier(shop, queue).PriceDropAsync(Shop.Buyer, [(shop.Charger, "Charger", 15m, 12m)]);

        var mail = Assert.Single(Drain(queue));
        Assert.StartsWith("https://shop.test/unsubscribe/", mail.UnsubscribeUrl);
        Assert.Contains($"href=\"{mail.UnsubscribeUrl}\"", mail.HtmlBody);
        var url = mail.UnsubscribeUrl!;
        Assert.Equal(new UnsubscribeTarget(Shop.Buyer, UnsubscribeKind.PriceAlerts, null), Service(shop).Read(url[(url.LastIndexOf('/') + 1)..]));
    }

    [Fact]
    public async Task Store_news_unsubscribes_from_that_store()
    {
        using var shop = new Shop();
        var follow = new StoreFollow { BuyerId = Shop.Buyer, SellerId = Shop.Green };
        shop.Db.StoreFollows.Add(follow);
        await shop.Db.SaveChangesAsync();
        var queue = new EmailQueue();
        await NewNotifier(shop, queue).StoreNewsAsync(follow.StoreFollowId, [shop.Rice], []);

        var mail = Assert.Single(Drain(queue));
        var url = mail.UnsubscribeUrl!;
        var target = Service(shop).Read(url[(url.LastIndexOf('/') + 1)..]);
        Assert.Equal(new UnsubscribeTarget(Shop.Buyer, UnsubscribeKind.StoreNews, Shop.Green), target);
    }

    [Fact]
    public async Task Order_mails_never_have_an_unsubscribe_link()
    {
        using var shop = new Shop();
        shop.Db.Orders.Add(new Order { OrderNumber = "T9", BuyerId = Shop.Buyer, RecipientName = "A", Phone = "012", ShippingAddress = "x", Status = OrderStatus.Pending });
        await shop.Db.SaveChangesAsync();
        var queue = new EmailQueue();
        await NewNotifier(shop, queue).OrderCancelledAsync(shop.Db.Orders.First().OrderId);
        var mail = Assert.Single(Drain(queue));
        Assert.Null(mail.UnsubscribeUrl);
        Assert.DoesNotContain("/unsubscribe/", mail.HtmlBody);
    }

    [Fact]
    public async Task Without_a_public_address_there_is_no_link_rather_than_a_broken_one()
    {
        using var shop = new Shop();
        var queue = new EmailQueue();
        await NewNotifier(shop, queue, publicBaseUrl: "").PriceDropAsync(Shop.Buyer, [(shop.Charger, "Charger", 15m, 12m)]);
        var mail = Assert.Single(Drain(queue));
        Assert.Null(mail.UnsubscribeUrl);
    }

    // ------------------------------------------------------------------ the headers

    private static async Task<string> SendAndReadAsync(EmailMessage message)
    {
        var dir = Path.Combine(Path.GetTempPath(), "os-mail-" + Guid.NewGuid().ToString("N"));
        try
        {
            var queue = new EmailQueue();
            var env = Substitute.For<IWebHostEnvironment>(); env.ContentRootPath.Returns(Path.GetTempPath());
            var sender = new EmailSenderService(queue, Options.Create(new EmailSettings { PickupDirectory = dir }), env, NullLogger<EmailSenderService>.Instance);
            queue.Enqueue(message);
            await sender.StartAsync(CancellationToken.None);
            // The mail library creates the file before it has finished writing it: wait until it has content and stops growing.
            string text = "";
            for (var i = 0; i < 100; i++)
            {
                await Task.Delay(100);
                if (!Directory.Exists(dir) || Directory.GetFiles(dir).Length == 0) continue;
                string now;
                try { now = File.ReadAllText(Directory.GetFiles(dir).Single()); } catch (IOException) { continue; }   // still being written
                if (now.Length > 0 && now == text && now.Contains("Subject:")) break;
                text = now;
            }
            await sender.StopAsync(CancellationToken.None);
            return text;
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task The_mail_carries_the_one_click_unsubscribe_headers()
    {
        var eml = await SendAndReadAsync(new EmailMessage("a@b.co", "A", "Hello", "<p>x</p>", "https://shop.test/unsubscribe/abc"));
        Assert.Contains("List-Unsubscribe: <https://shop.test/unsubscribe/abc>", eml);
        Assert.Contains("List-Unsubscribe-Post: List-Unsubscribe=One-Click", eml);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("http://shop.test/unsubscribe/abc")]                 // mail programs want https
    [InlineData("https://shop.test/u>\r\nBcc: evil@x.test")]         // no header injection
    public async Task Other_mails_and_odd_addresses_get_no_unsubscribe_headers(string? url)
    {
        var eml = await SendAndReadAsync(new EmailMessage("a@b.co", "A", "Hello", "<p>x</p>", url));
        Assert.DoesNotContain("List-Unsubscribe", eml);
        Assert.DoesNotContain("Bcc:", eml);
    }
}
