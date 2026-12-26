using System.Text.Json;
using IntuiMetra.Server.Storage;
using Npgsql;

namespace IntuiMetra.Server.Refresh;

/// <summary>
/// Listens for data agents' change notifications (M36). At the end of a run that changed rows,
/// an agent sends <c>NOTIFY intuimetra_data</c> with JSON such as
/// <c>{"run": 123, "entities": ["core.stock_movement"], "asAt": "2026-12-19T14:30:00"}</c>
/// (or just a comma-separated list of entities). The listener finds the Custom Views that read
/// those entities, raises their data version and tells open viewers.
/// </summary>
public sealed class DataChangeListener(ServerSettings settings, CustomViewStore store, DataVersions versions,
    RefreshHub hub, ILogger<DataChangeListener> log) : BackgroundService
{
    public const string Channel = "intuimetra_data";

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await using var c = new NpgsqlConnection(settings.MetadataConnection);
                await c.OpenAsync(stop);
                c.Notification += (_, e) => Handle(e.Payload);
                await using (var listen = new NpgsqlCommand($"LISTEN {Channel}", c)) await listen.ExecuteNonQueryAsync(stop);
                log.LogInformation("Listening for data changes on '{Channel}'", Channel);
                while (!stop.IsCancellationRequested) await c.WaitAsync(stop);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            catch (Exception ex)
            {
                if (Hosting.DatabaseDown.Is(ex)) log.LogWarning("Data change listener has no connection; retrying in 10 s: {Reason}", ex.Message);
                else log.LogWarning(ex, "Data change listener lost its connection; retrying in 10 s");
                await Task.Delay(TimeSpan.FromSeconds(10), stop).ContinueWith(_ => { });
            }
        }
    }

    private void Handle(string payload)
    {
        try
        {
            var (entities, asAt) = Parse(payload);
            if (entities.Count == 0) { log.LogWarning("Data change notification named no entities: {Payload}", payload); return; }
            var views = store.ViewsReading(entities);
            log.LogInformation("Data changed in {Entities}: {Count} Custom View(s) read it", string.Join(", ", entities), views.Count);
            if (views.Count == 0) return;
            foreach (var v in views) versions.Bump(v.Code);
            // Every affected view gets a new cache version; viewers refresh only views set to 'changes'.
            hub.Publish(views.Where(v => v.RefreshMode == "changes").Select(v => v.Code).ToList(), asAt ?? DateTime.Now);
        }
        catch (Exception ex) { log.LogError(ex, "Could not handle data change notification {Payload}", payload); }
    }

    private static (IReadOnlyList<string> Entities, DateTime? AsAt) Parse(string payload)
    {
        payload = payload.Trim();
        if (payload.StartsWith('{'))
        {
            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;
            var entities = root.TryGetProperty("entities", out var e) && e.ValueKind == JsonValueKind.Array
                ? e.EnumerateArray().Select(x => x.GetString()).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!.Trim()).ToList()
                : [];
            DateTime? asAt = root.TryGetProperty("asAt", out var a) && a.TryGetDateTime(out var d) ? d : null;
            return (entities, asAt);
        }
        return (payload.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), null);
    }
}
