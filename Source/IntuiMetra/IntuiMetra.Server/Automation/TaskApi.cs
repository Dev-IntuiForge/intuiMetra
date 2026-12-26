using System.Xml.Linq;
using IntuiMetra.Server.Auth;
using IntuiMetra.Server.Storage;

namespace IntuiMetra.Server.Automation;

/// <summary>
/// The task lists (M60, M61): each Custom View's tasks, and the site's email lists, FTP sites and folders.
/// Central's windows only, for a signed-in designer (PortGate). Run now asks the server to run one (M62).
/// </summary>
public static class TaskApi
{
    public sealed record OrderRequest(int[] Ids);
    public sealed record CopyRequest(string From, int TaskId);
    public sealed record ArchiveRequest(string? Folder, int KeepDays);

    public static void Map(WebApplication app)
    {
        var api = app.MapGroup("/api/tasks");
        api.AddEndpointFilter(async (ctx, next) =>
        {
            static IResult Say(string message, int status) => Results.Json(new { error = message }, statusCode: status);
            try { return await next(ctx); }
            catch (LockedViewException ex) { return Say(ex.Message, 403); }
            catch (KeyNotFoundException ex) { return Say(ex.Message, 404); }
            catch (InvalidOperationException ex) { return Say(ex.Message, 400); }
        });

        // ---- the site's lists ----
        api.MapGet("/destinations", (DestinationStore store) =>
        {
            var use = store.InUse();
            return new
            {
                email = store.EmailLists().Select(x => new { x.Name, x.To, x.Cc, x.Bcc, usedBy = DestinationStore.UsedBy(use, "email", x.Name) }),
                ftp = store.FtpSites().Select(x => new { x.Name, x.Protocol, x.Host, x.Port, x.Folder, x.UserName, x.HasPassword, x.PasswordLost, usedBy = DestinationStore.UsedBy(use, "ftp", x.Name) }),
                folder = store.Folders().Select(x => new { x.Name, x.Path, usedBy = DestinationStore.UsedBy(use, "folder", x.Name) }),
            };
        });
        api.MapPut("/destinations/{kind}", (string kind, DestinationRequest req, HttpContext http, UserStore users, DestinationStore store, ILogger<DestinationStore> log) =>
        {
            var me = Session.User(http, users)?.Login;
            store.Save(kind, req, me);
            log.LogInformation("Automation: {User} saved {Kind} {Name}", me, kind, req.Name);
            return Results.NoContent();
        });
        api.MapDelete("/destinations/{kind}", (string kind, string name, HttpContext http, UserStore users, DestinationStore store, ILogger<DestinationStore> log) =>
        {
            store.Delete(kind, name);
            log.LogInformation("Automation: {User} deleted {Kind} {Name}", Session.User(http, users)?.Login, kind, name);
            return Results.NoContent();
        });

        // ---- a view's tasks ----
        // Every view's tasks, for Copy from another view.
        api.MapGet("/views", (DestinationStore store) => store.InUse().Select(v => new { v.View.Code, v.View.Name, tasks = v.Tasks.Select(t => new { t.Id, t.Name }) }));

        api.MapGet("/views/{code}", (string code, CustomViewStore views, DestinationStore store, RunStore runs) => Describe(Find(views, code), views, store, runs));

        api.MapPut("/views/{code}", (string code, TaskItem task, CustomViewStore views, DestinationStore store, RunStore runs) =>
        {
            var view = Find(views, code);
            var known = store.Known();
            views.EditSettings(view.Code, (settings, dashboard) =>
            {
                var elements = TaskList.Elements(dashboard);
                if (TaskList.Problem(task, view.IsExplore, elements, known) is { } bad) throw new InvalidOperationException(bad);
                TaskList.Save(settings, task, elements);
            });
            return Describe(view, views, store, runs);
        });
        api.MapDelete("/views/{code}/{id:int}", (string code, int id, CustomViewStore views, DestinationStore store, RunStore runs) =>
        {
            var view = Find(views, code);
            views.EditSettings(view.Code, (settings, _) => TaskList.Delete(settings, id));
            return Describe(view, views, store, runs);
        });
        api.MapPut("/views/{code}/order", (string code, OrderRequest req, CustomViewStore views, DestinationStore store, RunStore runs) =>
        {
            var view = Find(views, code);
            views.EditSettings(view.Code, (settings, _) => TaskList.Order(settings, req.Ids));
            return Describe(view, views, store, runs);
        });
        api.MapPost("/views/{code}/copy", (string code, CopyRequest req, CustomViewStore views, DestinationStore store, RunStore runs) =>
        {
            var view = Find(views, code);
            var from = Find(views, req.From);
            var same = from.Code == view.Code;
            var source = views.Settings(from.Code);
            views.EditSettings(view.Code, (settings, dashboard) => TaskList.Copy(settings, source, req.TaskId, same, TaskList.Elements(dashboard)));
            return Describe(view, views, store, runs);
        });
        MapRuns(api);
    }

