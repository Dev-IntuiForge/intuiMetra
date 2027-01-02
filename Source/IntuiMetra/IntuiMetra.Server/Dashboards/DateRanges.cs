using System.Globalization;
using System.Xml.Linq;
using DevExpress.Data.Filtering;
using DevExpress.DataAccess;
using DevExpress.DataAccess.Sql;
using IntuiMetra.Server.Explore;
using IntuiMetra.Server.Storage;
using Npgsql;
using NpgsqlTypes;
using static IntuiMetra.Server.Translations.Words;

namespace IntuiMetra.Server.Dashboards;

/// <summary>A date range as chosen: its name and, where the name needs them, X and Y or two dates.</summary>
public sealed record Period(string? Range, int? X = 1, int? Y = 1, DateTime? Start = null, DateTime? End = null);

/// <summary>
/// Date ranges by name (M59, design note §5.12), the same for dashboards and Explore. PostgreSQL turns
/// a name into dates (report.period_start and report.period_end, Database/date_ranges.sql). A dashboard
/// carries five parameters, hidden from DevExpress's own dialog because IntuiMetra's Dates window sets
/// them. A query that should follow them uses them; one that needs another range doesn't.
/// </summary>
public static class DateRanges
{
    /// <summary>Unit: "X units starting Y units ago" needs X and Y. Custom: needs a start and an end date.</summary>
    public sealed record Range(string Name, string Group, string? Unit = null, bool Custom = false);

    /// <summary>The names people choose from: this list is the only one. report.period_bounds() knows them all.</summary>
    public static readonly IReadOnlyList<Range> All =
    [
        new("Today", "Days"), new("Yesterday", "Days"), new("X Days Starting Y Days Ago", "Days", "days"),
        new("This Week To Date", "Weeks"), new("This Week", "Weeks"), new("Last Week", "Weeks"), new("X Weeks Starting Y Weeks Ago", "Weeks", "weeks"),
        new("This Month To Date", "Months"), new("This Month", "Months"), new("Last Month", "Months"), new("X Months Starting Y Months Ago", "Months", "months"),
        new("This Quarter To Date", "Quarters"), new("This Quarter", "Quarters"), new("Last Quarter", "Quarters"), new("X Quarters Starting Y Quarters Ago", "Quarters", "quarters"),
        new("This Year To Date", "Years"), new("This Year", "Years"), new("Last Year", "Years"), new("Last Year To Date", "Years"), new("X Years Starting Y Years Ago", "Years", "years"),
        new("Today Last Year", "The same time last year"), new("Yesterday Last Year", "The same time last year"),
        new("This Week Last Year", "The same time last year"), new("This Week To Date Last Year", "The same time last year"), new("Last Week Last Year", "The same time last year"),
        new("This Month Last Year", "The same time last year"), new("This Month To Date Last Year", "The same time last year"), new("Last Month Last Year", "The same time last year"),
        new("This Quarter Last Year", "The same time last year"), new("This Quarter To Date Last Year", "The same time last year"), new("Last Quarter Last Year", "The same time last year"),
        new("Custom Date Range", "Other", Custom: true), new("Undefined Date Range", "Other"),
    ];

    /// <summary>What a new dashboard or exploration starts with.</summary>
    public const string Default = "This Month To Date";

    /// <summary>FlexQuery 360's parameter names, in the order the functions take them.</summary>
    public static readonly IReadOnlyList<(string Name, Type Type, NpgsqlDbType Db)> Parameters =
    [
        ("DateRange", typeof(string), NpgsqlDbType.Text), ("X", typeof(int), NpgsqlDbType.Integer), ("Y", typeof(int), NpgsqlDbType.Integer),
        ("CustomStartDate", typeof(DateTime), NpgsqlDbType.Timestamp), ("CustomEndDate", typeof(DateTime), NpgsqlDbType.Timestamp),
    ];
    private static readonly string[] Names = [.. Parameters.Select(p => p.Name)];

    // ---- dashboards ----

