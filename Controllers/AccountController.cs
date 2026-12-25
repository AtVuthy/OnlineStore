using Microsoft.EntityFrameworkCore;
using OnlineStore.Helpers;
using Microsoft.Extensions.Caching.Memory;
using OnlineStore.Localization;
using Microsoft.Extensions.Localization;
using Microsoft.AspNetCore.Authentication;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using OnlineStore.Models;
using OnlineStore.Models.ViewModels;
using OnlineStore.Services;

namespace OnlineStore.Controllers;

public class AccountController(
    UserManager<ApplicationUser> userManager,
    SignInManager<ApplicationUser> signInManager,
    OnlineStore.Services.IDriverDocuments driverDocuments,
    OnlineStore.Services.INotifier notifier,
    Microsoft.Extensions.Caching.Memory.IMemoryCache cache,
    Microsoft.Extensions.Options.IOptions<OnlineStore.Services.AccountSettings> accountOptions,
    Microsoft.Extensions.Options.IOptions<OnlineStore.Services.EmailSettings> emailOptions,
    ILogger<AccountController> logger, IStringLocalizer<SharedResource> L) : Controller
{
    [HttpGet, AllowAnonymous]
    public IActionResult Register(string? returnUrl = null, bool seller = false, bool driver = false, [FromQuery(Name = "ref")] string? invite = null)
    {
        if (User.Identity?.IsAuthenticated == true) return RedirectToAction("Index", "Home");
        ViewData["ReturnUrl"] = returnUrl;
        // Invite link from a friend: remember the code for 30 days (also if they sign up with Google/Facebook or come back later).
        if (!string.IsNullOrWhiteSpace(invite) && invite.Length <= 12 && invite.All(char.IsLetterOrDigit))
            Response.Cookies.Append(InviteCookie, invite.ToUpperInvariant(), new CookieOptions { MaxAge = TimeSpan.FromDays(30), HttpOnly = true, IsEssential = true, SameSite = SameSiteMode.Lax, Secure = Request.IsHttps });
        ViewData["Invited"] = !string.IsNullOrWhiteSpace(invite) || Request.Cookies.ContainsKey(InviteCookie);
        return View(new RegisterViewModel { AccountType = driver ? "driver" : seller ? "seller" : "buyer" });
    }

    internal const string InviteCookie = "os_invite";

    private ICaptcha Captcha => HttpContext.RequestServices.GetRequiredService<ICaptcha>();
    private void AddCaptchaError() => ModelState.AddModelError(TurnstileCaptcha.FormField, L["Please confirm that you are not a robot."]);

    /// <summary>A new buyer, seller or driver who came through an invite link is linked to who invited them (bonus after the first order / sale / delivery).</summary>
    private async Task UseInviteAsync(ApplicationUser user)
    {
        if (!Request.Cookies.TryGetValue(InviteCookie, out var code)) return;
        try { await HttpContext.RequestServices.GetRequiredService<ILoyaltyService>().AttachReferrerAsync(user, code); }
        catch (Exception ex) { logger.LogWarning(ex, "Could not link the invite"); }
        Response.Cookies.Delete(InviteCookie);
    }

    [HttpPost, AllowAnonymous, Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(RequestLimits.Register)]
    public async Task<IActionResult> Register(RegisterViewModel model, string? returnUrl = null)
    {
        ViewData["Invited"] = Request.Cookies.ContainsKey(InviteCookie);
        ViewData["ReturnUrl"] = returnUrl;
        if (!await Captcha.VerifyAsync(HttpContext)) AddCaptchaError();
        if (model.AccountType is not ("buyer" or "seller" or "driver")) model.AccountType = "buyer";
        if (model.RegisterAsSeller && string.IsNullOrWhiteSpace(model.StoreName))
            ModelState.AddModelError(nameof(model.StoreName), L["Please enter a store name."]);
        var driverProvinces = (model.DriverProvinces ?? []).Where(Provinces.IsValid).Distinct().ToList();
        if (model.RegisterAsDriver)
        {
            if (string.IsNullOrWhiteSpace(model.PhoneNumber)) ModelState.AddModelError(nameof(model.PhoneNumber), L["Drivers need a phone number so buyers and sellers can call them."]);
            if (model.VehicleType is null) ModelState.AddModelError(nameof(model.VehicleType), L["Please choose your vehicle."]);
            if (string.IsNullOrWhiteSpace(model.VehiclePlate)) ModelState.AddModelError(nameof(model.VehiclePlate), L["Please enter your plate number."]);
            if (driverProvinces.Count == 0) ModelState.AddModelError(nameof(model.DriverProvinces), L["Please choose at least one province where you deliver."]);
            if (model.DriverDocument is null) ModelState.AddModelError(nameof(model.DriverDocument), L["Please upload a photo of your ID card or driving licence."]);
        }
        if (!ModelState.IsValid) return View(model);

        string? document = null;
        if (model.RegisterAsDriver)
        {
            var (name, error) = await driverDocuments.SaveAsync(model.DriverDocument!);
            if (error is not null) { ModelState.AddModelError(nameof(model.DriverDocument), error); return View(model); }
            document = name;
        }

        var user = new ApplicationUser
        {
            TermsAcceptedAtUtc = DateTime.UtcNow, TermsVersion = Legal.Version,
            UserName = model.Email.Trim(),
            Email = model.Email.Trim(),
            FullName = model.FullName.Trim(),
            PreferredLanguage = Languages.All.Select(l => l.Culture).FirstOrDefault(c => c == System.Globalization.CultureInfo.CurrentUICulture.Name) ?? Languages.Default,
            PhoneNumber = model.PhoneNumber,
            Province = Provinces.IsValid(model.Province) ? model.Province : null,
            StoreName = model.RegisterAsSeller ? model.StoreName!.Trim() : null,
            StoreDescription = model.RegisterAsSeller ? model.StoreDescription?.Trim() : null,
            SellerStatus = model.RegisterAsSeller ? SellerStatus.Pending : SellerStatus.None,
            DriverStatus = model.RegisterAsDriver ? DriverStatus.Pending : DriverStatus.None,
            VehicleType = model.RegisterAsDriver ? model.VehicleType : null,
            VehiclePlate = model.RegisterAsDriver ? model.VehiclePlate!.Trim().ToUpperInvariant() : null,
            DriverProvinces = model.RegisterAsDriver ? string.Join(';', driverProvinces) : null,
            DriverDocument = document,
            // Without e-mail sending nothing can be confirmed; mark the address as accepted so these accounts
            // are not locked out later when SMTP is set up.
            EmailConfirmed = !ConfirmationActive
        };
        var result = await userManager.CreateAsync(user, model.Password);
        if (!result.Succeeded)
        {
            foreach (var e in result.Errors) ModelState.AddModelError(string.Empty, e.Description);
            return View(model);
        }

        await userManager.AddToRoleAsync(user, model.AccountType switch { "seller" => Roles.Seller, "driver" => Roles.Driver, _ => Roles.Buyer });
        await UseInviteAsync(user);   // buyers, sellers and drivers can all join through an invite link
        logger.LogInformation("New {Role} registered: {Email}", model.AccountType, user.Email);
        if (ConfirmationActive)
        {
            await SendConfirmationAsync(user);
            return RedirectToAction(nameof(CheckEmail), new { email = user.Email });
        }
        await signInManager.SignInAsync(user, isPersistent: false);

        if (model.RegisterAsDriver)
        {
            TempData["Info"] = (string)L["Welcome, {0}! Your driver account is awaiting approval. We will e-mail you when you can start taking deliveries.", user.FullName];
            return RedirectToAction("Index", "Jobs", new { area = "Driver" });
        }

        if (model.RegisterAsSeller)
        {
            TempData["Info"] = (string)L["Welcome, {0}! Your store \"{1}\" is awaiting approval. You can add products now; they go live once an admin approves your store.", user.FullName, user.StoreName ?? ""];
            return RedirectToAction("Index", "Dashboard", new { area = "Seller" });
        }
        TempData["Success"] = (string)(L["Welcome, {0}! Your account has been created.", user.FullName]);
        return LocalRedirect(SafeReturnUrl(returnUrl));
    }

    [HttpGet, AllowAnonymous]
    public IActionResult Login(string? returnUrl = null, string? email = null)
    {
        ViewData["ReturnUrl"] = returnUrl;
        ViewData["ShowCaptcha"] = Captcha.LoginNeedsCaptcha(HttpContext);
        return View(new LoginViewModel { Email = email ?? "" });
    }

    [HttpPost, AllowAnonymous, Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(RequestLimits.Login)]
    public async Task<IActionResult> Login(LoginViewModel model, string? returnUrl = null)
    {
        ViewData["ReturnUrl"] = returnUrl;
        // After a few wrong passwords from this address, the form also asks for the captcha.
        ViewData["ShowCaptcha"] = Captcha.LoginNeedsCaptcha(HttpContext);
        if (ViewData["ShowCaptcha"] is true && !await Captcha.VerifyAsync(HttpContext)) AddCaptchaError();
        if (!ModelState.IsValid) return View(model);

        // The box takes an e-mail address or the phone number the account logs in with.
        var found = await FindForLoginAsync(model.Email);
        var result = found is null ? Microsoft.AspNetCore.Identity.SignInResult.Failed
            : await signInManager.PasswordSignInAsync(found, model.Password, model.RememberMe, lockoutOnFailure: true);
        if (result.Succeeded)
            return await AfterLoginAsync(this, userManager, found, returnUrl);
        if (result.RequiresTwoFactor)
            return RedirectToAction("Login", "TwoFactor", new { returnUrl, rememberMe = model.RememberMe });
        if (result.IsNotAllowed)
        {
            // Identity says "not confirmed" before checking the password; only tell people who know the password.
            var user = found;
            if (user is not null && await userManager.CheckPasswordAsync(user, model.Password))
            {
                ViewData["Unconfirmed"] = user.Email;
                ModelState.AddModelError(string.Empty, L["Please confirm your e-mail address first. We sent you a link when you registered."]);
                return View(model);
            }
            if (user is not null) await userManager.AccessFailedAsync(user);
        }
        Captcha.LoginFailed(HttpContext);
        ViewData["ShowCaptcha"] = Captcha.LoginNeedsCaptcha(HttpContext);
        ModelState.AddModelError(string.Empty, result.IsLockedOut
            ? L["This account is locked. Please try again later or contact support."]
            : L["Invalid email or password."]);
        return View(model);
    }

    [HttpPost, Authorize]
    public async Task<IActionResult> Logout()
    {
        await signInManager.SignOutAsync();
        return RedirectToAction("Index", "Home");
    }

    [HttpGet, Authorize]
    public async Task<IActionResult> Profile()
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null) return Challenge();
        await ProfileInfoAsync(user);
        return View(new ProfileViewModel
        {
            FullName = user.FullName, Email = user.Email ?? "", PhoneNumber = user.PhoneNumber, Address = user.Address, Province = user.Province,
            IsSeller = User.IsInRole(Roles.Seller), StoreName = user.StoreName, StoreDescription = user.StoreDescription,
            IsBuyer = User.IsInRole(Roles.Buyer), CartReminders = !user.CartRemindersOff, PriceAlerts = !user.PriceAlertsOff
        });
    }

    [HttpPost, Authorize]
    public async Task<IActionResult> Profile(ProfileViewModel model)
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null) return Challenge();
        await ProfileInfoAsync(user);
        model.Email = user.Email ?? "";
        model.IsSeller = User.IsInRole(Roles.Seller);
        model.IsBuyer = User.IsInRole(Roles.Buyer);
        if (model.IsSeller && string.IsNullOrWhiteSpace(model.StoreName))
            ModelState.AddModelError(nameof(model.StoreName), L["Please enter a store name."]);
        if (!ModelState.IsValid) return View(model);

        user.FullName = model.FullName.Trim();
        user.PhoneNumber = model.PhoneNumber;
        user.Address = model.Address?.Trim();
        user.Province = Provinces.IsValid(model.Province) ? model.Province : null;
        if (model.IsBuyer) { user.CartRemindersOff = !model.CartReminders; user.PriceAlertsOff = !model.PriceAlerts; }
        if (model.IsSeller)
        {
            user.StoreName = model.StoreName!.Trim();
            user.StoreDescription = model.StoreDescription?.Trim();
        }
        var result = await userManager.UpdateAsync(user);
        if (!result.Succeeded)
        {
            foreach (var e in result.Errors) ModelState.AddModelError(string.Empty, e.Description);
            return View(model);
        }
        TempData["Success"] = (string)(L["Your profile has been updated."]);
        return RedirectToAction(nameof(Profile));
    }

    [HttpGet, AllowAnonymous]
    public IActionResult ForgotPassword() => View(new ForgotPasswordViewModel());

    /// <summary>
    /// Sends a reset link by e-mail. The answer is the same whether or not the address has an account,
    /// so nobody can use this page to find out who is registered. One e-mail per address every 2 minutes.
    /// </summary>
    [HttpPost, AllowAnonymous, ValidateAntiForgeryToken, Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(RequestLimits.Password)]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordViewModel model)
    {
        if (!await Captcha.VerifyAsync(HttpContext)) AddCaptchaError();
        if (!ModelState.IsValid) return View(model);
        var email = model.Email.Trim();
        var key = "pwreset:" + email.ToUpperInvariant();
        if (!cache.TryGetValue(key, out _))
        {
            cache.Set(key, true, TimeSpan.FromMinutes(2));
            var user = await userManager.FindByEmailAsync(email);
            if (user is not null)
            {
                var token = Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlEncode(System.Text.Encoding.UTF8.GetBytes(await userManager.GeneratePasswordResetTokenAsync(user)));
                var path = Url.Action(nameof(ResetPassword), new { email = user.Email, token })!;
                await notifier.PasswordResetAsync(user.Id, path);
                logger.LogInformation("Password reset link sent to user {UserId}", user.Id);
            }
        }
        TempData["Success"] = (string)L["If an account exists for {0}, we have sent it a link to choose a new password. The link works for 2 hours.", email];
        return RedirectToAction(nameof(Login));
    }

    [HttpGet, AllowAnonymous]
    public IActionResult ResetPassword(string? email, string? token)
    {
        if (string.IsNullOrEmpty(email) || string.IsNullOrEmpty(token))
        {
            TempData["Error"] = (string)L["This link is invalid or has expired. Please ask for a new one."];
            return RedirectToAction(nameof(ForgotPassword));
        }
        return View(new ResetPasswordViewModel { Email = email, Token = token });
    }

    [HttpPost, AllowAnonymous, ValidateAntiForgeryToken, Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(RequestLimits.Password)]
    public async Task<IActionResult> ResetPassword(ResetPasswordViewModel model)
    {
        if (!ModelState.IsValid) return View(model);
        var user = await userManager.FindByEmailAsync(model.Email);
        string? token = null;
        try { token = System.Text.Encoding.UTF8.GetString(Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlDecode(model.Token)); } catch (FormatException) { }
        if (user is null || token is null)
        {
            ModelState.AddModelError(string.Empty, L["This link is invalid or has expired. Please ask for a new one."]);
            return View(model);
        }
        var result = await userManager.ResetPasswordAsync(user, token, model.Password);
        if (!result.Succeeded)
        {
            foreach (var e in result.Errors)
                ModelState.AddModelError(string.Empty, e.Code == "InvalidToken" ? L["This link is invalid or has expired. Please ask for a new one."] : e.Description);
            return View(model);
        }
        // Forgetting the password often comes after several wrong tries: clear the counter (an admin lock stays).
        await userManager.ResetAccessFailedCountAsync(user);
        if (user.LockoutEnd is { } end && end > DateTimeOffset.UtcNow && end < DateTimeOffset.UtcNow.AddHours(1))
            await userManager.SetLockoutEndDateAsync(user, null);
        logger.LogInformation("User {UserId} reset their password", user.Id);
        TempData["Success"] = (string)L["Your password was changed. You can log in now."];
        return RedirectToAction(nameof(Login));
    }

    [AllowAnonymous]
    public IActionResult AccessDenied() => View();

    /// <summary>Telegram, two-step login and Google/Facebook status for the profile page.</summary>
    private async Task ProfileInfoAsync(ApplicationUser user)
    {
        ViewData["TelegramConnected"] = user.TelegramChatId is not null;
        ViewData["LoginPhone"] = user.LoginPhone is null ? null : PhoneNumbers.Display(user.LoginPhone);
        ViewData["TwoFactorEnabled"] = user.TwoFactorEnabled;
        ViewData["TwoFactorRequired"] = accountOptions.Value.TwoFactorRequiredFor(User);
        ViewData["HasPassword"] = await userManager.HasPasswordAsync(user);
        ViewData["Logins"] = await userManager.GetLoginsAsync(user);
        ViewData["Providers"] = (await signInManager.GetExternalAuthenticationSchemesAsync()).ToList();
    }

    // ===================== E-mail confirmation =====================

    private bool ConfirmationActive => OnlineStore.Services.AccountSecurity.ConfirmationActive(accountOptions.Value, emailOptions.Value);

    private async Task SendConfirmationAsync(ApplicationUser user)
    {
        var token = OnlineStore.Services.AccountSecurity.Encode(await userManager.GenerateEmailConfirmationTokenAsync(user));
        await notifier.ConfirmEmailAsync(user.Id, Url.Action(nameof(ConfirmEmail), new { userId = user.Id, token })!);
    }

    [HttpGet, AllowAnonymous]
    public IActionResult CheckEmail(string? email)
    {
        ViewData["Email"] = email;
        return View();
    }

    /// <summary>Sends the confirmation link again (same answer whether or not the address exists; one e-mail per 2 minutes).</summary>
    [HttpPost, AllowAnonymous, ValidateAntiForgeryToken, Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(RequestLimits.Password)]
    public async Task<IActionResult> ResendConfirmation(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return RedirectToAction(nameof(Login));
        email = email.Trim();
        var user = await userManager.FindByEmailAsync(email);
        if (user is not null && !user.EmailConfirmed && ConfirmationActive && !cache.TryGetValue("confirm:" + user.Id, out _))
        {
            cache.Set("confirm:" + user.Id, true, TimeSpan.FromMinutes(2));
            await SendConfirmationAsync(user);
        }
        TempData["Success"] = (string)L["If {0} has an account that is not confirmed yet, we have sent it a new link.", email];
        return RedirectToAction(nameof(CheckEmail), new { email });
    }

    [HttpGet, AllowAnonymous]
    public async Task<IActionResult> ConfirmEmail(string? userId, string? token)
    {
        var user = userId is null ? null : await userManager.FindByIdAsync(userId);
        var decoded = OnlineStore.Services.AccountSecurity.Decode(token);
        if (user is null || decoded is null)
        {
            TempData["Error"] = (string)L["This link is invalid or has expired. Log in to get a new one."];
            return RedirectToAction(nameof(Login));
        }
        if (!user.EmailConfirmed)
        {
            var result = await userManager.ConfirmEmailAsync(user, decoded);
            if (!result.Succeeded)
            {
                TempData["Error"] = (string)L["This link is invalid or has expired. Log in to get a new one."];
                return RedirectToAction(nameof(Login));
            }
            logger.LogInformation("User {UserId} confirmed their e-mail", user.Id);
        }
        TempData["Success"] = (string)(user.SellerStatus == SellerStatus.Pending
            ? L["Thank you, your e-mail address is confirmed. You can log in now. Your store \"{0}\" is awaiting approval; you can add products meanwhile.", user.StoreName ?? ""]
            : user.DriverStatus == DriverStatus.Pending
                ? L["Thank you, your e-mail address is confirmed. You can log in now. Your driver account is awaiting approval."]
                : L["Thank you, your e-mail address is confirmed. You can log in now."]);
        return RedirectToAction(nameof(Login), new { email = user.Email });
    }

    // ===================== Google / Facebook =====================

    private async Task<bool> ProviderExistsAsync(string? provider) =>
        provider is not null && (await signInManager.GetExternalAuthenticationSchemesAsync()).Any(s => s.Name == provider);

    [HttpPost, AllowAnonymous, ValidateAntiForgeryToken]
    public async Task<IActionResult> ExternalLogin(string provider, string? returnUrl = null)
    {
        if (!await ProviderExistsAsync(provider)) return RedirectToAction(nameof(Login));
        var redirect = Url.Action(nameof(ExternalLoginCallback), new { returnUrl });
        return Challenge(signInManager.ConfigureExternalAuthenticationProperties(provider, redirect), provider);
    }

    [HttpGet, AllowAnonymous]
    public async Task<IActionResult> ExternalLoginCallback(string? returnUrl = null, string? remoteError = null)
    {
        var info = await signInManager.GetExternalLoginInfoAsync();
        if (remoteError is not null || info is null)
        {
            TempData["Error"] = (string)L["Logging in with Google or Facebook did not work. Please try again."];
            return RedirectToAction(nameof(Login), new { returnUrl });
        }
        var result = await signInManager.ExternalLoginSignInAsync(info.LoginProvider, info.ProviderKey, isPersistent: false, bypassTwoFactor: false);
        if (result.Succeeded)
        {
            await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
            return await AfterLoginAsync(this, userManager, await userManager.FindByLoginAsync(info.LoginProvider, info.ProviderKey), returnUrl);
        }
        if (result.RequiresTwoFactor) return RedirectToAction("Login", "TwoFactor", new { returnUrl });
        if (result.IsLockedOut)
        {
            TempData["Error"] = (string)L["This account is locked. Please try again later or contact support."];
            return RedirectToAction(nameof(Login));
        }

        // No account uses this Google/Facebook login yet.
        var email = info.Principal.FindFirstValue(System.Security.Claims.ClaimTypes.Email);
        if (string.IsNullOrWhiteSpace(email))
        {
            TempData["Error"] = (string)L["Your {0} account did not share an e-mail address with us. Please register with your e-mail instead.", info.ProviderDisplayName ?? info.LoginProvider];
            return RedirectToAction(nameof(Register));
        }
        if (await userManager.FindByEmailAsync(email) is not null)
        {
            // Never join accounts automatically: the owner logs in with the password once and connects it in My Profile.
            TempData["Error"] = (string)L["An account with {0} already exists. Log in with your password, then connect {1} in My Profile.", email, info.ProviderDisplayName ?? info.LoginProvider];
            return RedirectToAction(nameof(Login), new { returnUrl, email });
        }
        ViewData["ReturnUrl"] = returnUrl;
        ViewData["Provider"] = info.ProviderDisplayName ?? info.LoginProvider;
        return View("ExternalRegister", new ExternalRegisterViewModel
        {
            Email = email,
            FullName = info.Principal.FindFirstValue(System.Security.Claims.ClaimTypes.Name) ?? ""
        });
    }

    [HttpPost, AllowAnonymous, ValidateAntiForgeryToken, Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(RequestLimits.Register)]
    public async Task<IActionResult> ExternalRegister(ExternalRegisterViewModel model, string? returnUrl = null)
    {
        var info = await signInManager.GetExternalLoginInfoAsync();
        if (info is null)
        {
            TempData["Error"] = (string)L["Logging in with Google or Facebook did not work. Please try again."];
            return RedirectToAction(nameof(Login));
        }
        ViewData["ReturnUrl"] = returnUrl;
        ViewData["Provider"] = info.ProviderDisplayName ?? info.LoginProvider;
        // The e-mail always comes from Google/Facebook, never from the form.
        model.Email = info.Principal.FindFirstValue(System.Security.Claims.ClaimTypes.Email) ?? "";
        if (model.AccountType is not ("buyer" or "seller")) model.AccountType = "buyer";
        if (model.AccountType == "seller" && string.IsNullOrWhiteSpace(model.StoreName))
            ModelState.AddModelError(nameof(model.StoreName), L["Please enter a store name."]);
        if (string.IsNullOrEmpty(model.Email)) return RedirectToAction(nameof(Register));
        if (!ModelState.IsValid) return View(model);

        var seller = model.AccountType == "seller";
        var user = new ApplicationUser
        {
            TermsAcceptedAtUtc = DateTime.UtcNow, TermsVersion = Legal.Version,
            UserName = model.Email, Email = model.Email,
            EmailConfirmed = true,   // Google and Facebook only give out addresses they have checked
            FullName = model.FullName.Trim(),
            PreferredLanguage = Languages.All.Select(l => l.Culture).FirstOrDefault(c => c == System.Globalization.CultureInfo.CurrentUICulture.Name) ?? Languages.Default,
            PhoneNumber = model.PhoneNumber,
            Province = Provinces.IsValid(model.Province) ? model.Province : null,
            StoreName = seller ? model.StoreName!.Trim() : null,
            StoreDescription = seller ? model.StoreDescription?.Trim() : null,
            SellerStatus = seller ? SellerStatus.Pending : SellerStatus.None
        };
        var result = await userManager.CreateAsync(user);
        if (result.Succeeded) result = await userManager.AddLoginAsync(user, info);
        if (!result.Succeeded)
        {
            foreach (var e in result.Errors) ModelState.AddModelError(string.Empty, e.Description);
            return View(model);
        }
        await userManager.AddToRoleAsync(user, seller ? Roles.Seller : Roles.Buyer);
        if (!seller) await UseInviteAsync(user);
        await signInManager.SignInAsync(user, isPersistent: false, info.LoginProvider);
        await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
        logger.LogInformation("New {Role} registered with {Provider}: {Email}", model.AccountType, info.LoginProvider, user.Email);
        if (seller)
        {
            TempData["Info"] = (string)L["Welcome, {0}! Your store \"{1}\" is awaiting approval. You can add products now; they go live once an admin approves your store.", user.FullName, user.StoreName ?? ""];
            return RedirectToAction("Index", "Dashboard", new { area = "Seller" });
        }
        TempData["Success"] = (string)L["Welcome, {0}! Your account has been created.", user.FullName];
        return LocalRedirect(SafeReturnUrl(returnUrl));
    }

    /// <summary>Connects Google/Facebook to the signed-in account (My Profile).</summary>
    [HttpPost, Authorize, ValidateAntiForgeryToken]
    public async Task<IActionResult> LinkLogin(string provider)
    {
        if (!await ProviderExistsAsync(provider)) return RedirectToAction(nameof(Profile));
        await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
        var redirect = Url.Action(nameof(LinkLoginCallback));
        return Challenge(signInManager.ConfigureExternalAuthenticationProperties(provider, redirect, userManager.GetUserId(User)), provider);
    }

    [HttpGet, Authorize]
    public async Task<IActionResult> LinkLoginCallback()
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null) return Challenge();
        var info = await signInManager.GetExternalLoginInfoAsync(user.Id);
        if (info is null)
        {
            TempData["Error"] = (string)L["Logging in with Google or Facebook did not work. Please try again."];
            return RedirectToAction(nameof(Profile), null, "logins");
        }
        var name = info.ProviderDisplayName ?? info.LoginProvider;
        var result = await userManager.AddLoginAsync(user, info);
        await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
        if (!result.Succeeded)
            TempData["Error"] = (string)L["This {0} account is already connected to another account here.", name];
        else
        {
            await notifier.SecurityNoticeAsync(user.Id, OnlineStore.Services.SecurityEvent.LoginAdded, name);
            TempData["Success"] = (string)L["Done. You can now log in with {0}.", name];
        }
        return RedirectToAction(nameof(Profile), null, "logins");
    }

    [HttpPost, Authorize, ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveLogin(string provider, string providerKey)
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null) return Challenge();
        var logins = await userManager.GetLoginsAsync(user);
        var login = logins.FirstOrDefault(l => l.LoginProvider == provider && l.ProviderKey == providerKey);
        if (login is null) return RedirectToAction(nameof(Profile), null, "logins");
        if (!await userManager.HasPasswordAsync(user) && logins.Count == 1)
        {
            TempData["Error"] = (string)L["This is your only way to log in. Set a password first (Log in → Forgot your password?), then remove it."];
            return RedirectToAction(nameof(Profile), null, "logins");
        }
        var result = await userManager.RemoveLoginAsync(user, provider, providerKey);
        if (result.Succeeded)
        {
            await signInManager.RefreshSignInAsync(user);
            await notifier.SecurityNoticeAsync(user.Id, OnlineStore.Services.SecurityEvent.LoginRemoved, login.ProviderDisplayName ?? provider);
            TempData["Success"] = (string)L["Removed. You can no longer log in with {0}.", login.ProviderDisplayName ?? provider];
        }
        return RedirectToAction(nameof(Profile), null, "logins");
    }

    /// <summary>Where to go after logging in: admins and sellers to their dashboards, everybody else back to where they were.</summary>
    /// <summary>An e-mail address, or a phone number in any usual form (012 345 678, +855 12 345 678).</summary>
    private async Task<ApplicationUser?> FindForLoginAsync(string input)
    {
        input = input.Trim();
        if (input.Contains('@')) return await userManager.FindByEmailAsync(input);
        var phone = PhoneNumbers.Normalize(input);
        return phone is null ? null : await userManager.Users.FirstOrDefaultAsync(u => u.LoginPhone == phone);
    }

    internal static async Task<IActionResult> AfterLoginAsync(Controller c, UserManager<ApplicationUser> users, ApplicationUser? user, string? returnUrl)
    {
        if (string.IsNullOrEmpty(returnUrl) && user is not null)
        {
            if (await users.IsInRoleAsync(user, Roles.Admin)) return c.RedirectToAction("Index", "Dashboard", new { area = "Admin" });
            if (await users.IsInRoleAsync(user, Roles.Seller)) return c.RedirectToAction("Index", "Dashboard", new { area = "Seller" });
        }
        return c.LocalRedirect(!string.IsNullOrEmpty(returnUrl) && c.Url.IsLocalUrl(returnUrl) ? returnUrl : c.Url.Content("~/"));
    }

    private string SafeReturnUrl(string? returnUrl) =>
        !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : Url.Content("~/");
}
