using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using OnlineStore.Data;
using OnlineStore.Localization;
using OnlineStore.Models;

namespace OnlineStore.Services;

/// <summary>Products that buyers reported, grouped for the admin.</summary>
public record ReportedProduct(Product Product, List<ProductReport> Reports)
{
    public DateTime Latest => Reports.Max(r => r.CreatedAtUtc);
}

/// <summary>Buyers report fake, wrong or forbidden products; admins dismiss the reports or hide the product.</summary>
public interface IProductReportService
{
    Task<ServiceResult> ReportAsync(string userId, int productId, ReportReason reason, string? details);
    Task<bool> HasReportedAsync(string userId, int productId);
    Task<int> OpenCountAsync();
    /// <summary>Products with open reports, most reported first.</summary>
    Task<List<ReportedProduct>> OpenAsync();
    Task<List<ProductReport>> HandledAsync(int take = 200);
    Task<ServiceResult> DismissAsync(int productId, string adminId, string? note);
    /// <summary>Hides the product (only an admin can list it again), closes its open reports and tells the seller.</summary>
    Task<ServiceResult> HideAsync(int productId, string adminId, string? note);
}

public class ProductReportService(ApplicationDbContext db, INotifier notifier, IStringLocalizer<SharedResource> L) : IProductReportService
{
    public const int MaxPerDay = 10;     // per buyer
    public const int MaxDetails = 1000;

    public async Task<ServiceResult> ReportAsync(string userId, int productId, ReportReason reason, string? details)
    {
        if (!Enum.IsDefined(reason)) return ServiceResult.Fail(L["Please choose a reason."]);
        details = string.IsNullOrWhiteSpace(details) ? null : details.Trim();
        if (details?.Length > MaxDetails) return ServiceResult.Fail(L["Please keep the details under {0} characters.", MaxDetails]);
        if (reason == ReportReason.Other && (details is null || details.Length < 5)) return ServiceResult.Fail(L["Please tell us what is wrong."]);
        var product = await db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.ProductId == productId && p.IsActive);
        if (product is null) return ServiceResult.Fail(L["Product not found."]);
        if (product.SellerId == userId) return ServiceResult.Fail(L["You can't report your own product."]);
        if (await HasReportedAsync(userId, productId)) return ServiceResult.Fail(L["You have already reported this product. Thank you."]);
        var since = DateTime.UtcNow.AddDays(-1);
        if (await db.ProductReports.CountAsync(r => r.ReporterId == userId && r.CreatedAtUtc > since) >= MaxPerDay)
            return ServiceResult.Fail(L["You have sent many reports today. Please try again tomorrow."]);
        db.ProductReports.Add(new ProductReport { ProductId = productId, ReporterId = userId, Reason = reason, Details = details });
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException) { return ServiceResult.Fail(L["You have already reported this product. Thank you."]); }   // double click
        return ServiceResult.Ok();
    }

    public Task<bool> HasReportedAsync(string userId, int productId) =>
        db.ProductReports.AnyAsync(r => r.ReporterId == userId && r.ProductId == productId);

    public Task<int> OpenCountAsync() =>
        db.ProductReports.Where(r => r.Status == ReportStatus.Open).Select(r => r.ProductId).Distinct().CountAsync();

    public async Task<List<ReportedProduct>> OpenAsync()
    {
        var reports = await db.ProductReports.AsNoTracking().Include(r => r.Reporter).Include(r => r.Product!).ThenInclude(p => p.Seller)
            .Where(r => r.Status == ReportStatus.Open).OrderByDescending(r => r.CreatedAtUtc).Take(2000).ToListAsync();
        return reports.GroupBy(r => r.ProductId).Select(g => new ReportedProduct(g.First().Product!, g.ToList()))
            .OrderByDescending(g => g.Reports.Count).ThenByDescending(g => g.Latest).ToList();
    }

    public Task<List<ProductReport>> HandledAsync(int take = 200) =>
        db.ProductReports.AsNoTracking().Include(r => r.Product).Include(r => r.Reporter).Include(r => r.HandledBy)
            .Where(r => r.Status != ReportStatus.Open).OrderByDescending(r => r.HandledAtUtc).Take(take).ToListAsync();

    public Task<ServiceResult> DismissAsync(int productId, string adminId, string? note) => Close(productId, adminId, note, ReportStatus.Dismissed);

    public async Task<ServiceResult> HideAsync(int productId, string adminId, string? note)
    {
        var product = await db.Products.FirstOrDefaultAsync(p => p.ProductId == productId);
        if (product is null) return ServiceResult.Fail(L["Product not found."]);
        note = Clean(note);
        product.IsActive = false;
        product.HiddenByAdmin = true;
        product.HiddenReason = note ?? L["Hidden after reports from buyers."].Value;
        var r = await Close(productId, adminId, note, ReportStatus.Hidden, allowNone: true);
        if (!r.Succeeded) return r;
        await notifier.ProductHiddenAsync(productId);
        return ServiceResult.Ok();
    }

    private async Task<ServiceResult> Close(int productId, string adminId, string? note, ReportStatus status, bool allowNone = false)
    {
        var open = await db.ProductReports.Where(r => r.ProductId == productId && r.Status == ReportStatus.Open).ToListAsync();
        if (open.Count == 0 && !allowNone) return ServiceResult.Fail(L["These reports were already handled."]);
        foreach (var r in open)
        {
            r.Status = status; r.HandledById = adminId; r.HandledAtUtc = DateTime.UtcNow; r.AdminNote = Clean(note);
        }
        await db.SaveChangesAsync();
        return ServiceResult.Ok();
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : (s.Trim().Length > 500 ? s.Trim()[..500] : s.Trim());
}
