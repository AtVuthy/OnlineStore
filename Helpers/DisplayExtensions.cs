using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using OnlineStore.Models;

namespace OnlineStore.Helpers;

public static class DisplayExtensions
{
    private static readonly CultureInfo Usd = CultureInfo.GetCultureInfo("en-US");

    public static string DisplayName(this Enum value) =>
        value.GetType().GetMember(value.ToString()).FirstOrDefault()
            ?.GetCustomAttribute<DisplayAttribute>()?.GetName() ?? value.ToString();

    /// <summary>Translated display name of an enum value (key = its English display name).</summary>
    public static string Localized(this Enum value, Microsoft.Extensions.Localization.IStringLocalizer L) => L[value.DisplayName()];

    /// <summary>"Sokha Chan" → "S*** C." so public winner lists don't show full names.</summary>
    public static string MaskName(this string? name)
    {
        var parts = (name ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "***";
        var first = parts[0].Length <= 1 ? parts[0] : parts[0][..1] + "***";
        return parts.Length > 1 ? $"{first} {parts[^1][..1]}." : first;
    }

    public static string Money(this decimal value) => value.ToString("C2", Usd);

    // Dates follow the reader's language: 10 Nov 2026 · 10 វិច្ឆិកា 2026 · 2026年11月10日
    private static bool Zh => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh";
    private static bool Km => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "km";

    public static string ToDate(this DateTime d) => d.ToString(Zh ? "yyyy年M月d日" : Km ? "d MMMM yyyy" : "dd MMM yyyy", CultureInfo.CurrentCulture);
    public static string ToDate(this DateOnly d) => d.ToDateTime(TimeOnly.MinValue).ToDate();
    public static string ToDateTime(this DateTime d) => d.ToDate() + " " + d.ToString("HH:mm", CultureInfo.InvariantCulture);
    public static string ToDayMonth(this DateTime d) => d.ToString(Zh ? "M月d日" : Km ? "d MMMM" : "dd MMM", CultureInfo.CurrentCulture);
    public static string ToDayMonth(this DateOnly d) => d.ToDateTime(TimeOnly.MinValue).ToDayMonth();

    public static string BadgeClass(this OrderStatus s) => s switch
    {
        OrderStatus.Pending => "text-bg-warning",
        OrderStatus.Processing => "text-bg-info",
        OrderStatus.Shipped => "text-bg-primary",
        OrderStatus.Delivered => "text-bg-success",
        _ => "text-bg-secondary"
    };

    public static string BadgeClass(this FulfilmentStatus s) => s switch
    {
        FulfilmentStatus.Pending => "text-bg-warning",
        FulfilmentStatus.Shipped => "text-bg-primary",
        FulfilmentStatus.Delivered => "text-bg-success",
        _ => "text-bg-secondary"
    };

    public static string BadgeClass(this PaymentStatus s) => s switch
    {
        PaymentStatus.Paid => "text-bg-success",
        PaymentStatus.Pending => "text-bg-warning",
        PaymentStatus.Refunded => "text-bg-info",
        _ => "text-bg-secondary"
    };

    public static string BadgeClass(this SellerStatus s) => s switch
    {
        SellerStatus.Approved => "text-bg-success",
        SellerStatus.Pending => "text-bg-warning",
        SellerStatus.Suspended => "text-bg-danger",
        _ => "text-bg-secondary"
    };
}
