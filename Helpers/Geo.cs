using System.Globalization;

namespace OnlineStore.Helpers;

/// <summary>Map pins: checks and Google Maps links (no API key needed).</summary>
public static class Geo
{
    /// <summary>Pins are accepted only inside a box around Cambodia (stops typing mistakes and fake values).</summary>
    public static bool InCambodia(decimal? lat, decimal? lng) => lat is >= 9.5m and <= 14.8m && lng is >= 102.2m and <= 107.8m;

    /// <summary>Both values rounded to 6 decimals (about 10 cm), or both null when the pin is missing or outside Cambodia.</summary>
    public static (decimal? Lat, decimal? Lng) Clean(decimal? lat, decimal? lng) =>
        InCambodia(lat, lng) ? (Math.Round(lat!.Value, 6), Math.Round(lng!.Value, 6)) : (null, null);

    public static string Text(decimal v) => v.ToString("0.######", CultureInfo.InvariantCulture);

    public static string? MapUrl(decimal? lat, decimal? lng) =>
        lat is null || lng is null ? null : $"https://www.google.com/maps/search/?api=1&query={Text(lat.Value)},{Text(lng.Value)}";

    public static string? DirectionsUrl(decimal? lat, decimal? lng) =>
        lat is null || lng is null ? null : $"https://www.google.com/maps/dir/?api=1&destination={Text(lat.Value)},{Text(lng.Value)}";
}
