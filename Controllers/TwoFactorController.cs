using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Models.ViewModels;
using OnlineStore.Services;
using QRCoder;

namespace OnlineStore.Controllers;

/// <summary>
/// Two-step login with an authenticator app (Google Authenticator, Microsoft Authenticator, Authy …)
/// plus 10 single-use recovery codes for a lost phone.
/// </summary>
[Route("Account/TwoFactor/[action]")]
public class TwoFactorController(
    UserManager<ApplicationUser> userManager,
    SignInManager<ApplicationUser> signInManager,
    INotifier notifier,
    IOptions<AccountSettings> account,
    IOptions<StoreSettings> store,
    ILogger<TwoFactorController> logger,
    IStringLocalizer<SharedResource> L) : Controller
{
    private const int RecoveryCodeCount = 10;

    /// <summary>App codes: digits only ("123 456" and "123-456" work too).</summary>
    private static string Clean(string code) => code.Replace(" ", "").Replace("-", "").Trim();

    /// <summary>Recovery codes look like "ABCDE-12345": keep the dash, ignore spaces and letter case.</summary>
    private static string CleanRecovery(string code) => code.Replace(" ", "").Trim().ToUpperInvariant();

    // ---------- Managing it (signed in) ----------

    [HttpGet, Authorize]
    public async Task<IActionResult> Index()
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null) return Challenge();
        if (!user.TwoFactorEnabled) return RedirectToAction(nameof(Setup));
        ViewData["CodesLeft"] = await userManager.CountRecoveryCodesAsync(user);
        ViewData["Required"] = account.Value.TwoFactorRequiredFor(User);
        ViewData["RememberedDevice"] = await signInManager.IsTwoFactorClientRememberedAsync(user);
        return View();
    }

    [HttpGet, Authorize]
    public async Task<IActionResult> Setup(bool required = false, string? returnUrl = null)
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null) return Challenge();
        if (user.TwoFactorEnabled) return RedirectToAction(nameof(Index));
        ViewData["Required"] = required || account.Value.TwoFactorRequiredFor(User);
        ViewData["ReturnUrl"] = returnUrl;
        return View(await SetupModelAsync(user));
    }

    [HttpPost, Authorize, ValidateAntiForgeryToken]
    public async Task<IActionResult> Setup(TwoFactorSetupViewModel model, string? returnUrl = null)
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null) return Challenge();
        if (user.TwoFactorEnabled) return RedirectToAction(nameof(Index));
        ViewData["Required"] = account.Value.TwoFactorRequiredFor(User);
        ViewData["ReturnUrl"] = returnUrl;
        if (ModelState.IsValid && !await userManager.VerifyTwoFactorTokenAsync(user, userManager.Options.Tokens.AuthenticatorTokenProvider, Clean(model.Code)))
            ModelState.AddModelError(string.Empty, L["That code is not right. Check that the time on your phone is correct and type the newest code."]);
        if (!ModelState.IsValid)
        {
            var fresh = await SetupModelAsync(user);
            model.SharedKey = fresh.SharedKey; model.QrCode = fresh.QrCode; model.Code = "";
            return View(model);
        }

        await userManager.SetTwoFactorEnabledAsync(user, true);
        var codes = await userManager.GenerateNewTwoFactorRecoveryCodesAsync(user, RecoveryCodeCount) ?? [];
        await signInManager.RefreshSignInAsync(user);   // adds the two-step claim, so Admin/Seller pages open
        await notifier.SecurityNoticeAsync(user.Id, SecurityEvent.TwoFactorOn);
        logger.LogInformation("User {UserId} turned on two-step login", user.Id);
        TempData["RecoveryCodes"] = string.Join(' ', codes);
        TempData["Success"] = (string)L["Two-step login is on. Keep your recovery codes somewhere safe."];
        return RedirectToAction(nameof(RecoveryCodes), new { returnUrl });
    }

    [HttpGet, Authorize]
    public IActionResult RecoveryCodes(string? returnUrl = null)
    {
        if (TempData["RecoveryCodes"] is not string codes) return RedirectToAction(nameof(Index));
        ViewData["ReturnUrl"] = returnUrl is not null && Url.IsLocalUrl(returnUrl) ? returnUrl : null;
        return View(codes.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    [HttpPost, Authorize, ValidateAntiForgeryToken]
    public async Task<IActionResult> NewRecoveryCodes()
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null) return Challenge();
        if (!user.TwoFactorEnabled) return RedirectToAction(nameof(Setup));
        var codes = await userManager.GenerateNewTwoFactorRecoveryCodesAsync(user, RecoveryCodeCount) ?? [];
        TempData["RecoveryCodes"] = string.Join(' ', codes);
        TempData["Success"] = (string)L["New recovery codes made. The old ones no longer work."];
        return RedirectToAction(nameof(RecoveryCodes));
    }

    /// <summary>New phone: forget the old app key and scan a new QR code.</summary>
    [HttpPost, Authorize, ValidateAntiForgeryToken]
    public async Task<IActionResult> Reset()
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null) return Challenge();
        await userManager.SetTwoFactorEnabledAsync(user, false);
        await userManager.ResetAuthenticatorKeyAsync(user);
        await signInManager.RefreshSignInAsync(user);
        logger.LogInformation("User {UserId} reset their authenticator app", user.Id);
        TempData["Info"] = (string)L["Scan the new QR code with your app. Until you finish, two-step login is off."];
        return RedirectToAction(nameof(Setup));
    }

    [HttpPost, Authorize, ValidateAntiForgeryToken]
    public async Task<IActionResult> Disable()
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null) return Challenge();
        if (account.Value.TwoFactorRequiredFor(User))
        {
            TempData["Error"] = (string)L["Your account must use two-step login, so it cannot be turned off. To use a new phone, choose \"Set up on a new phone\"."];
            return RedirectToAction(nameof(Index));
        }
        await userManager.SetTwoFactorEnabledAsync(user, false);
        await userManager.ResetAuthenticatorKeyAsync(user);
        await signInManager.ForgetTwoFactorClientAsync();
        await signInManager.RefreshSignInAsync(user);
        await notifier.SecurityNoticeAsync(user.Id, SecurityEvent.TwoFactorOff);
        logger.LogInformation("User {UserId} turned off two-step login", user.Id);
        TempData["Success"] = (string)L["Two-step login is off."];
        return RedirectToAction("Profile", "Account");
    }

    [HttpPost, Authorize, ValidateAntiForgeryToken]
    public async Task<IActionResult> ForgetDevice()
    {
        await signInManager.ForgetTwoFactorClientAsync();
        TempData["Success"] = (string)L["This device will ask for a code again next time."];
        return RedirectToAction(nameof(Index));
    }

    // ---------- Logging in (after the password or Google/Facebook) ----------

    [HttpGet, AllowAnonymous]
    public async Task<IActionResult> Login(string? returnUrl = null, bool rememberMe = false)
    {
        if (await signInManager.GetTwoFactorAuthenticationUserAsync() is null) return RedirectToAction("Login", "Account", new { returnUrl });
        ViewData["ReturnUrl"] = returnUrl;
        return View(new TwoFactorLoginViewModel { RememberMe = rememberMe });
    }

    [HttpPost, AllowAnonymous, ValidateAntiForgeryToken, Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(OnlineStore.Services.RequestLimits.Login)]
    public async Task<IActionResult> Login(TwoFactorLoginViewModel model, string? returnUrl = null)
    {
        ViewData["ReturnUrl"] = returnUrl;
        var user = await signInManager.GetTwoFactorAuthenticationUserAsync();
        if (user is null)
        {
            TempData["Error"] = (string)L["Please log in again."];
            return RedirectToAction("Login", "Account", new { returnUrl });
        }
        if (!ModelState.IsValid) return View(model);
        var result = await signInManager.TwoFactorAuthenticatorSignInAsync(Clean(model.Code), model.RememberMe, model.RememberDevice);
        if (result.Succeeded) return await AccountController.AfterLoginAsync(this, userManager, user, returnUrl);
        if (result.IsLockedOut)
        {
            TempData["Error"] = (string)L["This account is locked. Please try again later or contact support."];
            return RedirectToAction("Login", "Account");
        }
        logger.LogWarning("Wrong two-step code for user {UserId}", user.Id);
        ModelState.AddModelError(string.Empty, L["That code is not right. Check that the time on your phone is correct and type the newest code."]);
        model.Code = "";
        return View(model);
    }

    [HttpGet, AllowAnonymous]
    public async Task<IActionResult> Recovery(string? returnUrl = null)
    {
        if (await signInManager.GetTwoFactorAuthenticationUserAsync() is null) return RedirectToAction("Login", "Account", new { returnUrl });
        ViewData["ReturnUrl"] = returnUrl;
        return View(new RecoveryCodeLoginViewModel());
    }

    [HttpPost, AllowAnonymous, ValidateAntiForgeryToken, Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(OnlineStore.Services.RequestLimits.Login)]
    public async Task<IActionResult> Recovery(RecoveryCodeLoginViewModel model, string? returnUrl = null)
    {
        ViewData["ReturnUrl"] = returnUrl;
        var user = await signInManager.GetTwoFactorAuthenticationUserAsync();
        if (user is null)
        {
            TempData["Error"] = (string)L["Please log in again."];
            return RedirectToAction("Login", "Account", new { returnUrl });
        }
        if (!ModelState.IsValid) return View(model);
        var result = await signInManager.TwoFactorRecoveryCodeSignInAsync(CleanRecovery(model.Code));
        if (result.Succeeded)
        {
            var left = await userManager.CountRecoveryCodesAsync(user);
            logger.LogInformation("User {UserId} logged in with a recovery code ({Left} left)", user.Id, left);
            TempData["Info"] = (string)(left <= 3
                ? L["You used a recovery code; {0} left. Make new codes in My Profile → Two-step login.", left]
                : L["You used a recovery code; {0} left.", left]);
            return await AccountController.AfterLoginAsync(this, userManager, user, returnUrl);
        }
        if (result.IsLockedOut)
        {
            TempData["Error"] = (string)L["This account is locked. Please try again later or contact support."];
            return RedirectToAction("Login", "Account");
        }
        await userManager.AccessFailedAsync(user);
        ModelState.AddModelError(string.Empty, L["That recovery code is not right or was already used."]);
        return View(model);
    }

    private async Task<TwoFactorSetupViewModel> SetupModelAsync(ApplicationUser user)
    {
        var key = await userManager.GetAuthenticatorKeyAsync(user);
        if (string.IsNullOrEmpty(key))
        {
            await userManager.ResetAuthenticatorKeyAsync(user);
            key = await userManager.GetAuthenticatorKeyAsync(user);
        }
        var uri = AccountSecurity.AuthenticatorUri(store.Value.StoreName, user.Email ?? user.UserName ?? "", key!);
        using var gen = new QRCodeGenerator();
        using var data = gen.CreateQrCode(uri, QRCodeGenerator.ECCLevel.Q);
        return new TwoFactorSetupViewModel
        {
            SharedKey = AccountSecurity.FormatKey(key!),
            QrCode = "data:image/png;base64," + Convert.ToBase64String(new PngByteQRCode(data).GetGraphic(6))
        };
    }
}
