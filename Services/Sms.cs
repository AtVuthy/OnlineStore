using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Options;

namespace OnlineStore.Services;

/// <summary>
/// The "Sms" section: text messages for phone log-in codes and, for accounts without e-mail, order updates.
/// Provider: "Twilio" (works in Cambodia), "Simulator" (Development only: messages are saved as files), or "" (off).
/// </summary>
public class SmsSettings
{
    public string Provider { get; set; } = "";

    /// <summary>Simulator: folder for the messages (relative to the site).</summary>
    public string SimulatorDirectory { get; set; } = "App_Data/sms";

    /// <summary>Accounts that have no e-mail address get their order updates by SMS (each message costs money).</summary>
    public bool OrderUpdates { get; set; } = true;

    /// <summary>A phone log-in code works for this many minutes.</summary>
    public int CodeMinutes { get; set; } = 10;

    /// <summary>Codes one phone number may receive per day (each costs money).</summary>
    public int CodesPerNumberPerDay { get; set; } = 5;

    /// <summary>Seconds before the same number can ask for another code.</summary>
    public int SecondsBetweenCodes { get; set; } = 60;

    public TwilioSettings Twilio { get; set; } = new();

    public bool IsSimulator => Provider.Equals("Simulator", StringComparison.OrdinalIgnoreCase);
}

public class TwilioSettings
{
    public string AccountSid { get; set; } = "";
    public string AuthToken { get; set; } = "";
    /// <summary>The sender: a Twilio number (+1…) or an approved sender name such as "OnlineStore".</summary>
    public string From { get; set; } = "";
    /// <summary>Optional: a Messaging Service (MG…) instead of From.</summary>
    public string MessagingServiceSid { get; set; } = "";
}

public interface ISmsSender
{
    /// <summary>True when a provider is set up (and allowed here).</summary>
    bool Enabled { get; }
    /// <summary>Sends one message to an international number (+855…). False when it could not be sent.</summary>
    Task<bool> SendAsync(string to, string text, CancellationToken ct = default);
}

/// <summary>Picks the provider from the settings.</summary>
public class SmsSender(IOptions<SmsSettings> options, IHttpClientFactory http, IWebHostEnvironment env, ILogger<SmsSender> logger) : ISmsSender
{
    private SmsSettings S => options.Value;

    public bool Enabled => S.IsSimulator ? env.IsDevelopment() : S.Provider.Equals("Twilio", StringComparison.OrdinalIgnoreCase)
        && !string.IsNullOrWhiteSpace(S.Twilio.AccountSid) && !string.IsNullOrWhiteSpace(S.Twilio.AuthToken)
        && (!string.IsNullOrWhiteSpace(S.Twilio.From) || !string.IsNullOrWhiteSpace(S.Twilio.MessagingServiceSid));

    public async Task<bool> SendAsync(string to, string text, CancellationToken ct = default)
    {
        if (!Enabled)
        {
            logger.LogInformation("SMS (not sent, no SMS provider set up) to {To}", Helpers.PhoneNumbers.Masked(to));
            return false;
        }
        return S.IsSimulator ? await SimulateAsync(to, text, ct) : await TwilioAsync(to, text, ct);
    }

    private async Task<bool> SimulateAsync(string to, string text, CancellationToken ct)
    {
        var dir = Path.IsPathRooted(S.SimulatorDirectory) ? S.SimulatorDirectory : Path.Combine(env.ContentRootPath, S.SimulatorDirectory);
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, $"{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}-{to.TrimStart('+')}.txt");
        await File.WriteAllTextAsync(file, $"To: {to}\n\n{text}\n", Encoding.UTF8, ct);
        logger.LogInformation("SMS simulator: message to {To} saved in {File}", to, file);
        return true;
    }

    /// <summary>Twilio Messages API: POST /2010-04-01/Accounts/{sid}/Messages.json with To, From (or MessagingServiceSid) and Body.</summary>
    private async Task<bool> TwilioAsync(string to, string text, CancellationToken ct)
    {
        var t = S.Twilio;
        var form = new Dictionary<string, string> { ["To"] = to, ["Body"] = text };
        if (!string.IsNullOrWhiteSpace(t.MessagingServiceSid)) form["MessagingServiceSid"] = t.MessagingServiceSid;
        else form["From"] = t.From;
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, $"https://api.twilio.com/2010-04-01/Accounts/{Uri.EscapeDataString(t.AccountSid)}/Messages.json")
            {
                Content = new FormUrlEncodedContent(form)
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.ASCII.GetBytes($"{t.AccountSid}:{t.AuthToken}")));
            using var res = await http.CreateClient("sms").SendAsync(req, ct);
            if (res.IsSuccessStatusCode) return true;
            var body = await res.Content.ReadAsStringAsync(ct);
            string? message = null;
            try { using var doc = JsonDocument.Parse(body); message = doc.RootElement.TryGetProperty("message", out var m) ? m.GetString() : null; }
            catch (JsonException) { }
            logger.LogWarning("Twilio refused the SMS to {To}: HTTP {Status} {Message}", Helpers.PhoneNumbers.Masked(to), (int)res.StatusCode, message);
            return false;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "Twilio could not be reached for an SMS to {To}", Helpers.PhoneNumbers.Masked(to));
            return false;
        }
    }
}

/// <summary>Order updates by SMS are sent in the background, like e-mails.</summary>
public record SmsMessage(string To, string Text);

public class SmsQueue
{
    private readonly Channel<SmsMessage> channel = Channel.CreateBounded<SmsMessage>(new BoundedChannelOptions(1000) { FullMode = BoundedChannelFullMode.DropOldest });
    public void Enqueue(SmsMessage message) => channel.Writer.TryWrite(message);
    public IAsyncEnumerable<SmsMessage> ReadAllAsync(CancellationToken ct) => channel.Reader.ReadAllAsync(ct);
}

public class SmsSenderService(SmsQueue queue, ISmsSender sms) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var m in queue.ReadAllAsync(stoppingToken))
            await sms.SendAsync(m.To, m.Text, stoppingToken);   // logs its own failures; an order update is not worth retrying
    }
}
