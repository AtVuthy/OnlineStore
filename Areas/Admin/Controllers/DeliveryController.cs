using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using OnlineStore.Controllers;
using OnlineStore.Data;
using OnlineStore.Localization;
using OnlineStore.Models;
using OnlineStore.Services;

namespace OnlineStore.Areas.Admin.Controllers;

/// <summary>Admin → Delivery fees: marketplace default prices for sellers who have not set their own.</summary>
[Area("Admin"), Authorize(Roles = Roles.Admin)]
[Authorize(Policy = StaffPolicies.Catalogue)]
public class DeliveryController(ApplicationDbContext db, IDeliveryService delivery, IStringLocalizer<SharedResource> L)
    : DeliveryFeesControllerBase(db, delivery, L)
{
    protected override string? Owner => null;
}
