using System.Globalization;
using Ical.Net.CalendarComponents;
using Ical.Net.DataTypes;

namespace IntuiMetra.Server.Automation;

/// <summary>
/// When a job runs (M40). Times are local wall-clock times with no time zone ("floating" in
/// iCalendar terms), so a 07:00 job stays at 07:00 across daylight saving. The rule is the
/// RRULE the calendar's recurrence editor writes; occurrences removed in the calendar are in
/// <c>recurrence_exception</c>, as DevExtreme writes them (comma-separated yyyyMMddTHHmmss, in UTC with a Z).
/// </summary>
public static class Schedule
{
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
        ev.RecurrenceRule = new RecurrencePattern(rrule.Trim().StartsWith("RRULE:", StringComparison.OrdinalIgnoreCase) ? rrule.Trim()[6..] : rrule.Trim());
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

    /// <summary>The next occurrence after <paramref name="after"/>, looking up to a year ahead.</summary>
    public static DateTime? Next(DateTime start, string? rrule, string? exceptions, DateTime after) =>
        Occurrences(start, rrule, exceptions, after.AddSeconds(1), after.AddYears(1)).Select(t => (DateTime?)t).FirstOrDefault();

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
