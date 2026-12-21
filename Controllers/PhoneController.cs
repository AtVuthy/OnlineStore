using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using OnlineStore.Helpers;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Models.ViewModels;
using OnlineStore.Services;

namespace OnlineStore.Controllers;

/// <summary>
/// Phone numbers instead of e-mail: log in with a code sent by SMS, create a buyer account with a phone number,
/// and add a log-in phone to an existing account (My Profile).
/// </summary>
public class PhoneController(UserManager<ApplicationUser> userManager, SignInManager<ApplicationUser> signInManager, IPhoneCodeService codes,
    ICaptcha captcha, ILogger<PhoneController> logger, IStringLocalizer<SharedResource> L) : Controller
{
    private Task<ApplicationUser?> FindByPhoneAsync(string phone) => userManager.Users.FirstOrDefaultAsync(u => u.LoginPhone == phone);

    private string? Normalize(string? input, string field)
    {
        var phone = PhoneNumbers.Normalize(input);
        if (phone is null) ModelState.AddModelError(field, L["Please enter a valid phone number, for example 012 345 678."]);
        return phone;
    }

    private void AddCaptchaError() => ModelState.AddModelError(TurnstileCaptcha.FormField, L["Please confirm that you are not a robot."]);

    // ------------------------------------------------------------------ log in with a code

    [HttpGet, AllowAnonymous]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true) return RedirectToAction("Index", "Home");
        ViewData["ReturnUrl"] = returnUrl;
        ViewData["SmsOn"] = codes.Enabled;
        return View(new PhoneLoginViewModel());
    }

    /// <summary>
    /// Sends a log-in code. The answer is the same whether or not the number has an account (nobody can find out who is
    /// registered), but an SMS only goes to numbers of accounts that may log in this way.
    /// </summary>
    [HttpPost, AllowAnonymous, ValidateAntiForgeryToken, EnableRateLimiting(RequestLimits.Sms)]
    public async Task<IActionResult> SendLoginCode(PhoneLoginViewModel model, string? returnUrl = null)
    {
        ViewData["ReturnUrl"] = returnUrl;
        ViewData["SmsOn"] = codes.Enabled;
        ModelState.Remove(nameof(model.Code));
        var phone = Normalize(model.Phone, nameof(model.Phone));
        if (!await captcha.VerifyAsync(HttpContext)) AddCaptchaError();
        if (!ModelState.IsValid || phone is null) return View(nameof(Login), model);

        var user = await FindByPhoneAsync(phone);
        if (user is not null && CanUseCode(user))
        {
            // A failure (wait time, daily cap, SMS provider error) is only logged: showing it would tell the visitor
            // that this number has an account. The message below is the same in every case.
            var sent = await codes.SendAsync(phone, PhoneCodePurpose.Login);
            if (!sent.Succeeded)
                logger.LogInformation("Log-in code not sent to {Phone}: {Reason}", PhoneNumbers.Masked(phone), sent.Error);
        }
        else logger.LogInformation("Log-in code asked for {Phone}: no account that can log in by SMS", PhoneNumbers.Masked(phone));
        ModelState.Clear();
        TempData["Info"] = (string)L["If an account uses {0}, we have sent it a 6-digit code by SMS.", PhoneNumbers.Masked(phone)];
        return View(nameof(Login), new PhoneLoginViewModel { Phone = PhoneNumbers.Display(phone), RememberMe = model.RememberMe, CodeSent = true });
    }

    [HttpPost, AllowAnonymous, ValidateAntiForgeryToken, EnableRateLimiting(RequestLimits.Login)]
    public async Task<IActionResult> Login(PhoneLoginViewModel model, string? returnUrl = null)
    {
        ViewData["ReturnUrl"] = returnUrl;
        ViewData["SmsOn"] = codes.Enabled;
        model.CodeSent = true;
        var phone = Normalize(model.Phone, nameof(model.Phone));
        if (!ModelState.IsValid || phone is null) return View(model);

        var user = await FindByPhoneAsync(phone);
        if (user is not null && await userManager.IsLockedOutAsync(user))
        {
            ModelState.AddModelError(string.Empty, L["This account is locked. Please try again later or contact support."]);
            return View(model);
        }
        if (user is null || !CanUseCode(user) || !codes.Check(phone, PhoneCodePurpose.Login, model.Code))
        {
            if (user is not null) await userManager.AccessFailedAsync(user);
            ModelState.AddModelError(nameof(model.Code), L["That code is not right or has expired. Check the SMS, or ask for a new code."]);
            model.Code = "";
            return View(model);
        }
        await userManager.ResetAccessFailedCountAsync(user);
        await signInManager.SignInAsync(user, model.RememberMe, "sms");
        logger.LogInformation("User {UserId} logged in with an SMS code", user.Id);
        return await AccountController.AfterLoginAsync(this, userManager, user, returnUrl);
    }

    /// <summary>Accounts with two-step login (all admins and sellers) must use their password and authenticator app.</summary>
    private static bool CanUseCode(ApplicationUser user) => !user.TwoFactorEnabled;

    // ------------------------------------------------------------------ sign up with a phone number

    [HttpGet, AllowAnonymous]
    public IActionResult Register(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true) return RedirectToAction("Index", "Home");
        ViewData["ReturnUrl"] = returnUrl;
        ViewData["SmsOn"] = codes.Enabled;
        return View(new PhoneRegisterViewModel());
    }

    [HttpPost, AllowAnonymous, ValidateAntiForgeryToken, EnableRateLimiting(RequestLimits.Sms)]
    public async Task<IActionResult> SendSignUpCode(PhoneRegisterViewModel model, string? returnUrl = null)
    {
        ViewData["ReturnUrl"] = returnUrl;
        ViewData["SmsOn"] = codes.Enabled;
        var phone = Normalize(model.Phone, nameof(model.Phone));
        if (!await captcha.VerifyAsync(HttpContext)) AddCaptchaError();
        if (phone is not null && await FindByPhoneAsync(phone) is not null)
            ModelState.AddModelError(nameof(model.Phone), L["This number already has an account. Log in with it instead."]);
        if (!ModelState.IsValid || phone is null) return View(nameof(Register), model);

        var sent = await codes.SendAsync(phone, PhoneCodePurpose.SignUp);
        if (!sent.Succeeded)
        {
            ModelState.AddModelError(string.Empty, sent.Error!);
            return View(nameof(Register), model);
        }
        ModelState.Clear();
        TempData["Info"] = (string)L["We sent a 6-digit code to {0}.", PhoneNumbers.Masked(phone)];
        return View(nameof(Register), new PhoneRegisterViewModel { Phone = PhoneNumbers.Display(phone), CodeSent = true });
    }

    [HttpPost, AllowAnonymous, ValidateAntiForgeryToken, EnableRateLimiting(RequestLimits.Register)]
    public async Task<IActionResult> Register(PhoneRegisterViewModel model, string? returnUrl = null)
    {
        ViewData["ReturnUrl"] = returnUrl;
        ViewData["SmsOn"] = codes.Enabled;
        model.CodeSent = true;
        var phone = Normalize(model.Phone, nameof(model.Phone));
        if (string.IsNullOrWhiteSpace(model.FullName)) ModelState.AddModelError(nameof(model.FullName), L["The {0} field is required.", L["Full Name"]]);
        if (string.IsNullOrWhiteSpace(model.Code)) ModelState.AddModelError(nameof(model.Code), L["Please type the code from the SMS."]);
        if (string.IsNullOrEmpty(model.Password)) ModelState.AddModelError(nameof(model.Password), L["The {0} field is required.", L["Password"]]);
        if (!model.AcceptTerms) ModelState.AddModelError(nameof(model.AcceptTerms), L["Please agree to the Terms of Use and the Privacy Policy."]);
        if (!ModelState.IsValid || phone is null) return View(model);

        var user = new ApplicationUser
        {
            TermsAcceptedAtUtc = DateTime.UtcNow, TermsVersion = Legal.Version,
            UserName = phone,
            LoginPhone = phone,
            PhoneNumber = PhoneNumbers.Display(phone),
            PhoneNumberConfirmed = true,
            EmailConfirmed = true,   // there is no e-mail to confirm: the phone was checked with the SMS code
            FullName = model.FullName!.Trim(),
            Province = Provinces.IsValid(model.Province) ? model.Province : null,
            PreferredLanguage = Languages.All.Select(l => l.Culture).FirstOrDefault(c => c == System.Globalization.CultureInfo.CurrentUICulture.Name) ?? Languages.Default
        };
        // Check the password before the code is used up, so a weak password doesn't cost a new SMS.
        foreach (var v in userManager.PasswordValidators)
        {
            var r = await v.ValidateAsync(userManager, user, model.Password!);
            foreach (var e in r.Errors) ModelState.AddModelError(nameof(model.Password), e.Description);
        }
        if (await FindByPhoneAsync(phone) is not null)
            ModelState.AddModelError(nameof(model.Phone), L["This number already has an account. Log in with it instead."]);
        if (!ModelState.IsValid) return View(model);
        if (!codes.Check(phone, PhoneCodePurpose.SignUp, model.Code))
        {
            ModelState.AddModelError(nameof(model.Code), L["That code is not right or has expired. Check the SMS, or ask for a new code."]);
            model.Code = "";
            return View(model);
        }

        var result = await userManager.CreateAsync(user, model.Password!);
        if (!result.Succeeded)
        {
            foreach (var e in result.Errors) ModelState.AddModelError(string.Empty, e.Description);
            model.CodeSent = false;   // the code was used: start again
            return View(model);
        }
        await userManager.AddToRoleAsync(user, Roles.Buyer);
        if (Request.Cookies.TryGetValue(AccountController.InviteCookie, out var invite))
        {
            try { await HttpContext.RequestServices.GetRequiredService<ILoyaltyService>().AttachReferrerAsync(user, invite); }
            catch (Exception ex) { logger.LogWarning(ex, "Could not link the invite"); }
            Response.Cookies.Delete(AccountController.InviteCookie);
        }
        logger.LogInformation("New buyer registered with phone {Phone}", PhoneNumbers.Masked(phone));
        await signInManager.SignInAsync(user, isPersistent: false, "sms");
        TempData["Success"] = (string)L["Welcome, {0}! You can log in with your phone number from now on.", user.FullName];
        return LocalRedirect(!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : Url.Content("~/"));
    }

    // ------------------------------------------------------------------ My Profile → log in with my phone

    [HttpGet, Authorize]
    public async Task<IActionResult> Manage()
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null) return Challenge();
        ViewData["SmsOn"] = codes.Enabled;
        return View(ManageModel(user));
    }

    private static PhoneManageViewModel ManageModel(ApplicationUser user, string? phone = null, bool sent = false) => new()
    {
        Current = user.LoginPhone is null ? null : PhoneNumbers.Display(user.LoginPhone),
        PhoneOnly = string.IsNullOrEmpty(user.Email),
        Phone = phone ?? (user.LoginPhone is null && user.PhoneNumber is { } p ? p : null),
        CodeSent = sent
    };

    [HttpPost, Authorize, ValidateAntiForgeryToken, EnableRateLimiting(RequestLimits.Sms)]
    public async Task<IActionResult> SendVerifyCode(PhoneManageViewModel model)
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null) return Challenge();
        ViewData["SmsOn"] = codes.Enabled;
        var phone = Normalize(model.Phone, nameof(model.Phone));
        if (phone is not null && phone == user.LoginPhone) ModelState.AddModelError(nameof(model.Phone), L["You already log in with this number."]);
        else if (phone is not null && await FindByPhoneAsync(phone) is not null)
            ModelState.AddModelError(nameof(model.Phone), L["The phone number {0} is already used by another account.", PhoneNumbers.Display(phone)]);
        if (!ModelState.IsValid || phone is null) return View(nameof(Manage), ManageModel(user, model.Phone));

        var sent = await codes.SendAsync(phone, PhoneCodePurpose.Verify);
        if (!sent.Succeeded)
        {
            ModelState.AddModelError(string.Empty, sent.Error!);
            return View(nameof(Manage), ManageModel(user, model.Phone));
        }
        ModelState.Clear();
        TempData["Info"] = (string)L["We sent a 6-digit code to {0}.", PhoneNumbers.Masked(phone)];
        return View(nameof(Manage), ManageModel(user, PhoneNumbers.Display(phone), sent: true));
    }

    [HttpPost, Authorize, ValidateAntiForgeryToken, EnableRateLimiting(RequestLimits.Login)]
    public async Task<IActionResult> Verify(PhoneManageViewModel model)
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null) return Challenge();
        ViewData["SmsOn"] = codes.Enabled;
        var phone = Normalize(model.Phone, nameof(model.Phone));
        if (!ModelState.IsValid || phone is null) return View(nameof(Manage), ManageModel(user, model.Phone));
        if (!codes.Check(phone, PhoneCodePurpose.Verify, model.Code))
        {
            ModelState.AddModelError(nameof(model.Code), L["That code is not right or has expired. Check the SMS, or ask for a new code."]);
            return View(nameof(Manage), ManageModel(user, model.Phone, sent: true));
        }
        var phoneOnly = string.IsNullOrEmpty(user.Email);
        user.LoginPhone = phone;
        user.PhoneNumber = PhoneNumbers.Display(phone);
        user.PhoneNumberConfirmed = true;
        if (phoneOnly) user.UserName = phone;   // the user name of a phone account is its number
        var result = await userManager.UpdateAsync(user);
        if (!result.Succeeded)
        {
            foreach (var e in result.Errors) ModelState.AddModelError(string.Empty, e.Description);
            return View(nameof(Manage), ManageModel(await userManager.GetUserAsync(User) ?? user, model.Phone));
        }
        await userManager.UpdateSecurityStampAsync(user);
        await signInManager.RefreshSignInAsync(user);
        logger.LogInformation("User {UserId} set log-in phone {Phone}", user.Id, PhoneNumbers.Masked(phone));
        TempData["Success"] = (string)L["Done. You can now log in with {0} and a code by SMS.", PhoneNumbers.Display(phone)];
        return RedirectToAction(nameof(Manage));
    }

    [HttpPost, Authorize, ValidateAntiForgeryToken]
    public async Task<IActionResult> Remove()
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null) return Challenge();
        if (string.IsNullOrEmpty(user.Email))
        {
            TempData["Error"] = (string)L["Your account has no e-mail address, so it needs its phone number to log in."];
            return RedirectToAction(nameof(Manage));
        }
        user.LoginPhone = null;
        await userManager.UpdateAsync(user);
        await userManager.UpdateSecurityStampAsync(user);
        await signInManager.RefreshSignInAsync(user);
        TempData["Success"] = (string)L["You no longer log in with a phone number."];
        return RedirectToAction(nameof(Manage));
    }
}
