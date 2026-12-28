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
    public BannerStyle Style { get; set; } = BannerStyle.Classic;
    public int BackgroundLook { get; set; } = 1;
    public string? BackgroundImageUrl { get; set; }
    public IFormFile? BackgroundImage { get; set; }
    public bool RemoveBackground { get; set; }
}

/// <summary>One picture of a picture-style banner (Admin → Banners → Edit).</summary>
public class BannerImageForm
{
    public string? Title { get; set; }
    public string? Subtitle { get; set; }
    public string? LinkUrl { get; set; }
    /// <summary>The number of a seller's product; the picture then opens that product.</summary>
    public int? ProductId { get; set; }
    public IFormFile? Image { get; set; }
}

/// <summary>Admin → Home page banners: pictures with a heading and a button, shown in turn at the top of the home page.</summary>
[Area("Admin"), Authorize(Roles = Roles.Admin)]
[Authorize(Policy = StaffPolicies.Catalogue)]
public class BannersController(ApplicationDbContext db, IImageStorage images, IStringLocalizer<SharedResource> L) : Controller
{
    public const int MaxBanners = 10;

    public async Task<IActionResult> Index() =>
        View(await db.Banners.AsNoTracking().Include(b => b.Images).OrderBy(b => b.SortOrder).ThenBy(b => b.BannerId).ToListAsync());

    public IActionResult Create() => View("Form", new BannerForm { SortOrder = 10 });

    public async Task<IActionResult> Edit(int id)
    {
        var b = await db.Banners.FindAsync(id);
        if (b is null) return NotFound();
        ViewData["Pictures"] = await Pictures(id);
        return View("Form", new BannerForm
        {
            BannerId = b.BannerId, Title = b.Title, Subtitle = b.Subtitle, LinkUrl = b.LinkUrl, ButtonText = b.ButtonText,
            StartsOn = b.StartsAtUtc is { } s ? DateOnly.FromDateTime(s.ToLocalTime()) : null,
            EndsOn = b.EndsAtUtc is { } e ? DateOnly.FromDateTime(e.ToLocalTime().AddDays(-1)) : null,
            SortOrder = b.SortOrder, IsActive = b.IsActive, ImageUrl = b.ImageUrl,
            Style = b.Style, BackgroundLook = b.BackgroundLook, BackgroundImageUrl = b.BackgroundImageUrl
        });
    }

    private Task<List<BannerImage>> Pictures(int bannerId) =>
        db.BannerImages.AsNoTracking().Include(i => i.Product).Where(i => i.BannerId == bannerId).OrderBy(i => i.SortOrder).ThenBy(i => i.BannerImageId).ToListAsync();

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
        if (!Enum.IsDefined(m.Style)) m.Style = BannerStyle.Classic;
        m.BackgroundLook = Math.Clamp(m.BackgroundLook, 0, 2);
        if (!ModelState.IsValid) return await FormViewAsync(m, b);

