using System.Globalization;
using Cronos;
using Sigil.Domain.Enums;

namespace Sigil.Infrastructure.Services;

/// <summary>Works out when a scheduled job runs next.</summary>
internal static class CronSchedule
{
    /// <summary>The first run after <paramref name="after"/> (UTC), or <c>null</c> when the schedule cannot be read.</summary>
    /// <param name="after">For an interval, the start of the run before.</param>
    public static DateTime? Next(CronScheduleType type, string? schedule, string? timeZone, DateTime after)
    {
        if (schedule is null) return null;

        try
        {
            return type == CronScheduleType.Interval
                ? NextInterval(schedule, after)
                : CronExpression.Parse(schedule).GetNextOccurrence(DateTime.SpecifyKind(after, DateTimeKind.Utc), Zone(timeZone));
        }
        catch (Exception ex) when (ex is CronFormatException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static DateTime? NextInterval(string interval, DateTime after)
    {
        var parts = interval.Split(' ');
        if (parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var count) || count == 0) return null;

        return parts[1] switch
        {
            "minute" => after.AddMinutes(count),
            "hour" => after.AddHours(count),
            "day" => after.AddDays(count),
            "week" => after.AddDays(7.0 * count),
            "month" => after.AddMonths(count),
            "year" => after.AddYears(count),
            _ => null,
        };
    }

    private static TimeZoneInfo Zone(string? id) =>
        id is not null && TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) ? zone : TimeZoneInfo.Utc;
}
