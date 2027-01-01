using System.Xml.Linq;
using IntuiMetra.Server.Auth;
using IntuiMetra.Server.Explore;
using IntuiMetra.Server.Storage;

namespace IntuiMetra.Server.Automation;

/// <summary>
/// The task lists (M60, M61): each Custom View's tasks, and the site's email lists, FTP sites and folders.
/// Central's windows only, for a signed-in designer (PortGate). Run now asks the server to run one (M62).
/// </summary>
public static class TaskApi
{
    public sealed record OrderRequest(int[] Ids);
    private const int PreviewRows = 1000;
    public sealed record PreviewRequest(TaskOutput File, int? LayoutId);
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
            // A server nobody has approved yet: the page shows who it says it is and asks.
            catch (IdentityProblem ex) { return Results.Json(new { error = ex.Message, identity = ex.Identity }, statusCode: 409); }
            catch (SendProblem ex) { return Say(ex.Message, 400); }
        });

        // ---- the site's lists ----
        api.MapGet("/destinations", (DestinationStore store) =>
        {
            var use = store.InUse();
            return new
            {
                email = store.EmailLists().Select(x => new { x.Name, x.To, x.Cc, x.Bcc, usedBy = DestinationStore.UsedBy(use, "email", x.Name) }),
                ftp = store.FtpSites().Select(x => new { x.Name, x.Protocol, x.Host, x.Port, x.Folder, x.UserName, x.HasPassword, x.PasswordLost, x.TrustedKey, x.RenameAfter, usedBy = DestinationStore.UsedBy(use, "ftp", x.Name) }),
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

        // Signs in with what the form holds, before it's saved.
        api.MapPost("/destinations/ftp/check", async (DestinationRequest req, Sending sending, HttpContext http) => { await sending.CheckFtp(req, http.RequestAborted); return Results.NoContent(); });

        // ---- the mail server: any designer sees whether there is one, an administrator sets it ----
        api.MapGet("/mail", (HttpContext http, UserStore users, MailServerStore mail) =>
        {
            var m = mail.Get();
            var admin = Session.MayManageUsers(http, users);
            return new { set = m is not null, m?.FromAddress, m?.SecretLost, mayChange = admin,
                server = m is null || !admin ? null : new { m.Host, m.Port, m.Security, m.SignIn, m.UserName, m.Tenant, m.ClientId, hasSecret = m.Secret is not null, m.FromAddress, m.FromName, m.TrustedKey } };
        });
        var mailAdmin = api.MapGroup("/mail");
        mailAdmin.AddEndpointFilter(async (ctx, next) => Session.MayManageUsers(ctx.HttpContext, ctx.HttpContext.RequestServices.GetRequiredService<UserStore>())
            ? await next(ctx) : Results.Json(new { error = "Only an administrator can change the mail server." }, statusCode: 403));
        mailAdmin.MapPut("", (MailServerRequest req, HttpContext http, UserStore users, MailServerStore mail, ILogger<MailServerStore> log) =>
        {
            var me = Session.User(http, users)?.Login;
            mail.Save(mail.Read(req), me);
            log.LogInformation("Automation: {User} saved the mail server {Host}", me, req.Host);
            return Results.NoContent();
        });
        mailAdmin.MapDelete("", (HttpContext http, UserStore users, MailServerStore mail, ILogger<MailServerStore> log) =>
        {
            mail.Delete();
            log.LogInformation("Automation: {User} removed the mail server", Session.User(http, users)?.Login);
            return Results.NoContent();
        });
        mailAdmin.MapPost("/test", async (MailServerRequest req, Sending sending, HttpContext http) => { await sending.TestMail(req, http.RequestAborted); return Results.NoContent(); });

        // ---- a view's tasks ----
        // Every view's tasks, for Copy from another view.
        api.MapGet("/views", (DestinationStore store) => store.InUse().Select(v => new { v.View.Code, v.View.Name, tasks = v.Tasks.Select(t => new { t.Id, t.Name }) }));

        api.MapGet("/views/{code}", (string code, CustomViewStore views, HttpContext http) => Describe(Find(views, code), http));

        api.MapPut("/views/{code}", (string code, TaskItem task, CustomViewStore views, HttpContext http, DestinationStore store) =>
        {
            var view = Find(views, code);
            var known = store.Known();
            var layouts = Layouts(views, view);
            var details = Details(views, view);
            views.EditSettings(view.Code, (settings, dashboard) =>
            {
                var elements = TaskList.Elements(dashboard);
                if (TaskList.Problem(task, view.IsExplore, elements, known, layouts, details) is { } bad) throw new InvalidOperationException(bad);
                TaskList.Save(settings, task, elements, layouts, details);
            });
            return Describe(view, http);
        });
        api.MapDelete("/views/{code}/{id:int}", (string code, int id, CustomViewStore views, HttpContext http, SentRows memory) =>
        {
            var view = Find(views, code);
            views.EditSettings(view.Code, (settings, _) => TaskList.Delete(settings, id));
            memory.Forget(view.Code, id, deleted: true);
            return Describe(view, http);
        });
        // A Data Set's columns, to choose what identifies a row (M67). Only checks the SQL: reads no rows.
        api.MapGet("/views/{code}/columns", (string code, CustomViewStore views, ExploreService explore) =>
        {
            var sql = views.LoadExplore(Find(views, code).Code)?.Query ?? throw new InvalidOperationException("That isn't a Data Set.");
            try { return ExploreFiles.Shape(explore.Run(sql, maxRows: 0), null).Columns.Select(f => new { f.Name, f.Type }); }
            catch (ExploreService.Problem ex) { throw new InvalidOperationException($"The Data Set's SQL doesn't work: {ex.Message}"); }
        });
        // The first few rows of an XML or JSON file, as the task would write them (M68). Sends and keeps nothing.
        api.MapPost("/views/{code}/preview", (string code, PreviewRequest req, CustomViewStore views, ExploreService explore) =>
        {
            var saved = views.LoadExplore(Find(views, code).Code) ?? throw new InvalidOperationException("That isn't a Data Set.");
            if (!req.File.Shaped) throw new InvalidOperationException("Only XML and JSON files can be looked at here.");
            if (TaskList.LevelProblem(req.File, saved.DetailList) is { } bad) throw new InvalidOperationException(bad);
            var layout = (req.LayoutId is { } id ? saved.Layouts.Get(id) : null) ?? throw new InvalidOperationException("Choose a layout first.");
            try
            {
                using var at = explore.Begin();
                var all = DetailRows.Rows(explore, at, saved, layout.Layout, PreviewRows);
                var some = all.Only(all.Rows.Take(3).ToList());
                DetailRows.Read(explore, at, some, saved.DetailList, [req.File], layout.Layout);
                using var text = new MemoryStream();
                some.Write(req.File, "", text);
                var s = System.Text.Encoding.UTF8.GetString(text.GetBuffer(), 0, (int)text.Length);
                return new { text = s.Length > 100_000 ? s[..100_000] : s, cut = s.Length > 100_000, rows = some.Count, more = all.Rows.Count > some.Rows.Count, partOf = all.Partly ? PreviewRows : (int?)null };
            }
            catch (ExploreService.Problem ex) { throw new InvalidOperationException(ex.Message); }
        });
        // What a task remembers having sent, and forgetting it, to send everything again.
        api.MapGet("/views/{code}/{id:int}/sent", (string code, int id, SentRows memory) => new { count = memory.Count(code, id) });
        api.MapDelete("/views/{code}/{id:int}/sent", (string code, int id, CustomViewStore views, HttpContext http, UserStore users, SentRows memory, ILogger<SentRows> log) =>
        {
            memory.Forget(Find(views, code).Code, id);
            log.LogInformation("Automation: {User} made task {Task} of {View} forget what it has sent", Session.User(http, users)?.Login, id, code);
            return Results.NoContent();
        });
        api.MapPut("/views/{code}/order", (string code, OrderRequest req, CustomViewStore views, HttpContext http) =>
        {
            var view = Find(views, code);
            views.EditSettings(view.Code, (settings, _) => TaskList.Order(settings, req.Ids));
            return Describe(view, http);
        });
        api.MapPost("/views/{code}/copy", (string code, CopyRequest req, CustomViewStore views, HttpContext http) =>
        {
            var view = Find(views, code);
            var from = Find(views, req.From);
            var same = from.Code == view.Code;
            var source = views.Settings(from.Code);
            var layouts = Layouts(views, view);
            var details = Details(views, view);
            views.EditSettings(view.Code, (settings, dashboard) => TaskList.Copy(settings, source, req.TaskId, same, TaskList.Elements(dashboard), layouts, details));
            return Describe(view, http);
        });
        MapRuns(api);
        ScheduleApi.Map(app, api);
        WorkApi.Map(app);
        MapPrinters(api);
    }

    /// <summary>Each user's Printer 1 to 3 (M66): their own, or anyone's for an administrator. Only people who use
    /// Central plan automation, so only they are listed.</summary>
    private static void MapPrinters(RouteGroupBuilder api)
    {
        static AppUser Whose(string? id, HttpContext http, UserStore users)
        {
            var me = Session.User(http, users) ?? throw new InvalidOperationException("Sign in first.");
            if (string.IsNullOrEmpty(id) || id == me.Id) return me;
            if (!me.IsAdmin) throw new InvalidOperationException("Only an administrator can change someone else's printers.");
            return users.Get(id) ?? throw new KeyNotFoundException("That user has been deleted.");
        }
        api.MapGet("/printers", (string? user, HttpContext http, UserStore users, PrinterStore printers, TrayApp tray) =>
        {
            var who = Whose(user, http, users);
            var now = tray.Now;
            return new
            {
                user = new { who.Id, name = who.DisplayName },
                users = Session.MayManageUsers(http, users) ? users.All().Where(u => u.Active && Session.MayUseCentral(u)).Select(u => new { u.Id, name = u.DisplayName }) : [new { who.Id, name = who.DisplayName }],
                printers = printers.Of(who.Id), pc = Environment.MachineName, app = new { now.Running, now.User }, available = now.Printers,
            };
        });
        api.MapPut("/printers", (string? user, UserPrinter[] list, HttpContext http, UserStore users, PrinterStore printers, ILogger<PrinterStore> log) =>
        {
            var who = Whose(user, http, users);
            var me = Session.User(http, users)!.Login;
            printers.Save(who.Id, list, me);
            log.LogInformation("Automation: {User} set {Whose} printers: {Printers}", me, who.Login, string.Join("; ", list.Where(p => !string.IsNullOrWhiteSpace(p.Printer)).Select(p => $"{p.Number} = {p.Printer}")));
            return Results.NoContent();
        });
    }

    private static void MapRuns(RouteGroupBuilder api)
    {
        api.MapPost("/views/{code}/{id:int}/run", (string code, int id, HttpContext http, UserStore users, CustomViewStore views, TaskRunner runner) =>
        {
            var view = Find(views, code);
            var me = Session.User(http, users) ?? throw new InvalidOperationException("Sign in first.");
            return new { id = runner.Ask(view, id, me) };
        });
        // Makes the files to look at, and does none of the steps (M74).
        api.MapPost("/views/{code}/{id:int}/test", (string code, int id, HttpContext http, UserStore users, CustomViewStore views, TaskRunner runner) =>
            runner.Test(Find(views, code), id, Session.User(http, users) ?? throw new InvalidOperationException("Sign in first.")));
        api.MapGet("/tests/{id}/{at:int}", (string id, int at, HttpContext http, UserStore users, TaskRunner runner) =>
        {
            var (path, name) = runner.TestFile(id, at, Session.User(http, users) ?? throw new InvalidOperationException("Sign in first."));
            return Results.File(path, "application/octet-stream", name);   // always a download: a web page must not open as one of Central's own
        });
        api.MapGet("/views/{code}/runs", (string code, int? task, int? limit, RunStore runs) => runs.Runs(code, task, Math.Clamp(limit ?? 20, 1, 200)).Select(Show));
        api.MapPost("/runs/{id:long}/retry", (long id, HttpContext http, UserStore users, TaskRunner runner) =>
        {
            runner.Retry(id, Session.User(http, users) ?? throw new InvalidOperationException("Sign in first."));
            return Results.NoContent();
        });
        api.MapGet("/events", (long? run, bool? problems, bool? open, int? limit, RunStore runs) => runs.Events(run, problems == true, Math.Clamp(limit ?? 100, 1, 1000), open == true));
        api.MapGet("/archive", (RunStore runs, TaskRunner runner) => { var a = runs.Archive(); return new { a.Folder, a.KeepDays, usual = runner.UsualArchive }; });
        api.MapPut("/archive", (ArchiveRequest req, HttpContext http, UserStore users, RunStore runs, TaskRunner runner, ILogger<RunStore> log) =>
        {
            runner.SaveArchive(req.Folder, req.KeepDays);
            log.LogInformation("Automation: {User} set the archive to {Folder}, kept {Days} days", Session.User(http, users)?.Login, req.Folder, req.KeepDays);
            return Results.NoContent();
        });
    }

    /// <summary>A run for Central's pages: not the task's own definition, nor whose id it ran as.</summary>
    private static object Show(TaskRun r) => new { r.Id, r.TaskId, r.TaskName, r.Trigger, r.UserName, r.Status, r.QueuedLocal, r.StartedLocal, r.FinishedLocal, r.OccurrenceLocal, r.Message, r.Steps, r.Files, r.KeptIn };

    private static CustomViewInfo Find(CustomViewStore views, string code) =>
        views.Get(code) ?? throw new KeyNotFoundException($"Custom View '{code}' does not exist");

    private static DataSetLayouts? Layouts(CustomViewStore views, CustomViewInfo view) => view.IsExplore ? views.LoadExplore(view.Code)?.Layouts : null;

    private static IReadOnlyList<DataSetDetail>? Details(CustomViewStore views, CustomViewInfo view) => view.IsExplore ? views.LoadExplore(view.Code)?.DetailList : null;

    private static object Describe(CustomViewInfo view, HttpContext http)
    {
        T Get<T>() where T : notnull => http.RequestServices.GetRequiredService<T>();
        var (views, store, runs, runner, times) = (Get<CustomViewStore>(), Get<DestinationStore>(), Get<RunStore>(), Get<TaskRunner>(), Get<ScheduleStore>());
        var me = Session.User(http, Get<UserStore>());
        var dashboard = view.IsExplore ? null : views.Load(view.Code);
        var elements = TaskList.Elements(dashboard);
        var known = store.Known();
        var layouts = Layouts(views, view);
        var details = Details(views, view);
        var latest = runs.Latest(view.Code);
        var tasks = TaskList.Read(views.Settings(view.Code));
        var next = times.NextFor(view.Code, tasks.Select(t => t.Id!.Value));
        return new
        {
            view = new { view.Code, view.Name, view.IsExplore, view.IsEditable, view.IsUserDefined, designed = view.IsExplore || dashboard is not null },
            runs = true,   // Run now and Results can be offered
            layouts = layouts?.All.Select(l => new { l.Id, l.Name }), defaultLayout = layouts?.DefaultId, exportType = layouts?.ExportType,
            details = details?.Select(d => new { d.Id, d.Name, d.Parent }),
            elements = elements.Select(e => new { e.Ref, e.Caption, e.HasData, e.HasKeys, formats = TaskList.Formats("element", e) }),
            wholeFormats = TaskList.Formats(view.IsExplore ? "explore" : "dashboard", null),
            tasks = tasks.Select(t => new
            {
                // Elements and details by the name they have now.
                task = t with { LayoutName = layouts is not null && TaskList.Layout(t, layouts) is { } l ? l.Name : t.LayoutName, Outputs = t.Outputs!.Select(o => o.Source == "element" && TaskList.Find(o, elements) is { } e ? o with { Ref = e.Ref, Caption = e.Caption } : o with { Levels = o.Levels?.Select(l => l with { Name = details?.FirstOrDefault(d => d.Id == l.Id)?.Name ?? l.Name }).ToList() }).ToList() },
                problem = TaskList.Problem(t, view.IsExplore, elements, known, layouts, details),
                notYet = TaskList.Problem(t, view.IsExplore, elements, known, layouts, details) is null ? runner.NotReady(t, me) : null,
                last = latest.TryGetValue(t.Id!.Value, out var run) ? Show(run) : null,
                next = next.TryGetValue(t.Id.Value, out var at) ? at : (DateTime?)null,
            }),
        };
    }
}
