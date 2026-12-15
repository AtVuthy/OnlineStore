using System.ComponentModel.DataAnnotations;

namespace OnlineStore.Helpers;

/// <summary>Server-side check for required checkboxes (pair with the HTML "required" attribute for the client).</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class MustBeTrueAttribute : ValidationAttribute
{
    public override bool IsValid(object? value) => value is true;
}
