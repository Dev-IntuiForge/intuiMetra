using System.Text.Json;
using Npgsql;
using NpgsqlTypes;

namespace IntuiMetra.Server.Automation;

/// <summary>A step's result in a run. Status: waiting, running, parked (the tray app is to do it), done, failed or skipped. Sent: the files that have
/// already arrived at SentTo, so trying again doesn't send them there twice.</summary>
public sealed record StepState(int Id, string Kind, string To, string Status = "waiting", string? Message = null, DateTime? At = null, List<string>? Sent = null, string? SentTo = null);

/// <summary>A file a run made. Rows: null when it has no single set of rows.</summary>
public sealed record RunFile(string Name, string Format, long Bytes, int? Rows);

public sealed record TaskRun(long Id, string ViewCode, string ViewName, int TaskId, string TaskName, string Trigger, string? RunAsUserId, string? UserName,
    string Status, DateTime QueuedLocal, DateTime? StartedLocal, DateTime? FinishedLocal, string? Message, TaskItem Definition, List<StepState> Steps, List<RunFile> Files, string? KeptIn, DateTime? OccurrenceLocal,
    DateTime? WaitUntilLocal, string? ClaimToken)
{
    public string? KeptIn { get; set; } = KeptIn;
    /// <summary>A task that sends only new rows (M67): how many, of how many there.</summary>
    public int? NewRows { get; set; }
    public int? SeenRows { get; set; }
}

public sealed record LoggedEvent(long Id, DateTime AtLocal, string Level, string Code, string? Subject, string Message, long? RunId, int? StepId, string? UserName, DateTime? ClearedLocal);

/// <summary>An alert, or its all-clear, still to go to IFAgent.</summary>
public sealed record RelayItem(long Id, DateTime AtUtc, string Code, string? Subject, string Message, long? RunId, string? UserName, DateTime? ClearedLocal, bool Cleared);

