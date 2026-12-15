using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using OnlineStore.Controllers;
using OnlineStore.Data;
using OnlineStore.Localization;
using OnlineStore.Models;

namespace OnlineStore.Areas.Admin.Controllers;

/// <summary>Marketplace-wide coupons (paid by the marketplace).</summary>
[Area("Admin"), Authorize(Roles = Roles.Admin)]
[Authorize(Policy = StaffPolicies.Finance)]
public class CouponsController(ApplicationDbContext db, IStringLocalizer<SharedResource> L) : CouponsControllerBase(db, L)
{
    protected override string? Owner => null;
}
