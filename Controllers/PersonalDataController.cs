using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Localization;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Controllers;

public class PersonalDataViewModel
{
    public bool HasPassword { get; set; }
    public List<string> Blockers { get; set; } = [];
}

/// <summary>My Profile → "Your data": download a copy of everything the shop keeps about me, or delete my account.</summary>
[Authorize]
public class PersonalDataController(UserManager<ApplicationUser> userManager, SignInManager<ApplicationUser> signInManager, IPersonalDataService personalData,
    IStringLocalizer<SharedResource> L) : Controller
{
    /// <summary>The word to type before an account is deleted. It is the same in every language so that it can be checked simply.</summary>
    public const string ConfirmWord = "DELETE";

    [HttpGet("/my-data")]
    public async Task<IActionResult> Index()
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null) return Challenge();
        return View(new PersonalDataViewModel { HasPassword = await userManager.HasPasswordAsync(user), Blockers = await personalData.BlockersAsync(user.Id) });
    }

    /// <summary>
    /// Taking out data or deleting an account needs the password again: someone who finds a phone that is already logged in must not be able to do it.
    /// Accounts that only use Google or Facebook have no password; they first set one with "Forgot password" (the page tells them).
    /// </summary>
    private async Task<bool> ConfirmedAsync(ApplicationUser user, string? password)
    {
        if (!await userManager.HasPasswordAsync(user)) return false;
        if (string.IsNullOrEmpty(password) || !await userManager.CheckPasswordAsync(user, password))
        {
            await userManager.AccessFailedAsync(user);          // counts towards the lock-out like a wrong log-in password
            return false;
        }
        await userManager.ResetAccessFailedCountAsync(user);
        return true;
    }

    [HttpPost("/my-data/download"), EnableRateLimiting(RequestLimits.Login)]
    public async Task<IActionResult> Download(string? password)
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null) return Challenge();
        if (!await ConfirmedAsync(user, password))
        {
            TempData["Error"] = L["The password is not right."].Value;
            return RedirectToAction(nameof(Index));
        }
        // A temporary file (not memory) because chats with voice messages can make a big ZIP. It is removed when the download ends.
        var file = new FileStream(Path.GetTempFileName(), FileMode.Create, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose | FileOptions.Asynchronous);
        await personalData.WriteExportAsync(user.Id, file);
        file.Position = 0;
        Response.Headers.CacheControl = "no-store";
        return File(file, "application/zip", $"my-data-{DateTime.UtcNow:yyyy-MM-dd}.zip");
    }

    [HttpPost("/my-data/delete"), EnableRateLimiting(RequestLimits.Login)]
    public async Task<IActionResult> Delete(string? password, string? confirmWord, bool understand)
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null) return Challenge();
        if (!understand || !string.Equals(confirmWord?.Trim(), ConfirmWord, StringComparison.OrdinalIgnoreCase))
        {
            TempData["Error"] = L["Please tick the box and type {0} to confirm.", ConfirmWord].Value;
            return RedirectToAction(nameof(Index));
        }
        if (!await ConfirmedAsync(user, password))
        {
            TempData["Error"] = L["The password is not right."].Value;
            return RedirectToAction(nameof(Index));
        }
        var result = await personalData.DeleteAsync(user.Id, "self");
        if (!result.Succeeded)
        {
            TempData["Error"] = result.Error;
            return RedirectToAction(nameof(Index));
        }
        await signInManager.SignOutAsync();
        return RedirectToAction(nameof(Deleted));
    }

    [HttpGet("/my-data/deleted"), AllowAnonymous]
    public IActionResult Deleted() => View();
}
