using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using OnlineStore.Services;

namespace OnlineStore.Controllers;

/// <summary>The web app manifest: lets phones install the shop to the home screen like an app.</summary>
[AllowAnonymous]
public class PwaController(IOptions<StoreSettings> store) : Controller
{
    public static readonly string[] IconFiles = ["/img/icon-192.png", "/img/icon-512.png", "/img/icon-maskable-512.png"];

    /// <summary>
    /// Transparent icons (the logo fills the picture) in the sizes Windows, Android and desktop browsers pick from for the shortcut, the taskbar and the start menu.
    /// The maskable one has a solid background on purpose: phones cut it into a circle or rounded square.
    /// </summary>
    public static readonly (string Src, int Size, string Purpose)[] Icons =
    [
        ("/img/icon-48.png", 48, "any"), ("/img/icon-96.png", 96, "any"), (IconFiles[0], 192, "any"), ("/img/icon-256.png", 256, "any"),
        (IconFiles[1], 512, "any"), (IconFiles[2], 512, "maskable")
    ];

    /// <summary>The short name phones and desktops show under the icon: the whole name if it fits, else the first words that fit in 12 letters.</summary>
    public static string ShortName(string name)
    {
        if (name.Length <= 12) return name;
        var cut = name[..12];
        if (name[12] == ' ') return cut;                    // the cut falls exactly at the end of a word
        var space = cut.LastIndexOf(' ');
        return space >= 3 ? cut[..space] : cut;
    }

    [HttpGet("/manifest.webmanifest")]
    public IActionResult Manifest()
    {
        var name = string.IsNullOrWhiteSpace(store.Value.StoreName) ? "OnlineStore" : store.Value.StoreName.Trim();
        var manifest = new Dictionary<string, object?>
        {
            ["name"] = name,
            ["short_name"] = ShortName(name),
            ["description"] = "Shop from stores across Cambodia. Pay by KHQR, card or cash on delivery.",
            ["start_url"] = "/?source=app",
            ["scope"] = "/",
            ["display"] = "standalone",
            ["background_color"] = "#F2F6EF",
            ["theme_color"] = "#253D30",
            ["icons"] = Icons.Select(i => (object)new Dictionary<string, object?> { ["src"] = i.Src, ["sizes"] = $"{i.Size}x{i.Size}", ["type"] = "image/png", ["purpose"] = i.Purpose }).ToArray()
        };
        Response.Headers.CacheControl = "public, max-age=3600";
        return Content(JsonSerializer.Serialize(manifest), "application/manifest+json", Encoding.UTF8);
    }
}
