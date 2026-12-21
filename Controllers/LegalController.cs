using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace OnlineStore.Controllers;

/// <summary>Privacy Policy and Terms of Use (public pages; Google and Facebook sign-in also ask for the privacy address).</summary>
[AllowAnonymous]
public class LegalController : Controller
{
    [HttpGet("/privacy")] public IActionResult Privacy() => View();
    [HttpGet("/terms")] public IActionResult Terms() => View();
}
