using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using OnlineStore.Data;
using OnlineStore.Localization;
using OnlineStore.Models;

namespace OnlineStore.Services;

/// <summary>
/// Marketplace flash sales: the admin creates a campaign (name, % off, start and end), stores choose products to join.
/// A joined product's sale price, start and end come from the campaign, so buyers see it on sale only while the campaign runs.
/// </summary>
public interface IFlashSaleService
{
    Task<ServiceResult<FlashSale>> SaveAsync(int? id, string name, string? description, int percent, DateTime startsUtc, DateTime endsUtc);
    Task<ServiceResult> DeleteAsync(int id);
    /// <summary>The store adds products (only its own, listed ones).</summary>
    Task<ServiceResult<int>> JoinAsync(int flashSaleId, string sellerId, IEnumerable<int> productIds);
    /// <summary>The store takes a product out (only before the sale starts). The admin can take one out at any time (sellerId null).</summary>
    Task<ServiceResult> LeaveAsync(int productId, string? sellerId);
    /// <summary>The campaign a product is in now or soon (null when none).</summary>
    Task<FlashSale?> ActiveForAsync(Product product);
    /// <summary>Running campaign ending soonest, or else the next one to start (for the home page).</summary>
    Task<FlashSale?> FeaturedAsync();
    /// <summary>Sets the sale fields of a product from its campaign (after the price changed, or when it joins).</summary>
    void Apply(FlashSale sale, Product product);
}

public class FlashSaleService(ApplicationDbContext db, INotifier notifier, IStringLocalizer<SharedResource> L) : IFlashSaleService
{
    public async Task<ServiceResult<FlashSale>> SaveAsync(int? id, string name, string? description, int percent, DateTime startsUtc, DateTime endsUtc)
    {
        name = name?.Trim() ?? "";
        if (name.Length is 0 or > 100) return ServiceResult<FlashSale>.Fail(L["Please enter a name (up to 100 characters)."]);
        if (percent is < FlashSale.MinPercent or > FlashSale.MaxPercent)
            return ServiceResult<FlashSale>.Fail(L["The discount must be between {0}% and {1}%.", FlashSale.MinPercent, FlashSale.MaxPercent]);
        if (endsUtc <= startsUtc) return ServiceResult<FlashSale>.Fail(L["The end must be after the start."]);
        if (endsUtc <= DateTime.UtcNow) return ServiceResult<FlashSale>.Fail(L["The end can't be in the past."]);
        if (endsUtc - startsUtc > TimeSpan.FromDays(FlashSale.MaxDays)) return ServiceResult<FlashSale>.Fail(L["A flash sale can last at most {0} days.", FlashSale.MaxDays]);

        FlashSale? f;
        var isNew = id is null;
        if (isNew)
        {
            if (startsUtc < DateTime.UtcNow.AddMinutes(-5)) return ServiceResult<FlashSale>.Fail(L["The start can't be in the past."]);
            f = new FlashSale();
            db.FlashSales.Add(f);
        }
        else
        {
            f = await db.FlashSales.Include(x => x.Products).FirstOrDefaultAsync(x => x.FlashSaleId == id);
            if (f is null) return ServiceResult<FlashSale>.Fail(L["Flash sale not found."]);
            if (f.IsOver) return ServiceResult<FlashSale>.Fail(L["This flash sale is over and can't be changed."]);
        }
        f.Name = name;
        f.Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim()[..Math.Min(500, description.Trim().Length)];
        f.DiscountPercent = percent;
        f.StartsAtUtc = startsUtc;
        f.EndsAtUtc = endsUtc;
        foreach (var p in f.Products) Apply(f, p);   // joined products follow the new % and times
        await db.SaveChangesAsync();
        if (isNew) await notifier.FlashSaleAnnouncedAsync(f.FlashSaleId);
        return ServiceResult<FlashSale>.Ok(f);
    }

