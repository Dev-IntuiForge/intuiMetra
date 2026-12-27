using IntuiMetra.Server.Auth;
using IntuiMetra.Server.Licensing;
using IntuiMetra.Server.Storage;

namespace IntuiMetra.Server.Automation;

/// <summary>
/// The schedule (M65). <c>/api/tasks/schedules</c>: the schedule window, for a signed-in designer.
/// <c>/api/automation/status</c>: what the tray app shows. It has Central's certificate and key but no user, so this
/// only reads, and names no data. The printing it does is in <see cref="WorkApi"/>.
/// </summary>
public static class ScheduleApi
{
    public static void Map(WebApplication app, RouteGroupBuilder tasks)
    {
        var api = tasks.MapGroup("/schedules");
        api.MapGet("", (ScheduleStore store, DestinationStore places, CustomViewStore views, UserStore users) => Describe(store.All(), places, views, users));
        api.MapPost("", (ScheduleRequest req, HttpContext http, UserStore users, ScheduleStore store, DestinationStore places, CustomViewStore views, ILogger<ScheduleStore> log) =>
        {
            var me = Me(http, users);
            var s = store.Save(null, req, me);
            log.LogInformation("Automation: {User} scheduled {View} from {Start:yyyy-MM-dd HH:mm} {Rule} ({Id})", me.Login, s.ViewCode, s.StartLocal, s.Rrule, s.Id);
            return Describe([s], places, views, users)[0];
        });
        api.MapPut("/{id:long}", (long id, ScheduleRequest req, HttpContext http, UserStore users, ScheduleStore store, DestinationStore places, CustomViewStore views, ILogger<ScheduleStore> log) =>
        {
            var me = Me(http, users);
            var s = store.Save(id, req, me);
            log.LogInformation("Automation: {User} changed schedule {Id}: {View} from {Start:yyyy-MM-dd HH:mm} {Rule}, {On}", me.Login, id, s.ViewCode, s.StartLocal, s.Rrule, s.Enabled ? "on" : "off");
            return Describe([s], places, views, users)[0];
        });
        api.MapDelete("/{id:long}", (long id, HttpContext http, UserStore users, ScheduleStore store, ILogger<ScheduleStore> log) =>
        {
            store.Delete(id);
            log.LogInformation("Automation: {User} deleted schedule {Id}", Me(http, users).Login, id);
            return Results.NoContent();
        });
        // Every view's latest runs, for the window's side panel.
        tasks.MapGet("/runs", (int? limit, RunStore runs) => runs.Runs(null, null, Math.Clamp(limit ?? 40, 1, 200)).Select(r => new
        { r.Id, r.ViewName, r.TaskName, r.Trigger, r.UserName, r.Status, r.QueuedLocal, r.StartedLocal, r.FinishedLocal, r.OccurrenceLocal, r.Message, files = r.Files.Select(f => f.Name) }));

        app.MapGet("/api/automation/status", (ScheduleStore store, DestinationStore places, RunStore runs, LicenceService licences) =>
        {
            var now = DateTime.Now;
            var names = places.InUse().ToDictionary(v => v.View.Code, v => (v.View.Name, v.Tasks), StringComparer.OrdinalIgnoreCase);
            var recent = runs.Runs(null, null, 10);
            var central = licences.Status(Product.Central);
            return new
            {
                licence = new { allowed = licences.Allowed(Product.Central), unknown = licences.Unknown(Product.Central), message = central.Message },
                next = store.All().Select(s => (s, at: s.Next(now))).Where(x => x.at is not null && names.ContainsKey(x.s.ViewCode)).OrderBy(x => x.at).Take(10)
                    .Select(x => new { at = x.at, what = Label(names[x.s.ViewCode].Name, x.s, names[x.s.ViewCode].Tasks) }),
                recent = recent.Select(r => new { r.Id, at = r.FinishedLocal ?? r.StartedLocal ?? r.QueuedLocal, what = $"{r.ViewName}: {r.TaskName}", r.Status, r.Message }),
                alerts = runs.OpenAlerts(20).Select(e => new { e.Id, at = e.AtLocal, e.Message }),
            };
        });
    }

    private static AppUser Me(HttpContext http, UserStore users) => Session.User(http, users) ?? throw new InvalidOperationException("Sign in first.");

    private static string Label(string view, TaskSchedule s, List<TaskItem> tasks) =>
        s.TaskIds.Length == 0 && tasks.Count != 1 ? $"{view}: every task" : s.Of(tasks) is { Count: > 0 } mine ? $"{view}: {string.Join(", ", mine.Select(t => t.Name))}" : $"{view}: (deleted task)";

    private static List<object> Describe(List<TaskSchedule> list, DestinationStore places, CustomViewStore views, UserStore users)
    {
        var now = DateTime.Now;
        var known = places.InUse().ToDictionary(v => v.View.Code, v => (v.View.Name, v.Tasks), StringComparer.OrdinalIgnoreCase);
        return list.Select(s =>
        {
            var (name, tasks) = known.TryGetValue(s.ViewCode, out var v) ? v : (views.Get(s.ViewCode)?.Name ?? s.ViewCode, []);
            return (object)new
            {
                s.Id, s.ViewCode, s.TaskIds, s.StartLocal,
                // Only for drawing it: a run takes as long as it takes.
                endLocal = s.StartLocal.AddMinutes(30),
                s.Rrule, s.RecurrenceException, s.Enabled,
                next = s.Next(now),
                text = Label(name, s, tasks),
                runsAs = users.Get(s.RunAsUserId) is { } u ? u.DisplayName + (u.Active ? "" : " (inactive)") : $"{s.UserName} (removed)",
            };
        }).ToList();
    }
}
