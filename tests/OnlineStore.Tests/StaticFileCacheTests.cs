using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Hosting;
using OnlineStore.Helpers;

namespace OnlineStore.Tests;

/// <summary>How long browsers may keep the files in wwwroot.</summary>
public class StaticFileCacheTests
{
    [Theory]
    [InlineData("/js/site.js", true, "public, max-age=31536000, immutable")]       // ?v=hash: changes with the file, keep for a year
    [InlineData("/css/site.css", true, "public, max-age=31536000, immutable")]
    [InlineData("/js/site.js", false, "no-cache")]                                  // no version in the address: ask before using the copy
    [InlineData("/css/site.css", false, "no-cache")]
    [InlineData("/sw.js", false, "no-cache")]                                       // a new service worker must reach the phones
    [InlineData("/sw.js", true, "no-cache")]
    [InlineData("/offline.html", false, "no-cache")]
    [InlineData("/lib/jquery/dist/jquery.min.js", false, "public, max-age=604800")]
    [InlineData("/uploads/products/3f2a.jpg", false, "public, max-age=2592000")]
    [InlineData("/img/icon-192.png", false, "public, max-age=86400")]
    [InlineData("/favicon.ico", false, "public, max-age=86400")]
    [InlineData("/guides/buyer-en.mp4", false, "public, max-age=3600")]
    [InlineData("/JS/Site.js", true, "public, max-age=31536000, immutable")]       // letter case does not matter
    public void Each_kind_of_file_gets_a_time_that_fits(string path, bool versioned, string expected) =>
        Assert.Equal(expected, StaticFileCache.For(path, versioned));

    [Fact]
    public void Files_outside_the_known_folders_are_left_alone() => Assert.Null(StaticFileCache.For("/robots-old.txt", false));

    [Fact]
    public void A_version_in_the_address_does_not_make_a_guide_video_or_a_photo_permanent()
    {
        // only our own css / js / lib files change their ?v= when they change
        Assert.Equal("public, max-age=3600", StaticFileCache.For("/guides/buyer-en.mp4", true));
        Assert.Equal("public, max-age=2592000", StaticFileCache.For("/uploads/products/a.jpg", true));
    }

    [Fact]
    public async Task In_a_real_pipeline_the_header_is_sent_with_the_file()
    {
        var root = Path.Combine(Path.GetTempPath(), "os-www-" + Guid.NewGuid().ToString("N"));
        foreach (var f in new[] { "js/site.js", "sw.js", "uploads/products/a.jpg", "other/readme.txt" })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(root, f))!);
            File.WriteAllText(Path.Combine(root, f), "x");
        }
        try
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { WebRootPath = root });
            builder.WebHost.UseTestServer();
            await using var app = builder.Build();
            app.UseStaticFiles(new StaticFileOptions { OnPrepareResponse = StaticFileCache.Apply, ServeUnknownFileTypes = true });
            await app.StartAsync();
            var client = app.GetTestClient();

            async Task<string?> CacheControl(string url) { var r = await client.GetAsync(url); Assert.True(r.IsSuccessStatusCode, url); return r.Headers.CacheControl?.ToString(); }
            Assert.Equal("public, max-age=31536000, immutable", await CacheControl("/js/site.js?v=AbCdEf"));
            Assert.Equal("no-cache", await CacheControl("/js/site.js"));
            Assert.Equal("no-cache", await CacheControl("/sw.js"));
            Assert.Equal("public, max-age=2592000", await CacheControl("/uploads/products/a.jpg"));
            Assert.Null(await CacheControl("/other/readme.txt"));
        }
        finally { Directory.Delete(root, true); }
    }
}
