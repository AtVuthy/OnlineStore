using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Controllers;

public class PushKeysRequest { public string? P256dh { get; set; } public string? Auth { get; set; } }
public class PushSubscribeRequest { public string? Endpoint { get; set; } public PushKeysRequest? Keys { get; set; } }

/// <summary>"Notifications on this device": the browser's push subscription is sent here (see wwwroot/js/push.js) and kept for the signed-in person.</summary>
[EnableRateLimiting(RequestLimits.Forms)]
public class PushController(PushDeviceService devices, IVapidKeys vapid, IPushNotifier push, IOptions<PushSettings> options, UserManager<ApplicationUser> userManager,
    IStringLocalizer<SharedResource> L) : Controller
{
    /// <summary>Whether notifications are on, and the shop's PUBLIC key (the browser needs it to subscribe; it is meant to be public).</summary>
    [HttpGet("/push/config"), AllowAnonymous]
    public IActionResult Config()
    {
        Response.Headers.CacheControl = "no-store";
        return options.Value.Enabled ? Json(new { enabled = true, publicKey = vapid.Get().PublicKey }) : Json(new { enabled = false });
    }

    [HttpPost("/push/subscribe"), Authorize]
    public async Task<IActionResult> Subscribe([FromBody] PushSubscribeRequest request)
    {
        var result = await devices.SubscribeAsync(userManager.GetUserId(User)!, request?.Endpoint, request?.Keys?.P256dh, request?.Keys?.Auth, Request.Headers.UserAgent.ToString());
        if (!result.Succeeded) return BadRequest(new { error = result.Error });
        return Json(new { ok = true, devices = await devices.CountAsync(userManager.GetUserId(User)!) });
    }

    [HttpPost("/push/unsubscribe"), Authorize]
    public async Task<IActionResult> Unsubscribe([FromBody] PushSubscribeRequest request)
    {
        var removed = await devices.UnsubscribeAsync(userManager.GetUserId(User)!, request?.Endpoint);
        return Json(new { ok = true, removed });
    }

    /// <summary>Sends a test notification to all the person's devices, so they can see that it works.</summary>
    [HttpPost("/push/test"), Authorize]
    public async Task<IActionResult> Test()
    {
        var id = userManager.GetUserId(User)!;
        var count = await devices.CountAsync(id);
        if (count > 0)
            push.Notify(new PushNotice(id, L["Notifications are on"], L["This is a test. You will get order updates, messages and delivery news here."], "/", "test", TimeToLiveMinutes: 10));
        return Json(new { ok = true, devices = count });
    }
}
