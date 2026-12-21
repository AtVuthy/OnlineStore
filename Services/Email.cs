using System.Net;
using System.Net.Mail;
using System.Threading.Channels;
using Microsoft.Extensions.Options;

namespace OnlineStore.Services;

/// <summary>Bound from the "Email" section. With no Host and no PickupDirectory, e-mails are only logged.</summary>
public class EmailSettings
{
    public string Host { get; set; } = "";
    public int Port { get; set; } = 587;
    public bool EnableSsl { get; set; } = true;
    public string UserName { get; set; } = "";
    public string Password { get; set; } = "";
    public string From { get; set; } = "no-reply@onlinestore.local";
    public string FromName { get; set; } = "OnlineStore";

    /// <summary>Write each e-mail as an .eml file into this folder instead of sending it (testing).</summary>
    public string PickupDirectory { get; set; } = "";
}

/// <param name="UnsubscribeUrl">For marketing e-mails: an https address that switches them off. It goes into the List-Unsubscribe headers (the mail program's own Unsubscribe button).</param>
public record EmailMessage(string To, string ToName, string Subject, string HtmlBody, string? UnsubscribeUrl = null);

/// <summary>E-mails are queued and sent in the background, so a slow mail server never slows down a page.</summary>
public class EmailQueue
{
    private readonly Channel<EmailMessage> channel = Channel.CreateBounded<EmailMessage>(new BoundedChannelOptions(1000) { FullMode = BoundedChannelFullMode.DropOldest });
    public void Enqueue(EmailMessage message) => channel.Writer.TryWrite(message);
    public IAsyncEnumerable<EmailMessage> ReadAllAsync(CancellationToken ct) => channel.Reader.ReadAllAsync(ct);
}

public class EmailSenderService(EmailQueue queue, IOptions<EmailSettings> options, IWebHostEnvironment env, ILogger<EmailSenderService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var message in queue.ReadAllAsync(stoppingToken))
        {
            for (var attempt = 1; attempt <= 3; attempt++)
            {
                try
                {
                    await SendAsync(message, stoppingToken);
                    break;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Sending e-mail \"{Subject}\" to {To} failed (attempt {Attempt})", message.Subject, message.To, attempt);
                    if (attempt < 3) await Task.Delay(TimeSpan.FromSeconds(5 * attempt), stoppingToken);
                }
            }
        }
    }

    private async Task SendAsync(EmailMessage m, CancellationToken ct)
    {
        var s = options.Value;
        if (string.IsNullOrWhiteSpace(s.Host) && string.IsNullOrWhiteSpace(s.PickupDirectory))
        {
            logger.LogInformation("E-mail (not sent, no SMTP configured) to {To}: {Subject}", m.To, m.Subject);
            return;
        }
        using var mail = new MailMessage(new MailAddress(s.From, s.FromName), new MailAddress(m.To, m.ToName))
        {
            Subject = m.Subject, Body = m.HtmlBody, IsBodyHtml = true,
            SubjectEncoding = System.Text.Encoding.UTF8, BodyEncoding = System.Text.Encoding.UTF8
        };
        // Gmail, Outlook and Yahoo show an Unsubscribe button next to the sender when these two headers are there (RFC 8058, one click).
        if (m.UnsubscribeUrl is { } unsub && unsub.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !unsub.Any(char.IsControl) && !unsub.Contains('>'))
        {
            mail.Headers.Add("List-Unsubscribe", $"<{unsub}>");
            mail.Headers.Add("List-Unsubscribe-Post", "List-Unsubscribe=One-Click");
        }
        using var client = new SmtpClient();
        if (!string.IsNullOrWhiteSpace(s.PickupDirectory))
        {
            var dir = Path.IsPathRooted(s.PickupDirectory) ? s.PickupDirectory : Path.Combine(env.ContentRootPath, s.PickupDirectory);
            Directory.CreateDirectory(dir);
            client.DeliveryMethod = SmtpDeliveryMethod.SpecifiedPickupDirectory;
            client.PickupDirectoryLocation = dir;
        }
        else
        {
            client.Host = s.Host; client.Port = s.Port; client.EnableSsl = s.EnableSsl;
            if (!string.IsNullOrEmpty(s.UserName)) client.Credentials = new NetworkCredential(s.UserName, s.Password);
        }
        await client.SendMailAsync(mail, ct);
        logger.LogInformation("E-mail sent to {To}: {Subject}", m.To, m.Subject);
    }
}
