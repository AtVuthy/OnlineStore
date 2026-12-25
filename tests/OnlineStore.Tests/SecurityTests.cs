using Microsoft.Extensions.Configuration;
using OnlineStore.Data;
using OnlineStore.Helpers;

namespace OnlineStore.Tests;

/// <summary>Findings of the security review, kept as tests so they can never come back.</summary>
public class SecurityTests
{
    private static IConfiguration Seed(params (string Key, string? Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value))).Build();

    // ------------------------------------------------------------------ default passwords on a live server

    [Theory]
    [InlineData(null)] [InlineData("")] [InlineData("   ")]
    [InlineData("Admin@12345")] [InlineData("Seller@12345")] [InlineData("Buyer@12345")]
    [InlineData("Change-Me-Str0ng!")] [InlineData("Not-used-when-SampleData-is-false-1A")]
    public void A_live_server_refuses_to_create_an_administrator_with_a_missing_or_well_known_password(string? password) =>
        Assert.NotNull(SeedPolicy.AdminProblem(development: false, Seed(("AdminPassword", password))));

    [Fact]
    public void A_live_server_accepts_a_password_of_its_own_and_development_keeps_its_defaults()
    {
        Assert.Null(SeedPolicy.AdminProblem(false, Seed(("AdminPassword", "OsK4pQ9-real-secret"))));
        Assert.Null(SeedPolicy.AdminProblem(true, Seed()));
        Assert.Null(SeedPolicy.AdminProblem(true, Seed(("AdminPassword", "Admin@12345"))));
    }

    [Fact]
    public void Demo_data_is_off_by_default_on_a_live_server_and_on_in_development_unless_told_otherwise()
    {
        Assert.False(SeedPolicy.SampleData(development: false, Seed()));
        Assert.True(SeedPolicy.SampleData(development: true, Seed()));
        Assert.True(SeedPolicy.SampleData(false, Seed(("SampleData", "true"))));
        Assert.False(SeedPolicy.SampleData(true, Seed(("SampleData", "false"))));
    }

    [Fact]
    public void Demo_accounts_on_a_live_server_need_passwords_of_their_own_too()
    {
        Assert.NotNull(SeedPolicy.SampleProblem(false, Seed(("SellerPassword", "Seller@12345"), ("BuyerPassword", "xK9#mQ2-real"))));
        Assert.NotNull(SeedPolicy.SampleProblem(false, Seed(("SellerPassword", "xK9#mQ2-real"))));
        Assert.Null(SeedPolicy.SampleProblem(false, Seed(("SellerPassword", "xK9#mQ2-real"), ("BuyerPassword", "yL3$nR7-real"))));
        Assert.Null(SeedPolicy.SampleProblem(true, Seed()));
    }

    [Fact]
    public void The_installer_and_the_example_settings_never_hand_out_a_known_password()
    {
        var dir = AppContext.BaseDirectory; while (dir is not null && !File.Exists(Path.Combine(dir, "OnlineStore.csproj"))) dir = Path.GetDirectoryName(dir);
        var example = File.ReadAllText(Path.Combine(dir!, "deploy", "appsettings.Production.example.json"));
        // the example is a template: starting the site with it unedited must fail, not create a guessable administrator
        var cfg = new ConfigurationBuilder().AddJsonStream(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(example))).Build();
        Assert.NotNull(SeedPolicy.AdminProblem(false, cfg.GetSection("Seed")));
    }

    // ------------------------------------------------------------------ uploads: what the file really is

    private static byte[] Bytes(params int[] b) => b.Select(x => (byte)x).ToArray();

    [Fact]
    public void Real_images_and_pdfs_are_recognised_by_their_first_bytes()
    {
        Assert.True(FileSignature.Matches(".jpg", Bytes(0xFF, 0xD8, 0xFF, 0xE0, 0, 16)));
        Assert.True(FileSignature.Matches(".JPEG", Bytes(0xFF, 0xD8, 0xFF, 0xDB)));
        Assert.True(FileSignature.Matches(".png", Bytes(0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0)));
        Assert.True(FileSignature.Matches(".webp", "RIFF\0\0\0\0WEBPVP8 "u8.ToArray()));
        Assert.True(FileSignature.Matches(".pdf", "%PDF-1.7\n"u8.ToArray()));
    }

    [Theory]
    [InlineData(".jpg", "<html><script>alert(1)</script></html>")]    // a web page renamed to .jpg
    [InlineData(".png", "<svg xmlns='http://www.w3.org/2000/svg' onload='alert(1)'/>")]
    [InlineData(".webp", "MZ\u0090\u0000\u0003 this is a Windows program")]
    [InlineData(".pdf", "<?php system($_GET['c']); ?>")]
    [InlineData(".exe", "MZ")] [InlineData(".svg", "<svg/>")] [InlineData("", "x")]
    public void Anything_else_with_an_image_name_is_refused(string ext, string content) =>
        Assert.False(FileSignature.Matches(ext, System.Text.Encoding.Latin1.GetBytes(content)));

    [Fact]
    public void A_png_named_jpg_and_a_file_that_is_too_short_are_refused()
    {
        Assert.False(FileSignature.Matches(".jpg", Bytes(0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A)));
        Assert.False(FileSignature.Matches(".png", Bytes(0x89, 0x50)));
        Assert.False(FileSignature.Matches(".jpg", []));
    }

    // ------------------------------------------------------------------ search: a long word must not break the database call

    [Fact]
    public void A_very_long_search_word_is_cut_so_it_can_never_overflow_a_database_column()
    {
        var words = OnlineStore.Services.SearchService.Words(new string('a', 5000) + " coffee " + new string('b', 300));
        Assert.All(words, w => Assert.True(w.Length <= OnlineStore.Services.SearchService.MaxWordLength));
        Assert.Contains("coffee", words);
        Assert.Equal(3, words.Count);
    }

    [Fact]
    public void Many_words_are_limited_too()
    {
        var words = OnlineStore.Services.SearchService.Words(string.Join(' ', Enumerable.Range(0, 3000).Select(i => "w" + i)));
        Assert.True(words.Count <= 10);
    }
}
