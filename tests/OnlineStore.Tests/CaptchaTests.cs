using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using NSubstitute;
using OnlineStore.Services;

namespace OnlineStore.Tests;

/// <summary>The Cloudflare Turnstile check, with Cloudflare's answer faked.</summary>
public class CaptchaTests
{
    private sealed class FakeCloudflare(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public string? SentForm;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            SentForm = await request.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(status) { Content = new StringContent(body) };
        }
    }

    private static (TurnstileCaptcha Captcha, FakeCloudflare Cloudflare) Make(bool keys = true, HttpStatusCode status = HttpStatusCode.OK,
        string body = """{"success":true}""", int failuresBeforeCaptcha = 3)
    {
        var cloudflare = new FakeCloudflare(status, body);
        var http = Substitute.For<IHttpClientFactory>();
        http.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(cloudflare));
        var settings = new CaptchaSettings { SiteKey = keys ? "site" : "", SecretKey = keys ? "secret" : "", LoginFailuresBeforeCaptcha = failuresBeforeCaptcha };
        return (new TurnstileCaptcha(Options.Create(settings), http, new MemoryCache(new MemoryCacheOptions()), NullLogger<TurnstileCaptcha>.Instance), cloudflare);
    }

    private static DefaultHttpContext Post(string? token, string ip = "10.0.0.1")
    {
        var ctx = new DefaultHttpContext();
        ctx.Connection.RemoteIpAddress = IPAddress.Parse(ip);
        ctx.Request.Method = "POST";
        ctx.Request.ContentType = "application/x-www-form-urlencoded";
        ctx.Request.Form = new FormCollection(token is null ? [] : new() { [TurnstileCaptcha.FormField] = new StringValues(token) });
        return ctx;
    }

    [Fact]
    public async Task Without_keys_the_captcha_is_off_and_every_form_passes()
    {
        var (captcha, _) = Make(keys: false);
        Assert.False(captcha.Enabled);
        Assert.True(await captcha.VerifyAsync(Post(null)));
        Assert.False(captcha.LoginNeedsCaptcha(Post(null)));
    }

    [Fact]
    public async Task A_form_without_the_captcha_answer_is_refused()
    {
        var (captcha, _) = Make();
        Assert.False(await captcha.VerifyAsync(Post(null)));
        Assert.False(await captcha.VerifyAsync(Post("")));
    }

    [Fact]
    public async Task Cloudflare_decides_and_gets_the_secret_token_and_ip()
    {
        var (yes, cloudflare) = Make(body: """{"success":true}""");
        Assert.True(await yes.VerifyAsync(Post("tok123", "203.0.113.9")));
        Assert.Contains("secret=secret", cloudflare.SentForm);
        Assert.Contains("response=tok123", cloudflare.SentForm);
        Assert.Contains("remoteip=203.0.113.9", cloudflare.SentForm);

        var (no, _) = Make(body: """{"success":false,"error-codes":["invalid-input-response"]}""");
        Assert.False(await no.VerifyAsync(Post("tok123")));
    }

    [Fact]
    public async Task When_Cloudflare_is_down_people_can_still_sign_up()
    {
        var (captcha, _) = Make(status: HttpStatusCode.ServiceUnavailable, body: "down");
        Assert.True(await captcha.VerifyAsync(Post("tok123")));
    }

    [Fact]
    public async Task A_wrong_secret_key_in_the_settings_does_not_lock_everyone_out()
    {
        var (captcha, _) = Make(body: """{"success":false,"error-codes":["invalid-input-secret"]}""");
        Assert.True(await captcha.VerifyAsync(Post("tok123")));
    }

    [Fact]
    public void Log_in_asks_for_the_captcha_after_three_wrong_passwords_from_one_address()
    {
        var (captcha, _) = Make();
        var ctx = Post(null, "10.0.0.7");
        for (var i = 0; i < 2; i++) captcha.LoginFailed(ctx);
        Assert.False(captcha.LoginNeedsCaptcha(ctx));
        captcha.LoginFailed(ctx);
        Assert.True(captcha.LoginNeedsCaptcha(ctx));
        Assert.False(captcha.LoginNeedsCaptcha(Post(null, "10.0.0.8")));   // another address is not affected
    }

    [Fact]
    public void Log_in_can_always_ask_for_the_captcha()
    {
        var (captcha, _) = Make(failuresBeforeCaptcha: 0);
        Assert.True(captcha.LoginNeedsCaptcha(Post(null)));
    }
}