    /// <summary>
    /// Makes sure a dashboard has the five parameters, on opening and on saving, so none can be lost.
    /// Missing ones are added; one it has keeps its value and whether it is visible, but gets the right
    /// type back, and a value if it was cleared. DateRange always has our list of names, so DevExpress's
    /// own parameter window shows a drop-down, for a designer who makes the parameters visible.
    /// </summary>
    public static XDocument Complete(XDocument dashboard)
    {
        var root = dashboard.Root!;
        var list = root.Element("Parameters");
        var has = list?.Elements("Parameter").Select(p => (string?)p.Attribute("Name")).ToHashSet() ?? [];
        var missing = Parameters.Where(p => !has.Contains(p.Name)).Select(p => New(p.Name, p.Type)).ToList();
        foreach (var p in list?.Elements("Parameter").ToList() ?? [])
            if (Parameters.FirstOrDefault(x => x.Name == (string?)p.Attribute("Name")) is { Name: not null } known) Repair(p, known.Type);
        if (missing.Count > 0 && list is null)
        {
            list = new XElement("Parameters");
            // DevExpress's own order: after the data sources.
            if (root.Element("DataSources") is { } sources) sources.AddAfterSelf(list); else root.Add(list);
        }
        list!.Add(missing);
        var range = list.Elements("Parameter").First(p => (string?)p.Attribute("Name") == "DateRange");
        if (Named((string?)range.Attribute("Value")) is { } name) range.SetAttributeValue("Value", name);   // spelled as in the list
        range.Elements().Where(e => e.Name.LocalName.EndsWith("LookUpSettings")).Remove();
        range.Add(new XElement("StaticListLookUpSettings", new XElement("Values", All.Select(r => new XElement("Value", r.Name)))));
        return dashboard;
    }

    private static XElement New(string name, Type type) => new("Parameter",
        new XAttribute("Name", name),
        type == typeof(string) ? null : new XAttribute("Type", type.FullName!),
        new XAttribute("Visible", "false"),
        name == "DateRange" ? new XAttribute("Value", Default) : type == typeof(int) ? new XAttribute("Value", "1") : new XAttribute("AllowNull", "true"));

    // One value of the type the functions take: anything else and every query that follows the dates fails.
    private static void Repair(XElement p, Type type)
    {
        var was = ((string?)p.Attribute("Type"))?.Split(',')[0] ?? typeof(string).FullName;
        var value = (string?)p.Attribute("Value");
        if (was == type.FullName && (bool?)p.Attribute("AllowMultiselect") != true && (type == typeof(DateTime) || !string.IsNullOrWhiteSpace(value))) return;
        var usable = type == typeof(int) ? int.TryParse(value, out _)
            : type == typeof(DateTime) ? DateTime.TryParse(value, CultureInfo.InvariantCulture, out _)
            : Named(value) is not null;
        var fresh = New((string)p.Attribute("Name")!, type);
        if (usable) fresh.SetAttributeValue("Value", value);
        fresh.SetAttributeValue("Visible", (string?)p.Attribute("Visible"));
        if (p.Attribute("Description") is { } d) fresh.Add(new XAttribute(d));
        p.ReplaceWith(fresh);
    }

    /// <summary>The range that leaves nothing out.</summary>
    public static bool IsEvery(Period p) => Named(p.Range) == "Undefined Date Range";

