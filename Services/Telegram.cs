using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using OnlineStore.Data;
using OnlineStore.Localization;
using OnlineStore.Models;

namespace OnlineStore.Services;

/// <summary>
/// Bound from the "Telegram" section. Empty BotToken = Telegram is off.
/// BotToken "Simulator" = development: messages are written to App_Data/telegram-outbox instead of being sent.
/// </summary>
public class TelegramSettings
{
    public string BotToken { get; set; } = "";
    /// <summary>The bot's username without @, e.g. "MyShopBot" (used for the t.me link).</summary>
    public string BotUsername { get; set; } = "";
    /// <summary>true = Telegram calls /telegram/webhook (needs a public https address); false = the site asks Telegram for new messages.</summary>
    public bool UseWebhook { get; set; }
    /// <summary>Random secret Telegram sends with every webhook call.</summary>
    public string WebhookSecret { get; set; } = "";

    public bool Enabled => !string.IsNullOrWhiteSpace(BotToken);
    public bool IsSimulator => BotToken == "Simulator";
}

public record TelegramMessage(long ChatId, string Html, string? ButtonText = null, string? ButtonUrl = null);

/// <summary>Messages are queued and sent in the background, like e-mails.</summary>
public class TelegramQueue
{
    private readonly Channel<TelegramMessage> channel = Channel.CreateBounded<TelegramMessage>(new BoundedChannelOptions(1000) { FullMode = BoundedChannelFullMode.DropOldest });
    public void Enqueue(TelegramMessage m) => channel.Writer.TryWrite(m);
    public IAsyncEnumerable<TelegramMessage> ReadAllAsync(CancellationToken ct) => channel.Reader.ReadAllAsync(ct);
}

/// <summary>Talks to the Telegram Bot API (or the simulator).</summary>
public class TelegramClient(IHttpClientFactory http, IOptions<TelegramSettings> options, IWebHostEnvironment env, ILogger<TelegramClient> logger)
{
    private TelegramSettings S => options.Value;
    public string OutboxFolder => Path.Combine(env.ContentRootPath, "App_Data", "telegram-outbox");

    /// <summary>Sends one message. Returns false when the user blocked the bot or deleted the chat (403).</summary>
    public async Task<bool> SendAsync(TelegramMessage m, CancellationToken ct)
    {
        if (S.IsSimulator)
        {
            Directory.CreateDirectory(OutboxFolder);
            var file = Path.Combine(OutboxFolder, $"{DateTime.UtcNow:yyyyMMddHHmmssfff}-{Guid.NewGuid():N}.json");
            await File.WriteAllTextAsync(file, JsonSerializer.Serialize(m), ct);
            return true;
        }
        var body = new JsonObject { ["chat_id"] = m.ChatId, ["text"] = m.Html, ["parse_mode"] = "HTML", ["disable_web_page_preview"] = true };
        // Telegram only accepts real web addresses on buttons (not localhost).
        if (m.ButtonUrl is { } url && Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == "https" && !u.IsLoopback)
            body["reply_markup"] = new JsonObject { ["inline_keyboard"] = new JsonArray(new JsonArray(new JsonObject { ["text"] = m.ButtonText, ["url"] = url })) };
        var res = await CallAsync("sendMessage", body, ct);
        if (res.StatusCode == HttpStatusCode.Forbidden) return false;
        if (!res.IsSuccessStatusCode) logger.LogWarning("Telegram sendMessage failed: {Status} {Body}", (int)res.StatusCode, await res.Content.ReadAsStringAsync(ct));
        return true;
    }

    public async Task<HttpResponseMessage> CallAsync(string method, JsonObject body, CancellationToken ct)
    {
        var client = http.CreateClient("telegram");
        return await client.PostAsJsonAsync($"https://api.telegram.org/bot{S.BotToken}/{method}", body, ct);
    }
}

/// <summary>Sends queued messages; forgets a chat when the user blocked the bot.</summary>
public class TelegramSenderService(TelegramQueue queue, TelegramClient client, IServiceScopeFactory scopes, ILogger<TelegramSenderService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var m in queue.ReadAllAsync(stoppingToken))
        {
            try
            {
                if (!await client.SendAsync(m, stoppingToken))
                {
                    using var scope = scopes.CreateScope();
                    var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                    await db.Users.Where(u => u.TelegramChatId == m.ChatId).ExecuteUpdateAsync(s => s.SetProperty(u => u.TelegramChatId, (long?)null), stoppingToken);
                    logger.LogInformation("Telegram chat {Chat} blocked the bot; disconnected", m.ChatId);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Sending a Telegram message failed");
            }
        }
    }
}

