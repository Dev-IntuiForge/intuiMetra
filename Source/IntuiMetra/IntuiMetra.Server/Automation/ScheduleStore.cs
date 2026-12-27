using IntuiMetra.Server.Auth;
using IntuiMetra.Server.Storage;
using Npgsql;

namespace IntuiMetra.Server.Automation;

/// <summary>When a Custom View's tasks run. TaskIds: none = every task it has. FromLocal: when its times were last
/// set, so earlier ones aren't due. LastLocal: the latest time dealt with.</summary>
public sealed record TaskSchedule(long Id, string ViewCode, int[] TaskIds, DateTime StartLocal, string? Rrule, string? RecurrenceException, bool Enabled,
    string RunAsUserId, string? UserName, DateTime FromLocal, DateTime? LastLocal)
{
    public DateTime? Next(DateTime after) => Enabled ? Schedule.Next(StartLocal, Rrule, RecurrenceException, after) : null;
    public bool Covers(int task) => TaskIds.Length == 0 || TaskIds.Contains(task);
    /// <summary>Its tasks, in the view's order; one that has been deleted is left out.</summary>
    public List<TaskItem> Of(IEnumerable<TaskItem> tasks) => tasks.Where(t => t.Id is { } id && Covers(id)).ToList();
}

public sealed record ScheduleRequest(string? ViewCode, int[]? TaskIds, DateTime? StartLocal, string? Rrule, string? RecurrenceException, bool? Enabled);

/// <summary>The automation schedule (M65), in metra.task_schedule. All times are local wall-clock times.</summary>
public sealed class ScheduleStore(ServerSettings settings, CustomViewStore views, TaskRunner runner, RunStore runs)
{
    private const string Columns = "id, view_code, task_ids, start_local, rrule, recurrence_exception, enabled, run_as_user_id, user_name, from_local, last_local";
    private static readonly string[] Frequencies = ["HOURLY", "DAILY", "WEEKLY", "MONTHLY", "YEARLY"];

    private NpgsqlConnection Open()
    {
        var c = new NpgsqlConnection(settings.MetadataConnection);
        c.Open();
        return c;
    }

    private static string? Text(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);

