using System.Globalization;
using System.Text.RegularExpressions;
using IntuiMetra.Server.Auth;
using IntuiMetra.Server.Explore;
using IntuiMetra.Server.Hosting;
using IntuiMetra.Server.Licensing;
using IntuiMetra.Server.Scope;
using IntuiMetra.Server.Storage;

namespace IntuiMetra.Server.Automation;

/// <summary>
/// Runs tasks on the server, one at a time (M62, §5.2): look for rows, make every file in a folder of the run's
/// own, then do the steps in order, then keep the files in the archive, or in its Failed folder. If a file can't
/// be made no step runs. Trying again uses the same files and does only the steps that haven't worked. A run holds
/// the data its user may see (M50). A step only a signed-in Windows user can do, such as printing, parks the run until
/// the tray app has done it (M66), and other runs go on meanwhile.
/// </summary>
public sealed partial class TaskRunner(RunStore store, SentRows memory, CustomViewStore views, DestinationStore places, Sending sending, PrinterStore printers, ExploreService explore, ScopeService scope, UserStore users,
    Captions captions, ServerSettings settings, LicenceService licences, IConfiguration config, ILogger<TaskRunner> log) : BackgroundService
{
    private readonly SemaphoreSlim _ask = new(0);
    private static readonly TimeSpan[] Waits = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(8)];
    private TimeSpan TrayWait => TimeSpan.FromMinutes(config.GetValue("IntuiMetra:PrintWaitMinutes", 60.0));
    private TimeSpan TraySilent => TimeSpan.FromMinutes(config.GetValue("IntuiMetra:PrintSilentMinutes", 5.0));
    private string Home => config["IntuiMetra:AutomationFolder"] ?? LocalFiles.Folder + @"\Automation";
    public string UsualArchive => Path.Combine(Home, "Archive");

    // ---- asking ----

    public long Ask(CustomViewInfo view, int taskId, AppUser user)
    {
        if (!licences.Allowed(Product.Central)) throw new InvalidOperationException("Tasks run with a valid IntuiMetra Central licence.");
        var task = TaskList.Read(views.Settings(view.Code)).FirstOrDefault(t => t.Id == taskId) ?? throw new KeyNotFoundException("That task has been deleted.");
        if (Cant(view, task, user) is { } bad) throw new InvalidOperationException(bad);
        var id = store.Queue(view.Code, view.Name, task, "manual", user.Id, user.DisplayName) ?? throw new InvalidOperationException("This task is already running.");
        _ask.Release();
        return id;
    }

    /// <summary>With the files still there, the rest of its steps. Without them they are made again, holding what
    /// the person asking may see, not whoever asked first; and only if no step has been done, or it would be done twice.</summary>
    public void Retry(long id, AppUser user)
    {
        if (!licences.Allowed(Product.Central)) throw new InvalidOperationException("Tasks run with a valid IntuiMetra Central licence.");
        var run = store.Get(id) ?? throw new KeyNotFoundException("That run is no longer in the log.");
        var ready = Ready(run);
        if (!ready && Begun(run)) throw new InvalidOperationException("This run's files are no longer kept, and some of its steps were done. Use Run now to do the whole task again.");
        if (!store.Retry(run, ready ? null : user.Id, user.DisplayName)) throw new InvalidOperationException("Only a task's latest run can be tried again, and only if it failed.");
        log.LogInformation("Automation: {User} is trying run {Run} again", user.Login, id);
        _ask.Release();
    }

    /// <summary>Something has already gone out, so making the files again could send it twice.</summary>
    private static bool Begun(TaskRun run) => run.Steps.Any(s => s.Status == "done" || s.Sent is { Count: > 0 });

    /// <summary>How many files the task makes: a CSV file's details each have their own.</summary>
    private static int Expected(TaskItem task) => task.Outputs!.Sum(o => o.Files("").Count());

    private static bool Ready(TaskRun run) => run.KeptIn is not null && run.Files.Count == Expected(run.Definition) && run.Files.All(f => File.Exists(Path.Combine(run.KeptIn, f.Name)));

    /// <summary>Something is waiting: the schedule has asked.</summary>
    public void Wake() => _ask.Release();

    /// <summary>Why a task can't run as it is for this user, or null.</summary>
    public string? Cant(CustomViewInfo view, TaskItem task, AppUser? user) => Cant(view, task, user, view.IsExplore ? views.LoadExplore(view.Code) : null);
    private string? Cant(CustomViewInfo view, TaskItem task, AppUser? user, ExploreContent? set) =>
        TaskList.Problem(task, view.IsExplore, view.IsExplore ? [] : TaskList.Elements(views.Load(view.Code)), places.Known(), set?.Layouts, set?.DetailList) ?? NotReady(task, user);

    /// <summary>Why a task that is set up properly can't run here, for this user, yet.</summary>
    public string? NotReady(TaskItem task, AppUser? user) => sending.NotReady(task) ?? (user is null ? null : printers.NotReady(task, new(user.Id, user.DisplayName)));

    public void SaveArchive(string? folder, int keepDays)
    {
        folder = folder?.Trim() is { Length: > 0 } f ? f : null;
        if (keepDays is < 1 or > 3650) throw new InvalidOperationException("Keep files for 1 to 3650 days.");
        if (folder is not null)
        {
            if (!Path.IsPathFullyQualified(folder)) throw new InvalidOperationException(@"Give the archive folder's full path, such as D:\IntuiMetra archive or \\server\share\archive.");
            if (places.Folders().FirstOrDefault(x => Same(x.Path, folder)) is { } used) throw new InvalidOperationException($"That's the folder \u201C{used.Name}\u201D, which tasks copy to. Give the archive one of its own.");
            Writable(folder);
        }
        store.SaveArchive(folder, keepDays);
    }

    private static bool Same(string a, string b) => string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    private static void Writable(string folder)
    {
        if (!Directory.Exists(folder)) throw new InvalidOperationException(LocalFiles.CantOpen(folder));
        var probe = Path.Combine(folder, $"~{Guid.NewGuid():N}.im-part");
        try { File.WriteAllText(probe, ""); File.Delete(probe); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { throw new InvalidOperationException(LocalFiles.CantWrite(folder)); }
    }

    // ---- the worker ----

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        await Task.Yield();
        var started = false;
        var cleaned = DateTime.MinValue;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                if (!started)
                {
                    ClearTests(all: true);
                    foreach (var run in store.Interrupted())
                    {
                        for (var i = 0; i < run.Steps.Count; i++)
                            if (run.Steps[i].Status == "running") run.Steps[i] = run.Steps[i] with { Status = "failed", Message = "The server stopped, or lost the database, during this step, so it may have been done." };
                        store.Progress(run);
                        store.Event("alert", "TASK_FAILED", $"{run.ViewName}, {run.TaskName}: the server stopped, or lost the database, during this run.", run);
                    }
                    started = true;
                }
                // Just started: a run that is waiting mustn't fail because the licence hasn't been looked at yet.
                while (licences.Unknown(Product.Central)) await Task.Delay(TimeSpan.FromSeconds(1), stop);
                GiveUp();
                ClearTests(all: false);
                while (!stop.IsCancellationRequested && store.Next() is { } run) await Run(run, stop);
                if (DateTime.Now - cleaned > TimeSpan.FromHours(6)) { Clean(); cleaned = DateTime.Now; }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                started = false;   // the run it was doing, if any, is marked failed next time round
                log.LogError(ex, "Automation: the task runner couldn't work; it tries again in a minute");
            }
            try { await _ask.WaitAsync(TimeSpan.FromMinutes(1), stop); }
            catch (OperationCanceledException) { return; }
        }
    }

    private async Task Run(TaskRun run, CancellationToken stop)
    {
        var what = $"{run.ViewName}, {run.TaskName}";
        var status = "failed";
        var sent = false;
        string message;
        try
        {
            // Back from the tray app: some of it is done, so it is finished as it was begun, whatever has changed since.
            if (run.WaitUntilLocal is null && Start(run) is var view && !Ready(run))
            {
                if (Begun(run)) throw new InvalidOperationException("Its files are no longer kept, and some of its steps were done. Use Run now to do the whole task again.");
                run.Steps.Clear();
                run.Steps.AddRange(run.Definition.Steps!.Select(s => new StepState(s.Id!.Value, s.Kind!, s.To!)));
                if (!Make(run, view))
                {
                    var none = Nothing(run.Definition, run.SeenRows);
                    store.Finish(run, "nothing", none);
                    store.Event("info", "TASK_NOTHING", $"{what}: {none}", run);
                    Recovered(run, what);
                    return;
                }
            }
            if (!await Steps(run, what, stop)) return;   // parked: it comes back when the tray app has answered, or hasn't
            var failed = run.Steps.Where(s => s.Status == "failed").ToList();
            // Something went out, and nothing that was to stop the task failed (M67).
            sent = run.Definition.OnlyNew && run.Steps.Any(s => s.Status == "done") && failed.All(s => run.Definition.Steps!.First(d => d.Id == s.Id).OnFail == "continue");
            if (failed.Count > 0) throw new InvalidOperationException(string.Join(" ", failed.Select(s => $"{Named(s)}: {s.Message}")));
            status = "success";
            message = (run.Files.Count == 1 ? "1 file made; every step done." : $"{run.Files.Count} files made; every step done.") + (run.NewRows is { } n ? " " + NewOnes(n, run.SeenRows, run.Definition.When == "changedRows") : "");
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { throw; }   // recorded when the server starts again
        catch (Exception ex)
        {
            message = Plain(ex);
            if (ex is not (InvalidOperationException or ExploreService.Problem)) log.LogWarning(ex, "Automation: run {Run} of {Task} failed", run.Id, what);
        }
        Keep(run, status == "success", what);
        store.Finish(run, status, message, sent);
        if (status == "success")
        {
            store.Event("info", "TASK_DONE", $"{what}: {message} {string.Join(", ", run.Files.Select(f => f.Rows is { } n ? $"{f.Name} ({n:N0} rows)" : f.Name))}", run);
            Recovered(run, what);
        }
        else store.Event("alert", "TASK_FAILED", $"{what}: {message}", run);
    }

    private CustomViewInfo Start(TaskRun run)
    {
        if (!licences.Allowed(Product.Central)) throw new InvalidOperationException("The IntuiMetra Central licence isn't valid.");
        var view = views.Get(run.ViewCode) ?? throw new InvalidOperationException("The Custom View has been deleted.");
        return Cant(view, run.Definition, run.RunAsUserId is { } id ? users.Get(id) : null) is { } bad ? throw new InvalidOperationException(bad) : view;
    }

    private void Recovered(TaskRun run, string what)
    {
        if (store.Clear(run) > 0) store.Event("info", "TASK_RECOVERED", $"{what} works again.", run);
    }

    private static string Named(StepState s) => s.Kind switch { "folder" => $"Copy to {s.To}", "email" => $"Email {s.To}", "ftp" => $"FTP to {s.To}", "printer" => $"Print on {s.To}", _ => $"{s.Kind} {s.To}" };

    private static string Plain(Exception ex) => ex switch
    {
        ExploreService.Problem { Detail: { Length: > 0 } d } => $"{ex.Message} {d}",
        Npgsql.NpgsqlException and not Npgsql.PostgresException => "The database couldn't be reached.",
        _ => ex.Message,
    };

    // ---- the files ----

    /// <summary>Makes every file; false when the task sends only when there are rows, and there are none.</summary>
    private bool Make(TaskRun run, CustomViewInfo view)
    {
        var task = run.Definition;
        if (run.RunAsUserId is not { } id || users.Get(id) is not { Active: true }) throw new InvalidOperationException("The user it runs as has been removed or made inactive.");
        LocalFiles.PrivateFolder(Home);
        var work = Path.Combine(Home, "Work", run.Id.ToString(CultureInfo.InvariantCulture));
        if (Directory.Exists(work)) Directory.Delete(work, true);
        Directory.CreateDirectory(work);
        run.KeptIn = work;
        run.Files.Clear();
        store.Progress(run);

        if (MakeFiles(task, view, id, work, run.Files, (rows, changed, forget) => memory.Look(run, rows, changed, forget), test: false)) return true;
        Directory.Delete(work, true);
        run.KeptIn = null;
        run.Steps.Clear();
        return false;
    }

    private static string NewOnes(int n, int? seen, bool orChanged) =>
        orChanged ? n == 1 ? $"1 row out of {seen:N0} was new or changed." : $"{n:N0} rows out of {seen:N0} were new or changed."
            : n == 1 ? $"1 row out of {seen:N0} was new." : $"{n:N0} rows out of {seen:N0} were new.";

    private static string Nothing(TaskItem task, int? seen, bool test = false) => (seen, Changed: task.When == "changedRows") switch
    {
        (1, false) => "No new rows: the one there has been sent before.",
        (1, true) => "No new or changed rows: the one there has been sent before.",
        ( > 1 and var there, false) => $"No new rows: the {there:N0} there have been sent before.",
        ( > 1 and var there, true) => $"No new or changed rows: the {there:N0} there have been sent before.",
        _ => test ? "There were no rows." : "There were no rows, so nothing was sent.",
    };

    /// <summary>The files themselves, holding what this user may see. False when there is nothing to send: a run stops
    /// there, and a test makes them all the same, with every row, to be looked at.</summary>
    /// <param name="look">Which rows are new: the rows, whether changed ones count, and whether rows that have gone are forgotten.</param>
    private bool MakeFiles(TaskItem task, CustomViewInfo view, string userId, string work, List<RunFile> files, Func<IReadOnlyList<SeenRow>, bool, bool, bool[]> look, bool test)
    {
        void Made(string name, TaskOutput o, int? rows) => files.Add(new RunFile(name, o.Format!, new FileInfo(Path.Combine(work, name)).Length, rows));
        var any = true;
        var now = DateTime.Now;
        var named = task.Outputs!.Select(o => o.Files(FileName(o, view.Name, now)).ToList()).ToList();   // the first of each holds the main rows
        var names = named.Select(f => f[0].Name).ToList();
        if (named.SelectMany(f => f.Select(x => x.Name)).GroupBy(n => n, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } twice)
            throw new InvalidOperationException($"Two files would be called \u201C{twice.Key}\u201D: give each its own name.");

        using var _ = scope.WorkFor(userId);
        if (view.IsExplore)
        {
            var saved = views.LoadExplore(view.Code) ?? throw new InvalidOperationException("The Data Set has been deleted.");
            var layout = TaskList.Layout(task, saved.Layouts) ?? throw new InvalidOperationException($"The Data Set has no layout called \u201C{task.LayoutName}\u201D any more. Edit the task and choose another.");
            using var at = explore.Begin();
            var shaped = DetailRows.Rows(explore, at, saved, layout.Layout);
            if (task.When == "rows" && shaped.Count == 0) { if (!test) return false; any = false; }
            if (task.OnlyNew)
            {
                var changed = task.When == "changedRows";
                // A real row's own id never comes back as another row; a store and an item in trouble again is news again.
                var isNew = look(shaped.Keys(task.Keys!, changed), changed, task.Keys is not ["row_id" or "id" or "document_id"]);
                if (!isNew.Contains(true)) { if (!test) return false; any = false; }
                else if (!task.AllRows) shaped = shaped.Only(shaped.Rows.Where((_, i) => isNew[i]).ToList());
            }
            DetailRows.Read(explore, at, shaped, saved.DetailList, task.Outputs!, layout.Layout);   // only of the rows that go
            for (var i = 0; i < names.Count; i++)
            {
                foreach (var part in shaped.Files(task.Outputs![i], view.Name))
                {
                    var name = named[i].First(f => f.Detail == part.Detail).Name;
                    using (var file = File.Create(Path.Combine(work, name))) part.Write(file);
                    Made(name, task.Outputs[i], part.Rows);
                }
            }
            return any;
        }
        var design = views.Load(view.Code) ?? throw new InvalidOperationException("The view has no saved design.");
        ViewSettings.Take(design);
        var elements = TaskList.Elements(design);
        using var make = new DashboardFiles(design, view.Name, settings, scope, captions.All());
        TaskElement? Element(TaskOutput o) => o.Source == "element" ? TaskList.Find(o, elements) ?? throw new InvalidOperationException($"\u201C{o.Caption}\u201D is no longer in the dashboard.") : null;
        if (task.When == "rows" && make.Rows(Element(task.Outputs![task.TestIndex!.Value])!) == 0) { if (!test) return false; any = false; }
        // Before the files are made: a row that arrives in between is sent twice, not missed.
        if (task.OnlyNew)
        {
            if (!look(make.Keys(Element(task.Outputs![task.TestIndex!.Value])!), false, true).Contains(true)) { if (!test) return false; any = false; }
        }
        for (var i = 0; i < names.Count; i++)
        {
            var element = Element(task.Outputs![i]);
            File.WriteAllBytes(Path.Combine(work, names[i]), make.Make(task.Outputs[i].Format!, element));
            Made(names[i], task.Outputs[i], element is { Type: "Grid" } ? make.Rows(element) : null);
        }
        return any;
    }

    private static string FileName(TaskOutput o, string view, DateTime now)
    {
        var name = o.FileName!.Trim().Replace("{date}", now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Replace("{time}", now.ToString("HHmm", CultureInfo.InvariantCulture)).Replace("{view}", Safe(view));
        // Windows keeps a few names for itself (CON, NUL, COM1…), whatever comes after a dot.
        if (Regex.IsMatch(name, @"^(con|prn|aux|nul|com\d|lpt\d)(\.|$)", RegexOptions.IgnoreCase)) name = "_" + name;
        return name;
    }

    private static string Safe(string s) => string.Concat(s.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? ' ' : c)).Trim();

    // ---- the steps ----

    /// <summary>Does the steps still waiting, in order. False when the run has been parked for the tray app.</summary>
    private async Task<bool> Steps(TaskRun run, string what, CancellationToken stop)
    {
        for (var i = 0; i < run.Steps.Count; i++)
        {
            var state = run.Steps[i];
            if (state.Status == "done") continue;
            var step = run.Definition.Steps!.First(s => s.Id == state.Id);
            // Failed before the run was parked, or in the tray app: it isn't tried again by itself.
            if (state.Status == "failed") { if (step.OnFail == "continue") continue; Skip(run, i); return true; }
            if (step.Kind == "printer")
            {
                var until = DateTime.Now + TrayWait;
                run.Steps[i] = state with { Status = "parked", At = DateTime.Now, Message = $"Waiting until {until:HH:mm} for IntuiMetra's automation app, the icon beside the clock on the server's PC." };
                store.Park(run, until);
                return false;
            }
            void Set(string status, string? message) { run.Steps[i] = run.Steps[i] with { Status = status, Message = message, At = DateTime.Now }; store.Progress(run); }
            void Sent(string file) { run.Steps[i] = run.Steps[i] with { Sent = [.. run.Steps[i].Sent ?? [], file] }; store.Progress(run); }
            void Fail(string message)
            {
                if (run.Steps[i].Sent is { Count: > 0 } sent) message = $"{message.TrimEnd('.')}. Already there, and not sent again: {string.Join(", ", sent)}.";
                Set("failed", message);
                StepFailed(run, state, message);
            }
            Set("running", null);
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    // What arrived somewhere else, before the site or folder was changed, hasn't arrived here.
                    if (sending.Place(step) is var place && run.Steps[i].SentTo != place) run.Steps[i] = run.Steps[i] with { Sent = null, SentTo = place };
                    var had = run.Steps[i].Sent ?? [];
                    var done = step.Kind switch
                    {
                        "email" => await sending.Email(run, step, stop),
                        "ftp" => await sending.Ftp(run, step, had, Sent, stop),
                        "folder" => CopyToFolder(run, step, had, Sent),
                        _ => throw new InvalidOperationException("This version of IntuiMetra can't do that step."),
                    };
                    Set("done", done);
                    if (attempt > 0) store.Event("warning", "STEP_RETRIED", $"{what}: {Named(state)} worked at attempt {attempt + 1}.", run, state.Id);
                    break;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or SendProblem)
                {
                    if (ex is IOException or UnauthorizedAccessException or SendProblem { Retry: true } && attempt < Waits.Length) { await Task.Delay(Waits[attempt], stop); continue; }
                    Fail(ex.Message);
                    break;
                }
                // Anything else a mail or FTP server can cause: this step failed, not the whole runner.
                catch (Exception ex) when (ex is not (Npgsql.NpgsqlException or OperationCanceledException))
                {
                    log.LogWarning(ex, "Automation: step {Step} of run {Run} failed", state.Id, run.Id);
                    Fail(ex.Message);
                    break;
                }
            }
            if (run.Steps[i].Status != "failed" || step.OnFail == "continue") continue;
            Skip(run, i);
            return true;
        }
        return true;
    }

    private void Skip(TaskRun run, int failed)
    {
        for (var j = failed + 1; j < run.Steps.Count; j++) if (run.Steps[j].Status != "done") run.Steps[j] = run.Steps[j] with { Status = "skipped", Message = "An earlier step failed." };
        store.Progress(run);
    }

    private void StepFailed(TaskRun run, StepState step, string message) =>
        store.Event("warning", "STEP_FAILED", $"{run.ViewName}, {run.TaskName}: {Named(step)} failed: {message}", run, step.Id);

    // ---- the tray app's steps (M66) ----

    /// <summary>What the tray app says about the step it took. False when that step is no longer its to do.</summary>
    public bool Report(long id, string token, WorkApi.Progress p)
    {
        string? failed = null;
        StepState? step = null;
        var run = token.Length == 0 ? null : store.Unpark(id, token, r =>
        {
            var i = r.Steps.FindIndex(s => s.Status == "parked");
            var s = r.Steps[i];
            if (p.File is { } file && r.Files.Any(f => f.Name == file) && s.Sent?.Contains(file) != true) s = s with { Sent = [.. s.Sent ?? [], file], SentTo = p.Printer };
            if (p.Failed is { } why) s = Lost(s, failed = Told(s, why));
            else if (p.Done) s = s with { Status = "done", At = DateTime.Now, Message = s.Sent?.Count == 1 ? $"1 file sent to {p.Printer ?? s.SentTo}" : $"{s.Sent?.Count ?? 0} files sent to {p.Printer ?? s.SentTo}" };
            else if (p.File is null) s = s with { Message = "The automation app on the server's PC is printing it." };
            r.Steps[i] = step = s;
            return s.Status != "parked";
        });
        if (run is null) return false;
        if (failed is not null) StepFailed(run, step!, failed);
        if (step!.Status != "parked") _ask.Release();
        return true;
    }

    private static string Told(StepState s, string why) =>
        s.Sent is { Count: > 0 } sent ? $"{why.TrimEnd('.')}. Already printed, and not printed again: {string.Join(", ", sent)}." : why;
    private static StepState Lost(StepState s, string message) => s with { Status = "failed", At = DateTime.Now, Message = message };

    /// <summary>Nobody took it in time, or whoever did has gone quiet. It isn't printed again by itself: it may be on paper.</summary>
    private void GiveUp()
    {
        foreach (var late in store.Overdue(TraySilent))
        {
            string? failed = null;
            StepState? step = null;
            var taken = late.ClaimToken is not null;
            var run = store.Unpark(late.Id, late.ClaimToken, r =>
            {
                var i = r.Steps.FindIndex(s => s.Status == "parked");
                failed = Told(r.Steps[i], taken
                    ? "The automation app on the server's PC stopped answering while it was printing, so it may have been printed."
                    : $"IntuiMetra's automation app didn't print it in time: it has to be running, on the server's PC, with someone signed in to Windows. It waited {Length(TrayWait)}.");
                r.Steps[i] = step = Lost(r.Steps[i], failed);
                return true;
            });
            if (run is not null) StepFailed(run, step!, failed!);
        }
    }

    private static string Length(TimeSpan t) => t == TimeSpan.FromHours(1) ? "an hour" : $"{t.TotalMinutes:0.#} minutes";

    /// <summary>Every file is written beside its place under another name first, then renamed, so nothing watching
    /// the folder picks up half a file. One of the same name is replaced.</summary>
    private string CopyToFolder(TaskRun run, TaskStep step, List<string> had, Action<string> sent)
    {
        var folder = places.Folders().FirstOrDefault(f => string.Equals(f.Name, step.To, StringComparison.OrdinalIgnoreCase))?.Path ?? throw new InvalidOperationException("This site has no folder of that name.");
        if (!Directory.Exists(folder)) throw new IOException(LocalFiles.CantOpen(folder));
        var files = run.Files.Where(f => TaskList.Takes("folder", f.Format)).ToList();
        var parts = new List<(string Part, string Name)>();
        try
        {
            foreach (var f in files.Where(f => !had.Contains(f.Name)))
            {
                var part = Path.Combine(folder, $"~{Guid.NewGuid():N}.im-part");
                parts.Add((part, f.Name));
                try { File.Copy(Path.Combine(run.KeptIn!, f.Name), part); }
                catch (UnauthorizedAccessException) { throw new IOException(LocalFiles.CantWrite(folder)); }
            }
            foreach (var (part, name) in parts)
            {
                try { File.Move(part, Path.Combine(folder, name), true); }
                catch (UnauthorizedAccessException) { throw new IOException($"{name} in {folder} can't be replaced: it's open in another program, or read-only."); }
                sent(name);
            }
        }
        finally { foreach (var (part, _) in parts) try { File.Delete(part); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log.LogWarning("Automation: couldn't remove {File}: {Error}", part, ex.Message); } }
        return files.Count == 1 ? $"1 file copied to {folder}" : $"{files.Count} files copied to {folder}";
    }

    // ---- keeping the files ----

    /// <summary>To the archive, or its Failed folder. If that can't be done they stay where they are: what the
    /// task did still stands, so it isn't a failure and nobody sends it twice.</summary>
    private void Keep(TaskRun run, bool worked, string what)
    {
        if (run.KeptIn is not { } from) return;
        try
        {
            if (run.Files.Count == 0 || !worked && run.Files.Count < Expected(run.Definition))
            {
                if (Path.GetFullPath(from).StartsWith(Path.GetFullPath(Path.Combine(Home, "Work")) + @"\", StringComparison.OrdinalIgnoreCase) && Directory.Exists(from)) Directory.Delete(from, true);   // half made
                run.KeptIn = null;
                run.Files.Clear();
                return;
            }
            var (set, _) = store.Archive();
            if (set is null) LocalFiles.PrivateFolder(Home);
            else if (!Directory.Exists(set)) throw new IOException($"The archive folder {set} can't be opened.");
            var root = set ?? UsualArchive;
            if (!worked) root = Path.Combine(root, "Failed");
            var name = Safe(run.TaskName);
            var to = Path.Combine(root, $"{run.QueuedLocal:yyyy-MM-dd HHmm} {(name.Length > 60 ? name[..60].Trim() : name)} ({run.Id})");
            if (Same(from, to)) return;
            Directory.CreateDirectory(to);
            foreach (var f in run.Files) File.Copy(Path.Combine(from, f.Name), Path.Combine(to, f.Name), true);   // copied, so they take the archive's permissions
            run.KeptIn = to;
            store.Progress(run);
            Remove(from, run.Files);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            store.Event("warning", "ARCHIVE_FAILED", $"{what}: its files couldn't be put in the archive, and are in {run.KeptIn}. {ex.Message}", run);
        }
    }

    /// <summary>Takes away the files a run made, and its folder if nothing else is in it.</summary>
    private static void Remove(string folder, IEnumerable<RunFile> files)
    {
        if (!Directory.Exists(folder)) return;
        foreach (var f in files) File.Delete(Path.Combine(folder, f.Name));
        if (!Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
    }

    private void Clean()
    {
        var (_, days) = store.Archive();
        foreach (var run in store.Expired(days))
        {
            try
            {
                // An archive that can't be reached now isn't an archive that has gone.
                if (Path.GetPathRoot(run.KeptIn) is { } drive && !Directory.Exists(drive)) continue;
                Remove(run.KeptIn!, run.Files);
                store.NoFiles(run.Id);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log.LogWarning("Automation: couldn't clear {Folder}: {Error}", run.KeptIn, ex.Message); }
        }
        store.Trim();
    }
}
