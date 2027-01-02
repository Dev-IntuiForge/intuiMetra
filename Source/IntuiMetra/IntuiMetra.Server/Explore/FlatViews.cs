using System.Text.RegularExpressions;
using IntuiMetra.Server.Storage;

namespace IntuiMetra.Server.Explore;

/// <summary>
/// Flat views (M68 step 4, §4.9a): one row for each of a detail's rows, with the columns chosen from the rows above
/// beside it. The join is written here from the Data Set's links and saved as an ordinary ud_ view, which reads the
/// Data Set's own views. Nothing else is kept: the form can open a view again while its SQL is still as written here.
/// </summary>
public sealed class FlatViews(CustomViewStore store, ExploreService explore)
{
    /// <summary>Level: the detail's id, or empty for the main rows. As: its name in the view. Once: only on the first
    /// row of each, so that adding it up counts it once.</summary>
    public sealed record FlatColumn(string? Level, string? Name, string? As, bool Once = false);
    /// <summary>Detail: null for the main rows by themselves. View: the flat view to change; without it a new one is made.</summary>
    public sealed record FlatRequest(string? Detail, List<FlatColumn>? Columns, string? View = null, string? Name = null, string? Description = null, bool ShowInDashboards = true, bool Confirmed = false);

    private sealed record Level(string Id, string Name, string View, string Alias, IReadOnlyList<DetailLink> Links, IReadOnlyList<ExploreService.Column> Columns);

    private (CustomViewInfo Info, ExploreContent Content) Find(string code)
    {
        if (store.Get(code) is not { IsExplore: true } v || store.LoadExplore(v.Code) is not { } content) throw new ExploreService.Problem($"Data Set {code} not found", 404);
        if (content.MainView is null) throw new ExploreService.Problem("The SQL of this Data Set uses the date parameters, so no view can be made from it. Leave them out and choose a date column beside Dates.");
        return (v, content);
    }

    /// <summary>The main rows and each detail with their columns, and the flat views made from them before.</summary>
    public object Get(string code)
    {
        var (info, content) = Find(code);
        var columns = Columns(content);
        var reading = explore.ReadersOf(content.MainView!);
        var views = explore.UdViews().Where(v => reading.Contains(v.ViewName) && !ExploreService.IsDetail(v.ViewName))
            .Select(v => (View: v, Made: Read(content, columns, v.Sql))).Where(x => x.Made is not null)
            .Select(x => new
            {
                name = x.View.ViewName,
                // One written here is left out, so that it's written again for the columns as they become.
                Description = x.View.Description == Describe(info.Name, Chain(content, columns, x.Made!.Detail), x.Made.Columns!) ? null : x.View.Description,
                x.View.ReadOnly, x.View.ShowInDashboards, x.Made.Detail, x.Made.Columns
            });
        return new
        {
            dateColumn = content.DateColumn,
            levels = new[] { new { id = "", name = "Main", parent = (string?)null, columns = columns[""], links = Array.Empty<DetailLink>() as IReadOnlyList<DetailLink> } }
                .Concat(content.DetailList.Select(d => new { id = d.Id, name = d.Name, parent = (string?)(d.Parent ?? ""), columns = columns[d.Id], links = d.Links })),
            views,
        };
    }

    public object Preview(string code, FlatRequest req)
    {
        var (_, content) = Find(code);
        var sql = Sql(Chain(content, Columns(content), req.Detail), req.Columns);
        return new { sql, result = explore.Run(sql, 20) };
    }

    public string Save(string code, FlatRequest req, string? userId)
    {
        var (info, content) = Find(code);
        var chain = Chain(content, Columns(content), req.Detail);
        var sql = Sql(chain, req.Columns);
        CheckOneEach(chain, req.Columns!);
        var description = string.IsNullOrWhiteSpace(req.Description) ? Describe(info.Name, chain, req.Columns!) : req.Description.Trim();
        if (string.IsNullOrWhiteSpace(req.View)) return explore.SaveView(string.IsNullOrWhiteSpace(req.Name) ? throw new ExploreService.Problem("Give the view a name.") : req.Name, sql, description, false, "user", userId, show: req.ShowInDashboards).ViewName;
        var own = explore.UdViews().FirstOrDefault(v => v.ViewName == req.View && !ExploreService.IsDetail(v.ViewName)) ?? throw new ExploreService.Problem("No such view of this site's own.", 404);
        if (Read(content, Columns(content), own.Sql) is null) throw new ExploreService.Problem($"{own.ViewName} has been changed since this form opened. Open the form again.", 409);
        return explore.SaveView(own.ViewName, sql, description, true, "user", userId, confirmed: req.Confirmed, show: req.ShowInDashboards).ViewName;
    }

