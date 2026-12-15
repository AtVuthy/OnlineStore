using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using OnlineStore.Data;
using OnlineStore.Localization;
using OnlineStore.Models;

namespace OnlineStore.Areas.Admin.Controllers;

/// <summary>Delivery companies sellers choose from when they ship.</summary>
[Area("Admin"), Authorize(Roles = Roles.Admin)]
[Authorize(Policy = StaffPolicies.Catalogue)]
public class CouriersController(ApplicationDbContext db, IStringLocalizer<SharedResource> L) : Controller
{
    public async Task<IActionResult> Index()
    {
        ViewData["Parcels"] = await db.OrderItems.Where(i => i.CourierId != null)
            .GroupBy(i => i.CourierId!.Value).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        return View(await db.Couriers.AsNoTracking().OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ToListAsync());
    }

    [HttpPost]
    public async Task<IActionResult> Save(Courier input)
    {
        input.Name = input.Name?.Trim() ?? "";
        input.TrackingUrl = string.IsNullOrWhiteSpace(input.TrackingUrl) ? null : input.TrackingUrl.Trim();
        if (input.Name.Length is 0 or > 80) { TempData["Error"] = L["Please enter the courier name."].Value; return RedirectToAction(nameof(Index)); }
        if (input.TrackingUrl is not null && (!input.TrackingUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || !Uri.IsWellFormedUriString(input.TrackingUrl.Replace("{0}", "X"), UriKind.Absolute)))
        { TempData["Error"] = L["The tracking page must be a web address starting with https://"].Value; return RedirectToAction(nameof(Index)); }
        if (await db.Couriers.AnyAsync(c => c.Name == input.Name && c.CourierId != input.CourierId))
        { TempData["Error"] = L["\"{0}\" already exists.", input.Name].Value; return RedirectToAction(nameof(Index)); }

        var c = input.CourierId == 0 ? db.Couriers.Add(new Courier()).Entity : await db.Couriers.FindAsync(input.CourierId);
        if (c is null) return NotFound();
        c.Name = input.Name; c.Phone = input.Phone?.Trim(); c.TrackingUrl = input.TrackingUrl;
        c.IsOwnDelivery = input.IsOwnDelivery; c.IsActive = input.IsActive; c.SortOrder = input.SortOrder;
        await db.SaveChangesAsync();
        TempData["Success"] = L["\"{0}\" was saved.", c.Name].Value;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Delete(int id)
    {
        var c = await db.Couriers.FindAsync(id);
        if (c is null) return NotFound();
        if (await db.OrderItems.AnyAsync(i => i.CourierId == id))
        {
            c.IsActive = false; // keep the name on old orders
            TempData["Warning"] = L["\"{0}\" was used on orders, so it was switched off instead of deleted.", c.Name].Value;
        }
        else
        {
            db.Couriers.Remove(c);
            TempData["Success"] = L["\"{0}\" was deleted.", c.Name].Value;
        }
        await db.SaveChangesAsync();
        return RedirectToAction(nameof(Index));
    }
}