    // As report.period_bounds reads a name: any case, any spaces (FlexQuery 360 has a double space in some).
    private static string? Named(string? name) =>
        string.Join(' ', (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) is var plain
            ? All.FirstOrDefault(r => string.Equals(r.Name, plain, StringComparison.OrdinalIgnoreCase))?.Name : null;

    /// <summary>The range a dashboard starts with: its parameters' default values.</summary>
    public static Period Starts(XDocument dashboard)
    {
        string? V(string name) => (string?)dashboard.Root?.Element("Parameters")?.Elements("Parameter").FirstOrDefault(p => (string?)p.Attribute("Name") == name)?.Attribute("Value");
        DateTime? Day(string name) => DateTime.TryParse(V(name), CultureInfo.InvariantCulture, out var d) ? d.Date : null;
        return new(V("DateRange") ?? Default, int.TryParse(V("X"), out var x) ? x : 1, int.TryParse(V("Y"), out var y) ? y : 1, Day("CustomStartDate"), Day("CustomEndDate"));
    }

    /// <summary>Whether any of the dashboard's queries follow the dates.</summary>
    public static bool UsedBy(XDocument? dashboard) =>
        dashboard?.Root?.Element("DataSources")?.Descendants("Query").Any(q =>
            q.Elements("Parameter").Any(p => p.Value.Contains("?DateRange", StringComparison.OrdinalIgnoreCase))
            || Uses(q.Element("Sql")?.Value)) == true;

    /// <summary>Whether SQL mentions one of the parameters (as @DateRange), outside text and comments.</summary>
    public static bool Uses(string? sql) => sql is not null && SqlText.Parameters(sql, Names).Count > 0;

    /// <summary>
    /// Custom SQL that mentions @DateRange gets it, without the designer having to link a query parameter
    /// to the dashboard's by hand. Called as DevExpress checks the SQL, before every run. Parameters the
    /// query already has (a FlexQuery 360 dashboard's) are left as they are.
    /// </summary>
    public static void Link(CustomSqlQuery? query)
    {
        if (query?.Sql is not { } sql) return;
        foreach (var name in SqlText.Parameters(sql, Names).Select(p => p.Name).Distinct())
            if (!query.Parameters.Any(p => string.Equals(p.Name.TrimStart('@'), name, StringComparison.OrdinalIgnoreCase)))
                query.Parameters.Add(new QueryParameter(name, typeof(Expression), new Expression($"?{name}", Parameters.First(p => p.Name == name).Type)));
    }

    /// <summary>
    /// Explore's SQL with the parameters as $1 to $5 (give the command <see cref="Values"/> when it uses
    /// them). Done here rather than left to Npgsql, so the text PostgreSQL reads is known exactly and the
    /// position of an error can be put back to where it is in the SQL as written.
    /// </summary>
    public static (string Sql, bool UsesDates, Func<int?, int?> Written) Bind(string body)
    {
        var used = SqlText.Parameters(body, Names);
        var sql = body;
        foreach (var (name, at, length) in used.Reverse())
            sql = $"{sql[..at]}${Array.IndexOf(Names, name) + 1}{sql[(at + length)..]}";
        return (sql, used.Count > 0, position =>
        {
            if (position is not { } p) return null;
            foreach (var (_, at, length) in used)
            {
                if (p <= at + 1) break;
                p = Math.Max(at + 1, p + length - 2);   // "$1" is two characters
            }
            return p;
        });
    }

    // ---- dates ----

    /// <summary>The first and last day, as PostgreSQL works them out. Throws what's wrong with the range, in words.</summary>
    public static (DateOnly Start, DateOnly End) Resolve(Period period, string connection)
    {
        using var c = new NpgsqlConnection(connection);
        c.Open();
        using var cmd = new NpgsqlCommand("SELECT start_date, end_date FROM report.period_bounds($1, $2, $3, $4, $5)", c);
        foreach (var p in Values(period)) cmd.Parameters.Add(p);
        try
        {
            using var r = cmd.ExecuteReader();
            r.Read();
            return (r.GetFieldValue<DateOnly>(0), r.GetFieldValue<DateOnly>(1));
        }
        catch (PostgresException ex) when (ex.SqlState is "22023" or "22008" or "22003") { throw new ExploreService.Problem(ex.SqlState == "22023" ? ex.MessageText : T("Those numbers go too far back.")); }
        catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.UndefinedFunction)
        { throw new ExploreService.Problem(T("Date ranges aren't in this database yet. Run Database/date_ranges.sql, then try again."), 503); }
    }

    /// <summary>The five values in order, unnamed ($1 to $5).</summary>
    public static IEnumerable<NpgsqlParameter> Values(Period p)
    {
        object?[] values = [p.Range, p.X, p.Y, Plain(p.Start), Plain(p.End)];
        return Parameters.Select((x, i) => new NpgsqlParameter { NpgsqlDbType = x.Db, Value = values[i] ?? DBNull.Value });
        static DateTime? Plain(DateTime? d) => d is { } v ? DateTime.SpecifyKind(v, DateTimeKind.Unspecified) : null;
    }

