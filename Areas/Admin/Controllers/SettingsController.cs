using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using OnlineStore.Data;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Areas.Admin.Controllers;

public class GuideRoleRow
{
    public string Role { get; set; } = "";
    public bool Required { get; set; }
    public int Version { get; set; }
    public int Members { get; set; }
    public int Watched { get; set; }
    public Dictionary<string, (string Url, bool Uploaded)> Videos { get; set; } = [];
}

public class SettingsPageViewModel
{
    public MarketplaceSetting Settings { get; set; } = new();
    public int StoresWithOwnPhotoLimit { get; set; }
    public int StoresWithPaymentRules { get; set; }
    public List<GuideRoleRow> Guides { get; set; } = [];
}

/// <summary>Admin → Settings: photo limit for products and the guide videos (required or not, replace, ask to watch again).</summary>
[Area("Admin"), Authorize(Roles = Roles.Admin)]
[Authorize(Policy = StaffPolicies.FullAdmin)]
public class SettingsController(ApplicationDbContext db, IMarketplaceSettings settings, IGuideService guides, IStringLocalizer<SharedResource> L) : Controller
{
    private IQueryable<ApplicationUser> InRole(string role)
    {
        var roleId = db.Roles.Where(r => r.Name == role).Select(r => r.Id);
        return db.Users.Where(u => db.UserRoles.Any(ur => ur.UserId == u.Id && roleId.Contains(ur.RoleId)));
    }

    public async Task<IActionResult> Index()
    {
        var s = await settings.GetAsync();
        var model = new SettingsPageViewModel
        {
            Settings = s,
            StoresWithOwnPhotoLimit = await db.Users.CountAsync(u => u.MaxProductPhotos != null),
            StoresWithPaymentRules = await db.Users.CountAsync(u => u.AllowedPaymentMethods != null || (u.DisabledPaymentMethods != null && u.DisabledPaymentMethods != ""))
        };
        foreach (var role in GuideService.GuideRoles)
        {
            var (required, version) = role switch
            {
                Roles.Seller => (s.SellerGuideRequired, s.SellerGuideVersion),
                Roles.Driver => (s.DriverGuideRequired, s.DriverGuideVersion),
                _ => (s.BuyerGuideRequired, s.BuyerGuideVersion)
            };
            var members = InRole(role);
            model.Guides.Add(new GuideRoleRow
            {
                Role = role, Required = required, Version = version,
                Members = await members.CountAsync(),
                Watched = role switch
                {
                    Roles.Seller => await members.CountAsync(u => u.SellerGuideWatched >= version),
                    Roles.Driver => await members.CountAsync(u => u.DriverGuideWatched >= version),
                    _ => await members.CountAsync(u => u.BuyerGuideWatched >= version)
                },
                Videos = GuideService.Languages.ToDictionary(l => l, l => (guides.VideoUrl(role, l), guides.HasUpload(role, l)))
            });
        }
        return View(model);
    }

    [HttpPost]
    public async Task<IActionResult> Save(int maxProductPhotos, bool sellerGuideRequired, bool driverGuideRequired, bool buyerGuideRequired)
    {
        if (maxProductPhotos is < 1 or > MarketplaceSetting.PhotoLimitMax)
        {
            TempData["Error"] = L["Photos per product must be between 1 and {0}.", MarketplaceSetting.PhotoLimitMax].Value;
            return RedirectToAction(nameof(Index));
        }
        await settings.SaveAsync(s =>
        {
            s.MaxProductPhotos = maxProductPhotos;
            s.SellerGuideRequired = sellerGuideRequired;
            s.DriverGuideRequired = driverGuideRequired;
            s.BuyerGuideRequired = buyerGuideRequired;
        });
        TempData["Success"] = L["Settings saved."].Value;
        return RedirectToAction(nameof(Index));
    }

