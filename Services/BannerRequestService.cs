using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using OnlineStore.Data;
using OnlineStore.Localization;
using OnlineStore.Models;

namespace OnlineStore.Services;

/// <summary>One product in a banner request, with the picture the seller chose for it (if any).</summary>
public record BannerRequestProduct(int ProductId, IFormFile? Picture);

public interface IBannerRequestService
{
    /// <summary>A seller asks for one or more of their products to be shown in a home page banner.</summary>
    Task<ServiceResult<BannerRequest>> SubmitAsync(string sellerId, IReadOnlyList<BannerRequestProduct> products, string? note);
    Task<ServiceResult> CancelAsync(string sellerId, int requestId);
    /// <summary>The admin puts all the products into the chosen picture-style banner as new pictures.
    /// <paramref name="fee"/> overrides the fee the seller was shown (0 = free); the fee is taken off the seller's next payout.</summary>
    Task<ServiceResult> ApproveAsync(int requestId, int bannerId, string adminName, decimal? fee = null);
    Task<ServiceResult> RejectAsync(int requestId, string? note, string adminName);
}

public class BannerRequestService(ApplicationDbContext db, IImageStorage images, INotifier notifier, IMarketplaceSettings settings, IStringLocalizer<SharedResource> L) : IBannerRequestService
{
    private static string? Clean(string? s, int max) => string.IsNullOrWhiteSpace(s) ? null : s.Trim()[..Math.Min(max, s.Trim().Length)];

    public async Task<ServiceResult<BannerRequest>> SubmitAsync(string sellerId, IReadOnlyList<BannerRequestProduct> products, string? note)
    {
        var ids = products.Select(p => p.ProductId).Distinct().ToList();
        if (ids.Count == 0) return ServiceResult<BannerRequest>.Fail(L["Please choose at least one product."]);
        if (ids.Count > BannerRequest.MaxProductsPerRequest) return ServiceResult<BannerRequest>.Fail(L["You can ask for up to {0} products in one request.", BannerRequest.MaxProductsPerRequest]);
        var seller = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == sellerId);
        if (seller is null || seller.SellerStatus != SellerStatus.Approved) return ServiceResult<BannerRequest>.Fail(L["Only approved stores can ask for a banner place."]);
        var found = await db.Products.AsNoTracking().Include(p => p.Seller).Where(p => p.SellerId == sellerId && ids.Contains(p.ProductId)).ToListAsync();
        if (found.Count != ids.Count) return ServiceResult<BannerRequest>.Fail(L["Please choose your own products."]);
        var visible = ProductQueries.IsVisible.Compile();
        if (found.Any(p => !visible(p))) return ServiceResult<BannerRequest>.Fail(L["A product you chose is not shown to buyers, so it cannot be promoted."]);
        var pendingRequests = await db.BannerRequests.Include(r => r.Items).Where(r => r.SellerId == sellerId && r.Status == BannerRequestStatus.Pending).ToListAsync();
        if (pendingRequests.SelectMany(r => r.Items).Any(i => ids.Contains(i.ProductId))) return ServiceResult<BannerRequest>.Fail(L["You already asked for one of these products. Please wait for the answer."]);
        if (pendingRequests.Count >= BannerRequest.MaxPendingPerSeller) return ServiceResult<BannerRequest>.Fail(L["You can have {0} requests waiting at the same time.", BannerRequest.MaxPendingPerSeller]);

