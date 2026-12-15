using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using OnlineStore.Data;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Areas.Admin.Controllers;

public class BannerForm
{
    public int? BannerId { get; set; }
    public string Title { get; set; } = "";
    public string? Subtitle { get; set; }
    public string? LinkUrl { get; set; }
    public string? ButtonText { get; set; }
    public DateOnly? StartsOn { get; set; }
    public DateOnly? EndsOn { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public string? ImageUrl { get; set; }
    public IFormFile? Image { get; set; }
    public bool RemoveImage { get; set; }
}

/// <summary>Admin → Home page banners: pictures with a heading and a button, shown in turn at the top of the home page.</summary>
[Area("Admin"), Authorize(Roles = Roles.Admin)]
[Authorize(Policy = StaffPolicies.Catalogue)]
public class BannersController(ApplicationDbContext db, IImageStorage images, IStringLocalizer<SharedResource> L) : Controller
{
    public const int MaxBanners = 10;

    public async Task<IActionResult> Index() =>
        View(await db.Banners.AsNoTracking().OrderBy(b => b.SortOrder).ThenBy(b => b.BannerId).ToListAsync());

    public IActionResult Create() => View("Form", new BannerForm { SortOrder = 10 });

    public async Task<IActionResult> Edit(int id)
    {
        var b = await db.Banners.FindAsync(id);
        if (b is null) return NotFound();
        return View("Form", new BannerForm
        {
            BannerId = b.BannerId, Title = b.Title, Subtitle = b.Subtitle, LinkUrl = b.LinkUrl, ButtonText = b.ButtonText,
            StartsOn = b.StartsAtUtc is { } s ? DateOnly.FromDateTime(s.ToLocalTime()) : null,
            EndsOn = b.EndsAtUtc is { } e ? DateOnly.FromDateTime(e.ToLocalTime().AddDays(-1)) : null,
            SortOrder = b.SortOrder, IsActive = b.IsActive, ImageUrl = b.ImageUrl
        });
    }

    [HttpPost]
    public async Task<IActionResult> Save(BannerForm m)
    {
        Banner? b = null;
        if (m.BannerId is { } id)
        {
            b = await db.Banners.FindAsync(id);
            if (b is null) return NotFound();
        }
        else if (await db.Banners.CountAsync() >= MaxBanners)
        {
            TempData["Error"] = L["You can have up to {0} banners. Remove one first.", MaxBanners].Value;
            return RedirectToAction(nameof(Index));
        }
        m.Title = m.Title?.Trim() ?? "";
        m.LinkUrl = string.IsNullOrWhiteSpace(m.LinkUrl) ? null : m.LinkUrl.Trim();
        if (m.Title.Length is 0 or > 100) ModelState.AddModelError(nameof(m.Title), L["Please enter a heading (up to 100 characters)."]);
        if (m.LinkUrl is not null && !SafeLink(m.LinkUrl)) ModelState.AddModelError(nameof(m.LinkUrl), L["The link must be a page of this shop (starting with /) or an https:// address."]);
        if (m.StartsOn is { } so && m.EndsOn is { } eo && eo < so) ModelState.AddModelError(nameof(m.EndsOn), L["The last day must be on or after the first day."]);
        if (!ModelState.IsValid) { m.ImageUrl = b?.ImageUrl; return View("Form", m); }

        string? newImage = null;
        if (m.Image is { Length: > 0 })
        {
            var (url, error) = await images.SaveProductImageAsync(m.Image);
            if (error is not null) { ModelState.AddModelError(nameof(m.Image), error); m.ImageUrl = b?.ImageUrl; return View("Form", m); }
            newImage = url;
        }
        var isNew = b is null;
        b ??= new Banner();
        if (newImage is not null || m.RemoveImage) { images.Delete(b.ImageUrl); b.ImageUrl = newImage; }
        b.Title = m.Title;
        b.Subtitle = string.IsNullOrWhiteSpace(m.Subtitle) ? null : m.Subtitle.Trim()[..Math.Min(200, m.Subtitle.Trim().Length)];
        b.LinkUrl = m.LinkUrl;
        b.ButtonText = string.IsNullOrWhiteSpace(m.ButtonText) ? null : m.ButtonText.Trim()[..Math.Min(40, m.ButtonText.Trim().Length)];
        b.StartsAtUtc = m.StartsOn?.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local).ToUniversalTime();
        b.EndsAtUtc = m.EndsOn?.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Local).ToUniversalTime();
        b.SortOrder = m.SortOrder;
        b.IsActive = m.IsActive;
        if (isNew) db.Banners.Add(b);
        await db.SaveChangesAsync();
        TempData["Success"] = (isNew ? L["Banner \"{0}\" was added.", b.Title] : L["Banner \"{0}\" was saved.", b.Title]).Value;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Delete(int id)
    {
        var b = await db.Banners.FindAsync(id);
        if (b is null) return NotFound();
        images.Delete(b.ImageUrl);
        db.Banners.Remove(b);
        await db.SaveChangesAsync();
        TempData["Success"] = L["Banner \"{0}\" was removed.", b.Title].Value;
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Only links inside this shop or to https sites (no "javascript:" or other tricks).</summary>
    public static bool SafeLink(string url) =>
        (url.StartsWith('/') && !url.StartsWith("//") && !url.StartsWith("/\\")) ||
        (Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps);
}
