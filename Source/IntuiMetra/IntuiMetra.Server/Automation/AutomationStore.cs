using Npgsql;

namespace IntuiMetra.Server.Automation;

public sealed record JobInfo(long Id, string Name, string RunnerPc, DateTime StartLocal, DateTime EndLocal, string? Rrule,
    string? RecurrenceException, bool Enabled, string[] Views, string Format, string? OutputFolder, DateTime ModifiedLocal)
{
    public DateTime? Next(DateTime after) => Enabled ? Schedule.Next(StartLocal, Rrule, RecurrenceException, after) : null;
}

public sealed record JobRequest(string Name, string RunnerPc, DateTime StartLocal, DateTime EndLocal, string? Rrule,
    string? RecurrenceException, bool? Enabled, string[]? Views, string? Format, string? OutputFolder);

public sealed record RunnerInfo(string Pc, string? UserName, string? Version, DateTime? StartedLocal, DateTime? LastHeartbeatLocal,
    bool Paused, long? RunningJobId, string? LicenceStatus, string? LastFailure, DateTime? LastFailureLocal)
{
    /// <summary>Online: a heartbeat in the last <see cref="AutomationStore.OfflineAfter"/>.</summary>
    public bool Online => LastHeartbeatLocal is { } h && DateTime.Now - h < AutomationStore.OfflineAfter;
}

public sealed record RunInfo(long Id, long? JobId, string JobName, DateTime OccurrenceLocal, string Trigger, string? RunnerPc,
    string? UserName, string Status, DateTime? StartedLocal, DateTime? FinishedLocal, string? Message, string[]? Files);

/// <summary>Automation jobs, runners and runs (M40), in metra.automation_*. All times local.</summary>
public sealed class AutomationStore(ServerSettings settings)
{
    /// <summary>A runner polls every 30 seconds; after this long without one it's offline.</summary>
    public static readonly TimeSpan OfflineAfter = TimeSpan.FromSeconds(90);
    /// <summary>A scheduled run starts late, up to this long after its time (the PC was busy,
    /// asleep or restarting); after that it is missed, not run.</summary>
    public static readonly TimeSpan LateLimit = TimeSpan.FromMinutes(15);

    public static readonly string[] Formats = ["pdf", "xlsx", "png"];

    private NpgsqlConnection Open()
    {
        var c = new NpgsqlConnection(settings.MetadataConnection);
        c.Open();
        return c;
    }

    /// <summary>Times as the database keeps them: local, with no time zone.</summary>
    public static DateTime Local(DateTime t) =>
        DateTime.SpecifyKind(t.Kind == DateTimeKind.Utc ? t.ToLocalTime() : t, DateTimeKind.Unspecified);

    private static T? N<T>(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? default : r.GetFieldValue<T>(i);

    // ---- jobs ----

    private const string JobColumns = "id, name, runner_pc, start_local, end_local, rrule, recurrence_exception, enabled, views, format, output_folder, modified_local";

    private static JobInfo ReadJob(NpgsqlDataReader r) => new(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetDateTime(3), r.GetDateTime(4),
        N<string>(r, 5), N<string>(r, 6), r.GetBoolean(7), r.GetFieldValue<string[]>(8), r.GetString(9), N<string>(r, 10), r.GetDateTime(11));

    public IReadOnlyList<JobInfo> Jobs(string? pc = null)
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand($"SELECT {JobColumns} FROM metra.automation_job WHERE @pc::text IS NULL OR lower(runner_pc) = lower(@pc) ORDER BY name", c);
        cmd.Parameters.AddWithValue("pc", (object?)pc ?? DBNull.Value);
        using var r = cmd.ExecuteReader();
        var list = new List<JobInfo>();
        while (r.Read()) list.Add(ReadJob(r));
        return list;
    }

    public JobInfo? Job(long id) => Jobs().FirstOrDefault(j => j.Id == id);

    /// <summary>Checks a job before it's saved; returns the problem, or null.</summary>
    public static string? Validate(JobRequest j)
    {
        if (string.IsNullOrWhiteSpace(j.Name)) return "Give the job a name.";
        if (string.IsNullOrWhiteSpace(j.RunnerPc)) return "Choose the PC whose automation runner runs the job.";
        if (j.Format is { } f && !Formats.Contains(f)) return "The format must be pdf, xlsx or png.";
        if (j.Views is not { Length: > 0 }) return "Choose at least one Custom View to run.";
        if (!string.IsNullOrWhiteSpace(j.Rrule))
        {
            try { _ = Schedule.Next(Local(j.StartLocal), j.Rrule, null, Local(j.StartLocal).AddSeconds(-1)); }
            catch (Exception ex) { return "The repeat rule isn't valid: " + ex.Message; }
        }
        return null;
    }

