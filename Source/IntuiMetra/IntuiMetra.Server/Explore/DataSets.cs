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
    public sealed record SaveRequest(string? Sql, string? DateColumn, int? LayoutId, string? Layout, bool Confirmed = false);
    /// <summary>From: the Data Set this is a copy of, whose other layouts and tasks come too.</summary>
    public sealed record NewRequest(string? Name, string? Folder, string[]? Owners, string? Sql, string? ViewName, string? Description, bool ShowInDashboards,
        string? DateColumn, int? LayoutId, string? Layout, string? From);

    private CustomViewInfo Find(string code) => store.Get(code) is { IsExplore: true } v ? v : throw new ExploreService.Problem($"Data Set {code} not found", 404);
    private ExploreContent Load(string code) => store.LoadExplore(code) ?? throw new ExploreService.Problem($"Data Set {code} not found", 404);

    public object Get(string code)
    {
        var v = Find(code);
        var saved = Load(v.Code);
        var own = saved.MainView is null ? null : explore.UdViews().FirstOrDefault(x => x.ViewName == saved.MainView);
        var layouts = saved.Layouts;
        return new
        {
            view = v, sql = own?.Sql ?? saved.Query, dateColumn = saved.DateColumn,
            main = saved.MainView is null ? null : new { name = saved.MainView, own = own is not null, readOnly = own?.ReadOnly ?? true, description = own?.Description,
                usedBy = store.UsingReportView(saved.MainView).Where(x => x.Code != v.Code).Select(x => x.Name) },
            layouts = layouts.All, defaultLayout = layouts.DefaultId,
        };
    }

    public void Save(string code, SaveRequest req, string? userId)
    {
        var v = Find(code);
        store.EnsureEditable(v.Code);
        var old = Load(v.Code);
        // Before the view changes, so a layout deleted meanwhile doesn't leave half a save.
        if (req.LayoutId is { } id) old.Layouts.Set(id, req.Layout);
        CheckDates(req.Sql, req.DateColumn);
        var (view, sql, made) = Source(req.Sql, old.MainView, null, v.Name, null, true, v.Code, req.Confirmed, userId);
        Kept(made, userId, () =>
        {
            var date = DateColumn(view, req.DateColumn);
            store.EditExplore(v.Code, now =>
            {
                var layouts = now.Layouts;
                if (req.LayoutId is { } open) layouts.Set(open, req.Layout);
                return now with { MainView = view, Sql = sql, DateColumn = date, Layout = layouts.ToString() };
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
        var (view, sql, made) = Source(req.Sql, null, req.ViewName, req.Name, req.Description, req.ShowInDashboards, null, false, userId);
        return Kept(made, userId, () => store.CreateExplore(req.Name.Trim(), Folder(req.Folder),
            new ExploreContent(sql, layouts.ToString(), from?.Settings, view, DateColumn(view, req.DateColumn)), owners));
    }

    /// <summary>Deletes a Data Set, and with <paramref name="withView"/> its view if it's the site's own and nothing else
    /// uses it. Says what became of the view.</summary>
    public string? Delete(string code, bool withView, string? userId)
    {
        var v = Find(code);
        var view = Load(v.Code).MainView;
        if (!store.Delete(v.Code)) throw new ExploreService.Problem($"Data Set {code} not found", 404);
        if (!withView || view is null) return null;
        try { explore.DropView(view, userId); return $"Its view report.{view} was deleted too."; }
        catch (ExploreService.Problem p) { return $"Its view report.{view} was kept: {p.Message}"; }
    }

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
            throw new ExploreService.Problem($"The automation task{(tasks.Count == 1 ? "" : "s")} {string.Join(", ", tasks)} use{(tasks.Count == 1 ? "s" : "")} this layout, and won't run until another is chosen.", 409, confirm: true);
        store.EditExplore(v.Code, now => { var l = now.Layouts; l.Remove(id); return now with { Layout = l.ToString() }; });
    }

    // ---- the SQL ----

    /// <summary>Where the SQL goes: a view, or kept as it is. Made: a view created just now.</summary>
    private (string? View, string? Sql, string? Made) Source(string? text, string? current, string? viewName, string name, string? description, bool show,
        string? code, bool confirmed, string? userId)
    {
        if (SqlText.CheckSingle(text, out var body) is { } bad) throw new ExploreService.Problem(bad);
        var sql = body.Trim();
        if (current is not null && DateRanges.Uses(body))
            throw new ExploreService.Problem("SQL that uses the date parameters can't be a view, and this Data Set's view may be used elsewhere. Leave them out and choose a date column beside Dates, or use Save as\u2026 to keep this SQL in a new Data Set.");
        if (DateRanges.Uses(body)) { explore.Run(body, 0); return (null, sql, null); }
        if (Regex.Match(sql, @"^SELECT\s+\*\s+FROM\s+report\s*\.\s*([a-z_][a-z0-9_]{0,62})$", RegexOptions.IgnoreCase) is { Success: true } only)
        {
            explore.Run(body, 0);
            return (only.Groups[1].Value.ToLowerInvariant(), null, null);
        }
        if (current is not null && explore.UdViews().FirstOrDefault(x => x.ViewName == current) is { } own)
        {
            if (Same(own.Sql, sql)) return (current, null, null);
            explore.SaveView(current, sql, own.Description, true, own.MadeBy, userId, code, confirmed);
            return (current, null, null);
        }
        var saved = explore.SaveView(string.IsNullOrWhiteSpace(viewName) ? explore.FreeViewName(name) : viewName, sql, description, false, "user", userId, show: show);
        return (saved.ViewName, null, saved.ViewName);
    }

    private static bool Same(string a, string b) => Plain(a) == Plain(b);
    private static string Plain(string sql) => sql.Replace("\r\n", "\n").Trim().TrimEnd(';').TrimEnd();

    /// <summary>Before anything is saved: a view that other things use must not change for a save that's then refused.</summary>
    private void CheckDates(string? sql, string? column)
    {
        if (!string.IsNullOrWhiteSpace(column) && !DateRanges.Uses(sql)) explore.Run(sql, 0, new(DateRanges.Default), dateColumn: column.Trim());
    }

    private static string? DateColumn(string? view, string? column) => view is null || string.IsNullOrWhiteSpace(column) ? null : column.Trim();

    /// <summary>A view just made for a save that then fails is taken away again.</summary>
    private T Kept<T>(string? made, string? userId, Func<T> save)
    {
        try { return save(); }
        catch when (made is not null)
        {
            try { explore.DropView(made, userId); } catch (ExploreService.Problem) { }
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
