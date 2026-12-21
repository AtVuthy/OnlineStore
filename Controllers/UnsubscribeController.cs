using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using OnlineStore.Services;

namespace OnlineStore.Controllers;

/// <summary>
/// The unsubscribe link in marketing e-mails. Opening the link only asks "are you sure?" (mail scanners open links, so a GET must not change anything).
/// The button, or the mail program's own one-click "Unsubscribe" (it POSTs to the same address), switches the e-mails off.
/// The signed token in the address is the proof of who asked, so no log-in is needed.
/// </summary>
[AllowAnonymous, EnableRateLimiting(RequestLimits.Forms)]
public class UnsubscribeController(IUnsubscribeService unsubscribe) : Controller
{
    [HttpGet("/unsubscribe/{token}")]
    public async Task<IActionResult> Confirm(string token)
    {
        var what = await unsubscribe.DescribeAsync(token);
        ViewData["Token"] = token;
        return what is null ? View("Invalid") : View("Confirm", what);
    }

    [HttpPost("/unsubscribe/{token}"), IgnoreAntiforgeryToken]
    public async Task<IActionResult> Apply(string token)
    {
        var done = await unsubscribe.ApplyAsync(token);
        return done is null ? View("Invalid") : View("Done", done);
    }
}
