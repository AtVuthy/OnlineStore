using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Controllers;

public class GuideWatchViewModel
{
    public string Role { get; set; } = "";
    public string VideoUrl { get; set; } = "";
    public bool Required { get; set; }
    public bool AlreadyWatched { get; set; }
    public string? ReturnUrl { get; set; }
    public string Token { get; set; } = "";
}

/// <summary>Guide videos: the page every seller and driver watches before working (and buyers when required).</summary>
public class GuideController(IGuideService guides, UserManager<ApplicationUser> userManager, IDataProtectionProvider protection,
    IStringLocalizer<SharedResource> L) : Controller
{
    private IDataProtector Protector => protection.CreateProtector("Guide.Watch.v1");

    /// <summary>Help → Guide videos: the guides for the user's roles (the buyer guide for visitors).</summary>
    public async Task<IActionResult> Index()
    {
        var list = new List<(string Role, string Url, GuideStatus? Status)>();
        var user = await userManager.GetUserAsync(User);
        foreach (var role in GuideService.GuideRoles)
        {
            var mine = user is null ? role == Roles.Buyer : User.IsInRole(role) || User.IsInRole(Roles.Admin);
            if (!mine) continue;
            list.Add((role, guides.VideoUrl(role), user is null ? null : await guides.StatusForAsync(user, role)));
        }
        return View(list);
    }

    [Authorize]
    public async Task<IActionResult> Watch(string role, string? returnUrl)
    {
        if (!GuideService.IsGuideRole(role) || !(User.IsInRole(role) || User.IsInRole(Roles.Admin))) return NotFound();
        var user = await userManager.GetUserAsync(User);
        if (user is null) return Challenge();
        var status = await guides.StatusForAsync(user, role);
        return View(new GuideWatchViewModel
        {
            Role = role, VideoUrl = guides.VideoUrl(role), Required = status.Required, AlreadyWatched = status.Watched,
            ReturnUrl = returnUrl is not null && Url.IsLocalUrl(returnUrl) ? returnUrl : null,
            Token = Protector.Protect($"{user.Id}|{role}|{DateTime.UtcNow.Ticks}")
        });
    }

    /// <summary>
    /// Called by the page when the video has played to the end. The token says when the page was opened, so
    /// the time since then must be at least about the video's length (seeking ahead is blocked in the page too).
    /// </summary>
    [Authorize, HttpPost]
    public async Task<IActionResult> Done(string role, string token, double duration, string? returnUrl)
    {
        var userId = userManager.GetUserId(User)!;
        string[] parts;
        try { parts = Protector.Unprotect(token).Split('|'); }
        catch (System.Security.Cryptography.CryptographicException) { return BadRequest(); }
        if (parts.Length != 3 || parts[0] != userId || parts[1] != role || !long.TryParse(parts[2], out var ticks)) return BadRequest();

        var elapsed = (DateTime.UtcNow - new DateTime(ticks, DateTimeKind.Utc)).TotalSeconds;
        var needed = Math.Clamp(duration, 0, 3600) * 0.9 - 3;
        if (duration < 1 || elapsed < needed)
        {
            TempData["Error"] = L["Please watch the whole video."].Value;
            return RedirectToAction(nameof(Watch), new { role, returnUrl });
        }
        await guides.MarkWatchedAsync(userId, role);
        TempData["Success"] = L["Thank you for watching the guide. You can start now."].Value;
        if (returnUrl is not null && Url.IsLocalUrl(returnUrl)) return LocalRedirect(returnUrl);
        return role switch
        {
            Roles.Seller => RedirectToAction("Index", "Dashboard", new { area = "Seller" }),
            Roles.Driver => RedirectToAction("Index", "Jobs", new { area = "Driver" }),
            _ => RedirectToAction("Index", "Home")
        };
    }
}
