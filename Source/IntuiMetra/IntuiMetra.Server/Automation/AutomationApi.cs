using System.Drawing;
using DevExpress.DashboardCommon;
using DevExpress.DashboardWeb;
using DevExpress.Drawing.Printing;
using IntuiMetra.Server.Dashboards;
using IntuiMetra.Server.Storage;

namespace IntuiMetra.Server.Automation;

/// <summary>
/// Automation endpoints (M40).
/// <list type="bullet">
/// <item><c>/api/manage/automation/*</c>: Central's Automation page plans jobs and watches runners and runs.</item>
/// <item><c>/api/automation/*</c>: the automation runner polls (its heartbeat), claims and reports runs.</item>
/// <item><c>/api/manage/views/{code}/export</c>: the server builds a view's export; the runner delivers it.</item>
/// </list>
/// In production these are on the admin port with the admin key and client certificate (§7.2);
/// the spike serves them on the main port with neither.
/// </summary>
public static class AutomationApi
{
    public sealed record PollRequest(string? User, string? Version, bool Paused, long? RunningJobId, string? LicenceStatus, bool Starting);
    public sealed record StartRequest(long JobId, DateTime? Occurrence, string Pc, string? User);
    public sealed record FinishRequest(string Status, string? Message, string[]? Files);

    public static void Map(WebApplication app)
    {
        var manage = app.MapGroup("/api/manage/automation");

        manage.MapGet("/jobs", (AutomationStore store) =>
        {
            var now = DateTime.Now;
            return store.Jobs().Select(j => new { job = j, next = j.Next(now) });
        });
        // A job runs with the data scope of whoever last saved it (M50).
        manage.MapPost("/jobs", (JobRequest req, HttpContext http, IntuiMetra.Server.Auth.UserStore users, AutomationStore store) =>
            AutomationStore.Validate(req) is { } problem ? Results.BadRequest(new { error = problem })
            : Results.Ok(store.Job(store.SaveJob(null, req, IntuiMetra.Server.Auth.Session.User(http, users)?.Id))));
        manage.MapPut("/jobs/{id:long}", (long id, JobRequest req, HttpContext http, IntuiMetra.Server.Auth.UserStore users, AutomationStore store) =>
            AutomationStore.Validate(req) is { } problem ? Results.BadRequest(new { error = problem })
            : store.Job(id) is null ? Results.NotFound()
            : Results.Ok(store.Job(store.SaveJob(id, req, IntuiMetra.Server.Auth.Session.User(http, users)?.Id))));
        manage.MapDelete("/jobs/{id:long}", (long id, AutomationStore store) =>
            store.DeleteJob(id) ? Results.NoContent() : Results.NotFound());

        manage.MapGet("/runners", (AutomationStore store) =>
        {
            var now = DateTime.Now;
            var jobs = store.Jobs();
            return store.Runners().Select(r =>
            {
                var next = jobs.Where(j => string.Equals(j.RunnerPc, r.Pc, StringComparison.OrdinalIgnoreCase))
                               .Select(j => (j.Name, Time: j.Next(now))).Where(x => x.Time is not null).OrderBy(x => x.Time).FirstOrDefault();
                return new
                {
                    runner = r, online = r.Online,
                    runningJob = r.RunningJobId is { } id ? jobs.FirstOrDefault(j => j.Id == id)?.Name : null,
                    nextJob = next.Name, nextTime = next.Time,
                };
            });
        });
        manage.MapGet("/runs", (int? limit, AutomationStore store) => store.Runs(Math.Clamp(limit ?? 30, 1, 500)));

        // ---- the runner ----
        var runner = app.MapGroup("/api/automation");

        // The poll is the heartbeat. It answers with the jobs due now (at most the latest
        // unrun time of each, if within the late limit) and the PC's next jobs and recent runs.
        runner.MapPost("/runners/{pc}/poll", (string pc, PollRequest req, AutomationStore store, IntuiMetra.Server.Licensing.LicenceService licences) =>
        {
            store.Heartbeat(pc, req.User, req.Version, req.Paused, req.RunningJobId, req.LicenceStatus, req.Starting);
            var now = DateTime.Now;
            var jobs = store.Jobs(pc);
            // Automation comes with the Central licence (M41): it must be valid, but the runner takes no seat.
            var central = licences.Status(IntuiMetra.Server.Licensing.Product.Central);
            var licensed = licences.Allowed(IntuiMetra.Server.Licensing.Product.Central);
            var due = req.Paused || !licensed ? [] : jobs
                .Select(j => (j, times: store.Unrun(j, now - AutomationStore.LateLimit, now)))
                .Where(x => x.times.Count > 0)
                .Select(x => new { jobId = x.j.Id, name = x.j.Name, occurrence = x.times[^1] })
                .ToList();
            return Results.Ok(new
            {
                due,
                jobs = jobs.Select(j => new { id = j.Id, name = j.Name, enabled = j.Enabled, next = j.Next(now) }).OrderBy(j => j.next ?? DateTime.MaxValue),
                recent = store.Runs(8, pc),
                licence = new { allowed = licensed, state = central.State.ToString(), message = central.Message, licenceId = central.LicenceId, mode = licences.Options.Enforce ? "Enforce" : "Report" },
            });
        });

        // Claims a run; 409 if this scheduled time has already been claimed.
        runner.MapPost("/runs", (StartRequest req, AutomationStore store, IntuiMetra.Server.Licensing.LicenceService licences, ILogger<AutomationStore> log) =>
        {
            if (!licences.Allowed(IntuiMetra.Server.Licensing.Product.Central))
                return Results.Json(new { error = "Automation needs a valid IntuiMetra Central licence: " + licences.Status(IntuiMetra.Server.Licensing.Product.Central).Message }, statusCode: 403);
            if (store.Job(req.JobId) is not { } job) return Results.NotFound(new { error = $"Job {req.JobId} not found" });
            var trigger = req.Occurrence is null ? "manual" : "schedule";
            var occurrence = req.Occurrence is { } o ? AutomationStore.Local(o) : DateTime.Now;
            if (store.StartRun(job, occurrence, trigger, req.Pc, req.User) is not { } runId)
                return Results.Conflict(new { error = $"{job.Name} {occurrence:yyyy-MM-dd HH:mm} has already run" });
            log.LogInformation("Event: job {Job} started on {Pc} ({Trigger} {Time:yyyy-MM-dd HH:mm}), run {Run}", job.Name, req.Pc, trigger, occurrence, runId);
            return Results.Ok(new { runId, job });
        });

        runner.MapPut("/runs/{id:long}", (long id, FinishRequest req, AutomationStore store, ILogger<AutomationStore> log) =>
        {
            if (req.Status is not ("success" or "failed")) return Results.BadRequest(new { error = "Status is success or failed" });
            if (store.FinishRun(id, req.Status, req.Message, req.Files) is not { } run) return Results.NotFound();
            if (run.Status == "failed")
                log.LogWarning("Alert: job {Job} failed on {Pc}: {Message}", run.JobName, run.RunnerPc, run.Message);
            else
                log.LogInformation("Event: job {Job} completed on {Pc}: {Files}", run.JobName, run.RunnerPc, string.Join(", ", run.Files ?? []));
            return Results.Ok(run);
        });

        // ---- exports: the server queries and builds; the runner (or Central) delivers ----
        app.MapPost("/api/manage/views/{code}/export", (string code, string? format, long? job, HttpContext http, AutomationStore store, IntuiMetra.Server.Auth.UserStore users,
            IntuiMetra.Server.Scope.ScopeService scope, CustomViewStore views, DesignerConfigurator configurator, ILogger<AutomationStore> log) =>
        {
            // The data scope (M50): someone signed in (Central) always gets their own; job is ignored, so
            // nobody borrows a wider job's scope. With nobody signed in (the runner), a job's runs use the
            // scope of whoever last saved it, for that job's own views only; a job saved before M50 (no user)
            // runs with every site, as before. Nobody signed in and no job: no data (ScopeService).
            if (job is { } jobId && IntuiMetra.Server.Auth.Session.User(http, users) is null)
            {
                if (store.Job(jobId) is not { } j) return Results.NotFound(new { error = $"Job {jobId} not found" });
                if (!j.Views.Contains(code, StringComparer.OrdinalIgnoreCase))
                    return Results.BadRequest(new { error = $"{code} isn't one of {j.Name}'s views" });
                var runAs = store.RunAs(jobId);
                http.Items[IntuiMetra.Server.Scope.ScopeService.ItemKey] = runAs is null ? scope.AllSites() : scope.TokenFor(runAs);
            }
            format = (format ?? "pdf").ToLowerInvariant();
            if (!AutomationStore.Formats.Contains(format)) return Results.BadRequest(new { error = "The format must be pdf, xlsx or png." });
            if (views.Get(code) is not { } view) return Results.NotFound(new { error = $"Custom View {code} not found" });
            if (view.IsExplore) return Results.BadRequest(new { error = $"{view.Name} is an Explore view; automation exports dashboards only for now" });
            if (views.Load(view.Code) is null) return Results.BadRequest(new { error = $"{view.Name} has no saved design" });
            var exporter = new WebDashboardExporter(configurator);
            var size = new Size(1280, 800);
            var ms = new MemoryStream();
            var started = DateTime.Now;
            switch (format)
            {
                case "pdf":
                    // A4 by default (M39); the view's own paper, layout and size mode come with its settings (O-M15).
                    exporter.ExportToPdf(view.Code, ms, size, new DashboardState(), new DashboardPdfExportOptions
                    {
                        PaperKind = DXPaperKind.A4,
                        PageLayout = DashboardExportPageLayout.Landscape,
                        ScaleMode = DashboardExportScaleMode.AutoFitWithinOnePage,
                        ShowTitle = DevExpress.Utils.DefaultBoolean.True,
                    });
                    break;
                case "xlsx":
                    exporter.ExportToExcel(view.Code, ms, new DashboardState(), new DashboardExcelExportOptions { Format = ExcelFormat.Xlsx });
                    break;
                default:
                    exporter.ExportToImage(view.Code, ms, size, new DashboardState(), new DashboardImageExportOptions { Format = DashboardExportImageFormat.Png });
                    break;
            }
            log.LogInformation("Export: {Code} as {Format}, {Bytes} bytes in {Ms} ms", view.Code, format, ms.Length, (int)(DateTime.Now - started).TotalMilliseconds);
            var type = format switch { "pdf" => "application/pdf", "png" => "image/png", _ => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" };
            return Results.File(ms.ToArray(), type, $"{view.Code}.{format}");
        });
    }
}