        var r = new BannerRequest { SellerId = sellerId, Note = Clean(note, 300), FeePerProduct = Math.Round(Math.Max(0, (await settings.GetAsync()).BannerFeePerProduct), 2) };
        foreach (var id in ids)
        {
            var picture = products.First(p => p.ProductId == id).Picture;
            var item = new BannerRequestItem { ProductId = id };
            if (picture is { Length: > 0 })
            {
                var (saved, error) = await images.SaveProductImageAsync(picture);
                if (error is not null) { foreach (var done in r.Items) images.Delete(done.ImageUrl); return ServiceResult<BannerRequest>.Fail(error); }
                item.ImageUrl = saved;
            }
            else if (string.IsNullOrEmpty(found.First(p => p.ProductId == id).ImageUrl))
            {
                foreach (var done in r.Items) images.Delete(done.ImageUrl);
                return ServiceResult<BannerRequest>.Fail(L["\"{0}\" has no photo. Please upload a picture for it.", found.First(p => p.ProductId == id).ProductName]);
            }
            r.Items.Add(item);
        }
        db.BannerRequests.Add(r);
        await db.SaveChangesAsync();
        await notifier.BannerRequestSubmittedAsync(r.BannerRequestId);
        return ServiceResult<BannerRequest>.Ok(r);
    }

    public async Task<ServiceResult> CancelAsync(string sellerId, int requestId)
    {
        var r = await db.BannerRequests.Include(x => x.Items).FirstOrDefaultAsync(x => x.BannerRequestId == requestId && x.SellerId == sellerId);
        if (r is null) return ServiceResult.Fail(L["Request not found."]);
        if (r.Status != BannerRequestStatus.Pending) return ServiceResult.Fail(L["Only a request that is still waiting can be cancelled."]);
        r.Status = BannerRequestStatus.Cancelled;
        DropPictures(r);
        await db.SaveChangesAsync();
        return ServiceResult.Ok();
    }

    private void DropPictures(BannerRequest r)
    {
        foreach (var i in r.Items) { images.Delete(i.ImageUrl); i.ImageUrl = null; }
    }

    public async Task<ServiceResult> ApproveAsync(int requestId, int bannerId, string adminName, decimal? fee = null)
    {
        var r = await db.BannerRequests.Include(x => x.Items).ThenInclude(i => i.Product).FirstOrDefaultAsync(x => x.BannerRequestId == requestId);
        if (r is null) return ServiceResult.Fail(L["Request not found."]);
        if (r.Status != BannerRequestStatus.Pending) return ServiceResult.Fail(L["This request was already answered."]);
        if (r.Items.Count == 0) return ServiceResult.Fail(L["There is no picture for this request."]);
        var banner = await db.Banners.Include(b => b.Images).FirstOrDefaultAsync(b => b.BannerId == bannerId);
        if (banner is null) return ServiceResult.Fail(L["Please choose a banner."]);
        if (banner.Style == BannerStyle.Classic) return ServiceResult.Fail(L["Please choose a banner with a picture style (A to E)."]);
        if (banner.Images.Count + r.Items.Count > Banner.MaxImages)
            return ServiceResult.Fail(L["That banner has room for {0} more pictures, but this request has {1} products. Choose another banner.", Banner.MaxImages - banner.Images.Count, r.Items.Count]);
        var charge = Math.Round(fee ?? r.FeeQuote, 2);
        if (charge < 0 || charge > 100000) return ServiceResult.Fail(L["The fee must be 0 or more."]);
        var productIds = r.Items.Select(i => i.ProductId).ToList();
        var visibleCount = await db.Products.Where(p => productIds.Contains(p.ProductId)).Where(ProductQueries.IsVisible).CountAsync();
        if (visibleCount != productIds.Count) return ServiceResult.Fail(L["A product of this request is no longer shown to buyers."]);

        // Every product needs a picture; copies are made first so a failure leaves nothing half done.
        var urls = new List<string>(); var copies = new List<string>();
        foreach (var i in r.Items)
        {
            var url = i.ImageUrl;
            if (url is null) { url = images.Copy(i.Product!.ProductImageForBanner()); if (url is not null) copies.Add(url); }
            if (url is null) { foreach (var c in copies) images.Delete(c); return ServiceResult.Fail(L["There is no picture for this request."]); }
            urls.Add(url);
        }
        var order = banner.Images.Count == 0 ? 0 : banner.Images.Max(x => x.SortOrder) + 1;
        var made = new List<BannerImage>();
        for (var n = 0; n < r.Items.Count; n++)
        {
            var product = r.Items[n].Product!;
            var pic = new BannerImage { BannerId = bannerId, ImageUrl = urls[n], ProductId = product.ProductId, Title = product.ProductName[..Math.Min(80, product.ProductName.Length)], SortOrder = order + n };
            db.BannerImages.Add(pic); made.Add(pic);
        }
        r.Status = BannerRequestStatus.Approved;
        r.Banner = banner;
        r.FeeCharged = charge;
        r.ReviewedBy = adminName; r.ReviewedAtUtc = DateTime.UtcNow; r.AdminNote = null;
        foreach (var i in r.Items) i.ImageUrl = null;      // the pictures now belong to the banner
        await db.SaveChangesAsync();
        for (var n = 0; n < r.Items.Count; n++) r.Items[n].BannerImageId = made[n].BannerImageId;
        await db.SaveChangesAsync();
        await notifier.BannerRequestReviewedAsync(r.BannerRequestId);
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> RejectAsync(int requestId, string? note, string adminName)
    {
        var r = await db.BannerRequests.Include(x => x.Items).FirstOrDefaultAsync(x => x.BannerRequestId == requestId);
        if (r is null) return ServiceResult.Fail(L["Request not found."]);
        if (r.Status != BannerRequestStatus.Pending) return ServiceResult.Fail(L["This request was already answered."]);
        note = Clean(note, 500);
        if (note is null) return ServiceResult.Fail(L["Please write why, so the store can fix it."]);
        r.Status = BannerRequestStatus.Rejected;
        r.AdminNote = note; r.ReviewedBy = adminName; r.ReviewedAtUtc = DateTime.UtcNow;
        DropPictures(r);
        await db.SaveChangesAsync();
        await notifier.BannerRequestReviewedAsync(r.BannerRequestId);
        return ServiceResult.Ok();
    }
}

internal static class BannerRequestProductExtensions
{
    /// <summary>The product's main photo (what is copied when the seller did not upload a picture).</summary>
    public static string? ProductImageForBanner(this Product p) => p.ImageUrl;
}
