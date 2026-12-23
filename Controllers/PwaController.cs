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

    [HttpGet("/manifest.webmanifest")]
    public IActionResult Manifest()
    {
        var name = string.IsNullOrWhiteSpace(store.Value.StoreName) ? "OnlineStore" : store.Value.StoreName.Trim();
        var manifest = new Dictionary<string, object?>
        {
            ["name"] = name,
            ["short_name"] = name.Length <= 12 ? name : name[..12],
            ["description"] = "Shop from stores across Cambodia. Pay by KHQR, card or cash on delivery.",
            ["start_url"] = "/?source=app",
            ["scope"] = "/",
            ["display"] = "standalone",
            ["background_color"] = "#F2F6EF",
            ["theme_color"] = "#253D30",
            ["icons"] = new object[]
            {
                new Dictionary<string, object?> { ["src"] = IconFiles[0], ["sizes"] = "192x192", ["type"] = "image/png", ["purpose"] = "any" },
                new Dictionary<string, object?> { ["src"] = IconFiles[1], ["sizes"] = "512x512", ["type"] = "image/png", ["purpose"] = "any" },
                new Dictionary<string, object?> { ["src"] = IconFiles[2], ["sizes"] = "512x512", ["type"] = "image/png", ["purpose"] = "maskable" }
            }
        };
        Response.Headers.CacheControl = "public, max-age=3600";
        return Content(JsonSerializer.Serialize(manifest), "application/manifest+json", Encoding.UTF8);
    }
}
