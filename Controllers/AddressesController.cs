using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Controllers;

/// <summary>A buyer's saved delivery addresses.</summary>
[Authorize(Roles = Roles.Buyer)]
public class AddressesController(IAddressService addresses, UserManager<ApplicationUser> users, IStringLocalizer<SharedResource> L) : Controller
{
    private string Me => users.GetUserId(User)!;

    public async Task<IActionResult> Index() => View(await addresses.ListAsync(Me));

    public async Task<IActionResult> Create()
    {
        var list = await addresses.ListAsync(Me);
        if (list.Count >= SavedAddress.MaxPerBuyer)
        {
            TempData["Error"] = (string)L["You can keep up to {0} addresses. Please delete one first.", SavedAddress.MaxPerBuyer];
            return RedirectToAction(nameof(Index));
        }
        var u = await users.GetUserAsync(User);
        return View("Form", new SavedAddress
        {
            Label = list.Count == 0 ? L["Home"] : "", RecipientName = u?.FullName ?? "", Phone = u?.PhoneNumber ?? "",
            Province = Provinces.IsValid(u?.Province) ? u!.Province! : "", IsDefault = list.Count == 0
        });
    }

    [HttpPost]
    public Task<IActionResult> Create(SavedAddress input) => Save(input, null);

    public async Task<IActionResult> Edit(int id)
    {
        var a = await addresses.GetAsync(Me, id);
        return a is null ? NotFound() : View("Form", a);
    }

    [HttpPost]
    public Task<IActionResult> Edit(int id, SavedAddress input) => Save(input, id);

    private async Task<IActionResult> Save(SavedAddress input, int? id)
    {
        ModelState.Remove(nameof(SavedAddress.UserId));
        if (ModelState.IsValid)
        {
            var r = await addresses.SaveAsync(Me, input, id);
            if (r.Succeeded)
            {
                TempData["Success"] = (string)L["Address \"{0}\" saved.", r.Value!.Label];
                return RedirectToAction(nameof(Index));
            }
            ModelState.AddModelError(string.Empty, r.Error!);
        }
        input.SavedAddressId = id ?? 0;
        return View("Form", input);
    }

    [HttpPost]
    public async Task<IActionResult> Delete(int id)
    {
        var r = await addresses.DeleteAsync(Me, id);
        if (r.Succeeded) TempData["Success"] = (string)L["Address deleted."]; else TempData["Error"] = r.Error;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> MakeDefault(int id)
    {
        var r = await addresses.SetDefaultAsync(Me, id);
        if (r.Succeeded) TempData["Success"] = (string)L["This address is now used first at checkout."]; else TempData["Error"] = r.Error;
        return RedirectToAction(nameof(Index));
    }
}
