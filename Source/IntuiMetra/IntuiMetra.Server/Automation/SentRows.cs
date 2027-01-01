using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Npgsql;
using NpgsqlTypes;

namespace IntuiMetra.Server.Automation;

/// <summary>A row a task looks at: what identifies it, hashed, and when IntuiMetra last wrote it.</summary>
public sealed record SeenRow(Guid Key, DateTime? Written);

/// <summary>
/// The rows each task has sent (M67, §5.2), so it sends a row once. A run's new rows are kept with the run, and are
/// the task's only once its steps have worked (<see cref="Remember"/>), so a failed send isn't lost.
/// </summary>
public sealed class SentRows(ServerSettings settings)
{
    private NpgsqlConnection Open()
    {
        var c = new NpgsqlConnection(settings.MetadataConnection);
        c.Open();
        return c;
    }

    /// <summary>The columns' names are part of it, so choosing other columns starts afresh.</summary>
    public static Guid Key(IReadOnlyList<string> names, IEnumerable<object?> values)
    {
        var s = new StringBuilder();
        void Add(string? v) => s.Append(v is null ? "-" : v.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(v);
        foreach (var n in names) Add(n);
        // 5 and 5.00 are one value.
        foreach (var v in values)
            Add(v switch { null => null, decimal d => d.ToString("0.############################", CultureInfo.InvariantCulture), bool b => b ? "true" : "false", IFormattable f => f.ToString(null, CultureInfo.InvariantCulture), _ => v.ToString() });
        return new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(s.ToString())).AsSpan(0, 16));
    }

    /// <summary>Which of these rows are new, one answer each, kept with the run until they have been sent.
    /// Changed: a row IntuiMetra has written again since counts too. Forget: a row this user's last run saw, and which is
    /// no longer there, is forgotten, so it is new if it comes back.</summary>
    public bool[] Look(TaskRun run, IReadOnlyList<SeenRow> rows, bool changed, bool forget)
    {
        using var c = Open();
        using var t = c.BeginTransaction();
        int Do(string sql)
        {
            using var cmd = new NpgsqlCommand(sql, c, t) { CommandTimeout = 300 };
            cmd.Parameters.AddWithValue("v", run.ViewCode);
            cmd.Parameters.AddWithValue("t", run.TaskId);
            cmd.Parameters.AddWithValue("r", run.Id);
            cmd.Parameters.Add(new NpgsqlParameter("u", NpgsqlDbType.Text) { Value = (object?)run.RunAsUserId ?? DBNull.Value });
            cmd.Parameters.AddWithValue("c", changed);
            return cmd.ExecuteNonQuery();
        }
        Fill(c, t, rows);
        // This run looks again at whatever the task's earlier runs failed to send.
        Do("DELETE FROM metra.task_row_run x USING metra.task_run r WHERE r.id = x.run_id AND r.view_code = @v AND r.task_id = @t");
        if (forget) Do("DELETE FROM metra.task_row_sent s WHERE s.view_code = @v AND s.task_id = @t AND s.seen_by IS NOT DISTINCT FROM @u AND NOT EXISTS (SELECT 1 FROM look l WHERE l.row_key = s.row_key)");
        Do("UPDATE metra.task_row_sent s SET seen_by = @u FROM look l WHERE s.view_code = @v AND s.task_id = @t AND s.row_key = l.row_key AND s.seen_by IS DISTINCT FROM @u");
        Do("INSERT INTO metra.task_row_run (run_id, row_key, written_local) SELECT @r, l.row_key, l.written " + NewOnes);
        var isNew = new bool[rows.Count];
        using (var cmd = new NpgsqlCommand("SELECT l.at FROM look l JOIN metra.task_row_run x ON x.run_id = @r AND x.row_key = l.row_key", c, t))
        {
            cmd.Parameters.AddWithValue("r", run.Id);
            using var r = cmd.ExecuteReader();
            while (r.Read()) isNew[r.GetInt32(0)] = true;
        }
        run.NewRows = isNew.Count(x => x);
        run.SeenRows = rows.Count;
        Do($"UPDATE metra.task_run SET new_rows = {run.NewRows}, seen_rows = {run.SeenRows} WHERE id = @r");
        t.Commit();
        return isNew;
    }

    private const string NewOnes = """
        FROM look l LEFT JOIN metra.task_row_sent s ON s.view_code = @v AND s.task_id = @t AND s.row_key = l.row_key
        WHERE s.row_key IS NULL OR @c AND s.written_local IS DISTINCT FROM l.written
        """;

    private static void Fill(NpgsqlConnection c, NpgsqlTransaction t, IReadOnlyList<SeenRow> rows)
    {
        using (var cmd = new NpgsqlCommand("CREATE TEMP TABLE look (at integer, row_key uuid, written timestamp) ON COMMIT DROP", c, t)) cmd.ExecuteNonQuery();
        using (var w = c.BeginBinaryImport("COPY look FROM STDIN (FORMAT binary)"))
        {
            for (var i = 0; i < rows.Count; i++)
            {
                w.StartRow();
                w.Write(i, NpgsqlDbType.Integer);
                w.Write(rows[i].Key, NpgsqlDbType.Uuid);
                if (rows[i].Written is { } d) w.Write(DateTime.SpecifyKind(d, DateTimeKind.Unspecified), NpgsqlDbType.Timestamp); else w.WriteNull();
            }
            w.Complete();
        }
        using (var cmd = new NpgsqlCommand("ANALYZE look", c, t)) cmd.ExecuteNonQuery();
    }

    /// <summary>The same answer for a test (M74), which changes nothing: not what was sent, nor what a failed run has yet to send.</summary>
    public bool[] Peek(string view, int task, IReadOnlyList<SeenRow> rows, bool changed)
    {
        using var c = Open();
        using var t = c.BeginTransaction();   // never committed
        Fill(c, t, rows);
        var isNew = new bool[rows.Count];
        using var cmd = new NpgsqlCommand("SELECT l.at " + NewOnes, c, t) { CommandTimeout = 300 };
        cmd.Parameters.AddWithValue("v", view);
        cmd.Parameters.AddWithValue("t", task);
        cmd.Parameters.AddWithValue("c", changed);
        using var r = cmd.ExecuteReader();
        while (r.Read()) isNew[r.GetInt32(0)] = true;
        return isNew;
    }

    /// <summary>The run's new rows have been sent. In the caller's transaction, with the run's own result.</summary>
    public static void Remember(NpgsqlConnection c, NpgsqlTransaction t, long run)
    {
        using var cmd = new NpgsqlCommand("""
            INSERT INTO metra.task_row_sent (view_code, task_id, row_key, written_local, seen_by)
            SELECT r.view_code, r.task_id, x.row_key, x.written_local, r.run_as_user_id
            FROM metra.task_row_run x JOIN metra.task_run r ON r.id = x.run_id JOIN metra.custom_view v ON v.code = r.view_code WHERE x.run_id = @r
            ON CONFLICT (view_code, task_id, row_key) DO UPDATE SET written_local = excluded.written_local, seen_by = excluded.seen_by;
            DELETE FROM metra.task_row_run WHERE run_id = @r;
            """, c, t) { CommandTimeout = 300 };
        cmd.Parameters.AddWithValue("r", run);
        cmd.ExecuteNonQuery();
    }

    public long Count(string view, int task)
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand("SELECT count(*) FROM metra.task_row_sent WHERE view_code = @v AND task_id = @t", c);
        cmd.Parameters.AddWithValue("v", view);
        cmd.Parameters.AddWithValue("t", task);
        return (long)cmd.ExecuteScalar()!;
    }

    /// <summary>Forgets what a task has sent, so its next run sends everything. Not while it is running: that run would put its own rows back.</summary>
    public void Forget(string view, int task, bool deleted = false)
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand("""
            DELETE FROM metra.task_row_sent WHERE view_code = @v AND task_id = @t
            AND (@d OR NOT EXISTS (SELECT 1 FROM metra.task_run r WHERE r.view_code = @v AND r.task_id = @t AND r.status IN ('queued', 'running', 'parked')))
            """, c);
        cmd.Parameters.AddWithValue("v", view);
        cmd.Parameters.AddWithValue("t", task);
        cmd.Parameters.AddWithValue("d", deleted);
        if (cmd.ExecuteNonQuery() == 0 && !deleted && Count(view, task) > 0) throw new InvalidOperationException("The task is running. Wait until it has finished.");
    }
}
