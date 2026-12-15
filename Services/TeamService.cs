using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using OnlineStore.Data;
using OnlineStore.Localization;
using OnlineStore.Models;

namespace OnlineStore.Services;

/// <summary>The marketplace team: full admins and staff with limited areas (Support, Finance, Catalogue).</summary>
public interface ITeamService
{
    Task<List<ApplicationUser>> ListAsync();
    /// <summary>Creates a staff account without a password; the caller e-mails a link to choose one.</summary>
    Task<ServiceResult<ApplicationUser>> AddAsync(string email, string fullName, bool full, StaffArea areas);
    Task<ServiceResult> SetAccessAsync(string meId, string userId, bool full, StaffArea areas);
    /// <summary>Takes away admin access and locks the account (its history stays).</summary>
    Task<ServiceResult> RemoveAsync(string meId, string userId);
}

public class TeamService(ApplicationDbContext db, UserManager<ApplicationUser> users, IStringLocalizer<SharedResource> L) : ITeamService
{
    public const StaffArea AllAreas = StaffArea.Support | StaffArea.Finance | StaffArea.Catalogue;

    public async Task<List<ApplicationUser>> ListAsync() =>
        (await users.GetUsersInRoleAsync(Roles.Admin)).OrderBy(u => u.StaffAreas.HasValue).ThenBy(u => u.FullName).ToList();

    public async Task<ServiceResult<ApplicationUser>> AddAsync(string email, string fullName, bool full, StaffArea areas)
    {
        email = (email ?? "").Trim(); fullName = (fullName ?? "").Trim();
        if (fullName.Length is < 2 or > 100) return ServiceResult<ApplicationUser>.Fail(L["Please enter the person's name."]);
        if (!new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(email) || email.Length > 256)
            return ServiceResult<ApplicationUser>.Fail(L["Please enter a valid e-mail address."]);
        if (await users.FindByEmailAsync(email) is not null)
            return ServiceResult<ApplicationUser>.Fail(L["This e-mail already has an account. Please use a separate e-mail for staff."]);
        var u = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true, FullName = fullName, StaffAreas = full ? null : areas & AllAreas };
        var r = await users.CreateAsync(u);
        if (!r.Succeeded) return ServiceResult<ApplicationUser>.Fail(string.Join(" ", r.Errors.Select(e => e.Description)));
        await users.AddToRoleAsync(u, Roles.Admin);
        return ServiceResult<ApplicationUser>.Ok(u);
    }

    public async Task<ServiceResult> SetAccessAsync(string meId, string userId, bool full, StaffArea areas)
    {
        if (meId == userId) return ServiceResult.Fail(L["You can't change your own access. Ask another full admin."]);
        var u = await users.FindByIdAsync(userId);
        if (u is null || !await users.IsInRoleAsync(u, Roles.Admin)) return ServiceResult.Fail(L["Team member not found."]);
        if (!full && u.StaffAreas is null && !await OtherFullAdminAsync(userId))
            return ServiceResult.Fail(L["There must always be at least one full admin."]);
        u.StaffAreas = full ? null : areas & AllAreas;
        await users.UpdateAsync(u);
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> RemoveAsync(string meId, string userId)
    {
        if (meId == userId) return ServiceResult.Fail(L["You can't remove yourself. Ask another full admin."]);
        var u = await users.FindByIdAsync(userId);
        if (u is null || !await users.IsInRoleAsync(u, Roles.Admin)) return ServiceResult.Fail(L["Team member not found."]);
        if (u.StaffAreas is null && !await OtherFullAdminAsync(userId))
            return ServiceResult.Fail(L["There must always be at least one full admin."]);
        await users.RemoveFromRoleAsync(u, Roles.Admin);
        u.StaffAreas = StaffArea.None;   // never "full" again by accident
        await users.UpdateAsync(u);
        await users.SetLockoutEnabledAsync(u, true);
        await users.SetLockoutEndDateAsync(u, DateTimeOffset.MaxValue);
        await users.UpdateSecurityStampAsync(u);   // signs them out everywhere
        return ServiceResult.Ok();
    }

    private async Task<bool> OtherFullAdminAsync(string exceptId) =>
        (await users.GetUsersInRoleAsync(Roles.Admin)).Any(x => x.Id != exceptId && x.StaffAreas is null && !(x.LockoutEnd > DateTimeOffset.UtcNow));
}
