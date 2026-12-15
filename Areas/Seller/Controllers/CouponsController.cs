using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using OnlineStore.Controllers;
using OnlineStore.Data;
using OnlineStore.Localization;
using OnlineStore.Models;

namespace OnlineStore.Areas.Seller.Controllers;

/// <summary>A seller's own coupons: only for their products, paid from their earnings.</summary>
[Area("Seller"), Authorize(Roles = Roles.Seller)]
public class CouponsController(ApplicationDbContext db, UserManager<ApplicationUser> userManager, IStringLocalizer<SharedResource> L) : CouponsControllerBase(db, L)
{
    protected override string? Owner => userManager.GetUserId(User) ?? throw new InvalidOperationException("No seller id");
}
