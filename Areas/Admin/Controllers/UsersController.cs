using OnlineStore.Localization;
using Microsoft.Extensions.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Data;
using OnlineStore.Helpers;
using OnlineStore.Models;
using OnlineStore.Services;
using OnlineStore.Models.ViewModels;

namespace OnlineStore.Areas.Admin.Controllers;

/// <summary>Buyers (customers) and sellers: search, approve/suspend sellers, lock/unlock accounts.</summary>
[Area("Admin"), Authorize(Roles = Roles.Admin)]
[Authorize(Policy = StaffPolicies.People)]
public class UsersController(ApplicationDbContext db, UserManager<ApplicationUser> userManager, INotifier notifier,
    IMarketplaceSettings settings, IGuideService guides, Microsoft.Extensions.Options.IOptions<StoreSettings> store, IStringLocalizer<SharedResource> L) : Controller
{
    private IQueryable<ApplicationUser> InRole(string role)
    {
        var roleId = db.Roles.Where(r => r.Name == role).Select(r => r.Id);
        return db.Users.Where(u => db.UserRoles.Any(ur => ur.UserId == u.Id && roleId.Contains(ur.RoleId)));
    }

    public async Task<IActionResult> Buyers(string? q, int page = 1)
    {
        var now = DateTimeOffset.UtcNow;
        var query = Search(InRole(Roles.Buyer), q).Select(u => new UserListItem
        {
            Id = u.Id, FullName = u.FullName, Email = u.Email ?? "", PhoneNumber = u.PhoneNumber, LoginPhone = u.LoginPhone, CreatedAtUtc = u.CreatedAtUtc,
            Count = db.Orders.Count(o => o.BuyerId == u.Id),
            Amount = db.Payments.Where(p => p.Order!.BuyerId == u.Id && p.Status == PaymentStatus.Paid).Sum(p => (decimal?)p.Amount) ?? 0,
            IsLocked = u.LockoutEnd != null && u.LockoutEnd > now
        }).OrderBy(u => u.FullName);
        ViewData["Q"] = q;
        return View(await PaginatedList<UserListItem>.CreateAsync(query, page, 20));
    }

    public async Task<IActionResult> Sellers(string? q, SellerStatus? status, int page = 1)
    {
        var now = DateTimeOffset.UtcNow;
        var users = Search(InRole(Roles.Seller), q);
        if (status.HasValue) users = users.Where(u => u.SellerStatus == status);
        var query = users.Select(u => new UserListItem
        {
            Id = u.Id, FullName = u.FullName, Email = u.Email ?? "", PhoneNumber = u.PhoneNumber, CreatedAtUtc = u.CreatedAtUtc,
            StoreName = u.StoreName, SellerStatus = u.SellerStatus,
            Count = u.Products.Count(),
            Amount = db.OrderItems.Where(i => i.SellerId == u.Id && i.FulfilmentStatus == FulfilmentStatus.Delivered).Sum(i => (decimal?)(i.UnitPrice * i.Quantity)) ?? 0,
            IsLocked = u.LockoutEnd != null && u.LockoutEnd > now
        }).OrderBy(u => u.SellerStatus == SellerStatus.Pending ? 0 : 1).ThenBy(u => u.StoreName);
        ViewData["Q"] = q; ViewData["Status"] = status;
        return View(await PaginatedList<UserListItem>.CreateAsync(query, page, 20));
    }

    public async Task<IActionResult> Details(string id)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id);
        if (user is null) return NotFound();
        var isSeller = await userManager.IsInRoleAsync(user, Roles.Seller);
        ViewData["IsSeller"] = isSeller;
        ViewData["IsLocked"] = user.LockoutEnd > DateTimeOffset.UtcNow;
        ViewData["DefaultCommission"] = store.Value.CommissionPercent;
        ViewData["DefaultPhotos"] = (await settings.GetAsync()).MaxProductPhotos;
        ViewData["Guide"] = await guides.StatusForAsync(user, isSeller ? Roles.Seller : Roles.Buyer);
        ViewData["Logins"] = await userManager.GetLoginsAsync(user);
        ViewData["Orders"] = await db.Orders.AsNoTracking().Include(o => o.Payment).Include(o => o.Buyer).Include(o => o.Items)
            .Where(o => isSeller ? o.Items.Any(i => i.SellerId == id) : o.BuyerId == id)
            .OrderByDescending(o => o.CreatedAtUtc).Take(20).ToListAsync();
        if (!isSeller)
        {
            ViewData["Points"] = await db.PointsTransactions.Where(t => t.UserId == id).SumAsync(t => (int?)t.Points) ?? 0;
            ViewData["PointsHistory"] = await db.PointsTransactions.AsNoTracking().Where(t => t.UserId == id).OrderByDescending(t => t.Id).Take(10).ToListAsync();
        }
        ViewData["Products"] = isSeller
            ? await db.Products.AsNoTracking().Include(p => p.Category).Where(p => p.SellerId == id).OrderBy(p => p.ProductName).ToListAsync()
            : new List<Product>();
        return View(user);
    }

    /// <summary>Adds or takes away loyalty points by hand (e.g. a goodwill gesture), with a reason the buyer sees.</summary>
    [HttpPost, Authorize(Policy = StaffPolicies.Finance)]
    public async Task<IActionResult> AdjustPoints(string id, int points, string? note, [FromServices] ILoyaltyService loyalty)
    {
        var r = await loyalty.AdjustAsync(id, points, note ?? "");
        if (r.Succeeded) TempData["Success"] = (string)L["Points changed by {0}.", points > 0 ? "+" + points : points.ToString()];
        else TempData["Error"] = r.Error;
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, Authorize(Policy = StaffPolicies.Support)]
    public async Task<IActionResult> SetSellerStatus(string id, SellerStatus status)
    {
        var user = await InRole(Roles.Seller).FirstOrDefaultAsync(u => u.Id == id);
        if (user is null || status == SellerStatus.None) return NotFound();
        var changed = user.SellerStatus != status;
        user.SellerStatus = status;
        await db.SaveChangesAsync();
        if (changed) await notifier.SellerStatusChangedAsync(user.Id);
        TempData["Success"] = status switch
        {
            SellerStatus.Approved => L["{0} is approved. Its listed products are now visible to buyers.", user.StoreName ?? ""].Value,
            SellerStatus.Suspended => L["{0} is suspended. Its products are hidden from buyers.", user.StoreName ?? ""].Value,
            _ => L["{0} is set to {1}.", user.StoreName ?? "", status.Localized(L)].Value
        };
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>Commission override for one seller (empty = marketplace default). Applies to new orders only.</summary>
    [HttpPost, Authorize(Policy = StaffPolicies.Finance)]
    public async Task<IActionResult> SetCommission(string id, decimal? commissionPercent)
    {
        var user = await InRole(Roles.Seller).FirstOrDefaultAsync(u => u.Id == id);
        if (user is null) return NotFound();
        if (commissionPercent is < 0 or > 100)
        {
            TempData["Error"] = L["Commission must be between 0 and 100%."].Value;
            return RedirectToAction(nameof(Details), new { id });
        }
        user.CommissionPercent = commissionPercent is null ? null : Math.Round(commissionPercent.Value, 2);
        await db.SaveChangesAsync();
        TempData["Success"] = L["Commission for {0} is now {1}%. It applies to new orders.", user.StoreName ?? "", (user.CommissionPercent ?? store.Value.CommissionPercent).ToString("0.##")].Value;
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>
    /// Store rules: its own photo limit (empty = marketplace setting) and the payment methods it may take.
    /// The seller can switch allowed methods off for their store, never switch on one the admin did not allow.
    /// </summary>
    [HttpPost, Authorize(Policy = StaffPolicies.FullAdmin)]
    public async Task<IActionResult> SetStoreRules(string id, int? maxProductPhotos, List<PaymentMethod>? allowedMethods)
    {
        var user = await InRole(Roles.Seller).FirstOrDefaultAsync(u => u.Id == id);
        if (user is null) return NotFound();
        if (maxProductPhotos is < 1 or > MarketplaceSetting.PhotoLimitMax)
        {
            TempData["Error"] = L["Photos per product must be between 1 and {0}.", MarketplaceSetting.PhotoLimitMax].Value;
            return RedirectToAction(nameof(Details), new { id });
        }
        var allowed = (allowedMethods ?? []).Where(StorePayments.All.Contains).ToHashSet();
        if (allowed.Count == 0)
        {
            TempData["Error"] = L["Allow at least one payment method, or buyers cannot order from this store."].Value;
            return RedirectToAction(nameof(Details), new { id });
        }
        user.MaxProductPhotos = maxProductPhotos;
        user.AllowedPaymentMethods = allowed.Count == StorePayments.All.Length ? null : StorePayments.Join(allowed);
        await db.SaveChangesAsync();
        TempData["Success"] = L["Store rules for {0} were saved.", user.StoreName ?? ""].Value;
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, Authorize(Policy = StaffPolicies.Support)]
    public async Task<IActionResult> ToggleLock(string id)
    {
        var user = await userManager.FindByIdAsync(id);
        if (user is null) return NotFound();
        if (await userManager.IsInRoleAsync(user, Roles.Admin))
        {
            TempData["Error"] = (string)(L["Administrator accounts cannot be locked here."]);
            return RedirectToAction(nameof(Details), new { id });
        }
        var locked = user.LockoutEnd > DateTimeOffset.UtcNow;
        await userManager.SetLockoutEnabledAsync(user, true);
        await userManager.SetLockoutEndDateAsync(user, locked ? null : DateTimeOffset.MaxValue);
        if (!locked) await userManager.UpdateSecurityStampAsync(user); // signs the user out everywhere
        TempData["Success"] = (string)(locked ? L["{0} has been unlocked.", user.FullName] : L["{0} has been locked out.", user.FullName]);
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>For someone who never got the confirmation e-mail: an admin can accept the address by hand.</summary>
    [HttpPost, Authorize(Policy = StaffPolicies.Support)]
    public async Task<IActionResult> ConfirmEmail(string id)
    {
        var user = await userManager.FindByIdAsync(id);
        if (user is null) return NotFound();
        user.EmailConfirmed = true;
        await userManager.UpdateAsync(user);
        TempData["Success"] = (string)L["The e-mail address of {0} is now confirmed.", user.FullName];
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>For someone who lost their phone and recovery codes (check who they are first).</summary>
    /// <summary>
    /// A person asked the marketplace (by chat, e-mail or phone) to delete their account. Same rules as when they do it themselves:
    /// refused while orders, refunds, payouts or deliveries are open. Check who is asking before you use this.
    /// </summary>
    [HttpPost, Authorize(Policy = StaffPolicies.FullAdmin)]
    public async Task<IActionResult> Erase(string id, [FromServices] IPersonalDataService personalData)
    {
        var result = await personalData.DeleteAsync(id, "admin " + (User.Identity?.Name ?? ""));
        if (result.Succeeded) TempData["Success"] = L["The account was deleted and the personal information erased."].Value;
        else TempData["Error"] = result.Error;
        return result.Succeeded ? RedirectToAction(nameof(Buyers)) : RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, Authorize(Policy = StaffPolicies.FullAdmin)]
    public async Task<IActionResult> ResetTwoFactor(string id)
    {
        var user = await userManager.FindByIdAsync(id);
        if (user is null) return NotFound();
        if (user.Id == userManager.GetUserId(User))
        {
            TempData["Error"] = (string)L["You cannot do this for your own account. Use My Profile → Two-step login."];
            return RedirectToAction(nameof(Details), new { id });
        }
        await userManager.SetTwoFactorEnabledAsync(user, false);
        await userManager.ResetAuthenticatorKeyAsync(user);   // also signs them out everywhere
        await notifier.SecurityNoticeAsync(user.Id, SecurityEvent.TwoFactorOffByAdmin);
        TempData["Success"] = (string)L["Two-step login is off for {0}. If their account needs it, they will be asked to set it up again.", user.FullName];
        return RedirectToAction(nameof(Details), new { id });
    }

    private static IQueryable<ApplicationUser> Search(IQueryable<ApplicationUser> users, string? q)
    {
        if (string.IsNullOrWhiteSpace(q)) return users;
        var t = q.Trim();
        var phone = OnlineStore.Helpers.PhoneNumbers.Normalize(t) ?? t;   // "012 345 678" finds +85512345678
        return users.Where(u => u.FullName.Contains(t) || (u.Email != null && u.Email.Contains(t)) ||
                                (u.PhoneNumber != null && u.PhoneNumber.Contains(t)) || (u.LoginPhone != null && u.LoginPhone.Contains(phone)) || (u.StoreName != null && u.StoreName.Contains(t)));
    }
}
