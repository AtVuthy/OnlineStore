namespace OnlineStore.Helpers;

/// <summary>Builds day-by-day series in the server's time zone (zero for days without data).</summary>
public static class ChartSeries
{
    public static (DateTime FromUtc, List<DateTime> Days) Range(int days)
    {
        days = Math.Clamp(days, 7, 365);
        var today = DateTime.Now.Date;
        var list = Enumerable.Range(0, days).Select(i => today.AddDays(i - days + 1)).ToList();
        return (list[0].ToUniversalTime(), list);
    }

    public static decimal[] Sum<T>(IEnumerable<T> rows, List<DateTime> days, Func<T, DateTime> utc, Func<T, decimal> value)
    {
        var map = rows.GroupBy(r => utc(r).ToLocalTime().Date).ToDictionary(g => g.Key, g => g.Sum(value));
        return days.Select(d => Math.Round(map.GetValueOrDefault(d), 2)).ToArray();
    }

    public static int[] Count<T>(IEnumerable<T> rows, List<DateTime> days, Func<T, DateTime> utc)
    {
        var map = rows.GroupBy(r => utc(r).ToLocalTime().Date).ToDictionary(g => g.Key, g => g.Count());
        return days.Select(d => map.GetValueOrDefault(d)).ToArray();
    }
}
