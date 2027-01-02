using System.Collections.Concurrent;
using IntuiMetra.Server.Auth;
using IntuiMetra.Server.Hosting;
using IntuiMetra.Server.Storage;

namespace IntuiMetra.Server.Automation;

/// <summary>What a test made. Nothing: a real run would have stopped there, with nothing to send; the files were made all the same.</summary>
public sealed record TaskTest(string Id, List<RunFile> Files, string? Nothing, int? NewRows, int? SeenRows, List<TestStep> Steps, string? NotYet);

/// <summary>What a real run would do next, and with which of the files.</summary>
public sealed record TestStep(string Kind, string To, List<string> Files);

/// <summary>
/// Testing a task (M74, §5.2): its files are made as a real run makes them, for whoever asked to look at. No step is
/// done, and nothing is recorded: not a run, an event or an alert, nor which rows have been sent. The files go after an hour.
/// </summary>
public sealed partial class TaskRunner
{
    private static readonly TimeSpan TestsKept = TimeSpan.FromHours(1);
    private sealed record KeptTest(string UserId, string Folder, List<RunFile> Files, DateTime Until);
    private readonly ConcurrentDictionary<string, KeptTest> _tests = new();
    private readonly SemaphoreSlim _testing = new(1);
    private string TestHome => Path.Combine(Home, "Test");

    public TaskTest Test(CustomViewInfo view, int taskId, AppUser user)
    {
        var task = TaskList.Read(views.Settings(view.Code)).FirstOrDefault(t => t.Id == taskId) ?? throw new KeyNotFoundException("That task has been deleted.");
        // A printer not chosen yet, or no mail server, is no reason not to look at the files.
        var set = view.IsExplore ? views.LoadExplore(view.Code) : null;
        if (TaskList.Problem(task, view.IsExplore, view.IsExplore ? [] : TaskList.Elements(views.Load(view.Code)), places.Known(), set?.Layouts, set?.DetailList) is { } bad) throw new InvalidOperationException(bad);
        if (!_testing.Wait(0)) throw new InvalidOperationException("Another test is being made. Try again when it has finished.");
        var id = Guid.NewGuid().ToString("N");
        var work = Path.Combine(TestHome, id);
        var kept = false;
        try
        {
            LocalFiles.PrivateFolder(Home);
            Directory.CreateDirectory(work);
            var files = new List<RunFile>();
            (int New, int Seen)? found = null;
            var any = MakeFiles(task, view, user.Id, work, files, (rows, changed, _) =>
            {
                var isNew = memory.Peek(view.Code, taskId, rows, changed);
                found = (isNew.Count(x => x), rows.Count);
                return isNew;
            }, test: true);
            _tests[id] = new(user.Id, work, files, DateTime.Now + TestsKept);
            kept = true;
            log.LogInformation("Automation: {User} tested {View}, {Task}", user.Login, view.Name, task.Name);
            return new(id, files, any ? null : Nothing(task, found?.Seen, test: true), found?.New, found?.Seen,
                task.Steps!.Select(s => new TestStep(s.Kind!, s.To!, files.Where(f => TaskList.Takes(s.Kind, f.Format)).Select(f => f.Name).ToList())).ToList(), NotReady(task, user));
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            if (ex is not Explore.ExploreService.Problem) log.LogWarning(ex, "Automation: the test of {View}, {Task} failed", view.Name, task.Name);
            throw new InvalidOperationException(Plain(ex), ex);
        }
        finally
        {
            _testing.Release();
            if (!kept) RemoveTest(work);
        }
    }

    /// <summary>One of a test's files, for the person who made it.</summary>
    public (string Path, string Name) TestFile(string id, int at, AppUser user)
    {
        if (!_tests.TryGetValue(id, out var t) || t.UserId != user.Id || at < 0 || at >= t.Files.Count || Path.Combine(t.Folder, t.Files[at].Name) is var path && !File.Exists(path))
            throw new KeyNotFoundException("That test's files are no longer kept. Test the task again.");
        return (path, t.Files[at].Name);
    }

    /// <summary>Takes away tests that are an hour old, or, when the server starts, any it was stopped before clearing.</summary>
    private void ClearTests(bool all)
    {
        if (all)
        {
            if (Directory.Exists(TestHome)) foreach (var f in Directory.GetDirectories(TestHome)) if (!_tests.ContainsKey(Path.GetFileName(f)) && _testing.CurrentCount > 0) RemoveTest(f);
            return;
        }
        foreach (var (id, t) in _tests) if (t.Until < DateTime.Now && RemoveTest(t.Folder)) _tests.TryRemove(id, out _);
    }

    private bool RemoveTest(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, true); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log.LogWarning("Automation: couldn't clear {Folder}: {Error}", folder, ex.Message); return false; }
    }
}
