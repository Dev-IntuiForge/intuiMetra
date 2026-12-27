using System.Net;
using System.Text.Json;
using IntuiMetra.Server.Storage;

namespace IntuiMetra.Server.Automation;

/// <summary>
/// Passes the event log's alerts to IntuiPortal through IFAgent on this PC (M64, §5.2): each alert once,
/// then the news that it was put right. IFAgent signs them with IntuiMetra's own licence key, so this
/// holds no key. Nothing is marked as passed on until IFAgent has it on disk.
/// Setting <c>IntuiMetra:AlertRelay</c>: IFAgent's address; empty turns this off.
/// </summary>
public sealed class AlertRelay(RunStore store, CustomViewStore views, IConfiguration config, ILogger<AlertRelay> log) : BackgroundService
{
    private const int EachPass = 25;                       // IFAgent takes 60 a minute
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private string? _said;

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        var root = config["IntuiMetra:AlertRelay"] ?? "http://127.0.0.1:9410";
        // Off, it still closes the alerts of deleted tasks: the schedule window and the tray app show the open ones.
        var pass = !string.IsNullOrWhiteSpace(root);
        if (!pass) log.LogInformation("Alerts stay in the event log: IntuiMetra:AlertRelay is empty");
        var url = root.TrimEnd('/') + "/v1/intuimetra/messages";
        await Task.Yield();
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(config.GetValue("IntuiMetra:AlertRelaySeconds", 30)));
        do
        {
            try
            {
                Retire();
                if (pass) foreach (var a in store.ToRelay(EachPass))
                    if (!await Pass(url, a, stop)) break;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (Exception ex) when (Hosting.DatabaseDown.Is(ex)) { Say("the database can't be reached"); }
            catch (Exception ex) { Say(ex.Message); }
        } while (await Next(timer, stop));
    }

    private static async Task<bool> Next(PeriodicTimer timer, CancellationToken stop)
    {
        try { return await timer.WaitForNextTickAsync(stop); } catch (OperationCanceledException) { return false; }
    }

    /// <summary>A task that has been deleted can never work again, so its alerts would stay open for good.</summary>
    private void Retire()
    {
        foreach (var (view, task) in store.TasksWithAlerts())
        {
            var gone = views.Get(view) is null || TaskList.Read(views.Settings(view)).All(t => t.Id != task);
            if (gone && store.ClearDeleted(view, task) > 0)
                store.Event("info", "TASK_DELETED", $"Alerts of {view}, task {task}, were closed because the task has been deleted.");
        }
    }

    /// <summary>False when IFAgent can't take it now: the rest wait too, so the order is kept.</summary>
    private async Task<bool> Pass(string url, RelayItem a, CancellationToken stop)
    {
        var cleared = a.Cleared;
        HttpResponseMessage answer;
        try
        {
            answer = await _http.PostAsJsonAsync(url, new
            {
                id = $"{a.AtUtc.Ticks}-{a.Id}-{(cleared ? "cleared" : "raised")}",
                sourceVersion = typeof(AlertRelay).Assembly.GetName().Version?.ToString(3),
                code = a.Code,
                state = cleared ? "Cleared" : "Raised",
                severity = "Warning",
                subject = a.Subject,
                storeText = a.Message,
                detail = a.RunId is { } run ? $"Run {run}, started by {a.UserName ?? "the schedule"}" : null,
                when = new DateTimeOffset(DateTime.SpecifyKind(cleared ? a.ClearedLocal!.Value : a.AtUtc.ToLocalTime(), DateTimeKind.Local)),
            }, new JsonSerializerOptions(JsonSerializerDefaults.Web), stop);
        }
        catch (Exception ex) when (!stop.IsCancellationRequested && ex is HttpRequestException or TaskCanceledException)
        {
            Say("IFAgent isn't answering on this PC");
            return false;
        }
        using (answer)
        {
            if (answer.StatusCode is HttpStatusCode.Accepted or HttpStatusCode.BadRequest)
            {
                // A 400 would be the same every time, so it isn't tried again. It stays in the event log.
                if (answer.StatusCode == HttpStatusCode.BadRequest)
                    log.LogWarning("IFAgent refused event {Id} ({Code}): {Why}", a.Id, a.Code, await answer.Content.ReadAsStringAsync(stop));
                store.Relayed(a.Id, cleared);
                if (_said is not null) { log.LogInformation("IFAgent is taking alerts again"); _said = null; }
                return true;
            }
            Say(answer.StatusCode switch
            {
                HttpStatusCode.Forbidden => "this PC's Licence Server has no IntuiMetra licence",
                HttpStatusCode.TooManyRequests => "IFAgent is busy",
                HttpStatusCode.NotFound => "this IFAgent is too old to take IntuiMetra's alerts",
                var s => $"IFAgent answered {(int)s}",
            });
            return false;
        }
    }

    /// <summary>Once for each reason, not every 30 seconds.</summary>
    private void Say(string why)
    {
        if (_said == why) return;
        _said = why;
        log.LogWarning("Alerts wait in the event log: {Why}", why);
    }

    public override void Dispose() { _http.Dispose(); base.Dispose(); }
}
