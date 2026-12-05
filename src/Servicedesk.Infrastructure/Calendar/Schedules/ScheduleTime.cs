namespace Servicedesk.Infrastructure.Calendar.Schedules;

/// Pure date/time rules of calendar schedules. Template times are local
/// wall-clock minutes in the server zone (App.TimeZone); every day of a week
/// converts on its own, so 08:30 stays 08:30 across a DST change.
public static class ScheduleTime
{
    /// 0 = Monday … 6 = Sunday.
    public static int WeekdayIndex(DateOnly day) => ((int)day.DayOfWeek + 6) % 7;

    public static bool IsOn(int weekdays, DateOnly day) => (weekdays & (1 << WeekdayIndex(day))) != 0;

    public static DateOnly WeekStart(DateOnly day) => day.AddDays(-WeekdayIndex(day));

    public static bool IsMonday(DateOnly day) => WeekdayIndex(day) == 0;

    /// The days of the week starting at <paramref name="monday"/> that the
    /// weekday mask includes, in order.
    public static IReadOnlyList<DateOnly> Days(DateOnly monday, int weekdays) =>
        Enumerable.Range(0, 7).Select(i => monday.AddDays(i)).Where(d => IsOn(weekdays, d)).ToList();

    /// Local minute on a day → UTC. A time that does not exist (the hour
    /// skipped when the clocks go forward) moves to the first valid minute
    /// after it; an ambiguous time (clocks go back) is read as standard time.
    public static DateTime ToUtc(DateOnly day, int minute, TimeZoneInfo tz)
    {
        var local = DateTime.SpecifyKind(day.ToDateTime(TimeOnly.MinValue).AddMinutes(minute), DateTimeKind.Unspecified);
        for (var i = 0; i < 24 && tz.IsInvalidTime(local); i++) local = local.AddMinutes(15);
        return TimeZoneInfo.ConvertTimeToUtc(local, tz);
    }

    /// UTC → (local day, minute of that day). End times on the next midnight
    /// read as minute 1440 of the day they end, when <paramref name="endOf"/>
    /// is that day.
    public static int LocalMinute(DateTime utc, DateOnly endOf, TimeZoneInfo tz)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), tz);
        var day = DateOnly.FromDateTime(local);
        var minute = local.Hour * 60 + local.Minute;
        return day > endOf && minute == 0 ? ScheduleLimits.MinutesPerDay : minute;
    }

    public static DateOnly LocalDay(DateTime utc, TimeZoneInfo tz)
        => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), tz));

    public static bool ValidMinutes(int start, int end) => start >= 0 && end <= ScheduleLimits.MinutesPerDay && end > start;
}