    public async Task<ServiceResult> DeleteAsync(int id)
    {
        var f = await db.FlashSales.Include(x => x.Products).FirstOrDefaultAsync(x => x.FlashSaleId == id);
        if (f is null) return ServiceResult.Fail(L["Flash sale not found."]);
        foreach (var p in f.Products) Clear(p, f);
        db.FlashSales.Remove(f);
        await db.SaveChangesAsync();
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult<int>> JoinAsync(int flashSaleId, string sellerId, IEnumerable<int> productIds)
    {
        var f = await db.FlashSales.FirstOrDefaultAsync(x => x.FlashSaleId == flashSaleId);
        if (f is null) return ServiceResult<int>.Fail(L["Flash sale not found."]);
        if (f.IsOver) return ServiceResult<int>.Fail(L["This flash sale is over."]);
        var ids = productIds.Distinct().ToList();
        if (ids.Count == 0) return ServiceResult<int>.Fail(L["Please tick at least one product."]);
        var now = DateTime.UtcNow;
        var products = await db.Products.Include(p => p.FlashSale)
            .Where(p => ids.Contains(p.ProductId) && p.SellerId == sellerId && p.IsActive && !p.HiddenByAdmin && p.Approval == ProductApproval.Approved).ToListAsync();
        var added = 0;
        foreach (var p in products)
        {
            if (p.FlashSaleId == f.FlashSaleId) continue;
            // A product can be in one campaign at a time (a campaign that is over doesn't count).
            if (p.FlashSale is { } other && other.EndsAtUtc > now) continue;
            Apply(f, p);
            added++;
        }
        if (added == 0) return ServiceResult<int>.Fail(L["None of these products could join (they are hidden or already in another flash sale)."]);
        await db.SaveChangesAsync();
        return ServiceResult<int>.Ok(added);
    }

    public async Task<ServiceResult> LeaveAsync(int productId, string? sellerId)
    {
        var p = await db.Products.Include(x => x.FlashSale).FirstOrDefaultAsync(x => x.ProductId == productId && (sellerId == null || x.SellerId == sellerId));
        if (p?.FlashSale is not { } f) return ServiceResult.Fail(L["This product is not in a flash sale."]);
        if (sellerId is not null && !f.IsUpcoming) return ServiceResult.Fail(L["The flash sale has started, so products can't leave it any more."]);
        Clear(p, f);
        await db.SaveChangesAsync();
        return ServiceResult.Ok();
    }

    public async Task<FlashSale?> ActiveForAsync(Product product)
    {
        if (product.FlashSaleId is not { } id) return null;
        var f = product.FlashSale ?? await db.FlashSales.AsNoTracking().FirstOrDefaultAsync(x => x.FlashSaleId == id);
        return f is { IsOver: false } ? f : null;
    }

    public async Task<FlashSale?> FeaturedAsync()
    {
        var now = DateTime.UtcNow;
        return await db.FlashSales.AsNoTracking().Where(f => f.StartsAtUtc <= now && f.EndsAtUtc > now).OrderBy(f => f.EndsAtUtc).FirstOrDefaultAsync()
            ?? await db.FlashSales.AsNoTracking().Where(f => f.StartsAtUtc > now && f.StartsAtUtc < now.AddDays(7)).OrderBy(f => f.StartsAtUtc).FirstOrDefaultAsync();
    }

    public void Apply(FlashSale sale, Product product)
    {
        product.FlashSaleId = sale.FlashSaleId;
        product.FlashSale = sale;
        product.SalePrice = sale.PriceFor(product.Price);
        product.SaleStartsAtUtc = sale.StartsAtUtc;
        product.SaleEndsAtUtc = sale.EndsAtUtc;
        product.SaleSetAtUtc = DateTime.UtcNow;
    }

    private static void Clear(Product p, FlashSale f)
    {
        if (!f.IsOver)   // a finished campaign has already stopped; nothing to undo
        {
            p.SalePrice = null;
            p.SaleStartsAtUtc = null;
            p.SaleEndsAtUtc = null;
        }
        p.FlashSaleId = null;
        p.FlashSale = null;
    }
}
