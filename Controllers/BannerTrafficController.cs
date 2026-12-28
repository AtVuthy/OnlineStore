using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using OnlineStore.Services;

namespace OnlineStore.Controllers;

/// <summary>Counts how often home page banners are seen and clicked (Admin → Banner results, Seller → Promote my products).</summary>
public class BannerTrafficController(IBannerStatsService stats) : Controller
{
    /// <summary>The page says "a visitor saw this banner" once per visit (a tiny background request, no cookie, no personal data).</summary>
    [HttpPost("/b/view"), IgnoreAntiforgeryToken, EnableRateLimiting(RequestLimits.Banners)]
    public async Task<IActionResult> View(int bannerId)
    {
        if (!BannerStatsService.IsBot(Request.Headers.UserAgent)) await stats.RecordViewAsync(bannerId);
        return NoContent();
    }

    /// <summary>Every banner link goes through here: count the click, then open the product or page.</summary>
    [HttpGet("/b/go/{bannerId:int}/{imageId:int?}")]
    public async Task<IActionResult> Go(int bannerId, int imageId = 0)
    {
        string? target;
        if (BannerStatsService.IsBot(Request.Headers.UserAgent)) target = await stats.TargetAsync(bannerId, imageId);
        else target = await stats.ClickAsync(bannerId, imageId);
        if (target is null) return LocalRedirect("/");
        return target.StartsWith('/') ? LocalRedirect(target) : Redirect(target);
    }
}
