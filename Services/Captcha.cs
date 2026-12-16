using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace OnlineStore.Services;

/// <summary>
/// The "Captcha" section. Cloudflare Turnstile is used: free, and most people never see a puzzle.
/// Get the keys at https://dash.cloudflare.com → Turnstile. Empty keys switch the captcha off.
/// </summary>
public class CaptchaSettings
{
    public string SiteKey { get; set; } = "";
    public string SecretKey { get; set; } = "";

    /// <summary>The log-in form asks for the captcha after this many wrong passwords from one IP address (0 = always).</summary>
    public int LoginFailuresBeforeCaptcha { get; set; } = 3;

    public string VerifyUrl { get; set; } = "https://challenges.cloudflare.com/turnstile/v0/siteverify";

    public bool Enabled => !string.IsNullOrWhiteSpace(SiteKey) && !string.IsNullOrWhiteSpace(SecretKey);
}

public interface ICaptcha
{
    bool Enabled { get; }
    string SiteKey { get; }
    /// <summary>Checks the token the widget put in the form. True when the captcha is off.</summary>
    Task<bool> VerifyAsync(HttpContext http, CancellationToken ct = default);

    /// <summary>Should the log-in form show the captcha for this visitor?</summary>
    bool LoginNeedsCaptcha(HttpContext http);
    /// <summary>Counts a wrong password from this IP address (kept for an hour, also after a good log-in, so it can't be reset).</summary>
    void LoginFailed(HttpContext http);
}

public class TurnstileCaptcha(IOptions<CaptchaSettings> options, IHttpClientFactory http, IMemoryCache cache, ILogger<TurnstileCaptcha> logger) : ICaptcha
{
    public const string FormField = "cf-turnstile-response";
    private CaptchaSettings S => options.Value;
    public bool Enabled => S.Enabled;
    public string SiteKey => S.SiteKey;

    public async Task<bool> VerifyAsync(HttpContext ctx, CancellationToken ct = default)
    {
        if (!Enabled) return true;
        var token = ctx.Request.HasFormContentType ? ctx.Request.Form[FormField].ToString() : "";
        if (string.IsNullOrWhiteSpace(token) || token.Length > 2048) return false;
        try
        {
            using var res = await http.CreateClient("captcha").PostAsync(S.VerifyUrl, new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["secret"] = S.SecretKey,
                ["response"] = token,
                ["remoteip"] = RequestLimits.ByIp(ctx)
            }), ct);
            if (!res.IsSuccessStatusCode)
            {
                // Cloudflare is having trouble: let people in (the request limits still apply) rather than lock everyone out.
                logger.LogWarning("Captcha check failed with HTTP {Status}; the form was allowed", (int)res.StatusCode);
                return true;
            }
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
            var ok = doc.RootElement.TryGetProperty("success", out var s) && s.ValueKind == JsonValueKind.True;
            if (ok) return true;
            var errors = doc.RootElement.TryGetProperty("error-codes", out var e) && e.ValueKind == JsonValueKind.Array
                ? e.EnumerateArray().Select(x => x.GetString()).ToList() : [];
            if (errors.Contains("invalid-input-secret") || errors.Contains("missing-input-secret"))
            {
                // Our own setting is wrong: don't lock every visitor out because of it.
                logger.LogError("Captcha:SecretKey is not accepted by Cloudflare; the form was allowed. Fix the key in the Captcha section.");
                return true;
            }
            logger.LogInformation("Captcha refused for {Ip}: {Errors}", RequestLimits.ByIp(ctx), string.Join(",", errors));
            return false;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            logger.LogWarning(ex, "Captcha could not be checked; the form was allowed");
            return true;
        }
    }

    private static string FailKey(HttpContext ctx) => "login-fail:" + RequestLimits.ByIp(ctx);

    public bool LoginNeedsCaptcha(HttpContext ctx) =>
        Enabled && (S.LoginFailuresBeforeCaptcha <= 0 || (cache.TryGetValue(FailKey(ctx), out int n) && n >= S.LoginFailuresBeforeCaptcha));

    public void LoginFailed(HttpContext ctx)
    {
        if (!Enabled) return;
        var n = cache.TryGetValue(FailKey(ctx), out int c) ? c : 0;
        cache.Set(FailKey(ctx), n + 1, TimeSpan.FromHours(1));
    }
}
