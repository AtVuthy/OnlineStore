using OnlineStore.Localization;
using Microsoft.Extensions.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Data;
using OnlineStore.Helpers;
using OnlineStore.Models;
using OnlineStore.Models.ViewModels;
using OnlineStore.Services;

namespace OnlineStore.Areas.Seller.Controllers;

/// <summary>Seller product management. Every query is filtered by the signed-in seller's id (ownership check).</summary>
[Area("Seller"), Authorize(Roles = Roles.Seller)]
public class ProductsController(ApplicationDbContext db, IImageStorage images, IMarketplaceSettings settings, IFlashSaleService flashSales, UserManager<ApplicationUser> userManager, IStringLocalizer<SharedResource> L) : Controller
{
    private string SellerId => userManager.GetUserId(User)!;

    public async Task<IActionResult> Index(string? q, int? categoryId, string? stock, int page = 1)
    {
        var query = db.Products.AsNoTracking().Include(p => p.Category).Where(p => p.SellerId == SellerId);
        if (!string.IsNullOrWhiteSpace(q)) query = query.Where(p => p.ProductName.Contains(q.Trim()));
        if (categoryId.HasValue) query = query.Where(p => p.CategoryId == categoryId);
        query = stock switch
        {
            "out" => query.Where(p => p.Stock == 0),
            "low" => query.Where(p => p.Stock > 0 && p.Stock <= 5),
            "hidden" => query.Where(p => !p.IsActive),
            "waiting" => query.Where(p => p.Approval != ProductApproval.Approved),
            _ => query
        };
        ViewData["Q"] = q; ViewData["Stock"] = stock;
        ViewData["Categories"] = await CategoryList(categoryId);
        ViewData["Waiting"] = await HttpContext.RequestServices.GetRequiredService<IStockAlertService>().WaitingCountsAsync(SellerId);
        return View(await PaginatedList<Product>.CreateAsync(query.OrderBy(p => p.ProductName), page, 15));
    }

    public async Task<IActionResult> Create()
    {
        ViewData["Categories"] = await CategoryList(null);
        return View("Form", new ProductFormViewModel { PhotoLimit = await settings.PhotoLimitAsync(SellerId) });
    }

    [HttpPost]
    public async Task<IActionResult> Create(ProductFormViewModel input)
    {
        CheckSale(input);
        CheckPreOrder(input);
        if (!ModelState.IsValid) return await FormView(input);
        var product = new Product { SellerId = SellerId };
        Map(input, product);
        var optError = await ApplyOptionsAsync(product, input);
        if (optError is not null) { ModelState.AddModelError(nameof(input.Options), optError); return await FormView(input); }
        var error = await ApplyPhotosAsync(product, input);
        if (error is not null) { ModelState.AddModelError(nameof(input.NewImages), error); return await FormView(input); }
        var needsApproval = (await settings.GetAsync()).RequireProductApproval;
        product.Approval = needsApproval ? ProductApproval.Pending : ProductApproval.Approved;
        db.Products.Add(product);
        await db.SaveChangesAsync();
        TempData["Success"] = needsApproval
            ? L["\"{0}\" was added. Buyers can see it after the marketplace approves it (you get an e-mail).", product.ProductName].Value
            : L["\"{0}\" was added.", product.ProductName].Value;
        return RedirectToAction(nameof(Index));
    }

    public async Task<IActionResult> Edit(int id)
    {
        var p = await Own(id);
        if (p is null) return NotFound();
        ViewData["Categories"] = await CategoryList(p.CategoryId);
        if (p.HiddenByAdmin) ViewData["HiddenByAdmin"] = p.HiddenReason ?? "";
        ViewData["Approval"] = p.Approval;
        ViewData["ApprovalNote"] = p.ApprovalNote;
        var campaign = await flashSales.ActiveForAsync(p);
        ViewData["FlashSale"] = campaign;
        return View("Form", new ProductFormViewModel
        {
            ProductId = p.ProductId, ProductName = p.ProductName, Description = p.Description, Price = p.Price,
            SalePrice = p.SaleEndsAtUtc > DateTime.UtcNow ? p.SalePrice : null,
            SaleEndsOn = p.SaleEndsAtUtc > DateTime.UtcNow ? DateOnly.FromDateTime(p.SaleEndsAtUtc!.Value.ToLocalTime().AddDays(-1)) : null,
            Stock = p.Stock, IsPreOrder = p.IsPreOrder, PreOrderReleaseOn = p.IsPreOrder ? p.PreOrderReleaseDate : null,
            CategoryId = p.CategoryId, IsActive = p.IsActive, ExistingImages = p.Images.OrderBy(i => i.SortOrder).ToList(),
            PhotoLimit = await settings.PhotoLimitAsync(SellerId),
            VariantLabel = p.VariantLabel,
            Options = p.Variants.OrderBy(v => v.SortOrder).Select(v => new VariantInput { Id = v.ProductVariantId, Name = v.Name, Price = v.Price, Stock = v.Stock }).ToList()
        });
    }

