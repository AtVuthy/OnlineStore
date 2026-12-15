using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using OnlineStore.Localization;
using OnlineStore.Models;

namespace OnlineStore.Areas.Driver.Controllers;

/// <summary>Vehicle, plate number and the provinces the driver covers (name and phone are in My Profile).</summary>
[Area("Driver"), Authorize(Roles = Roles.Driver)]
public class ProfileController(UserManager<ApplicationUser> userManager, IStringLocalizer<SharedResource> L) : Controller
{
    public async Task<IActionResult> Index() => View(await userManager.GetUserAsync(User));

    [HttpPost]
    public async Task<IActionResult> Index(VehicleType? vehicleType, string? vehiclePlate, List<string>? provinces)
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null) return Challenge();
        var list = (provinces ?? []).Where(Provinces.IsValid).Distinct().ToList();
        if (vehicleType is null || string.IsNullOrWhiteSpace(vehiclePlate) || vehiclePlate.Length > 20 || list.Count == 0)
        {
            TempData["Error"] = L["Please choose your vehicle, enter the plate number and at least one province."].Value;
            return RedirectToAction(nameof(Index));
        }
        user.VehicleType = vehicleType; user.VehiclePlate = vehiclePlate.Trim().ToUpperInvariant(); user.DriverProvinces = string.Join(';', list);
        await userManager.UpdateAsync(user);
        TempData["Success"] = L["Your driver details were saved."].Value;
        return RedirectToAction(nameof(Index));
    }
}
