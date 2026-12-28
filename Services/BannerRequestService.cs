using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using OnlineStore.Data;
using OnlineStore.Localization;
using OnlineStore.Models;

namespace OnlineStore.Services;

public interface IBannerRequestService
{
    /// <summary>A seller asks for one of their products to be shown in a home page banner.</summary>
    Task<ServiceResult<BannerRequest>> SubmitAsync(string sellerId, int productId, string? note, IFormFile? picture);
    Task<ServiceResult> CancelAsync(string sellerId, int requestId);
    /// <summary>The admin puts the product into the chosen picture-style banner as a new picture.</summary>
    Task<ServiceResult> ApproveAsync(int requestId, int bannerId, string adminName);
    Task<ServiceResult> RejectAsync(int requestId, string? note, string adminName);
}

public class BannerRequestService(ApplicationDbContext db, IImageStorage images, INotifier notifier, IStringLocalizer<SharedResource> L) : IBannerRequestService
{
    private static string? Clean(string? s, int max) => string.IsNullOrWhiteSpace(s) ? null : s.Trim()[..Math.Min(max, s.Trim().Length)];

    public async Task<ServiceResult<BannerRequest>> SubmitAsync(string sellerId, int productId, string? note, IFormFile? picture)
    {
        var seller = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == sellerId);
        if (seller is null || seller.SellerStatus != SellerStatus.Approved) return ServiceResult<BannerRequest>.Fail(L["Only approved stores can ask for a banner place."]);
        var product = await db.Products.AsNoTracking().Include(p => p.Seller).FirstOrDefaultAsync(p => p.ProductId == productId && p.SellerId == sellerId);
        if (product is null) return ServiceResult<BannerRequest>.Fail(L["Please choose one of your products."]);
        if (!ProductQueries.IsVisible.Compile()(product)) return ServiceResult<BannerRequest>.Fail(L["This product is not shown to buyers, so it cannot be promoted."]);
        var pending = await db.BannerRequests.Where(r => r.SellerId == sellerId && r.Status == BannerRequestStatus.Pending).Select(r => r.ProductId).ToListAsync();
        if (pending.Contains(productId)) return ServiceResult<BannerRequest>.Fail(L["You already asked for this product. Please wait for the answer."]);
        if (pending.Count >= BannerRequest.MaxPendingPerSeller) return ServiceResult<BannerRequest>.Fail(L["You can have {0} requests waiting at the same time.", BannerRequest.MaxPendingPerSeller]);

        string? url = null;
        if (picture is { Length: > 0 })
        {
            var (saved, error) = await images.SaveProductImageAsync(picture);
            if (error is not null) return ServiceResult<BannerRequest>.Fail(error);
            url = saved;
        }
        else if (string.IsNullOrEmpty(product.ImageUrl))
            return ServiceResult<BannerRequest>.Fail(L["This product has no photo. Please upload a picture for the banner."]);

        var r = new BannerRequest { SellerId = sellerId, ProductId = productId, ImageUrl = url, Note = Clean(note, 300) };
        db.BannerRequests.Add(r);
        await db.SaveChangesAsync();
        await notifier.BannerRequestSubmittedAsync(r.BannerRequestId);
        return ServiceResult<BannerRequest>.Ok(r);
    }

    public async Task<ServiceResult> CancelAsync(string sellerId, int requestId)
    {
        var r = await db.BannerRequests.FirstOrDefaultAsync(x => x.BannerRequestId == requestId && x.SellerId == sellerId);
        if (r is null) return ServiceResult.Fail(L["Request not found."]);
        if (r.Status != BannerRequestStatus.Pending) return ServiceResult.Fail(L["Only a request that is still waiting can be cancelled."]);
        r.Status = BannerRequestStatus.Cancelled;
        images.Delete(r.ImageUrl); r.ImageUrl = null;
        await db.SaveChangesAsync();
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> ApproveAsync(int requestId, int bannerId, string adminName)
    {
        var r = await db.BannerRequests.Include(x => x.Product).FirstOrDefaultAsync(x => x.BannerRequestId == requestId);
        if (r is null) return ServiceResult.Fail(L["Request not found."]);
        if (r.Status != BannerRequestStatus.Pending) return ServiceResult.Fail(L["This request was already answered."]);
        var banner = await db.Banners.Include(b => b.Images).FirstOrDefaultAsync(b => b.BannerId == bannerId);
        if (banner is null) return ServiceResult.Fail(L["Please choose a banner."]);
        if (banner.Style == BannerStyle.Classic) return ServiceResult.Fail(L["Please choose a banner with a picture style (A to E)."]);
        if (banner.Images.Count >= Banner.MaxImages) return ServiceResult.Fail(L["That banner is full ({0} pictures). Choose another one.", Banner.MaxImages]);
        var product = r.Product!;
        if (!await db.Products.Where(p => p.ProductId == product.ProductId).Where(ProductQueries.IsVisible).AnyAsync())
            return ServiceResult.Fail(L["This product is no longer shown to buyers."]);

        var url = r.ImageUrl ?? images.Copy(product.ImageUrl);
        if (url is null) return ServiceResult.Fail(L["There is no picture for this request."]);
        var pic = new BannerImage
        {
            BannerId = bannerId, ImageUrl = url, ProductId = product.ProductId,
            Title = product.ProductName[..Math.Min(80, product.ProductName.Length)],
            SortOrder = banner.Images.Count == 0 ? 0 : banner.Images.Max(i => i.SortOrder) + 1
        };
        db.BannerImages.Add(pic);
        r.Status = BannerRequestStatus.Approved;
        r.Banner = banner;
        r.ImageUrl = null;                       // the picture now belongs to the banner
        r.ReviewedBy = adminName; r.ReviewedAtUtc = DateTime.UtcNow; r.AdminNote = null;
        await db.SaveChangesAsync();
        r.BannerImageId = pic.BannerImageId;
        await db.SaveChangesAsync();
        await notifier.BannerRequestReviewedAsync(r.BannerRequestId);
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> RejectAsync(int requestId, string? note, string adminName)
    {
        var r = await db.BannerRequests.FirstOrDefaultAsync(x => x.BannerRequestId == requestId);
        if (r is null) return ServiceResult.Fail(L["Request not found."]);
        if (r.Status != BannerRequestStatus.Pending) return ServiceResult.Fail(L["This request was already answered."]);
        note = Clean(note, 500);
        if (note is null) return ServiceResult.Fail(L["Please write why, so the store can fix it."]);
        r.Status = BannerRequestStatus.Rejected;
        r.AdminNote = note; r.ReviewedBy = adminName; r.ReviewedAtUtc = DateTime.UtcNow;
        images.Delete(r.ImageUrl); r.ImageUrl = null;
        await db.SaveChangesAsync();
        await notifier.BannerRequestReviewedAsync(r.BannerRequestId);
        return ServiceResult.Ok();
    }
}
