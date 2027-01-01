using System.Globalization;
using System.Text.RegularExpressions;
using IntuiMetra.Server.Explore;

namespace IntuiMetra.Server.Automation;

/// <summary>
/// Reads a Data Set for its files (M68, §4.9a): the main rows, then each detail's rows for the ones that go. Everything
/// comes from one snapshot of the database. A detail is read once for all the rows above it, not once for each.
/// </summary>
public static class DetailRows
{
    /// <summary>The main rows as the layout has them. Most: enough to look at; without it all of them, or none if there are too many.</summary>
    public static ExploreFiles Rows(ExploreService explore, ExploreService.Snapshot at, ExploreContent saved, string? layout, int? most = null)
    {
        var data = explore.Run(saved.Query, most, ExploreFiles.Dates(layout, saved.DateColumn is not null), forFile: most is null, dateColumn: saved.DateColumn, within: at);
        if (data.Truncated && most is null) throw TooMany("The query returns");
        var shaped = ExploreFiles.Shape(data, layout);
        shaped.Partly = data.Truncated;
        return shaped;
    }

    private static InvalidOperationException TooMany(string what) => new($"{what} more than {ExploreService.FileRows:N0} rows. Narrow it down: a file is never cut short.");

    /// <summary>Puts with the main rows whichever details the files hold. Sql: what the page ran for each detail, by its id, which
    /// may not be saved yet (M75); without it each is read from its view.</summary>
    public static void Read(ExploreService explore, ExploreService.Snapshot at, ExploreFiles main, IReadOnlyList<DataSetDetail> details, IReadOnlyList<TaskOutput> files, string? layout, IReadOnlyDictionary<string, string>? sql = null)
    {
        var wanted = files.Where(o => o.Holds).SelectMany(o => o.Levels ?? []).Select(l => l.Id).ToHashSet();
        var here = details.Where(d => wanted.Contains(d.Id)).ToList();
        if (here.Count == 0) return;
        var own = sql is null ? explore.UdViews().ToDictionary(v => v.ViewName, v => v.Sql) : [];
        void Below(ExploreFiles above, string? parent) => above.Parts = here.Where(d => d.Parent == parent).Select(d =>
        {
            ExploreFiles.Part part;
            try { part = sql is null ? One(explore, at, above, d, layout, d.Query, own.GetValueOrDefault(d.View)) : One(explore, at, above, d, layout, sql[d.Id], sql[d.Id]); }
            catch (ExploreService.Problem ex) { throw new InvalidOperationException($"{d.Name}: {ex.Message}"); }
            catch (InvalidOperationException ex) { throw new InvalidOperationException($"{d.Name}: {ex.Message}"); }
            Below(part.Files, d.Id);
            return part;
        }).ToList();
        Below(main, null);
    }

    private static ExploreFiles.Part One(ExploreService explore, ExploreService.Snapshot at, ExploreFiles above, DataSetDetail d, string? layout, string query, string? sql)
    {
        var from = d.Links.Select(l => above.Columns.FirstOrDefault(f => f.Name == l.From) ?? throw new InvalidOperationException($"it's linked by {l.From}, which the rows above it no longer have.")).ToList();
        var parents = above.Rows.Where(r => from.All(f => r[f.At] is not null)).ToList();   // nothing belongs to nothing
        var among = d.Links.Select((l, i) => new ExploreService.Among(l.To, parents.Select(r => Number(ExploreFiles.Plain(r[from[i].At]), from[i].Type)).ToHashSet())).ToList();
        var data = parents.Count == 0 ? explore.Run(query, 0, within: at) : explore.Run(query, forFile: true, among: among, within: at);
        if (data.Truncated) throw TooMany("it has");
        var to = d.Links.Select(l => data.Columns.ToList().FindIndex(c => c.Name == l.To) is >= 0 and var i ? i : throw new InvalidOperationException($"it's linked by {l.To}, which it no longer has.")).ToList();

        // PostgreSQL has found the rows; which belongs to which is worked out here, by the detail's own kind of column.
        // Should the two ever disagree, the task stops rather than leave a row out.
        var keys = among.Select((a, i) => a.Values.Select(v => Same(v, data.Columns[to[i]])).ToHashSet()).ToList();
        foreach (var r in data.Rows)
            for (var i = 0; i < to.Count; i++)
                if (!keys[i].Contains(Same(ExploreFiles.Plain(r[to[i]]), data.Columns[to[i]])))
                    throw new InvalidOperationException($"its rows can't be matched by {d.Links[i].To}, because {ExploreFiles.Plain(r[to[i]])} is written another way in the rows above. Make both columns the same type in the SQL.");

        // Document lines go in their own order, unless its SQL gives one; the layout's sorting then goes first.
        if (!Regex.IsMatch(sql ?? "", @"\border\s+by\b", RegexOptions.IgnoreCase) && data.Columns.ToList().FindIndex(c => c.Name is "line_no" or "seq" && c.DataType == "number") is >= 0 and var line)
            data = data with { Rows = data.Rows.OrderBy(r => r[line] is { } n ? Convert.ToDecimal(n, CultureInfo.InvariantCulture) : decimal.MinValue).ToList() };
        var shaped = ExploreFiles.ShapeDetail(data, layout, d);
        var byKey = shaped.Rows.GroupBy(r => string.Join('\0', to.Select(i => Same(ExploreFiles.Plain(r[i]), data.Columns[i])))).ToDictionary(g => g.Key, g => g.ToList());
        var of = new Dictionary<object?[], List<object?[]>>(ReferenceEqualityComparer.Instance);
        foreach (var r in parents)
            if (byKey.TryGetValue(string.Join('\0', from.Select((f, i) => Same(ExploreFiles.Plain(r[f.At]), data.Columns[to[i]]))), out var mine)) of[r] = mine;
        return new(d.Id, shaped, of, from, to.Select(i => shaped.Columns[i]).ToList());
    }

    /// <summary>5 and 5.00 are one number, and a fixed-length code's spaces at the end don't count.</summary>
    private static string Same(string value, ExploreService.Column column) =>
        column.Type.StartsWith("character(") || column.Type == "character" ? value.TrimEnd(' ') : Number(value, column.DataType);
    private static string Number(string value, string type) =>
        type == "number" && decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n.ToString("0.############################", CultureInfo.InvariantCulture) : value;
}
