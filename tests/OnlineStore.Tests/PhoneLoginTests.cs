using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using OnlineStore.Data;
using OnlineStore.Helpers;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Services;
using OnlineStore.Tests.Support;

namespace OnlineStore.Tests;

/// <summary>Phone numbers, SMS codes and accounts without e-mail.</summary>
public class PhoneLoginTests
{
    // ---------- phone numbers ----------

    [Theory]
    [InlineData("012 345 678", "+85512345678")]
    [InlineData("012-345-678", "+85512345678")]
    [InlineData("(012) 345678", "+85512345678")]
    [InlineData("12 345 678", "+85512345678")]
    [InlineData("85512345678", "+85512345678")]
    [InlineData("+855 12 345 678", "+85512345678")]
    [InlineData("+855 012 345 678", "+85512345678")]
    [InlineData("00855 12 345 678", "+85512345678")]
    [InlineData("097 1234 567", "+855971234567")]
    [InlineData("+66 81 234 5678", "+66812345678")]
    public void Phone_numbers_are_written_the_same_way(string typed, string expected) =>
        Assert.Equal(expected, PhoneNumbers.Normalize(typed));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("dara@example.com")]
    [InlineData("012 345")]
    [InlineData("012 345 678 999")]
    [InlineData("12+345678")]
    [InlineData("012 345 67a")]
    public void Things_that_are_not_phone_numbers_are_refused(string? typed) =>
        Assert.Null(PhoneNumbers.Normalize(typed));

    [Fact]
    public void Numbers_are_shown_the_way_people_write_them()
    {
        Assert.Equal("012 345 678", PhoneNumbers.Display("+85512345678"));
        Assert.Equal("097 123 4567", PhoneNumbers.Display("+855971234567"));
        Assert.Equal("+66812345678", PhoneNumbers.Display("+66812345678"));
        Assert.Equal("012 *** 678", PhoneNumbers.Masked("+85512345678"));
    }

    // ---------- SMS codes ----------

    private const string Phone = "+85512345678";

    private sealed class Clock : TimeProvider
    {
        // Starts at the real time: MemoryCache expires entries by the system clock, so a fixed date would make codes expire at once.
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
        public void Pass(TimeSpan t) => Now += t;
    }

    private sealed class Codes
    {
        public readonly ISmsSender Sms = Substitute.For<ISmsSender>();
        public readonly Clock Clock = new();
        public readonly List<string> Sent = [];
        public readonly PhoneCodeService Service;

        public Codes(SmsSettings? settings = null, bool smsWorks = true)
        {
            Sms.Enabled.Returns(true);
            Sms.SendAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(ci => { Sent.Add(ci.ArgAt<string>(1)); return smsWorks; });
            Service = new PhoneCodeService(Sms, new MemoryCache(new MemoryCacheOptions()), Options.Create(settings ?? new SmsSettings()),
                Options.Create(new StoreSettings { StoreName = "OnlineStore" }), new EnglishLocalizer(), NullLogger<PhoneCodeService>.Instance, Clock);
        }

        public string LastCode => Regex.Match(Sent[^1], @"^\d{6}").Value;
    }

    [Fact]
    public async Task A_code_is_sent_by_sms_and_works_once()
    {
        var c = new Codes();
        Assert.True((await c.Service.SendAsync(Phone, PhoneCodePurpose.Login)).Succeeded);
        Assert.Single(c.Sent);
        Assert.Matches(@"^\d{6} is your OnlineStore code\. It works for 10 minutes\.", c.Sent[0]);

        Assert.True(c.Service.Check(Phone, PhoneCodePurpose.Login, c.LastCode));
        Assert.False(c.Service.Check(Phone, PhoneCodePurpose.Login, c.LastCode));
    }

    [Fact]
    public async Task Spaces_in_the_typed_code_do_not_matter()
    {
        var c = new Codes();
        await c.Service.SendAsync(Phone, PhoneCodePurpose.Login);
        Assert.True(c.Service.Check(Phone, PhoneCodePurpose.Login, $" {c.LastCode[..3]} {c.LastCode[3..]} "));
    }

    [Fact]
    public async Task A_code_only_works_for_its_own_number_and_purpose()
    {
        var c = new Codes();
        await c.Service.SendAsync(Phone, PhoneCodePurpose.SignUp);
        Assert.False(c.Service.Check(Phone, PhoneCodePurpose.Login, c.LastCode));
        Assert.False(c.Service.Check("+85598765432", PhoneCodePurpose.SignUp, c.LastCode));
        Assert.True(c.Service.Check(Phone, PhoneCodePurpose.SignUp, c.LastCode));
    }

    [Fact]
    public async Task Five_wrong_tries_throw_the_code_away()
    {
        var c = new Codes();
        await c.Service.SendAsync(Phone, PhoneCodePurpose.Login);
        var right = c.LastCode;
        var wrong = right == "000000" ? "111111" : "000000";
        for (var i = 0; i < PhoneCodeService.MaxTries; i++)
            Assert.False(c.Service.Check(Phone, PhoneCodePurpose.Login, wrong));
        Assert.False(c.Service.Check(Phone, PhoneCodePurpose.Login, right));
    }

    [Fact]
    public async Task A_code_expires()
    {
        var c = new Codes();
        await c.Service.SendAsync(Phone, PhoneCodePurpose.Login);
        c.Clock.Pass(TimeSpan.FromMinutes(10.5));
        Assert.False(c.Service.Check(Phone, PhoneCodePurpose.Login, c.LastCode));
    }

    [Fact]
    public async Task A_new_code_replaces_the_old_one_after_the_wait()
    {
        var c = new Codes();
        await c.Service.SendAsync(Phone, PhoneCodePurpose.Login);
        var first = c.LastCode;

        var tooSoon = await c.Service.SendAsync(Phone, PhoneCodePurpose.Login);
        Assert.False(tooSoon.Succeeded);
        Assert.Equal("Please wait 60 seconds before asking for another code.", tooSoon.Error);
        Assert.Single(c.Sent);

        c.Clock.Pass(TimeSpan.FromSeconds(61));
        Assert.True((await c.Service.SendAsync(Phone, PhoneCodePurpose.Login)).Succeeded);
        if (c.LastCode != first) Assert.False(c.Service.Check(Phone, PhoneCodePurpose.Login, first));
        Assert.True(c.Service.Check(Phone, PhoneCodePurpose.Login, c.LastCode));
    }

    [Fact]
    public async Task One_number_gets_at_most_the_daily_number_of_codes()
    {
        var c = new Codes(new SmsSettings { CodesPerNumberPerDay = 3 });
        for (var i = 0; i < 3; i++)
        {
            Assert.True((await c.Service.SendAsync(Phone, PhoneCodePurpose.Login)).Succeeded);
            c.Clock.Pass(TimeSpan.FromMinutes(2));
        }
        var r = await c.Service.SendAsync(Phone, PhoneCodePurpose.Login);
        Assert.Equal("This number has had too many codes today. Please try again tomorrow.", r.Error);
        Assert.Equal(3, c.Sent.Count);
        // Another number is not affected.
        Assert.True((await c.Service.SendAsync("+85598765432", PhoneCodePurpose.Login)).Succeeded);
    }

    [Fact]
    public async Task When_the_sms_fails_the_code_does_not_work_and_no_wait_is_needed()
    {
        var c = new Codes(smsWorks: false);
        var r = await c.Service.SendAsync(Phone, PhoneCodePurpose.Login);
        Assert.Equal("We could not send the SMS. Please check the number and try again.", r.Error);
        Assert.False(c.Service.Check(Phone, PhoneCodePurpose.Login, c.LastCode));
        // The person can try again at once (no 60-second wait for a message that never came).
        await c.Service.SendAsync(Phone, PhoneCodePurpose.Login);
        Assert.Equal(2, c.Sent.Count);
    }

    [Fact]
    public async Task Nothing_is_sent_when_sms_is_not_set_up()
    {
        var c = new Codes();
        c.Sms.Enabled.Returns(false);
        Assert.False((await c.Service.SendAsync(Phone, PhoneCodePurpose.Login)).Succeeded);
        Assert.Empty(c.Sent);
    }

    // ---------- accounts with e-mail or phone ----------

    private static ServiceProvider Users(TestDb db)
    {
        var s = new ServiceCollection();
        s.AddLogging();
        s.AddScoped<ApplicationDbContext>(_ => db.NewContext());
        s.AddSingleton<IStringLocalizer<SharedResource>, EnglishLocalizer>();
        s.AddIdentityCore<ApplicationUser>(o => o.User.RequireUniqueEmail = false)
            .AddEntityFrameworkStores<ApplicationDbContext>()
            .AddUserValidator<EmailOrPhoneValidator>();
        return s.BuildServiceProvider();
    }

    [Fact]
    public async Task Accounts_need_an_email_or_a_phone_and_both_must_be_unique()
    {
        using var db = new TestDb();
        using var sp = Users(db);
        using var scope = sp.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        // Phone only: fine.
        Assert.True((await users.CreateAsync(new ApplicationUser { UserName = Phone, LoginPhone = Phone })).Succeeded);
        // E-mail only: fine.
        Assert.True((await users.CreateAsync(new ApplicationUser { UserName = "dara@test", Email = "dara@test" })).Succeeded);

        // Neither: refused.
        Assert.False((await users.CreateAsync(new ApplicationUser { UserName = "nobody" })).Succeeded);
        // Bad e-mail: refused.
        Assert.False((await users.CreateAsync(new ApplicationUser { UserName = "bad", Email = "not-an-email" })).Succeeded);

        // Same e-mail: refused.
        var sameEmail = await users.CreateAsync(new ApplicationUser { UserName = "dara2", Email = "dara@test" });
        Assert.Contains(sameEmail.Errors, e => e.Code == "DuplicateEmail");

        // Same phone: refused, with the number shown the usual way.
        var samePhone = await users.CreateAsync(new ApplicationUser { UserName = "other", Email = "other@test", LoginPhone = Phone });
        var error = Assert.Single(samePhone.Errors, e => e.Code == "DuplicatePhone");
        Assert.Equal("The phone number 012 345 678 is already used by another account.", error.Description);

        // Saving an account again does not clash with itself.
        var dara = await users.FindByEmailAsync("dara@test");
        dara!.LoginPhone = "+85598765432";
        Assert.True((await users.UpdateAsync(dara)).Succeeded);
    }
}
