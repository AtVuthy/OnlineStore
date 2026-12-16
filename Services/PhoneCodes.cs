using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using OnlineStore.Localization;

namespace OnlineStore.Services;

/// <summary>What a code is for: each needs its own code, so a sign-up code can't be used to log in.</summary>
public enum PhoneCodePurpose { Login, SignUp, Verify }

/// <summary>
/// 6-digit codes sent by SMS. A code works once, for <see cref="SmsSettings.CodeMinutes"/> minutes, and is thrown away
/// after 5 wrong tries. One number gets at most one code a minute and <see cref="SmsSettings.CodesPerNumberPerDay"/> a day.
/// Codes are kept in memory (one web server; a restart means asking for a new code). Only a hash of the code is kept.
/// </summary>
public interface IPhoneCodeService
{
    bool Enabled { get; }
    /// <summary>Sends a new code. The error says when the number has to wait.</summary>
    Task<ServiceResult> SendAsync(string phone, PhoneCodePurpose purpose, CancellationToken ct = default);
    /// <summary>True when the code is right (and then it can't be used again).</summary>
    bool Check(string phone, PhoneCodePurpose purpose, string? code);
}

public class PhoneCodeService(ISmsSender sms, IMemoryCache cache, IOptions<SmsSettings> options, IOptions<StoreSettings> store,
    IStringLocalizer<SharedResource> L, ILogger<PhoneCodeService> logger, TimeProvider clock) : IPhoneCodeService
{
    public const int MaxTries = 5;
    private TimeProvider Clock => clock;
    private SmsSettings S => options.Value;

    private sealed class Entry
    {
        public required byte[] Hash { get; init; }
        public required DateTimeOffset ExpiresAt { get; init; }
        public int WrongTries;
    }

    public bool Enabled => sms.Enabled;

    private static string CodeKey(string phone, PhoneCodePurpose p) => $"phone-code:{p}:{phone}";
    private static string WaitKey(string phone) => "phone-code-wait:" + phone;
    private string DayKey(string phone) => $"phone-code-day:{Clock.GetUtcNow():yyyyMMdd}:{phone}";

    public async Task<ServiceResult> SendAsync(string phone, PhoneCodePurpose purpose, CancellationToken ct = default)
    {
        if (!Enabled) return ServiceResult.Fail(L["Log-in by SMS is not available right now. Please use your e-mail and password."]);
        var now = Clock.GetUtcNow();
        if (cache.TryGetValue(WaitKey(phone), out DateTimeOffset nextAt) && nextAt > now)
            return ServiceResult.Fail(L["Please wait {0} seconds before asking for another code.", Math.Ceiling((nextAt - now).TotalSeconds)]);
        var today = cache.TryGetValue(DayKey(phone), out int n) ? n : 0;
        if (today >= Math.Max(1, S.CodesPerNumberPerDay))
            return ServiceResult.Fail(L["This number has had too many codes today. Please try again tomorrow."]);

        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        var minutes = Math.Clamp(S.CodeMinutes, 2, 30);
        cache.Set(CodeKey(phone, purpose), new Entry { Hash = Hash(phone, purpose, code), ExpiresAt = now.AddMinutes(minutes) }, now.AddMinutes(minutes));
        cache.Set(WaitKey(phone), now.AddSeconds(Math.Max(10, S.SecondsBetweenCodes)), now.AddMinutes(5));
        cache.Set(DayKey(phone), today + 1, now.AddDays(1));

        string text = L["{0} is your {1} code. It works for {2} minutes. Never tell anyone this code.", code, store.Value.StoreName, minutes];
        if (!await sms.SendAsync(phone, text, ct))
        {
            cache.Remove(CodeKey(phone, purpose));
            cache.Remove(WaitKey(phone));
            return ServiceResult.Fail(L["We could not send the SMS. Please check the number and try again."]);
        }
        logger.LogInformation("{Purpose} code sent to {Phone}", purpose, Helpers.PhoneNumbers.Masked(phone));
        return ServiceResult.Ok();
    }

    public bool Check(string phone, PhoneCodePurpose purpose, string? code)
    {
        code = new string((code ?? "").Where(char.IsAsciiDigit).ToArray());
        if (!cache.TryGetValue(CodeKey(phone, purpose), out Entry? e) || e is null) return false;
        if (e.ExpiresAt <= Clock.GetUtcNow()) { cache.Remove(CodeKey(phone, purpose)); return false; }
        if (code.Length == 6 && CryptographicOperations.FixedTimeEquals(Hash(phone, purpose, code), e.Hash))
        {
            cache.Remove(CodeKey(phone, purpose));   // one use only
            return true;
        }
        if (Interlocked.Increment(ref e.WrongTries) >= MaxTries) cache.Remove(CodeKey(phone, purpose));
        return false;
    }

    private static byte[] Hash(string phone, PhoneCodePurpose purpose, string code) =>
        SHA256.HashData(Encoding.UTF8.GetBytes($"{purpose}|{phone}|{code}"));
}
