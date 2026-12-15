using OnlineStore.Localization;
using Microsoft.Extensions.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Data;
using OnlineStore.Models;

namespace OnlineStore.Areas.Admin.Controllers;

[Area("Admin"), Authorize(Roles = Roles.Admin)]
[Authorize(Policy = StaffPolicies.Catalogue)]
public class CategoriesController(ApplicationDbContext db, IStringLocalizer<SharedResource> L) : Controller
{
    public async Task<IActionResult> Index()
    {
        var rows = await db.Categories.AsNoTracking().OrderBy(c => c.CategoryName)
            .Select(c => new { Category = c, Count = c.Products.Count() }).ToListAsync();
        return View(rows.Select(r => (r.Category, r.Count)).ToList());
    }

    public IActionResult Create() => View("Form", new Category());

    [HttpPost]
    public async Task<IActionResult> Create(Category input)
    {
        await ValidateNameAsync(input);
        if (!ModelState.IsValid) return View("Form", input);
        db.Categories.Add(new Category { CategoryName = input.CategoryName.Trim(), Description = input.Description?.Trim(), Icon = input.Icon?.Trim() });
        await db.SaveChangesAsync();
        TempData["Success"] = (string)(L["Category \"{0}\" was added.", input.CategoryName]);
        return RedirectToAction(nameof(Index));
    }

    public async Task<IActionResult> Edit(int id)
    {
        var c = await db.Categories.FindAsync(id);
        return c is null ? NotFound() : View("Form", c);
    }

    [HttpPost]
    public async Task<IActionResult> Edit(int id, Category input)
    {
        var c = await db.Categories.FindAsync(id);
        if (c is null) return NotFound();
        input.CategoryId = id;
        await ValidateNameAsync(input);
        if (!ModelState.IsValid) return View("Form", input);
        c.CategoryName = input.CategoryName.Trim();
        c.Description = input.Description?.Trim();
        c.Icon = input.Icon?.Trim();
        await db.SaveChangesAsync();
        TempData["Success"] = (string)(L["Category \"{0}\" was updated.", c.CategoryName]);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Delete(int id)
    {
        var c = await db.Categories.FindAsync(id);
        if (c is null) return NotFound();
        if (await db.Products.AnyAsync(p => p.CategoryId == id))
        {
            TempData["Error"] = (string)(L["\"{0}\" still has products. Move them to another category first.", c.CategoryName]);
            return RedirectToAction(nameof(Index));
        }
        db.Categories.Remove(c);
        await db.SaveChangesAsync();
        TempData["Success"] = (string)(L["Category \"{0}\" was deleted.", c.CategoryName]);
        return RedirectToAction(nameof(Index));
    }

    private async Task ValidateNameAsync(Category input)
    {
        ModelState.Remove(nameof(Category.Products));
        var name = input.CategoryName?.Trim() ?? "";
        if (await db.Categories.AnyAsync(c => c.CategoryName == name && c.CategoryId != input.CategoryId))
            ModelState.AddModelError(nameof(Category.CategoryName), L["A category with this name already exists."]);
    }
}
