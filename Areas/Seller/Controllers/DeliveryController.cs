using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using OnlineStore.Controllers;
using OnlineStore.Data;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Areas.Seller.Controllers;

/// <summary>Seller Center → Delivery fees: the seller's price per province (paid to the seller).</summary>
[Area("Seller"), Authorize(Roles = Roles.Seller)]
public class DeliveryController(ApplicationDbContext db, IDeliveryService delivery, UserManager<ApplicationUser> userManager, IStringLocalizer<SharedResource> L)
    : DeliveryFeesControllerBase(db, delivery, L)
{
    protected override string? Owner => userManager.GetUserId(User) ?? throw new InvalidOperationException("No seller id");
}
