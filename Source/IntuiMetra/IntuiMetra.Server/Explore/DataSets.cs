using System.Text.RegularExpressions;
using IntuiMetra.Server.Automation;
using IntuiMetra.Server.Dashboards;
using IntuiMetra.Server.Storage;

namespace IntuiMetra.Server.Explore;

/// <summary>
/// Data Sets (M68, §4.9a): a Custom View over a database view, with named layouts. Saving one saves its SQL as
/// a report.ud_ view, so dashboards can use it too. SQL that is only SELECT * FROM report.x uses that view as
/// it is; SQL that uses the date parameters itself can't be a view, and stays in the Data Set.
/// </summary>
public sealed class DataSets(CustomViewStore store, ExploreService explore)
{
    /// <summary>Confirmed: the person has been told what else uses the view.</summary>
    public sealed record SaveRequest(string? Sql, string? DateColumn, int? LayoutId, string? Layout, bool Confirmed = false, List<DetailRequest>? Details = null);
    /// <summary>A detail as the page has it. Without any list the details stay as they are.</summary>
    public sealed record DetailRequest(string? Id, string? Name, string? Sql, string? Parent, List<DetailLink>? Links);
    /// <summary>From: the Data Set this is a copy of, whose other layouts and tasks come too.</summary>
    public sealed record NewRequest(string? Name, string? Folder, string[]? Owners, string? Sql, string? ViewName, string? Description, bool ShowInDashboards,
        string? DateColumn, int? LayoutId, string? Layout, string? From, List<DetailRequest>? Details = null);

    private CustomViewInfo Find(string code) => store.Get(code) is { IsExplore: true } v ? v : throw new ExploreService.Problem($"Data Set {code} not found", 404);
    private ExploreContent Load(string code) => store.LoadExplore(code) ?? throw new ExploreService.Problem($"Data Set {code} not found", 404);

    public object Get(string code)
    {
        var v = Find(code);
        var saved = Load(v.Code);
        var views = explore.UdViews();
        var own = saved.MainView is null ? null : views.FirstOrDefault(x => x.ViewName == saved.MainView);
        var layouts = saved.Layouts;
        string[] mine = [.. saved.DetailList.Select(d => d.View), saved.MainView ?? ""];
        return new
        {
            view = v, sql = own?.Sql ?? saved.Query, dateColumn = saved.DateColumn,
            main = saved.MainView is null ? null : new { name = saved.MainView, own = own is not null, readOnly = own?.ReadOnly ?? true, description = own?.Description,
                usedBy = UsedBy(saved.MainView, v.Code, mine) },
            layouts = layouts.All, defaultLayout = layouts.DefaultId, exportType = layouts.ExportType,
            details = saved.DetailList.Select(d =>
            {
                var kept = views.FirstOrDefault(x => x.ViewName == d.View);
                return new { d.Id, d.Name, d.Parent, d.Links, sql = kept?.Sql ?? d.Query, view = new { name = d.View, own = kept is not null, readOnly = kept?.ReadOnly ?? true,
                    usedBy = UsedBy(d.View, v.Code, mine) } };
            }),
        };
    }

    /// <summary>What else reads a view: other Custom Views, and views such as flat ones, but not the Data Set's own.</summary>
    private IEnumerable<string> UsedBy(string view, string but, string[] mine) =>
        store.UsingReportView(view).Where(x => x.Code != but).Select(x => x.Name).Concat(explore.ReadersOf(view).Except(mine).Select(x => "the view " + x)).ToList();

    public void Save(string code, SaveRequest req, string? userId)
    {
        var v = Find(code);
        store.EnsureEditable(v.Code);
        var old = Load(v.Code);
        // Before the view changes, so a layout deleted meanwhile doesn't leave half a save.
        if (req.LayoutId is { } id) old.Layouts.Set(id, req.Layout);
        CheckDates(req.Sql, req.DateColumn);
        var (view, sql, details, made) = Sources(req.Sql, old.MainView, null, v.Name, null, true, req.Details, old.DetailList, true, v.Code, req.Confirmed, userId, req.Details is null ? [] : Missed(v.Code, old.DetailList.Where(d => !req.Details.Any(x => x.Id == d.Id))));
        Kept(made, userId, () =>
        {
            var date = DateColumn(view, req.DateColumn);
            store.EditExplore(v.Code, now =>
            {
                var layouts = now.Layouts;
                if (req.LayoutId is { } open) layouts.Set(open, req.Layout);
                return now with { MainView = view, Sql = sql, DateColumn = date, Layout = layouts.ToString(), Details = req.Details is null ? now.Details : DataSetDetails.ToText(details) };
            });
            return 0;
        });
    }