        string? newImage = null;
        if (m.Image is { Length: > 0 })
        {
            var (url, error) = await images.SaveProductImageAsync(m.Image);
            if (error is not null) { ModelState.AddModelError(nameof(m.Image), error); return await FormViewAsync(m, b); }
            newImage = url;
        }
        string? newBackground = null;
        if (m.BackgroundImage is { Length: > 0 })
        {
            var (url, error) = await images.SaveProductImageAsync(m.BackgroundImage);
            if (error is not null) { images.Delete(newImage); ModelState.AddModelError(nameof(m.BackgroundImage), error); return await FormViewAsync(m, b); }
            newBackground = url;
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
        b.Style = m.Style;
        b.BackgroundLook = m.BackgroundLook;
        if (newBackground is not null || m.RemoveBackground) { images.Delete(b.BackgroundImageUrl); b.BackgroundImageUrl = newBackground; }
        if (isNew) db.Banners.Add(b);
        await db.SaveChangesAsync();
        TempData["Success"] = (isNew ? L["Banner \"{0}\" was added.", b.Title] : L["Banner \"{0}\" was saved.", b.Title]).Value;
        // A picture-style banner needs its pictures next.
        if (isNew && b.Style != BannerStyle.Classic) return RedirectToAction(nameof(Edit), new { id = b.BannerId });
        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> FormViewAsync(BannerForm m, Banner? b)
    {
        m.ImageUrl = b?.ImageUrl;
        m.BackgroundImageUrl = b?.BackgroundImageUrl;
        if (b is not null) ViewData["Pictures"] = await Pictures(b.BannerId);
        return View("Form", m);
    }

    // ---- The pictures of a picture-style banner ----

    private static string? Clean(string? s, int max) => string.IsNullOrWhiteSpace(s) ? null : s.Trim()[..Math.Min(max, s.Trim().Length)];

    /// <summary>Checks the product number and the link; returns an error text or null. A product number wins over a link.</summary>
    private async Task<string?> ResolveLinkAsync(BannerImageForm m, BannerImage target)
    {
        var link = Clean(m.LinkUrl, 300);
        if (m.ProductId is { } pid)
        {
            if (!await db.Products.AnyAsync(p => p.ProductId == pid)) return L["There is no product with number {0}.", pid].Value;
            target.ProductId = pid; target.LinkUrl = null;
        }
        else
        {
            if (link is not null && !SafeLink(link)) return L["The link must be a page of this shop (starting with /) or an https:// address."].Value;
            target.ProductId = null; target.LinkUrl = link;
        }
        return null;
    }

    [HttpPost]
    public async Task<IActionResult> AddImage(int id, BannerImageForm m)
    {
        var b = await db.Banners.Include(x => x.Images).FirstOrDefaultAsync(x => x.BannerId == id);
        if (b is null) return NotFound();
        if (b.Images.Count >= Banner.MaxImages) { TempData["Error"] = L["A banner can hold up to {0} pictures.", Banner.MaxImages].Value; return RedirectToAction(nameof(Edit), new { id }); }
        if (m.Image is not { Length: > 0 }) { TempData["Error"] = L["Please choose a picture."].Value; return RedirectToAction(nameof(Edit), new { id }); }
        var pic = new BannerImage { Title = Clean(m.Title, 80), Subtitle = Clean(m.Subtitle, 80), SortOrder = b.Images.Count == 0 ? 0 : b.Images.Max(i => i.SortOrder) + 1 };
        if (await ResolveLinkAsync(m, pic) is { } problem) { TempData["Error"] = problem; return RedirectToAction(nameof(Edit), new { id }); }
        var (url, error) = await images.SaveProductImageAsync(m.Image);
        if (error is not null) { TempData["Error"] = error; return RedirectToAction(nameof(Edit), new { id }); }
        pic.ImageUrl = url!;
        b.Images.Add(pic);
        await db.SaveChangesAsync();
        TempData["Success"] = L["Picture added."].Value;
        return RedirectToAction(nameof(Edit), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> UpdateImage(int imageId, BannerImageForm m)
    {
        var pic = await db.BannerImages.FindAsync(imageId);
        if (pic is null) return NotFound();
        pic.Title = Clean(m.Title, 80); pic.Subtitle = Clean(m.Subtitle, 80);
        if (await ResolveLinkAsync(m, pic) is { } problem) { TempData["Error"] = problem; return RedirectToAction(nameof(Edit), new { id = pic.BannerId }); }
        if (m.Image is { Length: > 0 })
        {
            var (url, error) = await images.SaveProductImageAsync(m.Image);
            if (error is not null) { TempData["Error"] = error; return RedirectToAction(nameof(Edit), new { id = pic.BannerId }); }
            images.Delete(pic.ImageUrl); pic.ImageUrl = url!;
        }
        await db.SaveChangesAsync();
        TempData["Success"] = L["Picture saved."].Value;
        return RedirectToAction(nameof(Edit), new { id = pic.BannerId });
    }

    /// <summary>direction -1 = earlier, +1 = later.</summary>
    [HttpPost]
    public async Task<IActionResult> MoveImage(int imageId, int direction)
    {
        var pic = await db.BannerImages.FindAsync(imageId);
        if (pic is null) return NotFound();
        var all = await db.BannerImages.Where(i => i.BannerId == pic.BannerId).OrderBy(i => i.SortOrder).ThenBy(i => i.BannerImageId).ToListAsync();
        var at = all.FindIndex(i => i.BannerImageId == imageId);
        var to = at + Math.Sign(direction);
        if (to >= 0 && to < all.Count) (all[at], all[to]) = (all[to], all[at]);
        for (var n = 0; n < all.Count; n++) all[n].SortOrder = n;
        await db.SaveChangesAsync();
        return RedirectToAction(nameof(Edit), new { id = pic.BannerId });
    }

    [HttpPost]
    public async Task<IActionResult> DeleteImage(int imageId)
    {
        var pic = await db.BannerImages.FindAsync(imageId);
        if (pic is null) return NotFound();
        images.Delete(pic.ImageUrl);
        await db.BannerRequestItems.Where(r => r.BannerImageId == imageId).ExecuteUpdateAsync(s => s.SetProperty(r => r.BannerImageId, (int?)null));
        db.BannerImages.Remove(pic);
        await db.SaveChangesAsync();
        TempData["Success"] = L["Picture removed."].Value;
        return RedirectToAction(nameof(Edit), new { id = pic.BannerId });
    }

    [HttpPost]
    public async Task<IActionResult> Delete(int id)
    {
        var b = await db.Banners.Include(x => x.Images).FirstOrDefaultAsync(x => x.BannerId == id);
        if (b is null) return NotFound();
        images.Delete(b.ImageUrl);
        images.Delete(b.BackgroundImageUrl);
        foreach (var i in b.Images) images.Delete(i.ImageUrl);
        var pictureIds = b.Images.Select(i => i.BannerImageId).ToList();
        await db.BannerRequestItems.Where(r => r.BannerImageId != null && pictureIds.Contains(r.BannerImageId.Value)).ExecuteUpdateAsync(s => s.SetProperty(r => r.BannerImageId, (int?)null));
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
