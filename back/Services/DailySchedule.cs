using System.Globalization;

namespace ERental.Services;

internal static class DailySchedule
{
    public static DateTime NextRun(DateTime now, string? raw, TimeOnly fallback)
    {
        var at = TimeOnly.TryParse(raw, CultureInfo.InvariantCulture, out var parsed) ? parsed : fallback;
        var today = now.Date.Add(at.ToTimeSpan());
        return today > now ? today : today.AddDays(1);
    }
}
