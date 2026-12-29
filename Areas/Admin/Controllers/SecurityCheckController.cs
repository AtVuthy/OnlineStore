using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Areas.Admin.Controllers;

/// <summary>Admin → Security check: green / yellow / red view of the live site's safety settings. Read-only.</summary>
[Area("Admin"), Authorize(Roles = Roles.Admin)]
[Authorize(Policy = StaffPolicies.FullAdmin)]
public class SecurityCheckController(ISecurityCheck check) : Controller
{
    public async Task<IActionResult> Index() => View(await check.RunAsync(Request.IsHttps));
}
