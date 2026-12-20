using System.Diagnostics;

namespace IntuiMetra.Automation;

/// <summary>
/// The automation runner (M40): a tray app on each PC that runs jobs, as the signed-in user so
/// it has the user's drives, printers and Office. Every 30 seconds it polls IntuiMetra Server,
/// which is also its heartbeat, and runs the jobs the server says are due. For each Custom View
/// of a job the server builds the export and the runner saves it to the job's folder.
/// The licence: automation comes with the IntuiMetra Central licence (M41). It must be valid,
/// but the runner takes no seat. The server checks it and hands out no jobs while it isn't;
/// each poll answer says how it stands, and the runner shows and logs it.
/// </summary>
public sealed class RunnerContext : ApplicationContext
{
    private static readonly TimeSpan PollEvery = TimeSpan.FromSeconds(30);

    private readonly RunnerApi _api;
    private readonly string _pc = Environment.MachineName.ToUpperInvariant();
    private readonly string _user = Environment.UserDomainName + "\\" + Environment.UserName;
    private readonly string _version = typeof(RunnerContext).Assembly.GetName().Version?.ToString(3) ?? "?";
    private readonly NotifyIcon _tray;
    private readonly ToolStripMenuItem _status = new("Starting…") { Enabled = false };
    private readonly ToolStripMenuItem _next = new("Next jobs");
    private readonly ToolStripMenuItem _recent = new("Last results");
    private readonly ToolStripMenuItem _runNow = new("Run now");
    private readonly ToolStripMenuItem _pause = new("Pause") { CheckOnClick = true };
    private readonly CancellationTokenSource _stop = new();
    private readonly SynchronizationContext _ui;
    private bool _starting = true;
    private long? _runningJob;
    private string? _licence;
    private PollResult? _last;

    public RunnerContext(RunnerApi api)
    {
        _api = api;
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        var menu = new ContextMenuStrip();
        menu.Items.AddRange([
            new ToolStripMenuItem("IntuiMetra automation runner") { Enabled = false, Font = new Font(SystemFonts.MenuFont!, FontStyle.Bold) },
            _status, new ToolStripSeparator(), _next, _recent, _runNow, _pause, new ToolStripSeparator(),
            new ToolStripMenuItem("Open the log", null, (_, _) => Open(Log.File_)),
            new ToolStripMenuItem("Open the output folder", null, (_, _) => Open(DefaultFolder)),
            new ToolStripSeparator(),
            new ToolStripMenuItem("Exit", null, (_, _) => ExitThread()),
        ]);
        _pause.CheckedChanged += (_, _) => { Log.Write(_pause.Checked ? "Paused" : "Resumed"); _ = PollAsync(); };
        foreach (var m in new[] { _next, _recent, _runNow }) m.DropDownItems.Add(new ToolStripMenuItem("(none)") { Enabled = false });
        _tray = new NotifyIcon { Icon = LoadIcon(), Text = "IntuiMetra automation: starting", ContextMenuStrip = menu, Visible = true };
        Log.Write($"Start: runner {_version} on {_pc} as {_user}, server {api.Server}");
        _ = LoopAsync();
    }