    private static void MapRuns(RouteGroupBuilder api)
    {
        api.MapPost("/views/{code}/{id:int}/run", (string code, int id, HttpContext http, UserStore users, CustomViewStore views, TaskRunner runner) =>
        {
            var view = Find(views, code);
            var me = Session.User(http, users) ?? throw new InvalidOperationException("Sign in first.");
            return new { id = runner.Ask(view, id, me) };
        });
        api.MapGet("/views/{code}/runs", (string code, int? task, int? limit, RunStore runs) => runs.Runs(code, task, Math.Clamp(limit ?? 20, 1, 200)).Select(Show));
        api.MapPost("/runs/{id:long}/retry", (long id, HttpContext http, UserStore users, TaskRunner runner) =>
        {
            runner.Retry(id, Session.User(http, users) ?? throw new InvalidOperationException("Sign in first."));
            return Results.NoContent();
        });
        api.MapGet("/events", (long? run, bool? problems, int? limit, RunStore runs) => runs.Events(run, problems == true, Math.Clamp(limit ?? 100, 1, 1000)));
        api.MapGet("/archive", (RunStore runs, TaskRunner runner) => { var a = runs.Archive(); return new { a.Folder, a.KeepDays, usual = runner.UsualArchive }; });
        api.MapPut("/archive", (ArchiveRequest req, HttpContext http, UserStore users, RunStore runs, TaskRunner runner, ILogger<RunStore> log) =>
        {
            runner.SaveArchive(req.Folder, req.KeepDays);
            log.LogInformation("Automation: {User} set the archive to {Folder}, kept {Days} days", Session.User(http, users)?.Login, req.Folder, req.KeepDays);
            return Results.NoContent();
        });
    }

    /// <summary>A run for Central's pages: not the task's own definition, nor whose id it ran as.</summary>
    private static object Show(TaskRun r) => new { r.Id, r.TaskId, r.TaskName, r.Trigger, r.UserName, r.Status, r.QueuedLocal, r.StartedLocal, r.FinishedLocal, r.Message, r.Steps, r.Files, r.KeptIn };

    private static CustomViewInfo Find(CustomViewStore views, string code) =>
        views.Get(code) ?? throw new KeyNotFoundException($"Custom View '{code}' does not exist");

    private static object Describe(CustomViewInfo view, CustomViewStore views, DestinationStore store, RunStore runs)
    {
        var dashboard = view.IsExplore ? null : views.Load(view.Code);
        var elements = TaskList.Elements(dashboard);
        var known = store.Known();
        var latest = runs.Latest(view.Code);
        return new
        {
            view = new { view.Code, view.Name, view.IsExplore, view.IsEditable, view.IsUserDefined, designed = view.IsExplore || dashboard is not null },
            runs = true,   // Run now and Results can be offered
            elements = elements.Select(e => new { e.Ref, e.Caption, e.HasData, formats = TaskList.Formats("element", e) }),
            wholeFormats = TaskList.Formats(view.IsExplore ? "explore" : "dashboard", null),
            tasks = TaskList.Read(views.Settings(view.Code)).Select(t => new
            {
                // Elements by the name they have now.
                task = t with { Outputs = t.Outputs!.Select(o => o.Source == "element" && TaskList.Find(o, elements) is { } e ? o with { Ref = e.Ref, Caption = e.Caption } : o).ToList() },
                problem = TaskList.Problem(t, view.IsExplore, elements, known),
                notYet = TaskList.Problem(t, view.IsExplore, elements, known) is null ? TaskList.NotYet(t) : null,
                last = latest.TryGetValue(t.Id!.Value, out var run) ? Show(run) : null,
            }),
        };
    }
}
