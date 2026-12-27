using System.Globalization;
using Ical.Net.CalendarComponents;
using Ical.Net.DataTypes;

namespace IntuiMetra.Server.Automation;

/// <summary>
/// When a schedule's tasks run (M40, M65). Times are local wall-clock times with no time zone ("floating" in
/// iCalendar terms), so a 07:00 run stays at 07:00 across daylight saving. The rule is the
/// RRULE the calendar's recurrence editor writes; occurrences removed in the calendar are in
/// <c>recurrence_exception</c>, as DevExtreme writes them (comma-separated yyyyMMddTHHmmss, in UTC with a Z).
/// </summary>
public static class Schedule
{
    /// <summary>A time as the database keeps it: local, with no time zone, to the minute.</summary>
    public static DateTime Minute(DateTime t)
    {
        if (t.Kind == DateTimeKind.Utc) t = t.ToLocalTime();
        return new DateTime(t.Year, t.Month, t.Day, t.Hour, t.Minute, 0, DateTimeKind.Unspecified);
    }

    /// <summary>When a time really comes. One in the hour skipped as daylight saving starts comes an hour later by the
    /// clock: 02:30 is 03:30 that night.</summary>
    public static DateTime Happens(DateTime t) => TimeZoneInfo.Local.IsInvalidTime(t) ? t.AddHours(1) : t;

    public static string? Frequency(string rrule) =>
        System.Text.RegularExpressions.Regex.Match(rrule, @"(?:^|[;:])FREQ=([A-Z]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase) is { Success: true } m ? m.Groups[1].Value.ToUpperInvariant() : null;

    /// <summary>Occurrences that start in [from, to], in order.</summary>
    public static IEnumerable<DateTime> Occurrences(DateTime start, string? rrule, string? exceptions, DateTime from, DateTime to)
    {
        var removed = ParseExceptions(exceptions);
        if (string.IsNullOrWhiteSpace(rrule))
        {
            if (start >= from && start <= to && !removed.Contains(start)) yield return start;
            yield break;
        }
        var ev = new CalendarEvent { DtStart = Floating(start) };
        ev.RecurrenceRule = new RecurrencePattern(LocalUntil(rrule));
        // Start searching at the job's start or `from`, whichever is later.
        var searchFrom = from > start ? from : start;
        foreach (var o in ev.GetOccurrences(Floating(searchFrom)))
        {
            var t = Local(o.Period.StartTime);
            if (t > to) yield break;
            if (t < from || removed.Contains(t)) continue;
            yield return t;
        }
    }

    /// <summary>The removed occurrences, moved to a schedule's new time of day: otherwise they'd match nothing, and
    /// the runs skipped or moved would come back.</summary>
    public static string? Retime(string? exceptions, string rrule, DateTime was, DateTime now)
    {
        if (exceptions is null || was.TimeOfDay == now.TimeOfDay || Frequency(rrule) == "HOURLY") return exceptions;
        return string.Join(',', ParseExceptions(exceptions).Order().Select(t =>
            DateTime.SpecifyKind(t.TimeOfDay == was.TimeOfDay ? t.Date + now.TimeOfDay : t, DateTimeKind.Local).ToUniversalTime().ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture)));
    }

    /// <summary>The next occurrence after <paramref name="after"/>, looking up to a year ahead.</summary>
    public static DateTime? Next(DateTime start, string? rrule, string? exceptions, DateTime after) =>
        Occurrences(start, rrule, exceptions, after.AddSeconds(1), after.AddYears(1)).Select(t => (DateTime?)t).FirstOrDefault();

    /// <summary>DevExtreme writes UNTIL in UTC (midnight local at the start of the end date,
    /// e.g. UNTIL=20261223T110000Z for 24 December in New Zealand), but the job's times are
    /// local. The UNTIL time becomes a local time too, so both compare as wall-clock times.</summary>
    public static string LocalUntil(string rrule)
    {
        var rule = rrule.Trim();
        if (rule.StartsWith("RRULE:", StringComparison.OrdinalIgnoreCase)) rule = rule[6..];
        return System.Text.RegularExpressions.Regex.Replace(rule, @"UNTIL=(\d{8}T\d{6})Z", m =>
        {
            var utc = DateTime.SpecifyKind(DateTime.ParseExact(m.Groups[1].Value, "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture), DateTimeKind.Utc);
            return "UNTIL=" + utc.ToLocalTime().ToString("yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture);
        }, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }

    private static CalDateTime Floating(DateTime t) =>
        new(t.Year, t.Month, t.Day, t.Hour, t.Minute, t.Second);

    private static DateTime Local(CalDateTime t) =>
        new(t.Year, t.Month, t.Day, t.Hour, t.Minute, t.Second, DateTimeKind.Unspecified);

    private static HashSet<DateTime> ParseExceptions(string? s)
    {
        var set = new HashSet<DateTime>();
        if (string.IsNullOrWhiteSpace(s)) return set;
        foreach (var part in s.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            // DevExtreme writes removed occurrences in UTC (a trailing Z) even though the job's
            // times are local; the server's own time zone turns them back into local times.
            var utc = part.EndsWith('Z') || part.EndsWith('z');
            var p = part.TrimEnd('Z', 'z');
            if (DateTime.TryParseExact(p, ["yyyyMMdd'T'HHmmss", "yyyyMMdd'T'HHmm", "yyyy-MM-dd'T'HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var t))
                set.Add(utc ? DateTime.SpecifyKind(DateTime.SpecifyKind(t, DateTimeKind.Utc).ToLocalTime(), DateTimeKind.Unspecified) : t);
        }
        return set;
    }
}
