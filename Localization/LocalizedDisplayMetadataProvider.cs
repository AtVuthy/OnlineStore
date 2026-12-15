using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;
using Microsoft.Extensions.Localization;

namespace OnlineStore.Localization;

/// <summary>Properties without [Display(Name)] get their property name translated (e.g. "Email", "Password").</summary>
public class LocalizedDisplayMetadataProvider(IStringLocalizer localizer) : IDisplayMetadataProvider
{
    public void CreateDisplayMetadata(DisplayMetadataProviderContext context)
    {
        if (context.Key.MetadataKind != ModelMetadataKind.Property || context.Key.Name is null) return;
        if (context.DisplayMetadata.DisplayName is not null) return;
        var name = context.Key.Name;
        context.DisplayMetadata.DisplayName = () => localizer[name];
    }
}
