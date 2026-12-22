using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using OnlineStore.Data;
using OnlineStore.Helpers;
using OnlineStore.Localization;
using OnlineStore.Models;

namespace OnlineStore.Areas.Seller.Controllers;

public class BundleRowInput
{
    public int ProductId { get; set; }
    public int Quantity { get; set; } = 1;
}

public class BundleFormModel
{
    public int? BundleId { get; set; }
    public string Name { get; set; } = "";
    public decimal Price { get; set; }
    public bool IsActive { get; set; } = true;
    public List<BundleRowInput> Rows { get; set; } = [];
    public List<Product> Choices { get; set; } = [];
}

/// <summary>Seller Center → Bundles: "buy together and save" offers made of the seller's own products.</summary>
[Area("Seller"), Authorize(Roles = Roles.Seller)]
public class BundlesController(ApplicationDbContext db, UserManager<ApplicationUser> users, IStringLocalizer<SharedResource> L) : Controller
{
    public const int MaxBundlesPerSeller = 50;
    private string SellerId => users.GetUserId(User)!;

    public async Task<IActionResult> Index() =>
        View(await db.Bundles.AsNoTracking().Include(b => b.Items).ThenInclude(i => i.Product)
            .Where(b => b.SellerId == SellerId).OrderByDescending(b => b.CreatedAtUtc).ToListAsync());

    public async Task<IActionResult> Create() => await FormView(new BundleFormModel());

    [HttpPost]
    public async Task<IActionResult> Create(BundleFormModel input)
    {
        if (await db.Bundles.CountAsync(b => b.SellerId == SellerId) >= MaxBundlesPerSeller)
        {
            ModelState.AddModelError("", L["You can have at most {0} bundles.", MaxBundlesPerSeller]);
            return await FormView(input);
        }
        var bundle = new Bundle { SellerId = SellerId };
        return await SaveAsync(bundle, input, isNew: true);
    }

    public async Task<IActionResult> Edit(int id)
    {
        var b = await Own(id);
        if (b is null) return NotFound();
        return await FormView(new BundleFormModel
        {
            BundleId = b.BundleId, Name = b.Name, Price = b.Price, IsActive = b.IsActive,
            Rows = b.Items.OrderBy(i => i.BundleItemId).Select(i => new BundleRowInput { ProductId = i.ProductId, Quantity = i.Quantity }).ToList()
        });
    }

    [HttpPost]
    public async Task<IActionResult> Edit(int id, BundleFormModel input)
    {
        var b = await Own(id);
        if (b is null) return NotFound();
        input.BundleId = id;
        return await SaveAsync(b, input, isNew: false);
    }

    [HttpPost]
    public async Task<IActionResult> Toggle(int id)
    {
        var b = await Own(id);
        if (b is null) return NotFound();
        b.IsActive = !b.IsActive;
        await db.SaveChangesAsync();
        TempData["Success"] = (string)(b.IsActive ? L["\"{0}\" is on again.", b.Name] : L["\"{0}\" is switched off.", b.Name]);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Delete(int id)
    {
        var b = await Own(id);
        if (b is null) return NotFound();
        db.Bundles.Remove(b);   // orders already placed keep their discount: it is copied onto the order lines
        await db.SaveChangesAsync();
        TempData["Success"] = (string)L["\"{0}\" was deleted.", b.Name];
        return RedirectToAction(nameof(Index));
    }

    private Task<Bundle?> Own(int id) => db.Bundles.Include(b => b.Items).FirstOrDefaultAsync(b => b.BundleId == id && b.SellerId == SellerId);

    /// <summary>Rules: own products without options, 2 to 6 different products of 1 to 10 each, and a price below buying them one by one.</summary>
    private async Task<IActionResult> SaveAsync(Bundle bundle, BundleFormModel input, bool isNew)
    {
        var name = (input.Name ?? "").Trim();
        var rows = (input.Rows ?? []).Where(r => r.ProductId > 0).ToList();
        var ids = rows.Select(r => r.ProductId).Distinct().ToList();
        var products = await db.Products.Include(p => p.Variants).Where(p => p.SellerId == SellerId && ids.Contains(p.ProductId)).ToListAsync();
        var price = Math.Round(input.Price, 2);

        var problem = Check(name, price, rows, products);
        if (problem is not null)
        {
            ModelState.AddModelError("", problem);
            return await FormView(input);
        }
        bundle.Name = name;
        bundle.Price = price;
        bundle.IsActive = input.IsActive;
        bundle.Items.Clear();
        foreach (var r in rows) bundle.Items.Add(new BundleItem { ProductId = r.ProductId, Quantity = r.Quantity });
        if (isNew) db.Bundles.Add(bundle);
        await db.SaveChangesAsync();
        TempData["Success"] = (string)L["\"{0}\" was saved.", bundle.Name];
        return RedirectToAction(nameof(Index));
    }

    public string? Check(string name, decimal price, List<BundleRowInput> rows, List<Product> ownProducts)
    {
        if (name.Length is 0 or > 100) return L["Please give the bundle a name (up to 100 letters)."];
        if (rows.Select(r => r.ProductId).Distinct().Count() != rows.Count) return L["A product can be in a bundle only once. Use the quantity instead."];
        if (rows.Count < 2) return L["A bundle needs at least 2 different products."];
        if (rows.Count > Bundle.MaxItems) return L["A bundle can have at most {0} products.", Bundle.MaxItems];
        if (rows.Any(r => r.Quantity < 1 || r.Quantity > Bundle.MaxQuantity)) return L["The quantity of each product must be between 1 and {0}.", Bundle.MaxQuantity];
        if (rows.Any(r => ownProducts.All(p => p.ProductId != r.ProductId))) return L["You can only use your own products."];
        if (ownProducts.FirstOrDefault(p => p.Variants.Count > 0) is { } withOptions)
            return L["\"{0}\" has options (size, colour ...), so it can't be in a bundle yet.", withOptions.ProductName];
        if (price <= 0) return L["Please enter the bundle price."];
        var separately = rows.Sum(r => ownProducts.First(p => p.ProductId == r.ProductId).CurrentPrice * r.Quantity);
        if (price >= separately) return L["The bundle price must be lower than buying the products one by one ({0}).", separately.Money()];
        return null;
    }

    private async Task<IActionResult> FormView(BundleFormModel input)
    {
        input.Rows ??= [];
        while (input.Rows.Count < Bundle.MaxItems) input.Rows.Add(new BundleRowInput { ProductId = 0, Quantity = 1 });
        input.Choices = await db.Products.AsNoTracking().Include(p => p.Variants)
            .Where(p => p.SellerId == SellerId && p.IsActive && !p.HiddenByAdmin && p.Approval == ProductApproval.Approved)
            .OrderBy(p => p.ProductName).ToListAsync();
        return View("Form", input);
    }
}
