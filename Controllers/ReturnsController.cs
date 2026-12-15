using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using OnlineStore.Data;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Controllers;

public class ReturnCreateModel
{
    public int OrderItemId { get; set; }
    [Range(1, 1000)] public int Quantity { get; set; } = 1;
    public ReturnReason? Reason { get; set; }
    [StringLength(1000)] public string? Description { get; set; }
}

/// <summary>Buyer side of "return this item / report a problem" after delivery.</summary>
[Authorize(Roles = Roles.Buyer)]
public class ReturnsController(ApplicationDbContext db, IReturnService returns, IReturnPhotos photos, UserManager<ApplicationUser> userManager,
    IOptions<StoreSettings> store, IStringLocalizer<SharedResource> L) : Controller
{
    private string UserId => userManager.GetUserId(User)!;

    public async Task<IActionResult> Index()
    {
        var list = await db.ReturnRequests.AsNoTracking().Include(r => r.Seller).Include(r => r.OrderItem).ThenInclude(i => i!.Order)
            .Where(r => r.BuyerId == UserId).OrderByDescending(r => r.CreatedAtUtc).ToListAsync();
        ViewData["Settings"] = store.Value;
        return View(list);
    }

    private Task<OrderItem?> ItemAsync(int orderItemId) => db.OrderItems.AsNoTracking().Include(i => i.Order).Include(i => i.Seller).Include(i => i.Returns)
        .FirstOrDefaultAsync(i => i.OrderItemId == orderItemId && i.Order!.BuyerId == UserId);

    [HttpGet]
    public async Task<IActionResult> Create(int itemId)
    {
        var item = await ItemAsync(itemId);
        if (item is null) return NotFound();
        var (why, max) = returns.Eligibility(item);
        if (why is not null)
        {
            TempData["Error"] = why;
            return RedirectToAction("Details", "Orders", new { id = item.OrderId });
        }
        ViewData["Item"] = item; ViewData["Max"] = max;
        return View(new ReturnCreateModel { OrderItemId = itemId, Quantity = max == 1 ? 1 : 1 });
    }

    [HttpPost, RequestSizeLimit(20 * 1024 * 1024)]
    public async Task<IActionResult> Create(ReturnCreateModel model, List<IFormFile>? files)
    {
        var item = await ItemAsync(model.OrderItemId);
        if (item is null) return NotFound();
        if (model.Reason is null) ModelState.AddModelError(string.Empty, L["Please choose what is wrong."]);
        if (ModelState.IsValid)
        {
            var r = await returns.CreateAsync(UserId, model.OrderItemId, model.Quantity, model.Reason!.Value, model.Description ?? "", files ?? []);
            if (r.Succeeded)
            {
                TempData["Success"] = L["Your return request was sent to the store. They have {0} days to answer.", store.Value.ReturnAnswerDays].Value;
                return RedirectToAction(nameof(Details), new { id = r.Value });
            }
            ModelState.AddModelError(string.Empty, r.Error!);
        }
        var (why, max) = returns.Eligibility(item);
        if (why is not null) { TempData["Error"] = why; return RedirectToAction("Details", "Orders", new { id = item.OrderId }); }
        ViewData["Item"] = item; ViewData["Max"] = max;
        return View(model);
    }

    public async Task<IActionResult> Details(int id)
    {
        var r = await ReturnQueries.Full(db).FirstOrDefaultAsync(x => x.ReturnRequestId == id && x.BuyerId == UserId);
        if (r is null) return NotFound();
        ViewData["CanDispute"] = returns.CanDispute(r);
        ViewData["Settings"] = store.Value;
        return View(r);
    }

    [HttpPost]
    public async Task<IActionResult> Cancel(int id)
    {
        var r = await returns.CancelAsync(id, UserId);
        TempData[r.Succeeded ? "Success" : "Error"] = r.Succeeded ? L["Your return request was withdrawn."].Value : r.Error;
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> Dispute(int id, [StringLength(500)] string? note)
    {
        var r = await returns.DisputeAsync(id, UserId, note);
        TempData[r.Succeeded ? "Success" : "Error"] = r.Succeeded ? L["The marketplace team will look at your request and decide."].Value : r.Error;
        return RedirectToAction(nameof(Details), new { id });
    }

    public async Task<IActionResult> Photo(int id, int n)
    {
        var r = await db.ReturnRequests.AsNoTracking().FirstOrDefaultAsync(x => x.ReturnRequestId == id && x.BuyerId == UserId);
        return ReturnQueries.PhotoResult(this, photos, r, n);
    }
}

public static class ReturnQueries
{
    public static IQueryable<ReturnRequest> Full(ApplicationDbContext db) => db.ReturnRequests.AsNoTracking()
        .Include(r => r.Buyer).Include(r => r.Seller)
        .Include(r => r.OrderItem).ThenInclude(i => i!.Order).ThenInclude(o => o!.Payment)
        .Include(r => r.OrderItem).ThenInclude(i => i!.Product).ThenInclude(p => p!.Images);

    public static IActionResult PhotoResult(Controller c, IReturnPhotos photos, ReturnRequest? r, int n)
    {
        if (r is null || n < 0 || n >= r.PhotoList.Length) return c.NotFound();
        var file = photos.Open(r.PhotoList[n]);
        if (file is null) return c.NotFound();
        c.Response.Headers.CacheControl = "private, max-age=3600";
        return c.File(file.Value.Stream, file.Value.ContentType);
    }
}
