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
