using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Data;
using OnlineStore.Models;

namespace OnlineStore.Services;

/// <summary>
/// Needs an active team member (Admin role in the database, not locked) with one of the areas;
/// <see cref="FullOnly"/>: full admins only; <see cref="AnyMember"/>: any team member.
/// </summary>
public class StaffRequirement(StaffArea area, bool fullOnly = false, bool anyMember = false) : IAuthorizationRequirement
{
    public StaffArea Area { get; } = area;
    public bool FullOnly { get; } = fullOnly;
    public bool AnyMember { get; } = anyMember;
}

/// <summary>
/// Checks staff areas against the database on each request (cached for the request), so a change on the Team page
/// works at once, without logging the person out.
/// </summary>
public class StaffAuthorizationHandler(IHttpContextAccessor http, ApplicationDbContext db) : AuthorizationHandler<StaffRequirement>
{
    private const string CacheKey = "staff-areas";

    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, StaffRequirement req)
    {
        var user = context.User;
        if (!user.IsInRole(Roles.Admin)) return;
        var id = user.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (id is null) return;
        var items = http.HttpContext?.Items;
        Member? m;
        if (items is not null && items.TryGetValue(CacheKey, out var cached)) m = (Member?)cached;
        else
        {
            // The login cookie may be older than a change on the Team page, so the role and lock are read from the database.
            var now = DateTimeOffset.UtcNow;
            var adminRole = db.Roles.Where(r => r.Name == Roles.Admin).Select(r => r.Id);
            m = await db.Users.AsNoTracking()
                .Where(u => u.Id == id && !(u.LockoutEnd != null && u.LockoutEnd > now) && db.UserRoles.Any(ur => ur.UserId == u.Id && adminRole.Contains(ur.RoleId)))
                .Select(u => new Member(u.StaffAreas)).FirstOrDefaultAsync();
            if (items is not null) items[CacheKey] = m;
        }
        if (m is null) return;                     // no longer on the team
        var full = m.Areas is null;
        if (req.AnyMember || (req.FullOnly ? full : full || (m.Areas!.Value & req.Area) != 0)) context.Succeed(req);
    }
}

public record Member(StaffArea? Areas);

public static class StaffAccess
{
    public static void AddStaffPolicies(this AuthorizationOptions o)
    {
        o.AddPolicy(StaffPolicies.AnyMember, p => p.RequireRole(Roles.Admin).AddRequirements(new StaffRequirement(StaffArea.None, anyMember: true)));
        o.AddPolicy(StaffPolicies.FullAdmin, p => p.RequireRole(Roles.Admin).AddRequirements(new StaffRequirement(StaffArea.None, fullOnly: true)));
        o.AddPolicy(StaffPolicies.Support, p => p.RequireRole(Roles.Admin).AddRequirements(new StaffRequirement(StaffArea.Support)));
        o.AddPolicy(StaffPolicies.Finance, p => p.RequireRole(Roles.Admin).AddRequirements(new StaffRequirement(StaffArea.Finance)));
        o.AddPolicy(StaffPolicies.Catalogue, p => p.RequireRole(Roles.Admin).AddRequirements(new StaffRequirement(StaffArea.Catalogue)));
        o.AddPolicy(StaffPolicies.Moderation, p => p.RequireRole(Roles.Admin).AddRequirements(new StaffRequirement(StaffArea.Support | StaffArea.Catalogue)));
        o.AddPolicy(StaffPolicies.People, p => p.RequireRole(Roles.Admin).AddRequirements(new StaffRequirement(StaffArea.Support | StaffArea.Finance)));
    }

    /// <summary>Admins who should hear about something in this area (full admins always).</summary>
    public static IQueryable<ApplicationUser> AdminsFor(this ApplicationDbContext db, StaffArea area)
    {
        var adminRole = db.Roles.Where(r => r.Name == Roles.Admin).Select(r => r.Id);
        return db.Users.Where(u => db.UserRoles.Any(ur => ur.UserId == u.Id && adminRole.Contains(ur.RoleId))
            && (u.StaffAreas == null || (u.StaffAreas.Value & area) != 0));
    }
}
