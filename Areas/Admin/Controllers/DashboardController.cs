using OnlineStore.Helpers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Data;
using OnlineStore.Models;
using OnlineStore.Models.ViewModels;

namespace OnlineStore.Areas.Admin.Controllers;

[Area("Admin"), Authorize(Roles = Roles.Admin)]
[Authorize(Policy = StaffPolicies.AnyMember)]
public class DashboardController(ApplicationDbContext db, Microsoft.Extensions.Localization.IStringLocalizer<OnlineStore.Localization.SharedResource> L,
    OnlineStore.Services.IBackupStatus backups, IAuthorizationService authorization) : Controller
{
    public async Task<IActionResult> Index()
    {
        // Only full admins run the server, so only they see the backup state (and the nagging when backups are not set up).
        if ((await authorization.AuthorizeAsync(User, StaffPolicies.FullAdmin)).Succeeded) ViewData["Backup"] = await backups.GetAsync();
        var monthStart = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var paid = db.Payments.Where(p => p.Status == PaymentStatus.Paid);
        var sold = db.OrderItems.Where(i => i.FulfilmentStatus != FulfilmentStatus.Cancelled && i.Order!.Status != OrderStatus.Cancelled);

        ViewData["DisputedReturns"] = await db.ReturnRequests.CountAsync(r => r.Status == ReturnStatus.Disputed);
        var byStatus = await db.Orders.GroupBy(o => o.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync();
        var top = await sold.GroupBy(i => i.ProductName)
            .Select(g => new { Name = g.Key, Units = g.Sum(i => i.Quantity), Revenue = g.Sum(i => i.UnitPrice * i.Quantity) })
            .OrderByDescending(x => x.Revenue).Take(5).ToListAsync();

        return View(new AdminDashboardViewModel
        {
            Products = await db.Products.CountAsync(),
            Buyers = await UsersInRole(Roles.Buyer).CountAsync(),
            Sellers = await db.Users.CountAsync(u => u.SellerStatus == SellerStatus.Approved),
            SellersPending = await db.Users.CountAsync(u => u.SellerStatus == SellerStatus.Pending),
            OrdersPending = await db.Orders.CountAsync(o => o.Status == OrderStatus.Pending),
            PaymentsToVerify = await db.Payments.CountAsync(p => p.PaymentMethod == PaymentMethod.BankTransfer && p.Status == PaymentStatus.Pending && p.Order!.Status != OrderStatus.Cancelled),
            SalesTotal = await paid.SumAsync(p => (decimal?)p.Amount) ?? 0,
            SalesThisMonth = await paid.Where(p => p.PaidAtUtc >= monthStart).SumAsync(p => (decimal?)p.Amount) ?? 0,
            OrdersByStatus = byStatus.ToDictionary(x => x.Key, x => x.Count),
            // Commission is earned on delivered lines (it stays with the marketplace when the seller is paid).
            CommissionThisMonth = await db.OrderItems.Where(i => i.FulfilmentStatus == FulfilmentStatus.Delivered && i.DeliveredAtUtc >= monthStart).SumAsync(i => (decimal?)i.CommissionAmount) ?? 0,
            PayoutsRequested = await db.SellerPayouts.CountAsync(p => p.Status == PayoutStatus.Requested),
            PayoutsRequestedAmount = await db.SellerPayouts.Where(p => p.Status == PayoutStatus.Requested).SumAsync(p => (decimal?)p.Amount) ?? 0,
            RefundsDue = await db.Payments.CountAsync(p => p.RefundDue > 0),
            RefundsDueAmount = await db.Payments.SumAsync(p => (decimal?)p.RefundDue) ?? 0,
            OnlinePaidToday = await db.Payments.Where(p => (p.PaymentMethod == PaymentMethod.Card || p.PaymentMethod == PaymentMethod.Khqr) && p.Status == PaymentStatus.Paid && p.PaidAtUtc >= DateTime.UtcNow.Date).SumAsync(p => (decimal?)p.Amount) ?? 0,
            Reviews = await db.Reviews.CountAsync(r => !r.IsHidden),
            AverageRating = (decimal)(await db.Reviews.Where(r => !r.IsHidden).AverageAsync(r => (double?)r.Rating) ?? 0),
            ActiveCoupons = await db.Coupons.CountAsync(c => c.IsActive && (c.EndsAtUtc == null || c.EndsAtUtc > DateTime.UtcNow)),
            TopProducts = top.Select(t => (t.Name, t.Units, t.Revenue)).ToList(),
            RecentOrders = await db.Orders.AsNoTracking().Include(o => o.Buyer).Include(o => o.Payment).Include(o => o.Items)
                .OrderByDescending(o => o.CreatedAtUtc).Take(8).ToListAsync()
        });
    }

    /// <summary>Data for the dashboard charts (reloaded live when orders change).</summary>
    [HttpGet]
    public async Task<IActionResult> ChartData(int days = 30)
    {
        var (fromUtc, list) = ChartSeries.Range(days);
        var paid = await db.Payments.AsNoTracking().Where(p => p.PaidAtUtc >= fromUtc && (p.Status == PaymentStatus.Paid || p.Status == PaymentStatus.Refunded))
            .Select(p => new { At = p.PaidAtUtc!.Value, p.Amount, p.PaymentMethod }).ToListAsync();
        var orders = await db.Orders.AsNoTracking().Where(o => o.CreatedAtUtc >= fromUtc).Select(o => new { o.CreatedAtUtc, o.Status, o.Province }).ToListAsync();
        var byProvince = orders.Where(o => o.Province != null && o.Status != OrderStatus.Cancelled).GroupBy(o => o.Province!)
            .Select(g => (Name: g.Key, Count: g.Count())).OrderByDescending(x => x.Count).Take(10).ToList();
        var online = new[] { PaymentMethod.Card, PaymentMethod.Khqr };

        var statuses = Enum.GetValues<OrderStatus>();
        var monthStart = new DateTime(DateTime.Now.Year, DateTime.Now.Month, 1).AddMonths(-5);
        var commission = await db.OrderItems.AsNoTracking()
            .Where(i => i.FulfilmentStatus == FulfilmentStatus.Delivered && i.DeliveredAtUtc >= monthStart.ToUniversalTime())
            .Select(i => new { At = i.DeliveredAtUtc!.Value, i.CommissionAmount }).ToListAsync();
        var months = Enumerable.Range(0, 6).Select(k => monthStart.AddMonths(k)).ToList();
        var top = await db.OrderItems.AsNoTracking()
            .Where(i => i.FulfilmentStatus != FulfilmentStatus.Cancelled && i.Order!.Status != OrderStatus.Cancelled && i.Order.CreatedAtUtc >= fromUtc)
            .GroupBy(i => i.ProductName).Select(g => new { Name = g.Key, Revenue = g.Sum(i => i.UnitPrice * i.Quantity) })
            .OrderByDescending(x => x.Revenue).Take(6).ToListAsync();

        return Json(new
        {
            labels = list.Select(d => d.ToDayMonth()),
            sales = ChartSeries.Sum(paid, list, p => p.At, p => p.Amount),
            online = ChartSeries.Sum(paid.Where(p => online.Contains(p.PaymentMethod)), list, p => p.At, p => p.Amount),
            orders = ChartSeries.Count(orders, list, o => o.CreatedAtUtc),
            status = new
            {
                labels = statuses.Select(s => s.Localized(L)),
                counts = statuses.Select(s => orders.Count(o => o.Status == s)),
                colors = new[] { "#ffc107", "#0dcaf0", "#0d6efd", "#198754", "#adb5bd" }
            },
            commission = new
            {
                labels = months.Select(m => m.ToString(System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh" ? "yyyy年M月" : "MMM yyyy", System.Globalization.CultureInfo.CurrentCulture)),
                values = months.Select(m => commission.Where(c => c.At.ToLocalTime() >= m && c.At.ToLocalTime() < m.AddMonths(1)).Sum(c => c.CommissionAmount))
            },
            top = new { labels = top.Select(t => t.Name), values = top.Select(t => t.Revenue) },
            provinces = new { labels = byProvince.Select(p => L[p.Name].Value), values = byProvince.Select(p => p.Count) },
            text = new { provinceOrders = L["Orders"].Value, sales = L["Payments received"].Value, online = L["of which KHQR / card"].Value, orders = L["Orders"].Value, commission = L["Commission"].Value, revenue = L["Revenue"].Value }
        });
    }

    private IQueryable<ApplicationUser> UsersInRole(string role)
    {
        var roleId = db.Roles.Where(r => r.Name == role).Select(r => r.Id);
        return db.Users.Where(u => db.UserRoles.Any(ur => ur.UserId == u.Id && roleId.Contains(ur.RoleId)));
    }
}
