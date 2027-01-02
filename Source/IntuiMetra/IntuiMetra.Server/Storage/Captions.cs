using System.Xml.Linq;
using Npgsql;
using static IntuiMetra.Server.Translations.Words;

namespace IntuiMetra.Server.Storage;

/// <summary>
/// The captions columns have when nobody has given them one (M37, §4.8), the default ones in metra.translation. They are put
/// in as a dashboard is shown and never saved in it. A scheduled Excel or CSV file doesn't get them: another
/// program may read it, and changing a caption here must not change that file (§5.14).
/// In the reader's language where the general translations have the caption's words (M77).
/// </summary>
public sealed class Captions(ServerSettings settings)
{
    public sealed record Caption(string? View, string Column, string Text);

    public IReadOnlyList<Caption> All()
    {
        try
        {
            using var c = new NpgsqlConnection(settings.MetadataConnection);
            c.Open();
            using var cmd = new NpgsqlCommand("SELECT view_name, source, text FROM metra.translation WHERE type = 'column' AND is_default ORDER BY source, view_name", c);
            using var r = cmd.ExecuteReader();
            var list = new List<Caption>();
            while (r.Read()) list.Add(new(r.IsDBNull(0) ? null : r.GetString(0), r.GetString(1), r.GetString(2)));
            return list;
        }
        // translations.sql hasn't been run here: columns keep their own names.
        catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.UndefinedTable or PostgresErrorCodes.InsufficientPrivilege) { return []; }
    }

    /// <summary>Captions a dashboard's fields that have none of their own. Changes the copy it is given.</summary>
    public XDocument Show(XDocument dashboard) => Put(dashboard, All());

    public static XDocument Put(XDocument dashboard, IReadOnlyList<Caption> captions)
    {
        if (captions.Count == 0) return dashboard;
        var known = captions.ToDictionary(c => (c.View ?? "", c.Column), c => c.Text);
        // The view each query reads, when it's only one: a caption for that view wins.
        var views = dashboard.Descendants("SqlDataSource").SelectMany(s => s.Elements("Query")
                .Where(q => q.Element("Tables")?.Elements("Table").ToList() is { Count: 1 })
                .Select(q => (Key: ((string?)s.Attribute("ComponentName") ?? "", (string?)q.Attribute("Name") ?? ""), View: ((string?)q.Element("Tables")!.Element("Table")!.Attribute("Name") ?? "").Split('.')[^1])))
            .GroupBy(x => x.Key).ToDictionary(g => g.Key, g => g.First().View);

        foreach (var fields in dashboard.Descendants("DataItems"))
        {
            var element = fields.Parent!;
            var view = views.GetValueOrDefault(((string?)element.Attribute("DataSource") ?? "", (string?)element.Attribute("DataMember") ?? ""), "");
            // A grid column or a series can have the caption instead of its field.
            var named = element.Descendants().Where(e => e.Attribute("Name") is not null && e.Parent != fields)
                .SelectMany(e => e.Elements()).Select(e => (string?)e.Attribute("DefaultId")).OfType<string>().ToHashSet();
            var all = fields.Elements().ToList();
            foreach (var f in all)
            {
                if (!string.IsNullOrEmpty((string?)f.Attribute("Name")) || (string?)f.Attribute("DataMember") is not { Length: > 0 } column) continue;
                if ((string?)f.Attribute("DefaultId") is { } id && named.Contains(id)) continue;
                if (!known.TryGetValue((view, column), out var text) && !known.TryGetValue(("", column), out text)) continue;
                var how = f.Name.LocalName == "Measure" ? Summary((string?)f.Attribute("SummaryType")) : null;
                // The same date by year and by month would otherwise have one caption.
                if (f.Name.LocalName == "Dimension" && all.Where(x => x.Name == f.Name && (string?)x.Attribute("DataMember") == column).ToList() is { Count: > 1 } same
                    && same.Any(x => x.Attribute("DateTimeGroupInterval") is not null))
                    how = Interval((string?)f.Attribute("DateTimeGroupInterval") ?? "Year");   // DevExpress leaves its default out
                f.SetAttributeValue("Name", how is null ? T(text) : $"{T(text)} ({how})");
            }
        }
        return dashboard;
    }

    /// <summary>How a value is summarised, in the field picker's words (element-form.js); adding up goes without saying.</summary>
    private static string? Summary(string? type) => type switch
    {
        null or "" or "Sum" => null,
        "Min" => T("lowest"),
        "Max" => T("highest"),
        "CountDistinct" => T("number of different"),
        "Average" => T("average"),
        "Count" => T("count"),
        "Median" => T("median"),
        _ => Plainly(type),
    };

    private static string Interval(string type) => type switch
    {
        "Year" => T("year"),
        "Quarter" => T("quarter"),
        "Month" => T("month"),
        "Day" => T("day"),
        "DayOfWeek" => T("day of week"),
        "WeekOfYear" => T("week of year"),
        "MonthYear" => T("month year"),
        "QuarterYear" => T("quarter year"),
        "DayMonthYear" => T("day month year"),
        "Hour" => T("hour"),
        _ => Plainly(type),
    };

    private static string Plainly(string name) => string.Concat(name.Select((c, i) => char.IsUpper(c) ? (i > 0 ? " " : "") + char.ToLowerInvariant(c) : c.ToString()));
}