    /// <summary>The user whose data scope a job's runs use (M50); null for a job saved before M50.</summary>
    public string? RunAs(long id)
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand("SELECT run_as_user_id FROM metra.automation_job WHERE id = @id", c);
        cmd.Parameters.AddWithValue("id", id);
        return cmd.ExecuteScalar() as string;
    }

    public long SaveJob(long? id, JobRequest j, string? userId = null)
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand(id is null
            ? "INSERT INTO metra.automation_job (name, runner_pc, start_local, end_local, rrule, recurrence_exception, enabled, views, format, output_folder, run_as_user_id) " +
              "VALUES (@n, @pc, @s, @e, @r, @x, @en, @v, @f, @o, @ru) RETURNING id"
            : "UPDATE metra.automation_job SET name=@n, runner_pc=@pc, start_local=@s, end_local=@e, rrule=@r, recurrence_exception=@x, enabled=@en, " +
              "views=@v, format=@f, output_folder=@o, run_as_user_id=COALESCE(@ru, run_as_user_id), modified_local=now() WHERE id=@id RETURNING id", c);
        cmd.Parameters.AddWithValue("ru", (object?)userId ?? DBNull.Value);
        var start = Local(j.StartLocal);
        var end = Local(j.EndLocal) is var e && e > start ? e : start.AddMinutes(30);
        cmd.Parameters.AddWithValue("id", (object?)id ?? DBNull.Value);
        cmd.Parameters.AddWithValue("n", j.Name.Trim());
        cmd.Parameters.AddWithValue("pc", j.RunnerPc.Trim().ToUpperInvariant());
        cmd.Parameters.AddWithValue("s", start);
        cmd.Parameters.AddWithValue("e", end);
        cmd.Parameters.AddWithValue("r", string.IsNullOrWhiteSpace(j.Rrule) ? DBNull.Value : j.Rrule.Trim());
        cmd.Parameters.AddWithValue("x", string.IsNullOrWhiteSpace(j.RecurrenceException) ? DBNull.Value : j.RecurrenceException.Trim());
        cmd.Parameters.AddWithValue("en", j.Enabled ?? true);
        cmd.Parameters.AddWithValue("v", j.Views ?? []);
        cmd.Parameters.AddWithValue("f", j.Format ?? "pdf");
        cmd.Parameters.AddWithValue("o", string.IsNullOrWhiteSpace(j.OutputFolder) ? DBNull.Value : j.OutputFolder.Trim());
        return cmd.ExecuteScalar() is long newId ? newId : throw new KeyNotFoundException($"Job {id} not found");
    }

    public bool DeleteJob(long id)
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand("DELETE FROM metra.automation_job WHERE id = @id", c);
        cmd.Parameters.AddWithValue("id", id);
        return cmd.ExecuteNonQuery() > 0;
    }

    // ---- runners ----

    private const string RunnerColumns = "pc, user_name, version, started_local, last_heartbeat_local, paused, running_job_id, licence_status, last_failure, last_failure_local";

    public IReadOnlyList<RunnerInfo> Runners()
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand($"SELECT {RunnerColumns} FROM metra.automation_runner ORDER BY pc", c);
        using var r = cmd.ExecuteReader();
        var list = new List<RunnerInfo>();
        while (r.Read())
            list.Add(new RunnerInfo(r.GetString(0), N<string>(r, 1), N<string>(r, 2), N<DateTime?>(r, 3), N<DateTime?>(r, 4),
                r.GetBoolean(5), N<long?>(r, 6), N<string>(r, 7), N<string>(r, 8), N<DateTime?>(r, 9)));
        return list;
    }

    /// <summary>A runner's poll is its heartbeat; the first one of a session registers it.</summary>
    public void Heartbeat(string pc, string? user, string? version, bool paused, long? runningJobId, string? licenceStatus, bool starting)
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand(
            "INSERT INTO metra.automation_runner (pc, user_name, version, started_local, last_heartbeat_local, paused, running_job_id, licence_status) " +
            "VALUES (@pc, @u, @v, now(), now(), @p, @j, @l) " +
            "ON CONFLICT (pc) DO UPDATE SET user_name=@u, version=@v, last_heartbeat_local=now(), paused=@p, running_job_id=@j, licence_status=@l" +
            (starting ? ", started_local=now()" : ""), c);
        cmd.Parameters.AddWithValue("pc", pc.ToUpperInvariant());
        cmd.Parameters.AddWithValue("u", (object?)user ?? DBNull.Value);
        cmd.Parameters.AddWithValue("v", (object?)version ?? DBNull.Value);
        cmd.Parameters.AddWithValue("p", paused);
        cmd.Parameters.AddWithValue("j", (object?)runningJobId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("l", (object?)licenceStatus ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    // ---- runs ----

    private const string RunColumns = "id, job_id, job_name, occurrence_local, trigger, runner_pc, user_name, status, started_local, finished_local, message, files";

    public IReadOnlyList<RunInfo> Runs(int limit, string? pc = null)
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand($"SELECT {RunColumns} FROM metra.automation_run WHERE @pc::text IS NULL OR runner_pc = upper(@pc) " +
                                          "ORDER BY coalesce(started_local, occurrence_local) DESC, id DESC LIMIT @n", c);
        cmd.Parameters.AddWithValue("pc", (object?)pc ?? DBNull.Value);
        cmd.Parameters.AddWithValue("n", limit);
        using var r = cmd.ExecuteReader();
        var list = new List<RunInfo>();
        while (r.Read())
            list.Add(new RunInfo(r.GetInt64(0), N<long?>(r, 1), r.GetString(2), r.GetDateTime(3), r.GetString(4), N<string>(r, 5), N<string>(r, 6),
                r.GetString(7), N<DateTime?>(r, 8), N<DateTime?>(r, 9), N<string>(r, 10), N<string[]>(r, 11)));
        return list;
    }

    /// <summary>Scheduled times of a job that have no run yet, between <paramref name="from"/> and now.</summary>
    public IReadOnlyList<DateTime> Unrun(JobInfo job, DateTime from, DateTime now)
    {
        if (!job.Enabled) return [];
        // Edits restart the schedule: times before the last change aren't due or missed.
        var start = from > job.ModifiedLocal ? from : job.ModifiedLocal;
        var times = Schedule.Occurrences(job.StartLocal, job.Rrule, job.RecurrenceException, start, now).ToList();
        if (times.Count == 0) return times;
        using var c = Open();
        using var cmd = new NpgsqlCommand("SELECT occurrence_local FROM metra.automation_run WHERE job_id = @j AND trigger = 'schedule' AND occurrence_local >= @f", c);
        cmd.Parameters.AddWithValue("j", job.Id);
        cmd.Parameters.AddWithValue("f", start);
        using var r = cmd.ExecuteReader();
        var done = new HashSet<DateTime>();
        while (r.Read()) done.Add(r.GetDateTime(0));
        return times.Where(t => !done.Contains(t)).ToList();
    }

    /// <summary>Claims a run: the unique index on (job, scheduled time) refuses a second claim,
    /// so a scheduled time runs once even if a runner restarts. Returns null if already claimed.</summary>
    public long? StartRun(JobInfo job, DateTime occurrence, string trigger, string pc, string? user)
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand(
            "INSERT INTO metra.automation_run (job_id, job_name, occurrence_local, trigger, runner_pc, user_name, status, started_local) " +
            "VALUES (@j, @n, @o, @t, @pc, @u, 'running', now()) ON CONFLICT DO NOTHING RETURNING id", c);
        cmd.Parameters.AddWithValue("j", job.Id);
        cmd.Parameters.AddWithValue("n", job.Name);
        cmd.Parameters.AddWithValue("o", Local(occurrence));
        cmd.Parameters.AddWithValue("t", trigger);
        cmd.Parameters.AddWithValue("pc", pc.ToUpperInvariant());
        cmd.Parameters.AddWithValue("u", (object?)user ?? DBNull.Value);
        return cmd.ExecuteScalar() as long?;
    }

    public void Missed(JobInfo job, DateTime occurrence, string message)
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand(
            "INSERT INTO metra.automation_run (job_id, job_name, occurrence_local, trigger, runner_pc, status, message) " +
            "VALUES (@j, @n, @o, 'schedule', @pc, 'missed', @m) ON CONFLICT DO NOTHING", c);
        cmd.Parameters.AddWithValue("j", job.Id);
        cmd.Parameters.AddWithValue("n", job.Name);
        cmd.Parameters.AddWithValue("o", occurrence);
        cmd.Parameters.AddWithValue("pc", job.RunnerPc);
        cmd.Parameters.AddWithValue("m", message);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Records a run's result; a failure is also the runner's last failure.</summary>
    public RunInfo? FinishRun(long id, string status, string? message, string[]? files)
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand(
            "UPDATE metra.automation_run SET status=@s, message=@m, files=@f, finished_local=now() WHERE id=@id AND status='running' " +
            $"RETURNING {RunColumns}", c);
        cmd.Parameters.AddWithValue("id", id);
        cmd.Parameters.AddWithValue("s", status);
        cmd.Parameters.AddWithValue("m", (object?)message ?? DBNull.Value);
        cmd.Parameters.AddWithValue("f", (object?)files ?? DBNull.Value);
        RunInfo? run = null;
        using (var r = cmd.ExecuteReader())
            if (r.Read())
                run = new RunInfo(r.GetInt64(0), N<long?>(r, 1), r.GetString(2), r.GetDateTime(3), r.GetString(4), N<string>(r, 5), N<string>(r, 6),
                    r.GetString(7), N<DateTime?>(r, 8), N<DateTime?>(r, 9), N<string>(r, 10), N<string[]>(r, 11));
        if (run is { Status: "failed", RunnerPc: { } pc })
        {
            using var f = new NpgsqlCommand("UPDATE metra.automation_runner SET last_failure=@m, last_failure_local=now() WHERE pc=@pc", c);
            f.Parameters.AddWithValue("m", $"{run.JobName}: {message}");
            f.Parameters.AddWithValue("pc", pc);
            f.ExecuteNonQuery();
        }
        return run;
    }
}
