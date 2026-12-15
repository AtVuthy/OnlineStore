using OnlineStore.Helpers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OnlineStore.Data;
using OnlineStore.Models;
using OnlineStore.Models.ViewModels;
using OnlineStore.Services;

namespace OnlineStore.Areas.Seller.Controllers;

[Area("Seller"), Authorize(Roles = Roles.Seller)]
public class DashboardController(ApplicationDbContext db, UserManager<ApplicationUser> userManager, IOptions<StoreSettings> settings,
    Microsoft.Extensions.Localization.IStringLocalizer<OnlineStore.Localization.SharedResource> L) : Controller
{
    /// <summary>Data for the seller's charts: sales and earnings per day, items by status, best sellers.</summary>
    [HttpGet]
    public async Task<IActionResult> ChartData(int days = 30)
    {
        var id = userManager.GetUserId(User)!;
        var (fromUtc, list) = ChartSeries.Range(days);
        var lines = await db.OrderItems.AsNoTracking()
            .Where(i => i.SellerId == id && i.Order!.CreatedAtUtc >= fromUtc && i.Order.Status != OrderStatus.Cancelled && i.FulfilmentStatus != FulfilmentStatus.Cancelled
                        && !((i.Order.Payment!.PaymentMethod == PaymentMethod.Card || i.Order.Payment.PaymentMethod == PaymentMethod.Khqr) && i.Order.Payment.Status == PaymentStatus.Pending))
            .Select(i => new { i.Order!.CreatedAtUtc, Sale = i.UnitPrice * i.Quantity, i.SellerEarning, i.FulfilmentStatus, i.ProductName, i.Quantity }).ToListAsync();
        var statuses = new[] { FulfilmentStatus.Pending, FulfilmentStatus.Shipped, FulfilmentStatus.Delivered };
        var top = lines.GroupBy(l => l.ProductName).Select(g => new { Name = g.Key, Units = g.Sum(x => x.Quantity) }).OrderByDescending(x => x.Units).Take(6).ToList();
        return Json(new
        {
            labels = list.Select(d => d.ToDayMonth()),
            sales = ChartSeries.Sum(lines, list, l => l.CreatedAtUtc, l => l.Sale),
            earnings = ChartSeries.Sum(lines, list, l => l.CreatedAtUtc, l => l.SellerEarning),
            status = new
            {
                labels = statuses.Select(s => s.Localized(L)),
                counts = statuses.Select(s => lines.Count(l => l.FulfilmentStatus == s)),
                colors = new[] { "#ffc107", "#0d6efd", "#198754" }
            },
            top = new { labels = top.Select(t => t.Name), values = top.Select(t => t.Units) },
            text = new { sales = L["Sales"].Value, earnings = L["You earn"].Value, units = L["Units sold"].Value }
        });
    }

    public async Task<IActionResult> Index()
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null) return Challenge();
        var id = user.Id;
        ViewData["ClosedUntil"] = user.ClosedUntilToday;
        ViewData["Followers"] = await db.StoreFollows.CountAsync(f => f.SellerId == id);
        var monthStart = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var delivered = db.OrderItems.Where(i => i.SellerId == id && i.FulfilmentStatus == FulfilmentStatus.Delivered);
        var low = settings.Value.LowStockThreshold;
        ViewData["OpenReturns"] = await db.ReturnRequests.CountAsync(r => r.SellerId == id && (r.Status == ReturnStatus.Requested || r.Status == ReturnStatus.Approved));

        return View(new SellerDashboardViewModel
        {
            Status = user.SellerStatus,
            StoreName = user.StoreName,
            ProductCount = await db.Products.CountAsync(p => p.SellerId == id),
            ListedCount = await db.Products.CountAsync(p => p.SellerId == id && p.IsActive),
            PendingItems = await db.OrderItems.CountAsync(i => i.SellerId == id && i.FulfilmentStatus == FulfilmentStatus.Pending && i.Order!.Status != OrderStatus.Cancelled && !((i.Order.Payment!.PaymentMethod == PaymentMethod.Card || i.Order.Payment.PaymentMethod == PaymentMethod.Khqr) && i.Order.Payment.Status == PaymentStatus.Pending)),
            ShippedItems = await db.OrderItems.CountAsync(i => i.SellerId == id && i.FulfilmentStatus == FulfilmentStatus.Shipped),
            SalesTotal = await delivered.SumAsync(i => (decimal?)i.SellerEarning) ?? 0,
            SalesThisMonth = await delivered.Where(i => i.DeliveredAtUtc >= monthStart).SumAsync(i => (decimal?)(i.UnitPrice * i.Quantity)) ?? 0,
            LowStock = await db.Products.AsNoTracking().Where(p => p.SellerId == id && p.IsActive && p.Stock <= low)
                .OrderBy(p => p.Stock).Take(10).ToListAsync(),
            ToShip = await db.OrderItems.AsNoTracking().Include(i => i.Order)
                .Where(i => i.SellerId == id && i.FulfilmentStatus == FulfilmentStatus.Pending && i.Order!.Status != OrderStatus.Cancelled && !((i.Order.Payment!.PaymentMethod == PaymentMethod.Card || i.Order.Payment.PaymentMethod == PaymentMethod.Khqr) && i.Order.Payment.Status == PaymentStatus.Pending))
                .OrderBy(i => i.Order!.CreatedAtUtc).Take(10).ToListAsync()
        });
    }
}