    /// <summary>New products need approval; cart reminder e-mails.</summary>
    [HttpPost]
    public async Task<IActionResult> SaveShopRules(bool requireProductApproval, bool cartRemindersEnabled, int cartReminderHours)
    {
        if (cartReminderHours is < 1 or > 168)
        {
            TempData["Error"] = L["The reminder time must be from 1 to 168 hours."].Value;
            return RedirectToAction(nameof(Index));
        }
        await settings.SaveAsync(s =>
        {
            s.RequireProductApproval = requireProductApproval;
            s.CartRemindersEnabled = cartRemindersEnabled;
            s.CartReminderHours = cartReminderHours;
        });
        TempData["Success"] = L["Settings saved."].Value;
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Top menu bar: pinned, hidden while scrolling down, or normal; on all screens, phones only or computers only.</summary>
    [HttpPost]
    public async Task<IActionResult> SaveMenuBar(string? mode, string? devices)
    {
        var parsedMode = Helpers.MenuBar.ParseMode(mode);
        var parsedDevices = Helpers.MenuBar.ParseDevices(devices);
        await settings.SaveAsync(s => { s.MenuBarMode = parsedMode; s.MenuBarDevices = parsedDevices; });
        TempData["Success"] = L["Menu bar settings saved."].Value;
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Prices in Riel: on/off and the exchange rate the admin types in.</summary>
    [HttpPost]
    public async Task<IActionResult> SaveRiel(bool showRielPrices, int rielPerDollar)
    {
        if (rielPerDollar is < MarketplaceSetting.RielRateMin or > MarketplaceSetting.RielRateMax)
        {
            TempData["Error"] = L["The rate must be from {0} to {1} Riel.", MarketplaceSetting.RielRateMin, MarketplaceSetting.RielRateMax].Value;
            return RedirectToAction(nameof(Index));
        }
        await settings.SaveAsync(s => { s.ShowRielPrices = showRielPrices; s.RielPerDollar = rielPerDollar; });
        TempData["Success"] = L["Settings saved."].Value;
        return RedirectToAction(nameof(Index));
    }

    /// <summary>VAT on/off and the rate. Prices already include VAT; only stores that are VAT-registered have it worked out, from the next order on.</summary>
    [HttpPost]
    public async Task<IActionResult> SaveVat(bool vatEnabled, decimal vatRatePercent, bool vatOnDelivery)
    {
        if (vatRatePercent < 0 || vatRatePercent > OnlineStore.Helpers.Vat.MaxRate)
        {
            TempData["Error"] = L["The VAT rate must be from 0 to {0} percent.", (int)OnlineStore.Helpers.Vat.MaxRate].Value;
            return RedirectToAction(nameof(Index));
        }
        await settings.SaveAsync(s => { s.VatEnabled = vatEnabled; s.VatRatePercent = Math.Round(vatRatePercent, 2); s.VatOnDelivery = vatOnDelivery; });
        TempData["Success"] = L["Settings saved."].Value;
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Loyalty points and invite rewards.</summary>
    [HttpPost]
    public async Task<IActionResult> SaveLoyalty(bool loyaltyEnabled, int pointsPerDollar, int pointsForOneDollar, int maxRedeemPercent, int referralBonusPoints, decimal referralMinOrder, decimal sellerReferralBonus = 5, decimal driverReferralBonus = 3)
    {
        if (pointsPerDollar is < 0 or > 100 || pointsForOneDollar is < 1 or > 100000 || maxRedeemPercent is < 1 or > 100
            || referralBonusPoints is < 0 or > 100000 || referralMinOrder is < 0 or > 100000
            || sellerReferralBonus is < 0 or > 1000 || driverReferralBonus is < 0 or > 1000)
        {
            TempData["Error"] = L["Please check the loyalty numbers: points per $1 0–100, points for $1 off 1–100000, share 1–100%."].Value;
            return RedirectToAction(nameof(Index));
        }
        await settings.SaveAsync(s =>
        {
            s.LoyaltyEnabled = loyaltyEnabled;
            s.PointsPerDollar = pointsPerDollar;
            s.PointsForOneDollar = pointsForOneDollar;
            s.MaxRedeemPercent = maxRedeemPercent;
            s.ReferralBonusPoints = referralBonusPoints;
            s.ReferralMinOrder = Math.Round(referralMinOrder, 2);
            s.SellerReferralBonus = Math.Round(sellerReferralBonus, 2);
            s.DriverReferralBonus = Math.Round(driverReferralBonus, 2);
        });
        TempData["Success"] = L["Loyalty settings saved."].Value;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> SaveBannerFee(decimal bannerFeePerProduct)
    {
        if (bannerFeePerProduct is < 0 or > 1000) { TempData["Error"] = L["The banner fee must be between 0 and 1000."].Value; return RedirectToAction(nameof(Index)); }
        await settings.SaveAsync(s => s.BannerFeePerProduct = Math.Round(bannerFeePerProduct, 2));
        TempData["Success"] = L["Banner fee saved."].Value;
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Everyone in the role has to watch the guide again (e.g. after the video was replaced).</summary>
    [HttpPost]
    public async Task<IActionResult> AskToRewatch(string role)
    {
        if (!GuideService.IsGuideRole(role)) return NotFound();
        await settings.SaveAsync(s =>
        {
            if (role == Roles.Seller) s.SellerGuideVersion++;
            else if (role == Roles.Driver) s.DriverGuideVersion++;
            else s.BuyerGuideVersion++;
        });
        TempData["Success"] = L["Everyone with this role will be asked to watch the guide again."].Value;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, RequestSizeLimit(GuideService.MaxUploadBytes + 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = GuideService.MaxUploadBytes + 1024 * 1024)]
    public async Task<IActionResult> UploadGuide(string role, string lang, IFormFile? video)
    {
        if (!GuideService.IsGuideRole(role) || !GuideService.Languages.Contains(lang)) return NotFound();
        if (video is null) { TempData["Error"] = L["Choose an MP4 video first."].Value; return RedirectToAction(nameof(Index)); }
        var error = await guides.SaveUploadAsync(role, lang, video);
        if (error is not null) TempData["Error"] = L[error].Value;
        else TempData["Success"] = L["The new guide video is in use. Use \"Ask everyone to watch again\" if people should see it."].Value;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public IActionResult RemoveGuide(string role, string lang)
    {
        guides.DeleteUpload(role, lang);
        TempData["Success"] = L["The uploaded video was removed; the original guide is used again."].Value;
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Who in a role has (not) watched the current guide.</summary>
    public async Task<IActionResult> Watched(string role, bool missing = true)
    {
        if (!GuideService.IsGuideRole(role)) return NotFound();
        var s = await settings.GetAsync();
        var version = role switch { Roles.Seller => s.SellerGuideVersion, Roles.Driver => s.DriverGuideVersion, _ => s.BuyerGuideVersion };
        var q = InRole(role).AsNoTracking();
        q = role switch
        {
            Roles.Seller => q.Where(u => (u.SellerGuideWatched >= version) != missing),
            Roles.Driver => q.Where(u => (u.DriverGuideWatched >= version) != missing),
            _ => q.Where(u => (u.BuyerGuideWatched >= version) != missing)
        };
        ViewData["Role"] = role; ViewData["Missing"] = missing;
        return View(await q.OrderBy(u => u.FullName).Take(500).ToListAsync());
    }
}
