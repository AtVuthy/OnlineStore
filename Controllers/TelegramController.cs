using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Controllers;

/// <summary>Called by Telegram when someone writes to the bot (webhook mode).</summary>
[ApiController, AllowAnonymous, IgnoreAntiforgeryToken, Route("telegram")]
public class TelegramWebhookController(TelegramLinkService link, IOptions<TelegramSettings> options) : ControllerBase
{
    [HttpPost("webhook")]
    public async Task<IActionResult> Webhook()
    {
        var s = options.Value;
        var sent = Request.Headers["X-Telegram-Bot-Api-Secret-Token"].ToString();
        if (!s.Enabled || string.IsNullOrEmpty(s.WebhookSecret)
            || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(sent), Encoding.UTF8.GetBytes(s.WebhookSecret)))
            return Unauthorized();
        using var reader = new StreamReader(Request.Body);
        JsonNode? update;
        try { update = JsonNode.Parse(await reader.ReadToEndAsync()); } catch (System.Text.Json.JsonException) { return BadRequest(); }
        await link.HandleUpdateAsync(update);
        return Ok();
    }
}

/// <summary>My Profile → Telegram: connect, test, disconnect.</summary>
[Authorize, Route("Account/Telegram/[action]")]
public class TelegramAccountController(UserManager<ApplicationUser> users, TelegramLinkService link, TelegramQueue queue,
    IOptions<StoreSettings> store, IStringLocalizer<SharedResource> L) : Controller
{
    [HttpPost]
    public async Task<IActionResult> Connect()
    {
        if (!link.Settings.Enabled) return NotFound();
        var user = await users.GetUserAsync(User);
        if (user is null) return Challenge();
        var url = await link.NewLinkAsync(user);
        TempData["TelegramLink"] = url;
        return Redirect(Url.Action("Profile", "Account") + "#telegram");
    }

    [HttpGet]
    public async Task<IActionResult> Status()
    {
        var user = await users.GetUserAsync(User);
        return Json(new { connected = user?.TelegramChatId is not null });
    }

    [HttpPost]
    public async Task<IActionResult> Test()
    {
        var user = await users.GetUserAsync(User);
        if (user?.TelegramChatId is not { } chat) return RedirectToAction("Profile", "Account");
        queue.Enqueue(new TelegramMessage(chat, TelegramLinkService.Esc(L["👋 Test message from {0}. Notifications work!", store.Value.StoreName])));
        TempData["Success"] = (string)L["A test message was sent to your Telegram."];
        return Redirect(Url.Action("Profile", "Account") + "#telegram");
    }

    [HttpPost]
    public async Task<IActionResult> Disconnect()
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return Challenge();
        await link.DisconnectAsync(user);
        TempData["Success"] = (string)L["Telegram notifications are off."];
        return Redirect(Url.Action("Profile", "Account") + "#telegram");
    }

    /// <summary>Development only (BotToken "Simulator"): acts as if the user pressed Start in Telegram.</summary>
    [HttpPost]
    public async Task<IActionResult> SimulateStart()
    {
        if (!link.Settings.IsSimulator) return NotFound();
        var user = await users.GetUserAsync(User);
        if (user?.TelegramLinkCode is not { } code) return RedirectToAction("Profile", "Account");
        long chatId = 100000 + Math.Abs(user.Id.GetHashCode() % 900000);
        var update = new JsonObject { ["update_id"] = 1, ["message"] = new JsonObject { ["chat"] = new JsonObject { ["id"] = chatId, ["type"] = "private" }, ["text"] = "/start " + code } };
        await link.HandleUpdateAsync(update);
        return Redirect(Url.Action("Profile", "Account") + "#telegram");
    }
}
