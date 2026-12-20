using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace IntuiMetra.Automation;

public sealed record DueRun(long JobId, string Name, DateTime Occurrence);
public sealed record JobSummary(long Id, string Name, bool Enabled, DateTime? Next);
public sealed record RunSummary(long Id, string JobName, DateTime OccurrenceLocal, string Trigger, string Status,
    DateTime? StartedLocal, DateTime? FinishedLocal, string? Message, string[]? Files);
/// <summary>The Central licence as the server sees it; Allowed false means no jobs are handed out.</summary>
public sealed record RunnerLicence(bool Allowed, string State, string Message, string? LicenceId, string Mode);
public sealed record PollResult(DueRun[] Due, JobSummary[] Jobs, RunSummary[] Recent, RunnerLicence? Licence);
public sealed record Job(long Id, string Name, string RunnerPc, string[] Views, string Format, string? OutputFolder);
public sealed record Claim(long RunId, Job Job);
public sealed record LicenceInfo(string Product, string Status, string Detail);
public sealed record About(string Version, LicenceInfo[] Licences);

/// <summary>The automation runner's calls to IntuiMetra Server (M40). It holds no database
/// credentials: the server works out what's due and builds the exports.</summary>
public sealed class RunnerApi(Uri server)
{
    public IntuiMetra.Shared.AdminConnection Connection { get; } = new(server);
    private HttpClient? _client;
    // The admin port (M41): Central's client certificate and the admin key; the runner takes no seat.
    private HttpClient _http => _client ??= Connection.CreateClient(TimeSpan.FromMinutes(5));

    public Uri Server => server;

    /// <summary>The poll is the heartbeat; it returns what's due and the PC's jobs and runs.</summary>
    public async Task<PollResult> PollAsync(string pc, object state, CancellationToken stop) =>
        await Read<PollResult>(await _http.PostAsJsonAsync($"api/automation/runners/{Uri.EscapeDataString(pc)}/poll", state, stop));

    /// <summary>Claims a run; null if this scheduled time has already been claimed (409).</summary>
    public async Task<Claim?> StartAsync(long jobId, DateTime? occurrence, string pc, string user)
    {
        var r = await _http.PostAsJsonAsync("api/automation/runs", new { jobId, occurrence, pc, user });
        return r.StatusCode == HttpStatusCode.Conflict ? null : await Read<Claim>(r);
    }

    public async Task FinishAsync(long runId, bool ok, string message, string[] files) =>
        await Read<object>(await _http.PutAsJsonAsync($"api/automation/runs/{runId}", new { status = ok ? "success" : "failed", message, files }));

    /// <summary>The server builds the view's export; the runner saves (delivers) it.</summary>
    public async Task<byte[]> ExportAsync(string code, string format, long jobId)
    {
        // The job id lets the server use the job's user's data scope (M50).
        var r = await _http.PostAsync($"api/manage/views/{Uri.EscapeDataString(code)}/export?format={format}&job={jobId}", null);
        if (!r.IsSuccessStatusCode) throw new InvalidOperationException(await Problem(r));
        return await r.Content.ReadAsByteArrayAsync();
    }

    public async Task<About> AboutAsync() => await Read<About>(await _http.GetAsync("api/about"));

    private static async Task<T> Read<T>(HttpResponseMessage r)
    {
        if (!r.IsSuccessStatusCode) throw new InvalidOperationException(await Problem(r));
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task<string> Problem(HttpResponseMessage r)
    {
        var text = await r.Content.ReadAsStringAsync();
        try { if (System.Text.Json.JsonDocument.Parse(text).RootElement.TryGetProperty("error", out var e)) return e.GetString()!; } catch { }
        return $"{(int)r.StatusCode} {r.ReasonPhrase}";
    }
}
