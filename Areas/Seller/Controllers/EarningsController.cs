using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Services;
using OnlineStore.Helpers;

namespace OnlineStore.Areas.Seller.Controllers;

/// <summary>Seller earnings after commission, bank account for payouts, and payout requests.</summary>
[Area("Seller"), Authorize(Roles = Roles.Seller)]
public class EarningsController(OnlineStore.Data.ApplicationDbContext db, IPayoutService payouts, IExportService export, UserManager<ApplicationUser> userManager, IOptions<StoreSettings> store, IStringLocalizer<SharedResource> L, IReferralRewardService referrals) : Controller
{
    public async Task<IActionResult> Index()
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null) return Challenge();
        ViewData["User"] = user;
        ViewData["Settings"] = store.Value;
        ViewData["Invite"] = await referrals.CardAsync(user.Id, Url.Action("Register", "Account", new { area = "" }, Request.Scheme)!.Split('?')[0]);
        ViewData["Rate"] = user.CommissionPercent ?? store.Value.CommissionPercent;
        return View(await payouts.SummaryAsync(user.Id));
    }

    public async Task<IActionResult> ExportPayouts(DateOnly? from, DateOnly? to, string? format)
    {
        var sellerId = userManager.GetUserId(User)!;
        var (start, end) = ExportRange.Of(from, to, allowAll: true);
        var q = db.SellerPayouts.Where(p => p.SellerId == sellerId && p.RequestedAtUtc >= start && p.RequestedAtUtc < end);
        var file = export.Build([await export.PayoutsAsync(q)], format, "my-payouts");
        return File(file.Content, file.ContentType, file.FileName);
    }

    [HttpPost]
    public async Task<IActionResult> SaveBank([StringLength(100)] string? bankName, [StringLength(100)] string? accountName, [StringLength(50)] string? accountNumber)
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null) return Challenge();
        if (string.IsNullOrWhiteSpace(bankName) || string.IsNullOrWhiteSpace(accountName) || string.IsNullOrWhiteSpace(accountNumber) || !ModelState.IsValid)
        {
            TempData["Error"] = L["Please fill in the bank, account name and account number."].Value;
            return RedirectToAction(nameof(Index));
        }
        user.PayoutBankName = bankName.Trim();
        user.PayoutAccountName = accountName.Trim();
        user.PayoutAccountNumber = accountNumber.Trim();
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