    public List<TaskSchedule> All()
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand($"SELECT {Columns} FROM metra.task_schedule ORDER BY id", c);
        using var r = cmd.ExecuteReader();
        var list = new List<TaskSchedule>();
        while (r.Read())
            list.Add(new TaskSchedule(r.GetInt64(0), r.GetString(1), r.GetFieldValue<int[]>(2), r.GetDateTime(3), Text(r, 4), Text(r, 5), r.GetBoolean(6),
                r.GetString(7), Text(r, 8), r.GetDateTime(9), r.IsDBNull(10) ? null : r.GetDateTime(10)));
        return list;
    }

    public TaskSchedule Get(long id) => All().FirstOrDefault(s => s.Id == id) ?? throw new KeyNotFoundException("That has been taken off the schedule.");

    /// <summary>Its runs hold what this user may see (M50), whoever planned it before.</summary>
    public TaskSchedule Save(long? id, ScheduleRequest q, AppUser user)
    {
        var old = id is { } given ? Get(given) : null;
        if (string.IsNullOrWhiteSpace(q.ViewCode)) throw new InvalidOperationException("Choose a Custom View.");
        if (q.StartLocal is not { } asked) throw new InvalidOperationException("Give it a date and time.");
        var view = views.Get(q.ViewCode) ?? throw new InvalidOperationException("That Custom View has been deleted.");
        var start = Schedule.Minute(asked);
        var rule = string.IsNullOrWhiteSpace(q.Rrule) ? null : q.Rrule.Trim();
        var except = string.IsNullOrWhiteSpace(q.RecurrenceException) ? null : q.RecurrenceException.Trim();
        // Runs skipped, or moved, one by one stay so when the time of day changes.
        if (old is not null && except == old.RecurrenceException && rule is not null) except = Schedule.Retime(except, rule, old.StartLocal, start);
        var on = q.Enabled ?? true;
        var chosen = (q.TaskIds ?? []).Distinct().Order().ToArray();
        var now = DateTime.Now;
        var retimed = old is null || old.StartLocal != start || old.Rrule != rule || old.RecurrenceException != except || on && !old.Enabled;

        if (rule is not null)
        {
            var often = Schedule.Frequency(rule);
            if (!Frequencies.Contains(often)) throw new InvalidOperationException("It can repeat hourly, daily, weekly, monthly or yearly.");
            try { _ = Schedule.Next(start, rule, except, start.AddSeconds(-1)); }
            catch (Exception ex) { throw new InvalidOperationException("The way it repeats isn't valid: " + ex.Message); }
        }
        else if (on && retimed && start <= now) throw new InvalidOperationException("That time has already passed.");

        if (on)
        {
            // One that couldn't work is refused now rather than found out at seven in the morning. What breaks
            // later still runs, so it fails and raises an alert.
            var all = TaskList.Read(views.Settings(view.Code));
            if (all.Count == 0) throw new InvalidOperationException($"{view.Name} has no tasks yet. Add them in IntuiMetra Central.");
            if (chosen.FirstOrDefault(t => all.All(x => x.Id != t)) is var gone and not 0) throw new InvalidOperationException("One of its tasks has been deleted: choose again.");
            foreach (var t in all.Where(t => chosen.Length == 0 || chosen.Contains(t.Id!.Value)))
                if (runner.Cant(view, t, user) is { } bad) throw new InvalidOperationException($"\u201C{t.Name}\u201D can't be scheduled. {bad}");
        }

        using var c = Open();
        using var cmd = new NpgsqlCommand(old is null
            ? "INSERT INTO metra.task_schedule (view_code, task_ids, start_local, rrule, recurrence_exception, enabled, run_as_user_id, user_name, from_local) VALUES (@v, @t, @s, @r, @x, @e, @u, @n, @f) RETURNING id"
            : "UPDATE metra.task_schedule SET view_code = @v, task_ids = @t, start_local = @s, rrule = @r, recurrence_exception = @x, enabled = @e, run_as_user_id = @u, user_name = @n, "
              + "from_local = @f, modified_local = localtimestamp(0) WHERE id = @id RETURNING id", c);
        cmd.Parameters.AddWithValue("v", view.Code);
        cmd.Parameters.AddWithValue("t", chosen);
        cmd.Parameters.AddWithValue("s", start);
        cmd.Parameters.AddWithValue("r", (object?)rule ?? DBNull.Value);
        cmd.Parameters.AddWithValue("x", (object?)except ?? DBNull.Value);
        cmd.Parameters.AddWithValue("e", on);
        cmd.Parameters.AddWithValue("u", user.Id);
        cmd.Parameters.AddWithValue("n", user.DisplayName);
        // Times before this moment aren't due, or missed, once the times themselves have changed.
        cmd.Parameters.AddWithValue("f", DateTime.SpecifyKind(retimed ? now : old!.FromLocal, DateTimeKind.Unspecified));
        if (old is not null) cmd.Parameters.AddWithValue("id", old.Id);
        var saved = cmd.ExecuteScalar() as long? ?? throw new KeyNotFoundException("That has been taken off the schedule.");
        if (old is { Enabled: true } && !on) runs.ClearMissed(saved);
        return Get(saved);
    }

    public void Delete(long id)
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand("DELETE FROM metra.task_schedule WHERE id = @id", c);
        cmd.Parameters.AddWithValue("id", id);
        if (cmd.ExecuteNonQuery() == 0) throw new KeyNotFoundException("That has already been taken off the schedule.");
        runs.ClearMissed(id);
    }

    public void Handled(long id, DateTime occurrence)
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand("UPDATE metra.task_schedule SET last_local = @o WHERE id = @id AND (last_local IS NULL OR last_local < @o)", c);
        cmd.Parameters.AddWithValue("id", id);
        cmd.Parameters.AddWithValue("o", occurrence);
        cmd.ExecuteNonQuery();
    }

    /// <summary>When each of a view's tasks runs next.</summary>
    public Dictionary<int, DateTime> NextFor(string viewCode, IEnumerable<int> tasks)
    {
        var now = DateTime.Now;
        var mine = All().Where(s => s.ViewCode == viewCode).Select(s => (s, next: s.Next(now))).Where(x => x.next is not null).ToList();
        return tasks.Select(t => (t, at: mine.Where(x => x.s.Covers(t)).Min(x => x.next))).Where(x => x.at is not null).ToDictionary(x => x.t, x => x.at!.Value);
    }
}