/// <summary>Task runs and the event log (M62), in metra.task_run and metra.event_log. All times local.</summary>
public sealed class RunStore(ServerSettings settings, ILogger<RunStore> log)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string Columns = "id, view_code, view_name, task_id, task_name, trigger, run_as_user_id, user_name, status, queued_local, started_local, finished_local, message, definition, steps, files, kept_in, occurrence_local, wait_until_local, claim_token, new_rows, seen_rows";

    private NpgsqlConnection Open()
    {
        var c = new NpgsqlConnection(settings.MetadataConnection);
        c.Open();
        return c;
    }

    private NpgsqlCommand Command(NpgsqlConnection c, string sql, params (string Name, object? Value)[] values)
    {
        var cmd = new NpgsqlCommand(sql, c);
        foreach (var (name, value) in values) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return cmd;
    }

    private static NpgsqlCommand WithJson(NpgsqlCommand cmd, string name, object value)
    {
        cmd.Parameters.Add(new NpgsqlParameter(name, NpgsqlDbType.Jsonb) { Value = JsonSerializer.Serialize(value, Json) });
        return cmd;
    }

    private static T? N<T>(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? default : r.GetFieldValue<T>(i);

    private static List<TaskRun> Read(NpgsqlCommand cmd)
    {
        using var r = cmd.ExecuteReader();
        var list = new List<TaskRun>();
        while (r.Read())
            list.Add(new TaskRun(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetInt32(3), r.GetString(4), r.GetString(5), N<string>(r, 6), N<string>(r, 7), r.GetString(8),
                r.GetDateTime(9), N<DateTime?>(r, 10), N<DateTime?>(r, 11), N<string>(r, 12), JsonSerializer.Deserialize<TaskItem>(r.GetString(13), Json)!,
                JsonSerializer.Deserialize<List<StepState>>(r.GetString(14), Json)!, JsonSerializer.Deserialize<List<RunFile>>(r.GetString(15), Json)!, N<string>(r, 16), N<DateTime?>(r, 17), N<DateTime?>(r, 18), N<string>(r, 19)) { NewRows = N<int?>(r, 20), SeenRows = N<int?>(r, 21) });
        return list;
    }

    // ---- runs ----

    /// <summary>Asks for a run; null when the task is already waiting or running.</summary>
    public long? Queue(string viewCode, string viewName, TaskItem task, string trigger, string? runAs, string? user)
    {
        using var c = Open();
        using var cmd = WithJson(Command(c, """
            INSERT INTO metra.task_run (view_code, view_name, task_id, task_name, trigger, run_as_user_id, user_name, definition)
            VALUES (@v, @vn, @t, @tn, @tr, @ra, @u, @d) ON CONFLICT DO NOTHING RETURNING id
            """, ("v", viewCode), ("vn", viewName), ("t", task.Id), ("tn", task.Name), ("tr", trigger), ("ra", runAs), ("u", user)), "d", task);
        return cmd.ExecuteScalar() as long?;
    }

    /// <summary>The tasks a schedule has already run, or missed, for one of its times.</summary>
    public HashSet<int> Dealt(long schedule, DateTime occurrence)
    {
        using var c = Open();
        using var cmd = Command(c, "SELECT task_id FROM metra.task_run WHERE schedule_id = @s AND occurrence_local = @o", ("s", schedule), ("o", occurrence));
        using var r = cmd.ExecuteReader();
        var done = new HashSet<int>();
        while (r.Read()) done.Add(r.GetInt32(0));
        return done;
    }

    /// <summary>A planned run: waiting to start, or missed when there is a reason. False when the task is busy, or already dealt with.</summary>
    public TaskRun? Planned(TaskSchedule s, string viewName, TaskItem task, DateTime occurrence, string? missed)
    {
        using var c = Open();
        using var cmd = WithJson(Command(c, $"""
            INSERT INTO metra.task_run (view_code, view_name, task_id, task_name, trigger, run_as_user_id, user_name, definition, schedule_id, occurrence_local, status, message, finished_local)
            VALUES (@v, @vn, @t, @tn, 'schedule', @ra, @u, @d, @s, @o, @st, @m, CASE WHEN @st = 'missed' THEN localtimestamp(0) END) ON CONFLICT DO NOTHING RETURNING {Columns}
            """, ("v", s.ViewCode), ("vn", viewName), ("t", task.Id), ("tn", task.Name), ("ra", s.RunAsUserId), ("u", s.UserName), ("s", s.Id), ("o", occurrence), ("st", missed is null ? "queued" : "missed")), "d", task);
        cmd.Parameters.Add(new NpgsqlParameter("m", NpgsqlDbType.Text) { Value = (object?)missed ?? DBNull.Value });
        return Read(cmd).FirstOrDefault();
    }

    /// <summary>The next run waiting, now marked as running.</summary>
    public TaskRun? Next()
    {
        using var c = Open();
        using var cmd = Command(c, $"""
            UPDATE metra.task_run SET status = 'running', started_local = CASE WHEN wait_until_local IS NULL THEN localtimestamp(0) ELSE started_local END, finished_local = NULL, message = NULL
            WHERE id = (SELECT id FROM metra.task_run WHERE status = 'queued' ORDER BY id LIMIT 1 FOR UPDATE SKIP LOCKED) RETURNING {Columns}
            """);
        return Read(cmd).FirstOrDefault();
    }

    public void Progress(TaskRun run)
    {
        using var c = Open();
        using var cmd = WithJson(WithJson(Command(c, "UPDATE metra.task_run SET steps = @s, files = @f, kept_in = @k WHERE id = @id", ("id", run.Id), ("k", run.KeptIn)), "s", run.Steps), "f", run.Files);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Sent: its new rows have gone out, so they aren't sent again (M67). In one go with the result.</summary>
    public void Finish(TaskRun run, string status, string message, bool sent = false)
    {
        Progress(run);
        using var c = Open();
        using var t = c.BeginTransaction();
        if (sent) SentRows.Remember(c, t, run.Id);
        using var cmd = Command(c, "UPDATE metra.task_run SET status = @s, message = @m, finished_local = localtimestamp(0), wait_until_local = NULL, claim_token = NULL, claimed_local = NULL WHERE id = @id", ("id", run.Id), ("s", status), ("m", message));
        cmd.Transaction = t;
        cmd.ExecuteNonQuery();
        t.Commit();
    }

    // ---- parked: a step only the tray app can do (M66) ----

    /// <summary>The run waits, up to a time, for the tray app to do its parked step. Everything in one go, so it
    /// is never half parked.</summary>
    public void Park(TaskRun run, DateTime until)
    {
        using var c = Open();
        using var cmd = WithJson(WithJson(Command(c, "UPDATE metra.task_run SET status = 'parked', steps = @s, files = @f, kept_in = @k, wait_until_local = @w, claim_token = NULL, claimed_local = NULL WHERE id = @id AND status = 'running'",
            ("id", run.Id), ("k", run.KeptIn), ("w", DateTime.SpecifyKind(until, DateTimeKind.Unspecified))), "s", run.Steps), "f", run.Files);
        cmd.ExecuteNonQuery();
    }

    public bool AnyParked()
    {
        using var c = Open();
        using var cmd = Command(c, "SELECT EXISTS (SELECT 1 FROM metra.task_run WHERE status = 'parked' AND claim_token IS NULL AND wait_until_local > localtimestamp)");
        return cmd.ExecuteScalar() is true;
    }

    /// <summary>Gives the oldest parked run to one tray app, with the token it must show from then on.</summary>
    public TaskRun? Claim()
    {
        using var c = Open();
        using var cmd = Command(c, $"""
            UPDATE metra.task_run SET claim_token = @t, claimed_local = localtimestamp
            WHERE id = (SELECT id FROM metra.task_run WHERE status = 'parked' AND claim_token IS NULL AND wait_until_local > localtimestamp ORDER BY id LIMIT 1 FOR UPDATE SKIP LOCKED) RETURNING {Columns}
            """, ("t", Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16))));
        return Read(cmd).FirstOrDefault();
    }

    /// <summary>Changes a parked run's steps while nothing else can. Change: true once the step is over, one way or
    /// the other, and the run goes back to the server's own queue. Null when it is no longer parked, or no longer that tray app's.</summary>
    public TaskRun? Unpark(long id, string? token, Func<TaskRun, bool> change)
    {
        using var c = Open();
        using var t = c.BeginTransaction();
        TaskRun? run;
        using (var find = Command(c, $"SELECT {Columns} FROM metra.task_run WHERE id = @id AND status = 'parked' AND claim_token IS NOT DISTINCT FROM @t::text FOR UPDATE", ("id", id), ("t", token)))
        {
            find.Transaction = t;
            run = Read(find).FirstOrDefault();
        }
        if (run is null) return null;
        var over = change(run);
        using (var save = WithJson(Command(c, "UPDATE metra.task_run SET steps = @s, claimed_local = localtimestamp, status = CASE WHEN @o THEN 'queued' ELSE status END, claim_token = CASE WHEN @o THEN NULL ELSE claim_token END WHERE id = @id",
            ("id", id), ("o", over)), "s", run.Steps))
        {
            save.Transaction = t;
            save.ExecuteNonQuery();
        }
        t.Commit();
        return run;
    }

    /// <summary>Parked runs nobody took in time, and those whose tray app hasn't been heard from for a while.</summary>
    public List<TaskRun> Overdue(TimeSpan silent)
    {
        using var c = Open();
        using var cmd = Command(c, $"SELECT {Columns} FROM metra.task_run WHERE status = 'parked' AND (claim_token IS NULL AND wait_until_local <= localtimestamp OR claim_token IS NOT NULL AND claimed_local < localtimestamp - @q) ORDER BY id", ("q", silent));
        return Read(cmd);
    }

    /// <summary>Runs the server was doing when it stopped. They aren't started again by themselves: a step may
    /// have finished without saying so.</summary>
    public List<TaskRun> Interrupted()
    {
        using var c = Open();
        using var cmd = Command(c, $"""
            UPDATE metra.task_run SET status = 'failed', finished_local = localtimestamp(0), message = 'The server stopped, or lost the database, during this run.'
            WHERE status = 'running' RETURNING {Columns}
            """);
        return Read(cmd);
    }

    public TaskRun? Get(long id)
    {
        using var c = Open();
        using var cmd = Command(c, $"SELECT {Columns} FROM metra.task_run WHERE id = @id", ("id", id));
        return Read(cmd).FirstOrDefault();
    }

    /// <summary>The latest runs: a task's, a view's, or everything's.</summary>
    public List<TaskRun> Runs(string? viewCode, int? taskId, int limit)
    {
        using var c = Open();
        using var cmd = Command(c, $"SELECT {Columns} FROM metra.task_run WHERE (@v::text IS NULL OR view_code = @v) AND (@t::int IS NULL OR task_id = @t) ORDER BY id DESC LIMIT @n", ("v", viewCode), ("t", taskId), ("n", limit));
        return Read(cmd);
    }

    /// <summary>Each task's latest run.</summary>
    public Dictionary<int, TaskRun> Latest(string viewCode)
    {
        using var c = Open();
        using var cmd = Command(c, $"SELECT DISTINCT ON (task_id) {Columns} FROM metra.task_run WHERE view_code = @v ORDER BY task_id, id DESC", ("v", viewCode));
        return Read(cmd).ToDictionary(r => r.TaskId);
    }

    /// <summary>Puts a task's latest run back in the queue, if it failed. A time missed since then doesn't count as a run. Its finished steps aren't done again.
    /// RunAs: whose data to make the files from again, or null when they are still there.</summary>
    public bool Retry(TaskRun run, string? runAs, string? user)
    {
        // What failed, or wasn't reached, is to be done now; what has already arrived stays noted.
        var steps = run.Steps.Select(s => s.Status == "done" ? s : s with { Status = "waiting", Message = null }).ToList();
        using var c = Open();
        using var cmd = WithJson(Command(c, """
            UPDATE metra.task_run r SET status = 'queued', steps = @s, wait_until_local = NULL, claim_token = NULL, claimed_local = NULL, queued_local = localtimestamp(0), run_as_user_id = coalesce(@a, run_as_user_id), user_name = coalesce(@u, user_name) WHERE id = @id AND status = 'failed'
            AND NOT EXISTS (SELECT 1 FROM metra.task_run n WHERE n.view_code = r.view_code AND n.task_id = r.task_id AND n.id > r.id AND n.status <> 'missed')
            """, ("id", run.Id)), "s", steps);
        cmd.Parameters.Add(new NpgsqlParameter("a", NpgsqlDbType.Text) { Value = (object?)runAs ?? DBNull.Value });
        cmd.Parameters.Add(new NpgsqlParameter("u", NpgsqlDbType.Text) { Value = (object?)(runAs is null ? null : user) ?? DBNull.Value });
        return cmd.ExecuteNonQuery() == 1;
    }

    /// <summary>Finished runs whose files have been kept longer than the site asks.</summary>
    public List<TaskRun> Expired(int days)
    {
        using var c = Open();
        using var cmd = Command(c, $"SELECT {Columns} FROM metra.task_run WHERE kept_in IS NOT NULL AND status NOT IN ('queued', 'running', 'parked') AND finished_local < localtimestamp - make_interval(days => @d) ORDER BY id LIMIT 500", ("d", days));
        return Read(cmd);
    }

    public void NoFiles(long id)
    {
        using var c = Open();
        using var cmd = Command(c, "UPDATE metra.task_run SET kept_in = NULL WHERE id = @id", ("id", id));
        cmd.ExecuteNonQuery();
    }

    /// <summary>Runs and events over a year old, except alerts still open.</summary>
    public void Trim()
    {
        using var c = Open();
        using var cmd = Command(c, """
            DELETE FROM metra.event_log WHERE at_local < localtimestamp - interval '1 year' AND (level <> 'alert' OR cleared_local IS NOT NULL);
            DELETE FROM metra.task_run WHERE finished_local < localtimestamp - interval '1 year' AND kept_in IS NULL;
            """);
        cmd.ExecuteNonQuery();
    }

    // ---- events ----

    public static string Subject(TaskRun run) => $"{run.ViewCode}/{run.TaskId}";

    public void Event(string level, string code, string message, TaskRun? run = null, int? stepId = null, string? user = null)
    {
        log.Log(level == "info" ? LogLevel.Information : LogLevel.Warning, "{Kind}: {Code} {Message}", level == "alert" ? "Alert" : "Event", code, message);
        using var c = Open();
        using var cmd = Command(c, "INSERT INTO metra.event_log (level, code, subject, message, run_id, step_id, user_name) VALUES (@l, @c, @s, @m, @r, @st, @u)",
            ("l", level), ("c", code), ("s", run is null ? null : Subject(run)), ("m", message), ("r", run?.Id), ("st", stepId), ("u", user ?? run?.UserName));
        cmd.ExecuteNonQuery();
    }

    /// <summary>What failed, or was missed, has now worked: its open alerts are cleared. Returns how many there were.</summary>
    public int Clear(TaskRun run)
    {
        using var c = Open();
        using var cmd = Command(c, "UPDATE metra.event_log SET cleared_local = localtimestamp(0) WHERE level = 'alert' AND cleared_local IS NULL AND code IN ('TASK_FAILED', 'TASK_MISSED') AND subject = @s", ("s", Subject(run)));
        return cmd.ExecuteNonQuery();
    }

    /// <summary>A schedule deleted or switched off can't put right the times it missed, so those alerts are closed.</summary>
    public int ClearMissed(long schedule)
    {
        using var c = Open();
        using var cmd = Command(c, """
            UPDATE metra.event_log e SET cleared_local = localtimestamp(0) FROM metra.task_run r
            WHERE r.id = e.run_id AND r.schedule_id = @s AND e.code = 'TASK_MISSED' AND e.level = 'alert' AND e.cleared_local IS NULL
            """, ("s", schedule));
        return cmd.ExecuteNonQuery();
    }

    /// <summary>Alerts nobody has put right yet, newest first.</summary>
    public List<LoggedEvent> OpenAlerts(int limit) => Events(null, true, limit, true);

    // ---- alerts to IntuiPortal ----

    /// <summary>In the order they happened; an alert always comes before its own all-clear, even when the clocks go back.</summary>
    public List<RelayItem> ToRelay(int limit)
    {
        using var c = Open();
        using var cmd = Command(c, """
            SELECT id, at_utc, code, subject, message, run_id, user_name, cleared_local, false AS clears, at_local AS happened
            FROM metra.event_log WHERE level = 'alert' AND relayed_local IS NULL
            UNION ALL
            SELECT id, at_utc, code, subject, message, run_id, user_name, cleared_local, true, greatest(cleared_local, at_local)
            FROM metra.event_log WHERE level = 'alert' AND cleared_local IS NOT NULL AND clear_relayed_local IS NULL
            ORDER BY happened, id, clears LIMIT @n
            """, ("n", limit));
        using var r = cmd.ExecuteReader();
        var list = new List<RelayItem>();
        while (r.Read())
            list.Add(new RelayItem(r.GetInt64(0), r.GetDateTime(1), r.GetString(2), N<string>(r, 3), r.GetString(4), N<long?>(r, 5), N<string>(r, 6), N<DateTime?>(r, 7), r.GetBoolean(8)));
        return list;
    }

    public void Relayed(long id, bool cleared)
    {
        using var c = Open();
        using var cmd = Command(c, $"UPDATE metra.event_log SET {(cleared ? "clear_relayed_local" : "relayed_local")} = localtimestamp(0) WHERE id = @id", ("id", id));
        cmd.ExecuteNonQuery();
    }

    /// <summary>The tasks with an alert still open.</summary>
    public List<(string View, int Task)> TasksWithAlerts()
    {
        using var c = Open();
        using var cmd = Command(c, """
            SELECT DISTINCT r.view_code, r.task_id FROM metra.event_log e JOIN metra.task_run r ON r.id = e.run_id
            WHERE e.level = 'alert' AND e.cleared_local IS NULL
            """);
        using var r = cmd.ExecuteReader();
        var list = new List<(string, int)>();
        while (r.Read()) list.Add((r.GetString(0), r.GetInt32(1)));
        return list;
    }

    public int ClearDeleted(string view, int task)
    {
        using var c = Open();
        using var cmd = Command(c, """
            UPDATE metra.event_log e SET cleared_local = localtimestamp(0) FROM metra.task_run r
            WHERE r.id = e.run_id AND r.view_code = @v AND r.task_id = @t AND e.level = 'alert' AND e.cleared_local IS NULL
            """, ("v", view), ("t", task));
        return cmd.ExecuteNonQuery();
    }

    public List<LoggedEvent> Events(long? runId, bool problemsOnly, int limit, bool openAlerts = false)
    {
        using var c = Open();
        using var cmd = Command(c, """
            SELECT id, at_local, level, code, subject, message, run_id, step_id, user_name, cleared_local FROM metra.event_log
            WHERE (@r::bigint IS NULL OR run_id = @r) AND (NOT @p OR level <> 'info') AND (NOT @a OR level = 'alert' AND cleared_local IS NULL) ORDER BY id DESC LIMIT @n
            """, ("r", runId), ("p", problemsOnly), ("n", limit), ("a", openAlerts));
        using var r = cmd.ExecuteReader();
        var list = new List<LoggedEvent>();
        while (r.Read())
            list.Add(new LoggedEvent(r.GetInt64(0), r.GetDateTime(1), r.GetString(2), r.GetString(3), N<string>(r, 4), r.GetString(5), N<long?>(r, 6), N<int?>(r, 7), N<string>(r, 8), N<DateTime?>(r, 9)));
        return list;
    }

    // ---- the archive's settings ----

    public (string? Folder, int KeepDays) Archive()
    {
        using var c = Open();
        using var cmd = Command(c, "SELECT key, value FROM metra.app_setting WHERE key IN ('automation.archiveFolder', 'automation.keepDays')");
        using var r = cmd.ExecuteReader();
        string? folder = null;
        var days = 90;
        while (r.Read())
            if (r.GetString(0) == "automation.archiveFolder") folder = r.GetString(1) is { Length: > 0 } f ? f : null;
            else if (int.TryParse(r.GetString(1), out var d)) days = d;
        return (folder, days);
    }

    public void SaveArchive(string? folder, int keepDays)
    {
        using var c = Open();
        using var cmd = Command(c, """
            INSERT INTO metra.app_setting (key, value, modified_local) VALUES ('automation.archiveFolder', @f, now()), ('automation.keepDays', @d, now())
            ON CONFLICT (key) DO UPDATE SET value = excluded.value, modified_local = now()
            """, ("f", folder ?? ""), ("d", keepDays.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        cmd.ExecuteNonQuery();
    }
}
