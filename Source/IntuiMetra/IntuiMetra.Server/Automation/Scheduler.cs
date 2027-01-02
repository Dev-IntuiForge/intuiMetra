using IntuiMetra.Server.Licensing;
using IntuiMetra.Server.Storage;

namespace IntuiMetra.Server.Automation;

/// <summary>
/// Starts tasks at their planned times (M65, §5.2), with nobody signed in and no other program running. It only
/// queues them: <see cref="TaskRunner"/> does the work. A run can start up to 15 minutes late (the PC was
/// restarting, or the task was busy); after that it is recorded as missed, with an alert. After a long stop only
/// the latest time counts, never a backlog.
/// </summary>
public sealed class Scheduler(ScheduleStore schedules, RunStore runs, CustomViewStore views, TaskRunner runner, LicenceService licences, IConfiguration config, ILogger<Scheduler> log) : BackgroundService
{
    public static readonly TimeSpan LateLimit = TimeSpan.FromMinutes(15);

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        await Task.Yield();
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(config.GetValue("IntuiMetra:ScheduleSeconds", 5)));
        string? said = null;
        try
        {
            do
            {
                try { Look(DateTime.Now); said = null; }
                catch (Exception ex)
                {
                    // Once for each reason, not every few seconds.
                    if (said != ex.Message) log.LogWarning(Hosting.DatabaseDown.Is(ex) ? null : ex, "Automation: the schedule waits: {Reason}", ex.Message);
                    said = ex.Message;
                }
            } while (await timer.WaitForNextTickAsync(stop));
        }
        catch (OperationCanceledException) { }
    }

    private void Look(DateTime now)
    {
        // Straight after a start the licence hasn't been looked at: don't blame it for a missed run.
        if (licences.Unknown(Product.Central)) return;
        var licensed = licences.Allowed(Product.Central);
        Exception? failed = null;
        foreach (var s in schedules.All().Where(s => s.Enabled))
        {
            // One that can't be worked out doesn't hold up the others.
            try { Look(s, now, licensed); }
            catch (Exception ex) when (!Hosting.DatabaseDown.Is(ex)) { failed = ex; }
        }
        if (failed is not null) throw failed;
    }

    private void Look(TaskSchedule s, DateTime now, bool licensed)
    {
        var after = s.LastLocal is { } last && last > s.FromLocal ? last : s.FromLocal;
        var due = Schedule.Occurrences(s.StartLocal, s.Rrule, s.RecurrenceException, after, now).Where(t => t > after).ToList();
        if (due.Count == 0 || views.Get(s.ViewCode) is not { } view) return;
        var time = due[^1];
        var tasks = s.Of(TaskList.Read(views.Settings(view.Code)));
        var late = now - Schedule.Happens(time) > LateLimit;
        if (!licensed && !late) return;                 // it may be put right in time

        var dealt = runs.Dealt(s.Id, time);
        bool busy = false, asked = false;
        foreach (var task in tasks.Where(t => !dealt.Contains(t.Id!.Value)))
        {
            var latest = late ? runs.Runs(view.Code, task.Id, 1).FirstOrDefault() : null;
            var missed = !late ? null
                : !licensed ? $"the IntuiMetra Central licence wasn't valid ({licences.Status(Product.Central).Message})"
                : latest is { Status: "queued" or "running" or "parked" } ? "its last run was still going"
                : "IntuiMetra's server was off or asleep at the time, or couldn't reach its database";
            var run = runs.Planned(s, view.Name, task, time, missed is null ? null : $"Missed: {missed}.");
            if (run is null) { busy = true; continue; }   // still running from before: it gets its turn, up to the limit
            asked |= missed is null;
            if (missed is not null) runs.Event("alert", "TASK_MISSED", $"{view.Name}, {task.Name}: its run at {time:HH:mm} on {time:d MMMM} was missed: {missed}.", run);
        }
        if (asked) runner.Wake();
        if (busy) return;
        if (tasks.Count == 0) runs.Event("warning", "SCHEDULE_EMPTY", $"{view.Name}: nothing ran at {time:HH:mm} on {time:d MMMM}, because the tasks it was planned for have been deleted.");
        if (due.Count > 1) runs.Event("warning", "SCHEDULE_CAUGHT_UP", due.Count == 2 ? $"{view.Name}: an earlier planned time passed without a run, {due[0]:HH:mm} on {due[0]:d MMMM}."
            : $"{view.Name}: {due.Count - 1} earlier planned times passed without a run, from {due[0]:HH:mm} on {due[0]:d MMMM}.");
        schedules.Handled(s.Id, time);
    }
}