    /// <summary>For print: "This Month To Date: 1 Dec 2026 to 26 Dec 2026". The month as a word reads the same in any country.</summary>
    public static string Describe(Period p, DateOnly start, DateOnly end)
    {
        if (end.Year == 9999) return T("All dates");
        var dates = start == end ? Day(start) : T($"{Day(start)} to {Day(end)}");
        var range = All.FirstOrDefault(r => string.Equals(r.Name, p.Range?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (range is { Custom: true }) return dates;
        return range is { Unit: not null } ? $"{Filled(range, p.X, p.Y)}: {dates}" : $"{T(range?.Name ?? p.Range ?? "")}: {dates}";
    }

    /// <summary>"X Days Starting Y Days Ago" with its numbers in: wherever the language puts them, as dates.js does.</summary>
    private static string Filled(Range range, int? x, int? y)
    {
        var (name, units) = (range.Name, range.Unit!);
        var said = T(name);
        if (said == name) said = name.ToLowerInvariant().Replace("x ", "X ").Replace(" y ", " Y ");
        said = System.Text.RegularExpressions.Regex.Replace(said, @"(?<!\p{L})[XY](?!\p{L})", m => $"{(m.Value == "X" ? x : y)}");
        return System.Text.RegularExpressions.Regex.Replace(said, $@"(?<!\d)1 {System.Text.RegularExpressions.Regex.Escape(T(units))}", $"1 {T(units.TrimEnd('s'))}");
    }

    /// <summary>The period in a dashboard's parameters, or null when it has no DateRange.</summary>
    public static Period? From(IEnumerable<DevExpress.Data.IParameter> parameters)
    {
        var all = parameters.ToDictionary(p => p.Name, p => p.Value, StringComparer.OrdinalIgnoreCase);
        return all.GetValueOrDefault("DateRange") is string range
            ? new Period(range, all.GetValueOrDefault("X") as int?, all.GetValueOrDefault("Y") as int?, all.GetValueOrDefault("CustomStartDate") as DateTime?, all.GetValueOrDefault("CustomEndDate") as DateTime?)
            : null;
    }

    /// <summary>What a PDF says about its dates; nothing when the dashboard's queries don't follow them.
    /// Dates that can't be worked out are left off: the elements themselves show what is wrong.</summary>
    public static string? Printed(XDocument? dashboard, Period period, string connection)
    {
        if (!UsedBy(dashboard)) return null;
        try { var (start, end) = Resolve(period, connection); return Describe(period, start, end); }
        catch (ExploreService.Problem) { return null; }
    }

    // ---- pages ----

    /// <summary>For the Dates window in the viewer, designer and Explore. On both ports: it only turns names into dates.</summary>
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/dates", () => Results.Ok(new { ranges = All, @default = Default }));
        app.MapGet("/api/dates/resolve", (string? range, int? x, int? y, DateTime? start, DateTime? end, ServerSettings settings) =>
        {
            try
            {
                var (from, to) = Resolve(new Period(range, x, y, start, end), settings.ReportingConnection);
                return Results.Ok(new { start = from, end = to });
            }
            catch (ExploreService.Problem ex) { return Results.Json(new { error = ex.Message }, statusCode: ex.Status); }
        });
        // Whether to offer the dates at all (the browser isn't told what a dashboard's queries are), and the
        // range it starts with, so people can choose the dates before they run it.
        app.MapGet("/api/dates/view/{code}", (string code, HttpContext http, CustomViewStore store, Auth.UserStore users) =>
            store.VisibleTo(Auth.Session.User(http, users)).Any(v => !v.IsExplore && string.Equals(v.Code, code, StringComparison.OrdinalIgnoreCase))
                ? Results.Ok(store.Load(code) is { } d && UsedBy(d)
                    ? new { uses = true, starts = (object?)For(Starts(Complete(d))) } : new { uses = false, starts = (object?)null })
                : Results.NotFound());
        // As dates.js has a period.
        static object For(Period p) => new { range = Named(p.Range) ?? p.Range, x = p.X, y = p.Y, start = p.Start?.ToString("yyyy-MM-dd"), end = p.End?.ToString("yyyy-MM-dd") };
    }
}

/// <summary>
/// InPeriod([business_date], ?DateRange, ?X, ?Y, ?CustomStartDate, ?CustomEndDate): the date condition in
/// the queries Add element makes, which have no SQL of their own. PostgreSQL works out the dates, so it is
/// the same condition as in custom SQL. A column with a time counts to the end of the last day.
/// </summary>
public sealed class InPeriodFunction : ICustomFunctionOperatorFormattable
{
    public const string FunctionName = "InPeriod";
    public string Name => FunctionName;
    public Type ResultType(params Type[] operands) => typeof(bool);
    public object Evaluate(params object[] operands) => throw new NotSupportedException("InPeriod is a database condition: use it in a query's filter.");
    public string Format(Type providerType, params string[] operands)
    {
        var period = string.Join(", ", operands.Skip(1));
        return $"({operands[0]} >= report.period_start({period}) AND {operands[0]} < report.period_end({period}) + 1)";
    }

    public static void Register() => CriteriaOperator.RegisterCustomFunction(new InPeriodFunction());
}