    private Dictionary<string, IReadOnlyList<ExploreService.Column>> Columns(ExploreContent content)
    {
        var all = new Dictionary<string, IReadOnlyList<ExploreService.Column>> { [""] = explore.Run(content.Query, 0).Columns };
        foreach (var d in content.DetailList) all[d.Id] = explore.Run(d.Query, 0).Columns;
        return all;
    }

    /// <summary>The main rows, then each detail down to the one asked for.</summary>
    private static List<Level> Chain(ExploreContent content, Dictionary<string, IReadOnlyList<ExploreService.Column>> columns, string? detail)
    {
        var path = new List<DataSetDetail>();
        for (var at = detail; !string.IsNullOrEmpty(at); at = path[0].Parent)
            path.Insert(0, content.DetailList.FirstOrDefault(d => d.Id == at) ?? throw new ExploreService.Problem("That detail isn't in the Data Set any more. Open the form again."));
        return [new("", "Main", content.MainView!, "m", [], columns[""]), .. path.Select((d, i) => new Level(d.Id, d.Name, d.View, $"d{i + 1}", d.Links, columns[d.Id]))];
    }

    private static string Name(string name) => Regex.IsMatch(name, "^[a-z_][a-z0-9_]*$") ? name : "\"" + name.Replace("\"", "\"\"") + "\"";
    private static readonly Regex Sortable = new(@"^(text|character|date|timestamp|boolean|smallint|integer|bigint|uuid)", RegexOptions.CultureInvariant);

    /// <summary>
    /// The join. A main row without any of the detail stays, so totals agree with the main rows. A total on the first
    /// row only is numbered within its row's links; the chosen main columns are named there too, which changes nothing,
    /// because they're the same on all of its rows, but lets PostgreSQL apply a date or store condition before it numbers.
    /// </summary>
    private static string Sql(IReadOnlyList<Level> chain, IReadOnlyList<FlatColumn>? columns)
    {
        if (columns is not { Count: > 0 }) throw new ExploreService.Problem("Tick at least one column.");
        var seen = new HashSet<string>();
        var list = new List<string>();
        var windows = new SortedDictionary<int, string>();
        var ahead = columns.Where(c => string.IsNullOrEmpty(c.Level) && !c.Once && chain[0].Columns.Any(x => x.Name == c.Name && Sortable.IsMatch(x.Type))).Select(c => "m." + Name(c.Name!)).ToList();
        foreach (var c in columns)
        {
            var at = chain.ToList().FindIndex(l => l.Id == (c.Level ?? ""));
            if (at < 0) throw new ExploreService.Problem("A column belongs to a detail that this view doesn't have.");
            var level = chain[at];
            var column = level.Columns.FirstOrDefault(x => x.Name == c.Name) ?? throw new ExploreService.Problem($"{level.Name} has no column called {c.Name} any more.");
            var name = c.As?.Trim() ?? "";
            if (!Regex.IsMatch(name, "^[a-z][a-z0-9_]{0,62}$")) throw new ExploreService.Problem($"\u201C{name}\u201D can't be a column's name. It starts with a small letter and has only small letters, digits and underscores (up to 63).");
            if (!seen.Add(name)) throw new ExploreService.Problem($"Two columns are called {name}. Give one another name.");
            var from = $"{level.Alias}.{Name(column.Name)}";
            if (c.Once)
            {
                if (at == chain.Count - 1) throw new ExploreService.Problem($"{name} is on one row already.");
                if (column.DataType != "number") throw new ExploreService.Problem($"{name} isn't a number, so it can't be on the first row only.");
                if (!windows.ContainsKey(at))
                {
                    var within = chain[at + 1].Links.Select(l => $"{level.Alias}.{Name(l.From)}").Concat(ahead).Distinct();
                    var order = chain.Skip(at + 1).SelectMany(l => l.Columns.Where(x => x.Name is "line_no" or "seq").Select(x => $"{l.Alias}.{x.Name}")).ToList();
                    windows[at] = $"first_{level.Alias} AS (PARTITION BY {string.Join(", ", within)}{(order.Count == 0 ? "" : " ORDER BY " + string.Join(", ", order))})";
                }
                list.Add($"CASE WHEN row_number() OVER first_{level.Alias} = 1 THEN {from} END AS {name}");
            }
            else list.Add(name == column.Name ? from : $"{from} AS {name}");
        }
        var joins = chain.Skip(1).Select((l, i) => $"\n  LEFT JOIN report.{l.View} AS {l.Alias} ON {string.Join(" AND ", l.Links.Select(x => $"{chain[i].Alias}.{Name(x.From)} = {l.Alias}.{Name(x.To)}"))}");
        return $"SELECT {string.Join(",\n       ", list)}\n  FROM report.{chain[0].View} AS m{string.Concat(joins)}{(windows.Count == 0 ? "" : "\nWINDOW " + string.Join(",\n       ", windows.Values))}";
    }

