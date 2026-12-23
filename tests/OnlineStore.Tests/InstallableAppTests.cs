using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using OnlineStore.Controllers;
using OnlineStore.Services;

namespace OnlineStore.Tests;

/// <summary>The web app manifest, its icons and the service worker files.</summary>
public class InstallableAppTests
{
    private static string WwwRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "OnlineStore.csproj"))) dir = dir.Parent;
        return Path.Combine(dir?.FullName ?? throw new InvalidOperationException("OnlineStore.csproj not found"), "wwwroot");
    }

    private static JsonElement Manifest(string storeName)
    {
        var result = (ContentResult)new PwaController(Options.Create(new StoreSettings { StoreName = storeName })) { ControllerContext = new ControllerContext { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext() } }.Manifest();
        Assert.Equal("application/manifest+json", result.ContentType!.Split(';')[0]);
        return JsonDocument.Parse(result.Content!).RootElement.Clone();
    }

    [Fact]
    public void Manifest_uses_the_store_name_and_can_be_installed()
    {
        var m = Manifest("Khmer Market Place");
        Assert.Equal("Khmer Market Place", m.GetProperty("name").GetString());
        Assert.Equal("Khmer Market", m.GetProperty("short_name").GetString());   // home-screen labels are short
        Assert.Equal("standalone", m.GetProperty("display").GetString());
        Assert.Equal("/", m.GetProperty("scope").GetString());
        Assert.StartsWith("/", m.GetProperty("start_url").GetString());
    }

    [Fact]
    public void Manifest_falls_back_to_a_name_when_the_store_name_is_empty() =>
        Assert.Equal("OnlineStore", Manifest("  ").GetProperty("name").GetString());

    [Theory]
    [InlineData("DailyGo Cambodia", "DailyGo")]                 // too long: only the whole words that fit
    [InlineData("OnlineStore", "OnlineStore")]                   // fits as it is
    [InlineData("Green Market", "Green Market")]                 // exactly 12
    [InlineData("Khmer Market Cambodia", "Khmer Market")]        // the cut falls exactly at the end of a word
    [InlineData("Supercalifragilistic", "Supercalifra")]         // one long word: cut
    [InlineData("A Verylongwordhere", "A Verylongwo")]           // a space too early is not worth cutting at
    public void The_short_name_is_whole_words_when_it_has_to_be_cut(string name, string expected) =>
        Assert.Equal(expected, OnlineStore.Controllers.PwaController.ShortName(name));

    [Fact]
    public void The_desktop_icons_are_transparent_and_the_logo_fills_them_but_the_maskable_one_has_a_solid_background()
    {
        // PNG colour type 6 = RGBA (has transparency), 2 = RGB (solid).
        byte ColourType(string src) => File.ReadAllBytes(Path.Combine(WwwRoot(), src.TrimStart('/')))[25];
        foreach (var (src, _, purpose) in OnlineStore.Controllers.PwaController.Icons)
            Assert.Equal(purpose == "maskable" ? (byte)2 : (byte)6, ColourType(src));
        var sizes = OnlineStore.Controllers.PwaController.Icons.Select(i => i.Size).ToHashSet();
        Assert.Superset(new HashSet<int> { 48, 96, 192, 256, 512 }, sizes);   // the sizes Windows and desktop browsers choose from
    }

    [Fact]
    public void Every_icon_in_the_manifest_exists_with_the_size_it_claims()
    {
        foreach (var icon in Manifest("S").GetProperty("icons").EnumerateArray())
        {
            var file = Path.Combine(WwwRoot(), icon.GetProperty("src").GetString()!.TrimStart('/'));
            Assert.True(File.Exists(file), file);
            var bytes = File.ReadAllBytes(file);
            Assert.Equal(0x89, bytes[0]);                                     // PNG signature
            var width = (bytes[16] << 24) | (bytes[17] << 16) | (bytes[18] << 8) | bytes[19];
            var height = (bytes[20] << 24) | (bytes[21] << 16) | (bytes[22] << 8) | bytes[23];
            Assert.Equal($"{width}x{height}", icon.GetProperty("sizes").GetString());
        }
        Assert.Contains(Manifest("S").GetProperty("icons").EnumerateArray(), i => i.GetProperty("purpose").GetString() == "maskable");
    }

    [Fact]
    public void The_service_worker_never_stores_pages_and_the_offline_page_it_shows_exists()
    {
        var sw = File.ReadAllText(Path.Combine(WwwRoot(), "sw.js"));
        Assert.Contains("'/offline.html'", sw);
        Assert.True(File.Exists(Path.Combine(WwwRoot(), "offline.html")));
        Assert.True(File.Exists(Path.Combine(WwwRoot(), "img", "apple-touch-icon.png")));
        Assert.Contains("request.method !== 'GET'", sw);                      // forms and payments are never touched
        Assert.Contains("request.mode === 'navigate'", sw);
        // pages are answered from the network only: no cache.put / cache.add on the navigation branch
        var navigation = sw[sw.IndexOf("request.mode === 'navigate'", StringComparison.Ordinal)..];
        navigation = navigation[..navigation.IndexOf("return;", StringComparison.Ordinal)];
        Assert.DoesNotContain("put(", navigation);
    }
}
