using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using OnlineStore.Controllers;
using OnlineStore.Helpers;
using OnlineStore.Models.ViewModels;
using OnlineStore.Services;
using OnlineStore.Tests.Support;

namespace OnlineStore.Tests;

/// <summary>Privacy Policy and Terms of Use: agreement at sign-up, and every text translated.</summary>
public class LegalTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "OnlineStore.csproj"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("OnlineStore.csproj not found");
    }

    private static List<ValidationResult> Validate(object model)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(model, new ValidationContext(model), results, validateAllProperties: true);
        return results;
    }

    [Fact]
    public void Email_sign_up_needs_the_agreement()
    {
        var model = new RegisterViewModel { FullName = "A", Email = "a@b.co" };
        Assert.Contains(Validate(model), r => r.MemberNames.Contains(nameof(RegisterViewModel.AcceptTerms)));
        model.AcceptTerms = true;
        Assert.DoesNotContain(Validate(model), r => r.MemberNames.Contains(nameof(RegisterViewModel.AcceptTerms)));
    }

    [Fact]
    public void Google_and_Facebook_sign_up_needs_the_agreement()
    {
        var model = new ExternalRegisterViewModel { FullName = "A", Email = "a@b.co" };
        Assert.Contains(Validate(model), r => r.MemberNames.Contains(nameof(ExternalRegisterViewModel.AcceptTerms)));
        model.AcceptTerms = true;
        Assert.DoesNotContain(Validate(model), r => r.MemberNames.Contains(nameof(ExternalRegisterViewModel.AcceptTerms)));
    }

    [Fact]
    public void Asking_for_an_SMS_code_does_not_need_the_agreement_yet_it_is_checked_when_the_account_is_made()
    {
        // The phone form has two steps; the first one (the code) only has the number, so the model itself must not demand the box.
        Assert.DoesNotContain(Validate(new PhoneRegisterViewModel { Phone = "012 345 678" }), r => r.MemberNames.Contains(nameof(PhoneRegisterViewModel.AcceptTerms)));
        var controller = File.ReadAllText(Path.Combine(RepoRoot(), "Controllers", "PhoneController.cs"));
        Assert.Contains("if (!model.AcceptTerms)", controller);                  // the second step refuses without it
    }

    [Fact]
    public void The_version_is_a_real_date_and_every_sign_up_saves_it()
    {
        Assert.Matches(@"^\d{4}-\d{2}-\d{2}$", Legal.Version);
        Assert.True(Legal.Date.Year >= 2026);
        foreach (var file in new[] { "AccountController.cs", "PhoneController.cs" })
            Assert.Contains("TermsAcceptedAtUtc = DateTime.UtcNow, TermsVersion = Legal.Version", File.ReadAllText(Path.Combine(RepoRoot(), "Controllers", file)));
    }

    [Fact]
    public void Every_text_on_the_legal_pages_is_translated_into_Khmer_and_Chinese_with_the_same_placeholders()
    {
        var root = RepoRoot();
        var km = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(root, "Resources", "km.json")))!;
        var zh = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(root, "Resources", "zh-Hans.json")))!;
        var files = Directory.GetFiles(Path.Combine(root, "Views", "Legal"), "*.cshtml").Concat([Path.Combine(root, "Views", "Account", "Register.cshtml")]);
        var keys = files.SelectMany(f => Regex.Matches(File.ReadAllText(f), "L\\[\"((?:[^\"\\\\]|\\\\.)*)\"").Select(m => m.Groups[1].Value.Replace("\\\"", "\""))).Distinct().ToList();
        Assert.True(keys.Count > 60, $"found only {keys.Count} texts");
        var problems = new List<string>();
        foreach (var key in keys)
        {
            var placeholders = Regex.Matches(key, @"\{\d+\}").Select(m => m.Value).Order().ToList();
            foreach (var (name, dict) in new[] { ("km", km), ("zh", zh) })
            {
                if (!dict.TryGetValue(key, out var text)) { problems.Add($"{name}: missing \"{key[..Math.Min(50, key.Length)]}\""); continue; }
                if (!Regex.Matches(text, @"\{\d+\}").Select(m => m.Value).Order().SequenceEqual(placeholders)) problems.Add($"{name}: placeholders differ in \"{key[..Math.Min(50, key.Length)]}\"");
            }
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public async Task The_sitemap_lists_both_pages()
    {
        using var shop = new Shop();
        var http = new DefaultHttpContext();
        http.Request.Scheme = "https"; http.Request.Host = new HostString("shop.test");
        var seo = new SeoController(shop.Db, Options.Create(new StoreSettings()), new MemoryCache(new MemoryCacheOptions())) { ControllerContext = new ControllerContext { HttpContext = http } };
        var xml = ((ContentResult)await seo.Sitemap()).Content!;
        Assert.Contains("<loc>https://shop.test/privacy</loc>", xml);
        Assert.Contains("<loc>https://shop.test/terms</loc>", xml);
    }
}
