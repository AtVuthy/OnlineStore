using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using OnlineStore.Data;
using OnlineStore.Localization;
using OnlineStore.Models;

namespace OnlineStore.Services;

public interface IReviewService
{
    /// <summary>Only buyers who received the product (a delivered order line) may review it.</summary>
    Task<bool> CanReviewAsync(int productId, string buyerId);
    Task<ServiceResult> SaveAsync(int productId, string buyerId, int rating, string? comment);
    Task<ServiceResult> DeleteAsync(int reviewId, string buyerId);
    Task<ServiceResult> ReplyAsync(int reviewId, string sellerId, string? reply);
    Task<ServiceResult> SetHiddenAsync(int reviewId, bool hidden);
}

public class ReviewService(ApplicationDbContext db, INotifier notifier, IStringLocalizer<SharedResource> L, ILogger<ReviewService> logger) : IReviewService
{
    public Task<bool> CanReviewAsync(int productId, string buyerId) =>
        db.OrderItems.AnyAsync(i => i.ProductId == productId && i.Order!.BuyerId == buyerId && i.FulfilmentStatus == FulfilmentStatus.Delivered);

    public async Task<ServiceResult> SaveAsync(int productId, string buyerId, int rating, string? comment)
    {
        if (rating is < 1 or > 5) return ServiceResult.Fail(L["Please choose 1 to 5 stars."]);
        comment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
        if (comment?.Length > 1000) return ServiceResult.Fail(L["The review can be at most 1000 characters."]);
        if (!await CanReviewAsync(productId, buyerId)) return ServiceResult.Fail(L["You can review a product after it was delivered to you."]);

        var review = await db.Reviews.FirstOrDefaultAsync(r => r.ProductId == productId && r.BuyerId == buyerId);
        var isNew = review is null;
        if (review is null)
        {
            review = new Review { ProductId = productId, BuyerId = buyerId };
            db.Reviews.Add(review);
        }
        review.Rating = rating;
        review.Comment = comment;
        review.UpdatedAtUtc = DateTime.UtcNow;
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException) { return ServiceResult.Fail(L["You have already reviewed this product."]); } // double submit
        await RecalculateAsync(productId);
        if (isNew)
        {
            try { await notifier.NewReviewAsync(review.ReviewId); } catch (Exception ex) { logger.LogError(ex, "Review notification failed"); }
        }
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> DeleteAsync(int reviewId, string buyerId)
    {
        var review = await db.Reviews.FirstOrDefaultAsync(r => r.ReviewId == reviewId && r.BuyerId == buyerId);
        if (review is null) return ServiceResult.Fail(L["Review not found."]);
        db.Reviews.Remove(review);
        await db.SaveChangesAsync();
        await RecalculateAsync(review.ProductId);
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> ReplyAsync(int reviewId, string sellerId, string? reply)
    {
        var review = await db.Reviews.FirstOrDefaultAsync(r => r.ReviewId == reviewId && r.Product!.SellerId == sellerId);
        if (review is null) return ServiceResult.Fail(L["Review not found."]);
        reply = string.IsNullOrWhiteSpace(reply) ? null : reply.Trim();
        if (reply?.Length > 1000) return ServiceResult.Fail(L["The reply can be at most 1000 characters."]);
        review.SellerReply = reply;
        review.RepliedAtUtc = reply is null ? null : DateTime.UtcNow;
        await db.SaveChangesAsync();
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> SetHiddenAsync(int reviewId, bool hidden)
    {
        var review = await db.Reviews.FirstOrDefaultAsync(r => r.ReviewId == reviewId);
        if (review is null) return ServiceResult.Fail(L["Review not found."]);
        review.IsHidden = hidden;
        await db.SaveChangesAsync();
        await RecalculateAsync(review.ProductId);
        return ServiceResult.Ok();
    }

    /// <summary>Keeps the product's average and count in step with its visible reviews.</summary>
    private async Task RecalculateAsync(int productId)
    {
        var visible = db.Reviews.Where(r => r.ProductId == productId && !r.IsHidden);
        var count = await visible.CountAsync();
        var avg = count == 0 ? 0m : Math.Round((decimal)await visible.AverageAsync(r => (double)r.Rating), 2);
        await db.Products.Where(p => p.ProductId == productId)
            .ExecuteUpdateAsync(u => u.SetProperty(p => p.RatingAverage, avg).SetProperty(p => p.RatingCount, count));
    }
}