    public string Create(NewRequest req, string? userId)
    {
        if (string.IsNullOrWhiteSpace(req.Name)) throw new ExploreService.Problem("A name is required.");
        if (req.Name.Trim().Length > 100) throw new ExploreService.Problem("A name can be up to 100 characters.");
        var owners = (req.Owners ?? []).Where(o => !string.IsNullOrWhiteSpace(o)).ToList();
        var known = store.Owners().Select(o => o.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (owners.FirstOrDefault(o => !known.Contains(o)) is { } unknown) throw new ExploreService.Problem($"Unknown owner: {unknown}");
        var from = string.IsNullOrEmpty(req.From) ? null : Load(Find(req.From).Code);
        var layouts = DataSetLayouts.Read(from?.Layout);
        layouts.Set(req.LayoutId ?? layouts.DefaultId, req.Layout);
        CheckDates(req.Sql, req.DateColumn);
        var (view, sql, details, made) = Sources(req.Sql, null, req.ViewName, req.Name, req.Description, req.ShowInDashboards, req.Details, from?.DetailList ?? [], false, null, false, userId);
        return Kept(made, userId, () => store.CreateExplore(req.Name.Trim(), Folder(req.Folder),
            new ExploreContent(sql, layouts.ToString(), from?.Settings, view, DateColumn(view, req.DateColumn), DataSetDetails.ToText(details)), owners));
    }

    /// <summary>Deletes a Data Set, and with <paramref name="withView"/> its view if it's the site's own and nothing else
    /// uses it. Says what became of the view.</summary>
    public string? Delete(string code, bool withView, string? userId)
    {
        var v = Find(code);
        var saved = Load(v.Code);
        List<string> views = [.. saved.DetailList.Select(d => d.View), .. saved.MainView is { } main ? new[] { main } : []];
        if (!store.Delete(v.Code)) throw new ExploreService.Problem($"Data Set {code} not found", 404);
        if (!withView || views.Count == 0) return null;
        var own = explore.UdViews().Select(x => x.ViewName).ToHashSet();
        List<string> gone = [], kept = [];
        foreach (var view in views.Distinct())
        {
            if (!own.Contains(view)) continue;   // IntuiMetra's own stay, and needn't be mentioned
            try { explore.DropView(view, userId); gone.Add("report." + view); }
            catch (ExploreService.Problem p) { kept.Add($"Its view report.{view} was kept: {p.Message}"); }
        }
        if (gone.Count + kept.Count == 0) return null;
        return string.Join(" ", (gone.Count == 0 ? [] : new[] { gone.Count == 1 ? $"Its view {gone[0]} was deleted too." : $"Its views {string.Join(", ", gone)} were deleted too." }).Concat(kept));
    }

    // ---- exporting (M75) ----

    /// <summary>What is on the page, as a CSV, XML or JSON file: made as an automation task makes one, so what another program
    /// will be sent can be checked. Every main row, with its details inside it in XML and JSON. Excel is made by the page itself, as shown.</summary>
    public sealed record ExportRequest(string? Format, string? Sql, string? DateColumn, string? Layout, List<ExportDetail>? Details = null, string? Name = null);
    /// <summary>A detail as the page ran it, and what the file calls its list and each row.</summary>
    public sealed record ExportDetail(string? Id, string? Name, string? Parent, List<DetailLink>? Links, string? Sql, string? List, string? Row);

    /// <summary>The main rows on the page's Excel sheet, by the columns that link details to them.</summary>
    public sealed record DetailsRequest(List<ExploreService.Column>? Columns, List<System.Text.Json.JsonElement[]>? Rows, List<ExportDetail>? Details, string? Layout);
    public sealed record SheetColumn(string Name, string Type);
    public sealed record DetailSheet(string Id, IReadOnlyList<SheetColumn> Columns, IEnumerable<object?[]> Rows);
    /// <summary>The most rows of one detail the page puts in Excel: it builds the file itself.</summary>
    public const int SheetRows = 250_000;

    /// <summary>The details of the main rows the page is exporting to Excel (M75), a table for each.</summary>
    public List<DetailSheet> Sheets(DetailsRequest req)
    {
        var (held, details) = Asked(req.Details);
        if (held.Count == 0 || req.Columns is not { Count: > 0 } columns || req.Rows is not { } given || given.Any(r => r is null || r.Length != columns.Count))
            throw new ExploreService.Problem("The details aren't complete. Run the Data Set again.");
        static object? Value(System.Text.Json.JsonElement v) => v.ValueKind switch
        {
            System.Text.Json.JsonValueKind.String => v.GetString(), System.Text.Json.JsonValueKind.Number => v.TryGetDecimal(out var n) ? n : v.GetDouble(),
            System.Text.Json.JsonValueKind.True => true, System.Text.Json.JsonValueKind.False => false, _ => null,
        };
        var fields = columns.Select((c, i) => new ExploreFiles.Field(c.Name, c.Name, c.DataType, i)).ToList();
        var main = new ExploreFiles { Groups = [], Fields = fields, Columns = fields, Rows = given.Select(r => r.Select(Value).ToArray()).ToList() };
        var output = new TaskOutput(null, "explore", null, null, "xlsx", null, Levels: held.Select(d => new TaskLevel(d.Id, d.Name, d.Name, null)).ToList());
        try
        {
            using var at = explore.Begin();
            DetailRows.Read(explore, at, main, details, [output], req.Layout, held.ToDictionary(d => d.Id!, d => d.Sql!));
            return main.Tables(output).Skip(1).Select(t => t.Rows.Count > SheetRows
                ? throw new ExploreService.Problem($"{t.Name} has {t.Rows.Count:N0} rows, more than the {SheetRows:N0} this page can put in Excel. Choose fewer main rows or Main rows only, or make the file with an automation task.")
                : new DetailSheet(t.Detail!, t.Fields.Select(f => new SheetColumn(f.Name, f.Type)).ToList(), t.Rows.Select(r => t.Fields.Select(f => r[f.At]).ToArray()))).ToList();
        }
        catch (InvalidOperationException ex) { throw new ExploreService.Problem(ex.Message); }
    }

    private static (List<ExportDetail> Held, List<DataSetDetail> Details) Asked(List<ExportDetail>? asked)
    {
        var held = asked ?? [];
        if (held.Any(d => string.IsNullOrEmpty(d.Id) || d.Links is not { Count: > 0 } || string.IsNullOrWhiteSpace(d.Sql)) || held.DistinctBy(d => d.Id).Count() != held.Count)
            throw new ExploreService.Problem("The details aren't complete. Run the Data Set again.");
        return (held, held.Select(d => new DataSetDetail(d.Id!, d.Name ?? "", "", string.IsNullOrEmpty(d.Parent) ? null : d.Parent, d.Links!)).ToList());
    }

    /// <summary>The rows as a file. CSV with details is a zip, holding a file for each.</summary>
    public (Stream File, int Rows) Export(ExportRequest req)
    {
        if (req.Format is not ("csv" or "xml" or "json")) throw new ExploreService.Problem("Choose CSV, XML or JSON.");
        var (held, details) = Asked(req.Details);
        var output = new TaskOutput(null, "explore", null, null, req.Format, null, Levels: held.Select(d => new TaskLevel(d.Id, d.Name, d.List, d.Row)).ToList());
        if (TaskList.LevelProblem(output, details) is { } bad) throw new ExploreService.Problem(bad);
        var file = new FileStream(Path.Combine(Path.GetTempPath(), $"intuimetra-{Guid.NewGuid():N}.tmp"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.DeleteOnClose);
        try
        {
            using var at = explore.Begin();
            var rows = DetailRows.Rows(explore, at, new ExploreContent(req.Sql, null, DateColumn: string.IsNullOrWhiteSpace(req.DateColumn) ? null : req.DateColumn.Trim()), req.Layout);
            DetailRows.Read(explore, at, rows, details, [output], req.Layout, held.ToDictionary(d => d.Id!, d => d.Sql!));
            if (req.Format == "csv" && held.Count > 0)
            {
                var name = string.Concat((req.Name ?? "").Select(c => Path.GetInvalidFileNameChars().Contains(c) ? ' ' : c)).Trim();
                var names = output.Files(name.Length == 0 ? "Data Set" : name.Length > 100 ? name[..100].Trim() : name).ToDictionary(f => f.Detail ?? "", f => f.Name);
                using var zip = new System.IO.Compression.ZipArchive(file, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true);
                foreach (var part in rows.Files(output, ""))
                    using (var entry = zip.CreateEntry(names[part.Detail ?? ""]).Open()) part.Write(entry);
            }
            else rows.Write(output, "", file);
            file.Position = 0;
            return (file, rows.Count);
        }
        catch (Exception ex)
        {
            file.Dispose();
            if (ex is InvalidOperationException) throw new ExploreService.Problem(ex.Message);
            throw;
        }
    }

    public void SetExportType(string code, string? type) =>
        store.EditExplore(Find(code).Code, now => { var l = now.Layouts; l.SetExportType(type); return now with { Layout = l.ToString() }; });

    // ---- layouts ----

    public int AddLayout(string code, string? name, string? layout)
    {
        var id = 0;
        store.EditExplore(Find(code).Code, now => { var l = now.Layouts; id = l.Add(name, layout); return now with { Layout = l.ToString() }; });
        return id;
    }

    public void ChangeLayout(string code, int id, string? name, bool makeDefault) =>
        store.EditExplore(Find(code).Code, now =>
        {
            var l = now.Layouts;
            if (name is not null) l.Rename(id, name);
            if (makeDefault) l.MakeDefault(id);
            return now with { Layout = l.ToString() };
        });

    public void DeleteLayout(string code, int id, bool confirmed)
    {
        var v = Find(code);
        var layouts = Load(v.Code).Layouts;
        var tasks = TaskList.Read(store.Settings(v.Code)).Where(t => TaskList.Layout(t, layouts)?.Id == id).Select(t => $"\u201C{t.Name}\u201D").ToList();
        if (tasks.Count > 0 && !confirmed && layouts.All.Count > 1)
            throw new ExploreService.Problem(tasks.Count == 1 ? $"The automation task {tasks[0]} uses this layout, and won't run until another is chosen." : $"The automation tasks {string.Join(", ", tasks)} use this layout, and won't run until another is chosen.", 409, confirm: true);
        store.EditExplore(v.Code, now => { var l = now.Layouts; l.Remove(id); return now with { Layout = l.ToString() }; });
    }

    /// <summary>What to ask before these details go: the automation tasks that send them stop.</summary>
    private List<string> Missed(string code, IEnumerable<DataSetDetail> gone)
    {
        var tasks = TaskList.Read(store.Settings(code));
        return gone.Select(d => (d.Name, By: tasks.Where(t => t.Outputs!.Any(o => o.Levels?.Any(l => l.Id == d.Id) == true)).Select(t => $"\u201C{t.Name}\u201D").ToList())).Where(x => x.By.Count > 0)
            .Select(x => x.By.Count == 1 ? $"The automation task {x.By[0]} sends {x.Name}, which this takes out, and won't run until it is changed." : $"The automation tasks {string.Join(", ", x.By)} send {x.Name}, which this takes out, and won't run until they are changed.").ToList();
    }

    // ---- the SQL ----

    /// <summary>
    /// Where the SQL of the main rows and of each detail goes: views, or the main SQL kept as it is. Everything is
    /// checked first, then all the views are saved together. Made: the views that are new.
    /// </summary>
    private (string? View, string? Sql, IReadOnlyList<DataSetDetail> Details, IReadOnlyList<string> Made) Sources(string? text, string? current, string? viewName, string name,
        string? description, bool show, List<DetailRequest>? asked, IReadOnlyList<DataSetDetail> before, bool saving, string? code, bool confirmed, string? userId, IReadOnlyList<string>? also = null)
    {
        if (SqlText.CheckSingle(text, out var body) is { } bad) throw new ExploreService.Problem(bad);
        var own = explore.UdViews().ToDictionary(v => v.ViewName);
        var changes = new List<ExploreService.ViewChange>();
        var mainSql = body.Trim();
        string? view = null, kept = null;
        if (DateRanges.Uses(body))
        {
            if (current is not null)
                throw new ExploreService.Problem("SQL that uses the date parameters can't be a view, and this Data Set's view may be used elsewhere. Leave them out and choose a date column beside Dates, or use Save as\u2026 to keep this SQL in a new Data Set.");
            explore.Run(body, 0);
            kept = mainSql;
        }
        else if (Only(mainSql) is { } only) { explore.Run(body, 0); view = only; }
        else if (current is not null && own.GetValueOrDefault(current) is { } mine)
        {
            view = current;
            if (!Same(mine.Sql, mainSql)) changes.Add(new(current, mainSql, mine.Description, true, mine.MadeBy));
        }
        else
        {
            view = string.IsNullOrWhiteSpace(viewName) ? explore.FreeViewName(name)
                : ExploreService.ViewName(viewName) ?? throw new ExploreService.Problem("A view name starts with a letter and has only letters, digits and underscores (up to 60).");
            changes.Add(new(view, mainSql, description, false, "user", show));
        }

        var details = new List<DataSetDetail>();
        if (asked is not null)
        {
            DataSetDetails.Check(asked.Select(d => (d.Id, d.Name, d.Parent, (IReadOnlyList<DetailLink>?)d.Links)).ToList());
            var sql = new Dictionary<string, string>();
            foreach (var d in asked)
            {
                var id = d.Id!;
                if (SqlText.CheckSingle(d.Sql, out var part) is { } wrong) throw DataSetDetails.Bad(id, wrong);
                if (DateRanges.Uses(part)) throw DataSetDetails.Bad(id, "A detail can't use the date parameters. It follows the main rows, so the dates belong there.");
                sql[id] = part.Trim();
                var was = before.FirstOrDefault(x => x.Id == id)?.View;
                string at;
                if (Only(sql[id]) is { } reads) at = reads;
                else if (was is not null && own.GetValueOrDefault(was) is { } mine && (saving || Same(mine.Sql, sql[id])))
                {
                    at = was;
                    if (!Same(mine.Sql, sql[id])) changes.Add(new(was, sql[id], mine.Description, true, mine.MadeBy, Level: id));
                }
                else
                {
                    at = explore.FreeViewName($"{name} {d.Name}", ExploreService.DetailPrefix, changes.Select(x => x.View));
                    changes.Add(new(at, sql[id], $"{d.Name!.Trim()} of the Data Set {name.Trim()}", false, "user", false, id));
                }
                details.Add(new(id, d.Name!.Trim(), at, string.IsNullOrEmpty(d.Parent) ? null : d.Parent, d.Links!.Select(l => new DetailLink(l.From, l.To)).ToList()));
            }
            foreach (var x in changes.Where(x => (view == x.View ? 1 : 0) + details.Count(d => d.View == x.View) > 1))
                throw new ExploreService.Problem($"Two parts of this Data Set read {x.View}, and one of them changes it. Give one its own SQL.") { Level = x.Level };
            // Each by itself first, so what's wrong is told about the right one.
            explore.Run(body, 0);
            foreach (var d in details)
                try { explore.Run(sql[d.Id], 0); }
                catch (ExploreService.Problem p) { throw p.At(d.Id); }
            foreach (var d in details)
                try { explore.CheckLinks(d.Parent is null ? body : sql[d.Parent], sql[d.Id], d.Links, d.Id, d.Name); }
                catch (ExploreService.Problem p) when (p.Level is null) { throw p.At(d.Id); }
        }
        else if (changes.Count > 0)
        {
            explore.Run(body, 0);
            foreach (var d in before.Where(d => d.Parent is null)) explore.CheckLinks(body, d.Query, d.Links, d.Id, d.Name);   // the details stay, so the main rows must still fit them
        }
        explore.SaveViews(changes, userId, code, confirmed, also);
        return (view, kept, details, changes.Where(x => !x.Replace).Select(x => x.View).ToList());
    }

    /// <summary>The view, when all the SQL does is read one as it is.</summary>
    private static string? Only(string sql) =>
        Regex.Match(sql, @"^SELECT\s+\*\s+FROM\s+report\s*\.\s*([a-z_][a-z0-9_]{0,62})$", RegexOptions.IgnoreCase) is { Success: true } m ? m.Groups[1].Value.ToLowerInvariant() : null;

    private static bool Same(string a, string b) => Plain(a) == Plain(b);
    private static string Plain(string sql) => sql.Replace("\r\n", "\n").Trim().TrimEnd(';').TrimEnd();

    /// <summary>Before anything is saved: a view that other things use must not change for a save that's then refused.</summary>
    private void CheckDates(string? sql, string? column)
    {
        if (!string.IsNullOrWhiteSpace(column) && !DateRanges.Uses(sql)) explore.Run(sql, 0, new(DateRanges.Default), dateColumn: column.Trim());
    }

    private static string? DateColumn(string? view, string? column) => view is null || string.IsNullOrWhiteSpace(column) ? null : column.Trim();

    /// <summary>Views just made for a save that then fails are taken away again.</summary>
    private T Kept<T>(IReadOnlyList<string> made, string? userId, Func<T> save)
    {
        try { return save(); }
        catch when (made.Count > 0)
        {
            foreach (var view in made.Reverse()) try { explore.DropView(view, userId); } catch (ExploreService.Problem) { }
            throw;
        }
    }

    private static string? Folder(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return null;
        var parts = folder.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length == 0 ? null : string.Join('/', parts);
    }
}
