using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Models;

namespace OnlineStore.Services;

/// <summary>
/// Accounts need an e-mail address or a log-in phone number. An e-mail, when there is one, must be valid and unique
/// (Identity's own check would refuse accounts without e-mail, so RequireUniqueEmail is off and this takes its place).
/// </summary>
public class EmailOrPhoneValidator(IdentityErrorDescriber describer, Microsoft.Extensions.Localization.IStringLocalizer<OnlineStore.Localization.SharedResource> L) : IUserValidator<ApplicationUser>
{
    private static readonly System.ComponentModel.DataAnnotations.EmailAddressAttribute EmailCheck = new();

    public async Task<IdentityResult> ValidateAsync(UserManager<ApplicationUser> manager, ApplicationUser user)
    {
        var errors = new List<IdentityError>();
        var email = await manager.GetEmailAsync(user);
        if (string.IsNullOrWhiteSpace(email))
        {
            if (string.IsNullOrWhiteSpace(user.LoginPhone)) errors.Add(describer.InvalidEmail(email));
        }
        else if (!EmailCheck.IsValid(email)) errors.Add(describer.InvalidEmail(email));
        else
        {
            var owner = await manager.FindByEmailAsync(email);
            if (owner is not null && !string.Equals(await manager.GetUserIdAsync(owner), await manager.GetUserIdAsync(user), StringComparison.Ordinal))
                errors.Add(describer.DuplicateEmail(email));
        }
        if (!string.IsNullOrWhiteSpace(user.LoginPhone)
            && await manager.Users.AnyAsync(u => u.LoginPhone == user.LoginPhone && u.Id != user.Id))
            errors.Add(new IdentityError { Code = "DuplicatePhone", Description = L["The phone number {0} is already used by another account.", Helpers.PhoneNumbers.Display(user.LoginPhone)] });
        return errors.Count == 0 ? IdentityResult.Success : IdentityResult.Failed([.. errors]);
    }
}
