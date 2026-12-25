using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using OnlineStore.Helpers;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Areas.Driver.Controllers;

/// <summary>Driver earnings (delivery fees), cash held, bank account and payout requests.</summary>
[Area("Driver"), Authorize(Roles = Roles.Driver)]
public class EarningsController(IPayoutService payouts, UserManager<ApplicationUser> userManager, IOptions<StoreSettings> store, IStringLocalizer<SharedResource> L, IReferralRewardService referrals) : Controller
{
    public async Task<IActionResult> Index()
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null) return Challenge();
        ViewData["User"] = user;
        ViewData["Settings"] = store.Value;
        ViewData["Invite"] = await referrals.CardAsync(user.Id, Url.Action("Register", "Account", new { area = "" }, Request.Scheme)!.Split('?')[0]);
        return View(await payouts.DriverSummaryAsync(user.Id));
    }

    [HttpPost]
    public async Task<IActionResult> SaveBank(string? bankName, string? accountName, string? accountNumber)
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null) return Challenge();
        if (string.IsNullOrWhiteSpace(bankName) || string.IsNullOrWhiteSpace(accountName) || string.IsNullOrWhiteSpace(accountNumber)
            || bankName.Length > 100 || accountName.Length > 100 || accountNumber.Length > 50)
        {
            TempData["Error"] = L["Please fill in the bank, account name and account number."].Value;
            return RedirectToAction(nameof(Index));
        }
        user.PayoutBankName = bankName.Trim(); user.PayoutAccountName = accountName.Trim(); user.PayoutAccountNumber = accountNumber.Trim();
        await userManager.UpdateAsync(user);
        TempData["Success"] = L["Your payout account was saved."].Value;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> RequestPayout()
    {
        var r = await payouts.RequestAsync(userManager.GetUserId(User)!);
        TempData[r.Succeeded ? "Success" : "Error"] = r.Succeeded ? L["Payout of {0} requested. We will transfer it soon.", r.Value!.Amount.Money()].Value : r.Error;
        return RedirectToAction(nameof(Index));
    }
}
