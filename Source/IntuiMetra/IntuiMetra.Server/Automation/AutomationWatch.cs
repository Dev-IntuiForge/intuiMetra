namespace IntuiMetra.Server.Automation;

/// <summary>
/// Monitors automation (M40), like HermesServer watches IntuiPay's tray app: every minute it
/// records scheduled runs that are past the late limit as missed, and notices runners that
/// stop sending heartbeats. These are the alerts and events that go to IntuiPortal through
/// IFAgent; the spike writes them to the server log (alert routing isn't built yet).
/// </summary>
public sealed class AutomationWatch(AutomationStore store, IntuiMetra.Server.Licensing.LicenceService licences, ILogger<AutomationWatch> log) : BackgroundService
{
    private readonly HashSet<string> _offline = new(StringComparer.OrdinalIgnoreCase);

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try { Check(); }
            catch (Exception ex) when (Hosting.DatabaseDown.Is(ex)) { log.LogWarning("Automation watch waits for the database: {Reason}", ex.Message); }
            catch (Exception ex) { log.LogWarning(ex, "Automation watch failed"); }
        } while (await timer.WaitForNextTickAsync(stop));
    }

    private void Check()
    {
        var now = DateTime.Now;
        var runners = store.Runners().ToDictionary(r => r.Pc, StringComparer.OrdinalIgnoreCase);
        foreach (var r in runners.Values)
        {
            if (!r.Online && _offline.Add(r.Pc))
                log.LogWarning("Alert: automation runner on {Pc} stopped sending heartbeats (last {Last:HH:mm:ss})", r.Pc, r.LastHeartbeatLocal);
            else if (r.Online && _offline.Remove(r.Pc))
                log.LogInformation("Event: automation runner on {Pc} is back online", r.Pc);
        }
        // Straight after a start the licences aren't checked yet: don't blame them for a missed run.
        if (licences.Options.Enforce && licences.Status(IntuiMetra.Server.Licensing.Product.Central).State == IntuiMetra.Server.Licensing.LicenceState.NotChecked) return;
        foreach (var job in store.Jobs())
        {
            // Times more than the late limit ago, over the last day, that never ran.
            foreach (var t in store.Unrun(job, now.AddDays(-1), now - AutomationStore.LateLimit))
            {
                var central = licences.Status(IntuiMetra.Server.Licensing.Product.Central);
                var why = !licences.Allowed(IntuiMetra.Server.Licensing.Product.Central) ? $"the IntuiMetra Central licence wasn't valid ({central.Message})"
                        : !runners.TryGetValue(job.RunnerPc, out var runner) ? $"no automation runner has registered on {job.RunnerPc}"
                        : !runner.Online ? $"the automation runner on {job.RunnerPc} was offline"
                        : runner.Paused ? $"the automation runner on {job.RunnerPc} was paused"
                        : $"the automation runner on {job.RunnerPc} didn't start it within {AutomationStore.LateLimit.TotalMinutes:0} minutes";
                store.Missed(job, t, "Missed: " + why);
                log.LogWarning("Alert: job {Job} missed its {Time:yyyy-MM-dd HH:mm} run: {Why}", job.Name, t, why);
            }
        }
    }
}
