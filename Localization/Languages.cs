using System.Globalization;

namespace OnlineStore.Localization;

public static class Languages
{
    public const string Default = "en";

    /// <summary>Culture name → name shown in the language menu (in its own language).</summary>
    public static readonly (string Culture, string Native, string Short)[] All =
    [
        ("en", "English", "EN"),
        ("km", "ខ្មែរ", "ខ្មែរ"),
        ("zh-Hans", "中文", "中文")
    ];

    public static readonly CultureInfo[] Cultures = All.Select(l => new CultureInfo(l.Culture)).ToArray();

    public static bool IsKhmer => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "km";
    public static bool IsChinese => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh";
}
