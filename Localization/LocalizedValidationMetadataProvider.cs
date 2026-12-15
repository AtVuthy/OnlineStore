using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;

namespace OnlineStore.Localization;

/// <summary>
/// Gives every validation attribute an English message template, so the shared
/// localizer can translate it (attributes without ErrorMessage would otherwise
/// use built-in English text that bypasses localization).
/// </summary>
public class LocalizedValidationMetadataProvider : IValidationMetadataProvider
{
    public void CreateValidationMetadata(ValidationMetadataProviderContext context)
    {
        foreach (var attr in context.ValidationMetadata.ValidatorMetadata.OfType<ValidationAttribute>())
        {
            if (attr.ErrorMessage is not null || attr.ErrorMessageResourceName is not null) continue;
            attr.ErrorMessage = attr switch
            {
                RequiredAttribute => "The {0} field is required.",
                StringLengthAttribute { MinimumLength: > 0 } => "The {0} must be between {2} and {1} characters long.",
                StringLengthAttribute => "The {0} can be at most {1} characters long.",
                RangeAttribute => "The {0} must be between {1} and {2}.",
                EmailAddressAttribute => "Please enter a valid email address.",
                PhoneAttribute => "Please enter a valid phone number.",
                _ => null
            };
        }
    }
}