/// <summary>Connecting accounts: one-time codes, /start and /stop from the bot.</summary>
public class TelegramLinkService(ApplicationDbContext db, TelegramQueue queue, IOptions<TelegramSettings> options, IOptions<StoreSettings> store,
    IStringLocalizer<SharedResource> L, ILogger<TelegramLinkService> logger)
{
    public TelegramSettings Settings => options.Value;

    /// <summary>A new code for the user, valid 30 minutes; the link opens the bot with it.</summary>
    public async Task<string> NewLinkAsync(ApplicationUser user)
    {
        user.TelegramLinkCode = Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
        user.TelegramLinkExpiresAtUtc = DateTime.UtcNow.AddMinutes(30);
        await db.SaveChangesAsync();
        return $"https://t.me/{Settings.BotUsername}?start={user.TelegramLinkCode}";
    }

    public async Task DisconnectAsync(ApplicationUser user)
    {
        if (user.TelegramChatId is { } chat)
            Reply(chat, user, () => L["Notifications from {0} are off. Connect again from My Profile at any time.", store.Value.StoreName]);
        user.TelegramChatId = null;
        user.TelegramLinkCode = null;
        await db.SaveChangesAsync();
    }

    /// <summary>Handles one update from Telegram (a message to the bot).</summary>
    public async Task HandleUpdateAsync(JsonNode? update)
    {
        var msg = update?["message"];
        var chatId = msg?["chat"]?["id"]?.GetValue<long>();
        var text = msg?["text"]?.GetValue<string>()?.Trim() ?? "";
        if (chatId is null || msg?["chat"]?["type"]?.GetValue<string>() is not ("private" or null)) return;

        if (text.StartsWith("/start", StringComparison.OrdinalIgnoreCase))
        {
            var code = text.Length > 6 ? text[6..].Trim() : "";
            var user = code.Length == 24 ? await db.Users.FirstOrDefaultAsync(u => u.TelegramLinkCode == code) : null;
            if (user is null || user.TelegramLinkExpiresAtUtc < DateTime.UtcNow)
            {
                Reply(chatId.Value, null, () => L["To get notifications here, open My Profile on {0} and click \"Connect Telegram\".", store.Value.StoreName]);
                return;
            }
            // One Telegram chat belongs to one account.
            await db.Users.Where(u => u.TelegramChatId == chatId && u.Id != user.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.TelegramChatId, (long?)null));
            user.TelegramChatId = chatId;
            user.TelegramLinkCode = null;
            user.TelegramLinkExpiresAtUtc = null;
            await db.SaveChangesAsync();
            logger.LogInformation("User {UserId} connected Telegram", user.Id);
            Reply(chatId.Value, user, () => L["✅ Connected to {0} as {1}. Your notifications will come here. Send /stop to turn them off.", store.Value.StoreName, user.FullName]);
            return;
        }
        var me = await db.Users.FirstOrDefaultAsync(u => u.TelegramChatId == chatId);
        if (text.Equals("/stop", StringComparison.OrdinalIgnoreCase) && me is not null)
        {
            me.TelegramChatId = null;
            await db.SaveChangesAsync();
            Reply(chatId.Value, me, () => L["Notifications from {0} are off. Connect again from My Profile at any time.", store.Value.StoreName]);
            return;
        }
        Reply(chatId.Value, me, () => me is null
            ? L["To get notifications here, open My Profile on {0} and click \"Connect Telegram\".", store.Value.StoreName]
            : L["This bot only sends notifications. To chat with a store, use the website. Send /stop to turn notifications off."]);
    }

    /// <summary>Answers in the user's language (English for strangers); the text is composed inside that language.</summary>
    private void Reply(long chatId, ApplicationUser? user, Func<string> compose)
    {
        var (ui, culture) = (System.Globalization.CultureInfo.CurrentUICulture, System.Globalization.CultureInfo.CurrentCulture);
        try
        {
            var lang = Languages.All.Any(l => l.Culture == user?.PreferredLanguage) ? user!.PreferredLanguage! : Languages.Default;
            System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo(lang);
            queue.Enqueue(new TelegramMessage(chatId, Esc(compose())));
        }
        finally { System.Globalization.CultureInfo.CurrentUICulture = ui; System.Globalization.CultureInfo.CurrentCulture = culture; }
    }

    public static string Esc(string s) => WebUtility.HtmlEncode(s);
}

/// <summary>
/// Receives messages sent to the bot. Polling (default) works behind any firewall: the site asks Telegram for new messages.
/// With UseWebhook, the site registers /telegram/webhook once and Telegram calls it (needs a public https address).
/// </summary>
public class TelegramReceiverService(TelegramClient client, IServiceScopeFactory scopes, IOptions<TelegramSettings> options,
    IOptions<StoreSettings> store, ILogger<TelegramReceiverService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var s = options.Value;
        if (!s.Enabled || s.IsSimulator) return;
        try
        {
            if (s.UseWebhook)
            {
                var url = store.Value.PublicBaseUrl.TrimEnd('/') + "/telegram/webhook";
                var res = await client.CallAsync("setWebhook", new JsonObject { ["url"] = url, ["secret_token"] = s.WebhookSecret, ["allowed_updates"] = new JsonArray("message") }, stoppingToken);
                logger.LogInformation("Telegram webhook {Url}: {Status}", url, (int)res.StatusCode);
                return;
            }
            await client.CallAsync("deleteWebhook", new JsonObject(), stoppingToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogWarning(ex, "Telegram set-up failed"); }

        long offset = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var res = await client.CallAsync("getUpdates", new JsonObject { ["offset"] = offset, ["timeout"] = 50, ["allowed_updates"] = new JsonArray("message") }, stoppingToken);
                if (!res.IsSuccessStatusCode)
                {
                    logger.LogWarning("Telegram getUpdates failed: {Status}", (int)res.StatusCode);
                    await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
                    continue;
                }
                var json = JsonNode.Parse(await res.Content.ReadAsStringAsync(stoppingToken));
                foreach (var u in json?["result"]?.AsArray() ?? [])
                {
                    offset = Math.Max(offset, u!["update_id"]!.GetValue<long>() + 1);
                    using var scope = scopes.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<TelegramLinkService>().HandleUpdateAsync(u);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Telegram polling failed; retrying");
                await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
            }
        }
    }
}
