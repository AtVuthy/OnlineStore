using System.Globalization;
using Microsoft.AspNetCore.Razor.TagHelpers;
using OnlineStore.Services;

namespace OnlineStore.TagHelpers;

/// <summary>
/// <c>&lt;riel usd="@price" /&gt;</c> writes "≈ 41,000 ៛" under a $ price, using the admin's rate
/// (Admin → Settings → Prices in Riel). Writes nothing when Riel prices are switched off.
/// </summary>
[HtmlTargetElement("riel", Attributes = "usd", TagStructure = TagStructure.WithoutEndTag)]
public class RielTagHelper(IMarketplaceSettings settings) : TagHelper
{
    public decimal Usd { get; set; }

    /// <summary>Extra CSS classes (default: small grey text).</summary>
    public string? Class { get; set; }

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var s = await settings.GetAsync();
        if (!s.ShowRielPrices || s.RielPerDollar <= 0) { output.SuppressOutput(); return; }
        output.TagName = "span";
        output.TagMode = TagMode.StartTagAndEndTag;
        output.Attributes.SetAttribute("class", "js-riel text-muted " + (Class ?? "small d-block"));
        output.Attributes.SetAttribute("data-rate", s.RielPerDollar.ToString(CultureInfo.InvariantCulture));
        output.Content.SetContent(Format(Usd, s.RielPerDollar));
    }

    /// <summary>Rounded to the nearest 100 Riel, the smallest note in daily use.</summary>
    public static string Format(decimal usd, int rate) =>
        "≈ " + (Math.Round(usd * rate / 100m, MidpointRounding.AwayFromZero) * 100m).ToString("#,0", CultureInfo.InvariantCulture) + " ៛";
}
