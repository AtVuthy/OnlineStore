using Microsoft.EntityFrameworkCore;
using OnlineStore.Data;
using OnlineStore.Models;

namespace OnlineStore.Services;

/// <summary>Buyers' saved products (heart button).</summary>
public interface IWishlistService
{
    Task<(bool Saved, int Count)> ToggleAsync(string userId, int productId);
    Task<bool> RemoveAsync(string userId, int productId);
    Task<int> CountAsync(string userId);
    Task<List<int>> ProductIdsAsync(string userId);
    Task<List<WishlistItem>> ListAsync(string userId);
}

public class WishlistService(ApplicationDbContext db) : IWishlistService
{
    public const int MaxItems = 200;

    public async Task<(bool Saved, int Count)> ToggleAsync(string userId, int productId)
    {
        var existing = await db.WishlistItems.FirstOrDefaultAsync(w => w.UserId == userId && w.ProductId == productId);
        if (existing is not null)
        {
            db.WishlistItems.Remove(existing);
            await db.SaveChangesAsync();
            return (false, await CountAsync(userId));
        }
        var product = await db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.ProductId == productId && p.IsActive);
        var count = await CountAsync(userId);
        if (product is null || count >= MaxItems) return (false, count);
        db.WishlistItems.Add(new WishlistItem { UserId = userId, ProductId = productId, PriceWhenAdded = product.CurrentPrice });
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException) { /* double click: already saved */ }
        return (true, await CountAsync(userId));
    }

    public async Task<bool> RemoveAsync(string userId, int productId) =>
        await db.WishlistItems.Where(w => w.UserId == userId && w.ProductId == productId).ExecuteDeleteAsync() > 0;

    public Task<int> CountAsync(string userId) => db.WishlistItems.CountAsync(w => w.UserId == userId);

    public Task<List<int>> ProductIdsAsync(string userId) => db.WishlistItems.Where(w => w.UserId == userId).Select(w => w.ProductId).ToListAsync();

    public Task<List<WishlistItem>> ListAsync(string userId) => db.WishlistItems.AsNoTracking()
        .Include(w => w.Product).ThenInclude(p => p!.Seller)
        .Include(w => w.Product).ThenInclude(p => p!.Images)
        .Include(w => w.Product).ThenInclude(p => p!.Variants)
        .Where(w => w.UserId == userId).OrderByDescending(w => w.CreatedAtUtc).ToListAsync();
}
