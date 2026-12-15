using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Localization;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Areas.Admin.Controllers;

/// <summary>Full admins manage the team: add staff, choose their areas, remove them.</summary>
[Area("Admin"), Authorize(Roles = Roles.Admin)]
[Authorize(Policy = StaffPolicies.FullAdmin)]
public class TeamController(ITeamService team, UserManager<ApplicationUser> users, INotifier notifier, IStringLocalizer<SharedResource> L) : Controller
{
    private static StaffArea Combine(List<StaffArea>? areas) => (areas ?? []).Aggregate(StaffArea.None, (a, b) => a | b);

    public async Task<IActionResult> Index()
    {
        ViewData["MeId"] = users.GetUserId(User);
        return View(await team.ListAsync());
    }

    [HttpPost]
    public async Task<IActionResult> Add(string email, string fullName, bool full, List<StaffArea>? areas)
    {
        var r = await team.AddAsync(email, fullName, full, Combine(areas));
        if (!r.Succeeded) { TempData["Error"] = r.Error; return RedirectToAction(nameof(Index)); }
        await SendLink(r.Value!);
        TempData["Success"] = (string)L["{0} was added. We e-mailed them a link to choose a password.", r.Value!.FullName];
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> SetAccess(string id, bool full, List<StaffArea>? areas)
    {
        var r = await team.SetAccessAsync(users.GetUserId(User)!, id, full, Combine(areas));
        if (r.Succeeded) TempData["Success"] = (string)L["Access saved. It works at once."]; else TempData["Error"] = r.Error;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Remove(string id)
    {
        var r = await team.RemoveAsync(users.GetUserId(User)!, id);
        if (r.Succeeded) TempData["Success"] = (string)L["Removed from the team. The account is locked."]; else TempData["Error"] = r.Error;
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Sends the "choose your password" link again (it works for 2 hours).</summary>
    [HttpPost]
    public async Task<IActionResult> SendLink(string id)
    {
        var u = await users.FindByIdAsync(id);
        if (u is null || !await users.IsInRoleAsync(u, Roles.Admin)) return NotFound();
        await SendLink(u);
        TempData["Success"] = (string)L["We e-mailed {0} a new link.", u.FullName];
        return RedirectToAction(nameof(Index));
    }

    private async Task SendLink(ApplicationUser u)
    {
        var token = WebEncoders.Base64UrlEncode(System.Text.Encoding.UTF8.GetBytes(await users.GeneratePasswordResetTokenAsync(u)));
        var path = Url.Action("ResetPassword", "Account", new { area = "", email = u.Email, token })!;
        await notifier.StaffInviteAsync(u.Id, path);
    }
}