    /// <summary>What was asked for to write this SQL, or null when it isn't as this Data Set would write it now.</summary>
    private static FlatRequest? Read(ExploreContent content, Dictionary<string, IReadOnlyList<ExploreService.Column>> columns, string sql)
    {
        sql = sql.Replace("\r\n", "\n").Trim();
        if (!sql.StartsWith("SELECT ") || sql.IndexOf("\n  FROM report.", StringComparison.Ordinal) is not (> 0 and var end)) return null;
        var parts = sql["SELECT ".Length..end].Split(",\n       ").Select(x => Regex.Match(x,
            "^(?<once>CASE WHEN row_number\\(\\) OVER first_\\w+ = 1 THEN )?(?<at>m|d\\d+)\\.(?:(?<n>[a-z_][a-z0-9_]*)|\"(?<q>(?:[^\"]|\"\")+)\")(?: END)?(?: AS (?<as>[a-z][a-z0-9_]*))?$")).ToList();
        if (parts.Any(p => !p.Success)) return null;
        foreach (var detail in content.DetailList.Select(d => (string?)d.Id).Prepend(null))
        {
            var chain = Chain(content, columns, detail);
            var asked = parts.Select(p =>
            {
                var name = p.Groups["q"].Success ? p.Groups["q"].Value.Replace("\"\"", "\"") : p.Groups["n"].Value;
                return new FlatColumn(chain.FirstOrDefault(l => l.Alias == p.Groups["at"].Value)?.Id ?? "?", name, p.Groups["as"].Success ? p.Groups["as"].Value : name, p.Groups["once"].Success);
            }).ToList();
            try { if (Sql(chain, asked) == sql) return new(detail, asked); }
            catch (ExploreService.Problem) { }
        }
        return null;
    }

    /// <summary>Each row above must be the only one its details are linked to. Otherwise the details repeat, and a
    /// total on the first row only would lose the other rows' totals.</summary>
    private void CheckOneEach(IReadOnlyList<Level> chain, IReadOnlyList<FlatColumn> columns)
    {
        for (var i = 0; i < chain.Count - 1; i++)
        {
            var (above, below) = (chain[i], chain[i + 1]);
            var links = below.Links.Select(l => l.From).Distinct().ToList();
            static string Quoted(string name) => "\"" + name.Replace("\"", "\"\"") + "\"";   // by itself, a name such as order would mean something else
            var by = string.Join(", ", links.Select(Quoted));
            // Rows without a link have no details to repeat, but would share one first row.
            var where = columns.Any(c => c.Once && (c.Level ?? "") == above.Id) ? "" : $" WHERE {string.Join(" AND ", links.Select(l => Quoted(l) + " IS NOT NULL"))}";
            if (explore.Run($"SELECT 1 AS more FROM report.{above.View}{where} GROUP BY {by} HAVING count(*) > 1", 1).Rows.Count > 0)
                throw new ExploreService.Problem($"{above.Name} has more than one row with the same {string.Join(" and ", links)}, so rows of {below.Name} would be counted more than once. Link {below.Name} by columns that are different on every row of {above.Name}.");
        }
    }

    private static string Describe(string set, IReadOnlyList<Level> chain, IReadOnlyList<FlatColumn> columns)
    {
        if (chain.Count == 1) return $"The main rows of the Data Set {set}, with the columns chosen.";
        var once = chain.Take(chain.Count - 1).Select(l => (l.Name, Of: columns.Where(c => c.Once && (c.Level ?? "") == l.Id).Select(c => c.As!.Trim()).ToList())).Where(x => x.Of.Count > 0)
            .Select(x => " " + (x.Of.Count == 1 ? $"{x.Of[0]} is on the first row only of each row of {x.Name}: add it up by columns of {x.Name}, not of {chain[^1].Name}."
                : $"{string.Join(", ", x.Of)} are on the first row only of each row of {x.Name}: add them up by columns of {x.Name}, not of {chain[^1].Name}."));
        return $"One row for each of {chain[^1].Name} in the Data Set {set}, and one for each row of {chain[^2].Name} without any.{string.Concat(once)}";
    }
}
