namespace OnlineStore.Helpers;

/// <summary>The Privacy Policy and Terms of Use pages. Change <see cref="Version"/> whenever you change what they say.</summary>
public static class Legal
{
    /// <summary>The date of the latest wording (yyyy-MM-dd). It is shown on both pages and saved with each sign-up.</summary>
    public const string Version = "2026-12-21";

    public static DateOnly Date => DateOnly.ParseExact(Version, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
}