    [HttpPost]
    public async Task<IActionResult> Edit(int id, ProductFormViewModel input)
    {
        var product = await Own(id);
        if (product is null) return NotFound();
        input.ProductId = id;
        input.ExistingImages = product.Images.OrderBy(i => i.SortOrder).ToList();
        // In a flash sale the sale price follows the campaign; the seller's own sale fields are ignored.
        var campaign = await flashSales.ActiveForAsync(product);
        CheckPreOrder(input);
        if (campaign is null) CheckSale(input);
        else { ViewData["FlashSale"] = campaign; input.SalePrice = null; input.SaleEndsOn = null; ModelState.Remove(nameof(input.SalePrice)); ModelState.Remove(nameof(input.SaleEndsOn)); }
        if (!ModelState.IsValid) return await FormView(input);

        Map(input, product);
        var resent = product.Approval == ProductApproval.Rejected;   // fixed after "not approved": check it again
        if (resent) { product.Approval = ProductApproval.Pending; product.ApprovalNote = null; }
        if (campaign is not null) flashSales.Apply(campaign, product);
        else product.SaleStartsAtUtc = null;   // the seller's own sale starts straight away
        var optError = await ApplyOptionsAsync(product, input);
        if (optError is not null) { ModelState.AddModelError(nameof(input.Options), optError); return await FormView(input); }
        var error = await ApplyPhotosAsync(product, input);
        if (error is not null) { ModelState.AddModelError(nameof(input.NewImages), error); return await FormView(input); }
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            TempData["Error"] = (string)(L["This product was just changed (probably sold). Please check the stock and try again."]);
            return RedirectToAction(nameof(Edit), new { id });
        }
        TempData["Success"] = resent
            ? L["\"{0}\" was updated and sent to the marketplace to check again.", product.ProductName].Value
            : (string)(L["\"{0}\" was updated.", product.ProductName]);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> ToggleListed(int id)
    {
        var product = await Own(id);
        if (product is null) return NotFound();
        if (product.HiddenByAdmin)
        {
            TempData["Error"] = (string)L["The marketplace hid this product. Please contact the marketplace to list it again."];
            return RedirectToAction(nameof(Index));
        }
        product.IsActive = !product.IsActive;
        await db.SaveChangesAsync();
        TempData["Success"] = (string)(product.IsActive ? L["\"{0}\" is now listed.", product.ProductName] : L["\"{0}\" is now hidden from buyers.", product.ProductName]);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Delete(int id)
    {
        var product = await Own(id);
        if (product is null) return NotFound();
        if (await db.OrderItems.AnyAsync(i => i.ProductId == id))
        {
            product.IsActive = false;
            await db.SaveChangesAsync();
            TempData["Warning"] = (string)(L["\"{0}\" has orders, so it was hidden instead of deleted.", product.ProductName]);
            return RedirectToAction(nameof(Index));
        }
        foreach (var img in product.Images) images.Delete(img.Url);
        // Its place in a banner request goes with it; a request left with no products is removed (a picture already in a banner stays there, without the product link).
        var items = await db.BannerRequestItems.Where(i => i.ProductId == id).Include(i => i.Request!).ThenInclude(r => r.Items).ToListAsync();
        foreach (var item in items)
        {
            images.Delete(item.ImageUrl);
            item.Request!.Items.Remove(item);
            db.BannerRequestItems.Remove(item);
            if (item.Request.Items.Count == 0 && item.Request.Status == BannerRequestStatus.Pending) db.BannerRequests.Remove(item.Request);
        }
        db.Products.Remove(product);
        await db.SaveChangesAsync();
        TempData["Success"] = (string)(L["\"{0}\" was deleted.", product.ProductName]);
        return RedirectToAction(nameof(Index));
    }

    private Task<Product?> Own(int id) => db.Products.Include(p => p.Images).Include(p => p.Variants).FirstOrDefaultAsync(p => p.ProductId == id && p.SellerId == SellerId);

    /// <summary>
    /// Saves the options (size, colour …): adds new rows, updates kept ones, removes the others.
    /// A removed option disappears from carts; old orders keep its name. With options, the product's stock is their total.
    /// </summary>
    private async Task<string?> ApplyOptionsAsync(Product product, ProductFormViewModel input)
    {
        var rows = input.Options.Where(o => !string.IsNullOrWhiteSpace(o.Name)).Select(o => { o.Name = o.Name!.Trim(); return o; }).ToList();
        if (rows.Count > ProductFormViewModel.MaxOptions) return L["A product can have at most {0} options.", ProductFormViewModel.MaxOptions];
        var dup = rows.GroupBy(o => o.Name!, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        if (dup is not null) return L["The option \"{0}\" is listed twice.", dup.Key];

        product.VariantLabel = rows.Count > 0 && !string.IsNullOrWhiteSpace(input.VariantLabel) ? input.VariantLabel.Trim() : null;
        var removed = product.Variants.Where(v => !rows.Any(r => r.Id == v.ProductVariantId)).ToList();
        foreach (var v in removed)
        {
            await db.OrderItems.Where(i => i.ProductVariantId == v.ProductVariantId).ExecuteUpdateAsync(s => s.SetProperty(i => i.ProductVariantId, (int?)null));
            db.CartItems.RemoveRange(await db.CartItems.Where(i => i.ProductVariantId == v.ProductVariantId).ToListAsync());
            product.Variants.Remove(v);
            db.ProductVariants.Remove(v);
        }
        for (var k = 0; k < rows.Count; k++)
        {
            var r = rows[k];
            var v = product.Variants.FirstOrDefault(x => r.Id is not null && x.ProductVariantId == r.Id);
            if (v is null) product.Variants.Add(v = new ProductVariant());
            v.Name = r.Name!;
            v.Price = r.Price is { } price ? Math.Round(price, 2) : null;
            v.Stock = r.Stock;
            v.SortOrder = k;
        }
        // A product sold with options can no longer be put in the cart without one.
        if (rows.Count > 0 && product.ProductId != 0)
            db.CartItems.RemoveRange(await db.CartItems.Where(i => i.ProductId == product.ProductId && i.ProductVariantId == null).ToListAsync());
        if (product.Variants.Count > 0) product.Stock = product.Variants.Sum(v => v.Stock);
        return null;
    }

    /// <summary>
    /// Removes ticked photos, adds uploaded ones (up to the store's limit set by the admin), puts the chosen cover first
    /// and syncs Product.ImageUrl. Photos saved before the admin lowered the limit stay; only new uploads are blocked.
    /// </summary>
    private async Task<string?> ApplyPhotosAsync(Product product, ProductFormViewModel input)
    {
        var uploads = (input.NewImages ?? []).Where(f => f.Length > 0).ToList();
        var remove = input.RemoveImageIds ?? [];
        var keep = product.Images.Where(i => !remove.Contains(i.ProductImageId)).ToList();
        var limit = await settings.PhotoLimitAsync(SellerId);
        if (uploads.Count > 0 && keep.Count + uploads.Count > limit)
            return limit == 1 ? L["A product can have only 1 photo."] : L["A product can have at most {0} photos.", limit];

        var saved = new List<string>();
        foreach (var file in uploads)
        {
            var (url, error) = await images.SaveProductImageAsync(file);
            if (error is not null)
            {
                foreach (var u in saved) images.Delete(u); // all or nothing
                return $"{file.FileName}: {error}";
            }
            saved.Add(url!);
        }
        foreach (var removed in product.Images.Except(keep).ToList())
        {
            images.Delete(removed.Url);
            product.Images.Remove(removed);
            db.ProductImages.Remove(removed);
        }
        foreach (var url in saved) product.Images.Add(new ProductImage { Url = url, SortOrder = 1000 + product.Images.Count });

        var ordered = product.Images.OrderBy(i => i.ProductImageId != 0 && i.ProductImageId == input.CoverImageId ? 0 : 1).ThenBy(i => i.SortOrder).ToList();
        for (var k = 0; k < ordered.Count; k++) ordered[k].SortOrder = k;
        product.ImageUrl = ordered.FirstOrDefault()?.Url;
        return null;
    }

    private async Task<IActionResult> FormView(ProductFormViewModel input)
    {
        if (input.ProductId is { } pid)
            input.ExistingImages = await db.ProductImages.AsNoTracking().Where(i => i.ProductId == pid).OrderBy(i => i.SortOrder).ToListAsync();
        ViewData["Categories"] = await CategoryList(input.CategoryId);
        input.PhotoLimit = await settings.PhotoLimitAsync(SellerId);
        return View("Form", input);
    }

    private async Task<List<SelectListItem>> CategoryList(int? selected) =>
        (await db.Categories.AsNoTracking().OrderBy(c => c.CategoryName).ToListAsync())
            .Select(c => new SelectListItem(L[c.CategoryName], c.CategoryId.ToString(), c.CategoryId == selected)).ToList();

    public const int MaxSaleDays = 90;

    /// <summary>Sale price rules: lower than the price, with a last day from today up to 90 days ahead.</summary>
    private void CheckSale(ProductFormViewModel m)
    {
        if (m.SalePrice is null) { if (m.SaleEndsOn is not null) ModelState.AddModelError(nameof(m.SalePrice), L["Please enter the sale price."]); return; }
        if (m.SalePrice >= m.Price) ModelState.AddModelError(nameof(m.SalePrice), L["The sale price must be lower than the price."]);
        var today = DateOnly.FromDateTime(DateTime.Now);
        if (m.SaleEndsOn is null) ModelState.AddModelError(nameof(m.SaleEndsOn), L["Please choose the last day of the sale."]);
        else if (m.SaleEndsOn < today) ModelState.AddModelError(nameof(m.SaleEndsOn), L["The last day can't be in the past."]);
        else if (m.SaleEndsOn > today.AddDays(MaxSaleDays)) ModelState.AddModelError(nameof(m.SaleEndsOn), L["A sale can last at most {0} days.", MaxSaleDays]);
    }

    /// <summary>Pre-order rules: a release day from tomorrow up to 180 days ahead, and at least one pre-order accepted.</summary>
    private void CheckPreOrder(ProductFormViewModel m)
    {
        // With options (size, colour ...) the quota is the total of the options' stock, as for any product.
        var rows = m.Options.Where(o => !string.IsNullOrWhiteSpace(o.Name)).ToList();
        var quota = rows.Count > 0 ? rows.Sum(o => o.Stock) : m.Stock;
        switch (PreOrders.Check(m.IsPreOrder, m.PreOrderReleaseOn, quota, PreOrders.Today()))
        {
            case PreOrderProblem.DateMissing: ModelState.AddModelError(nameof(m.PreOrderReleaseOn), L["Please choose the day the product is expected."]); break;
            case PreOrderProblem.DateNotInFuture: ModelState.AddModelError(nameof(m.PreOrderReleaseOn), L["The expected day must be after today. Once the product is in stock, untick pre-order."]); break;
            case PreOrderProblem.DateTooFar: ModelState.AddModelError(nameof(m.PreOrderReleaseOn), L["A pre-order can be at most {0} days ahead.", PreOrders.MaxDaysAhead]); break;
            case PreOrderProblem.NoQuota: ModelState.AddModelError(nameof(m.Stock), L["For a pre-order, enter in Stock how many pre-orders you will accept."]); break;
        }
    }

    private static void Map(ProductFormViewModel m, Product p)
    {
        p.PreOrderReleaseDate = m.IsPreOrder ? m.PreOrderReleaseOn : null;
        var sale = m.SalePrice is { } sp ? Math.Round(sp, 2) : (decimal?)null;
        if (sale is not null && sale != p.SalePrice) p.SaleSetAtUtc = DateTime.UtcNow;
        p.SalePrice = sale;
        // The sale ends at midnight after the last day (server time).
        p.SaleEndsAtUtc = m.SalePrice is not null && m.SaleEndsOn is { } d ? d.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Local).ToUniversalTime() : null;
        p.ProductName = m.ProductName.Trim();
        p.Description = m.Description?.Trim();
        p.Price = Math.Round(m.Price, 2);
        p.Stock = m.Stock;
        p.CategoryId = m.CategoryId;
        p.IsActive = m.IsActive && !p.HiddenByAdmin;   // a product hidden by the marketplace stays hidden
    }
}