    /// <summary>Where a job's files go when it names no folder.</summary>
    public static string DefaultFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "IntuiMetra Automation");

    private static Icon LoadIcon()
    {
        using var s = typeof(RunnerContext).Assembly.GetManifestResourceStream("IntuiMetra.Automation.intuimetra.ico");
        return s is null ? SystemIcons.Application : new Icon(s, SystemInformation.SmallIconSize);
    }

    private async Task LoopAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            await PollAsync();
            try { await Task.Delay(PollEvery, _stop.Token); } catch (OperationCanceledException) { break; }
        }
    }

    /// <summary>Logs the Central licence when its state changes (from the poll answer).</summary>
    private void NoteLicence(RunnerLicence? l)
    {
        var now = l is null ? "Unknown" : l.Allowed ? l.State : $"{l.State} (not allowed)";
        if (now == _licence) return;
        _licence = now;
        Log.Write(l is null ? "Licence: the server didn't say"
            : $"Licence: IntuiMetra Central {l.State}{(l.LicenceId is null ? "" : " " + l.LicenceId)}, {(l.Allowed ? "jobs run" : "no jobs run")} ({l.Message}; {l.Mode} mode). No seat taken.");
    }

    private async Task PollAsync()
    {
        try
        {
            var result = await _api.PollAsync(_pc, new { user = _user, version = _version, paused = _pause.Checked, runningJobId = _runningJob, licenceStatus = _licence, starting = _starting }, _stop.Token);
            if (_starting) Log.Write("Registered with the server");
            _starting = false;
            _last = result;
            NoteLicence(result.Licence);
            _ui.Post(_ => ShowState(null), null);
            if (_runningJob is null && !_pause.Checked)
                foreach (var due in result.Due)
                    await RunAsync(due.JobId, due.Occurrence, due.Name);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Log.Write($"Poll failed: {ex.Message}");
            _ui.Post(_ => ShowState("Can't reach IntuiMetra Server: " + ex.Message), null);
        }
    }

    /// <summary>Runs one job: claims it (so it runs once), exports each view, saves the files, reports.</summary>
    private async Task RunAsync(long jobId, DateTime? occurrence, string name)
    {
        Claim? claim;
        try { claim = await _api.StartAsync(jobId, occurrence, _pc, _user); }
        catch (Exception ex) { Log.Write($"{name}: couldn't start: {ex.Message}"); return; }
        if (claim is null) { Log.Write($"{name} {occurrence:yyyy-MM-dd HH:mm}: already run, skipped"); return; }

        var job = claim.Job;
        _runningJob = job.Id;
        _ui.Post(_ => ShowState(null), null);
        Log.Write($"{job.Name}: run {claim.RunId} started ({(occurrence is null ? "run now" : $"scheduled {occurrence:yyyy-MM-dd HH:mm}")})");
        var files = new List<string>();
        try
        {
            var folder = string.IsNullOrWhiteSpace(job.OutputFolder) ? Path.Combine(DefaultFolder, Safe(job.Name)) : Environment.ExpandEnvironmentVariables(job.OutputFolder);
            Directory.CreateDirectory(folder);
            var stamp = (occurrence ?? DateTime.Now).ToString("yyyy-MM-dd HHmm");
            foreach (var code in job.Views)
            {
                var bytes = await _api.ExportAsync(code, job.Format, job.Id);
                var path = Path.Combine(folder, $"{Safe(code)} {stamp}.{job.Format}");
                await File.WriteAllBytesAsync(path, bytes);
                files.Add(path);
                Log.Write($"{job.Name}: {code} saved to {path} ({bytes.Length:N0} bytes)");
            }
            await _api.FinishAsync(claim.RunId, true, $"{files.Count} file(s) saved in {folder}", [.. files]);
            Log.Write($"{job.Name}: run {claim.RunId} succeeded");
        }
        catch (Exception ex)
        {
            Log.Write($"{job.Name}: run {claim.RunId} failed: {ex.Message}");
            try { await _api.FinishAsync(claim.RunId, false, ex.Message, [.. files]); } catch (Exception ex2) { Log.Write($"Couldn't report the failure: {ex2.Message}"); }
            _ui.Post(_ => _tray.ShowBalloonTip(8000, "IntuiMetra automation", $"{job.Name} failed: {ex.Message}", ToolTipIcon.Warning), null);
        }
        finally
        {
            _runningJob = null;
            _ui.Post(_ => ShowState(null), null);
        }
    }

    private static string Safe(string name) => string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

    private void ShowState(string? problem)
    {
        var running = _runningJob is { } id ? _last?.Jobs.FirstOrDefault(j => j.Id == id)?.Name : null;
        var unlicensed = _last?.Licence is { Allowed: false } l ? $"Not licensed: {l.Message}" : null;
        var state = problem ?? unlicensed ?? (running is not null ? $"Running {running}" : _pause.Checked ? "Paused" : $"Online · polled {DateTime.Now:HH:mm:ss}");
        _status.Text = state;
        var tip = "IntuiMetra automation: " + state;
        _tray.Text = tip.Length > 127 ? tip[..127] : tip;
        if (_last is null) return;

        Fill(_next, _last.Jobs.Where(j => j.Next is not null).Take(10)
            .Select(j => new ToolStripMenuItem($"{j.Next:ddd d MMM HH:mm}  {j.Name}") { Enabled = false }));
        Fill(_recent, _last.Recent.Select(r => new ToolStripMenuItem(
            $"{(r.Status == "success" ? "✓" : r.Status == "running" ? "…" : "✗")}  {r.StartedLocal ?? r.OccurrenceLocal:d MMM HH:mm}  {r.JobName}{(r.Status == "success" ? "" : " — " + r.Status)}",
            null, (_, _) => { if (r.Files is { Length: > 0 } f) Open(Path.GetDirectoryName(f[0])!); })
            { ToolTipText = r.Message }));
        Fill(_runNow, _last.Jobs.Select(j => new ToolStripMenuItem(j.Name, null, async (_, _) =>
        {
            if (_runningJob is not null) { _tray.ShowBalloonTip(4000, "IntuiMetra automation", "A job is already running.", ToolTipIcon.Info); return; }
            await RunAsync(j.Id, null, j.Name);
            await PollAsync();   // show the result in Last results
        })));
    }

    private static void Fill(ToolStripMenuItem menu, IEnumerable<ToolStripMenuItem> items)
    {
        menu.DropDownItems.Clear();
        menu.DropDownItems.AddRange(items.ToArray<ToolStripItem>());
        if (menu.DropDownItems.Count == 0) menu.DropDownItems.Add(new ToolStripMenuItem("(none)") { Enabled = false });
    }

    private static void Open(string path)
    {
        try
        {
            if (!File.Exists(path)) Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) { Log.Write($"Couldn't open {path}: {ex.Message}"); }
    }

    protected override void ExitThreadCore()
    {
        Log.Write("Exit");
        _stop.Cancel();
        _tray.Visible = false;
        _tray.Dispose();
        base.ExitThreadCore();
    }
}
