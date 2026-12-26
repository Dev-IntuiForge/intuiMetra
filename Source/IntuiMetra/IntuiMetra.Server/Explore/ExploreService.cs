using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using IntuiMetra.Server.Dashboards;
using IntuiMetra.Server.Storage;
using Npgsql;

namespace IntuiMetra.Server.Explore;

/// <summary>
/// Explore (M48, §4.9): runs SQL read-only as the dashboard login, lists what it can read, and
/// saves the site's own views as report.ud_* through the author login (M47, §7.1a).
/// </summary>
public sealed class ExploreService(ServerSettings settings, CustomViewStore views, IntuiMetra.Server.Scope.ScopeService scope, ILogger<ExploreService> log)
{
    public const string Prefix = "ud_";
    public const int DefaultRows = 10_000, MaxRows = 100_000;
    /// <summary>For a file (M62). Past this a task fails: a file is never cut short.</summary>
    public const int FileRows = 1_000_000;
    public const int TimeoutSeconds = 120;
    private const string WrapStart = "SELECT * FROM (\n";

    /// <summary>A refusal or a PostgreSQL error, for the page. Position is 1-based in the SQL as sent.</summary>
    public sealed class Problem(string message, int status = 400, int? position = null, string? detail = null, string? hint = null) : Exception(message)
    {
        public int Status { get; } = status;
        public int? Position { get; } = position;
        public string? Detail { get; } = detail;
        public string? Hint { get; } = hint;
    }

    public sealed record Column(string Name, string Type, string DataType);
    public sealed record Result(IReadOnlyList<Column> Columns, IReadOnlyList<object?[]> Rows, bool Truncated, long Milliseconds);

    // ---- running SQL ----

    /// <summary>
    /// Runs one SELECT as the read-only dashboard login, inside a read-only transaction, wrapped as
    /// a subquery so only a query can run and the row count is capped. The time limit is a cancel
    /// from Npgsql, which the SQL itself can't turn off.
    /// </summary>
    public Result Run(string? sql, int? maxRows = null, Period? period = null, bool forFile = false)
    {
        if (SqlText.CheckSingle(sql, out var body) is { } bad) throw new Problem(bad);
        var limit = forFile ? FileRows : Math.Clamp(maxRows ?? DefaultRows, 0, MaxRows);   // 0: check the query and its columns only
        // Dates (M59). Without a period the SQL can only be checked.
        var bound = DateRanges.Bind(body);
        if (bound.UsesDates && period is null && limit > 0) throw new Problem("This SQL uses the date range (@DateRange), so choose one with Dates first.");
        period ??= new(DateRanges.Default);
        var watch = Stopwatch.StartNew();
        using var c = new NpgsqlConnection(scope.Reporting());
        c.Open();
        using var tx = c.BeginTransaction();
        using (var ro = new NpgsqlCommand("SET TRANSACTION READ ONLY", c, tx)) ro.ExecuteNonQuery();
        using var cmd = new NpgsqlCommand($"{WrapStart}{bound.Sql}\n) AS explore LIMIT {(limit == 0 ? 0 : limit + 1)}", c, tx) { CommandTimeout = TimeoutSeconds };
        if (bound.UsesDates) foreach (var p in DateRanges.Values(period)) cmd.Parameters.Add(p);
        try
        {
            using var r = cmd.ExecuteReader();
            var columns = Enumerable.Range(0, r.FieldCount)
                .Select(i => new Column(r.GetName(i), r.GetDataTypeName(i), r.GetDataTypeName(i) == "date" ? "date" : DataType(r.GetFieldType(i)))).ToList();
            var rows = new List<object?[]>();
            var truncated = false;
            while (r.Read())
            {
                if (rows.Count == limit) { truncated = true; break; }
                var row = new object?[r.FieldCount];
                for (var i = 0; i < row.Length; i++) row[i] = Value(r, i);
                rows.Add(row);
            }
            return new Result(columns, rows, truncated, watch.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            var told = Translate(ex, WrapStart.Length);
            throw told is Problem p ? new Problem(p.Message, p.Status, bound.Written(p.Position), p.Detail, p.Hint) : told;
        }
    }

    private static string DataType(Type t) =>
        t == typeof(bool) ? "boolean"
        : t == typeof(DateTime) || t == typeof(DateTimeOffset) ? "datetime"
        : t == typeof(DateOnly) ? "date"
        : t == typeof(short) || t == typeof(int) || t == typeof(long) || t == typeof(decimal) || t == typeof(float) || t == typeof(double) ? "number"
        : "string";

    private static object? Value(NpgsqlDataReader r, int i)
    {
        if (r.IsDBNull(i)) return null;
        object v;
        try { v = r.GetValue(i); }
        catch (InvalidCastException) { return r.GetProviderSpecificValue(i)?.ToString(); }   // e.g. numeric beyond decimal
        return v switch
        {
            DateTime d when d.TimeOfDay == TimeSpan.Zero && r.GetDataTypeName(i) == "date" => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            DateTime d => d.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
            DateTimeOffset d => d.LocalDateTime.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
            DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            bool or short or int or long or decimal or float or double or string => v,
            byte[] b => $"({b.Length} bytes)",
            Array a => string.Join(", ", a.Cast<object?>()),
            _ => v.ToString(),
        };
    }

    private static Exception Translate(Exception ex, int offset)
    {
        if (ex is Problem) return ex;
        if (ex is PostgresException pg)
        {
            if (pg.SqlState == "57014") return new Problem($"Stopped: the query ran longer than {TimeoutSeconds / 60} minutes.");
            int? pos = pg.Position > offset ? pg.Position - offset : null;
            return new Problem(pg.MessageText, 400, pos, pg.Detail, pg.Hint);
        }
        if (ex is NpgsqlException { InnerException: TimeoutException })
            return new Problem($"Stopped: the query ran longer than {TimeoutSeconds / 60} minutes.");
        return ex;
    }

    // ---- what Explore can read ----

    public sealed record CatalogColumn(string Name, string Type, string? Comment);
    public sealed record CatalogObject(string Schema, string Name, string Kind, string? Comment, bool Own, IReadOnlyList<CatalogColumn> Columns);

    /// <summary>The report views and core tables the dashboard login can read, with columns and comments.</summary>
    public IReadOnlyList<CatalogObject> Catalog()
    {
        using var c = new NpgsqlConnection(scope.Reporting());
        c.Open();
        using var cmd = new NpgsqlCommand("""
            SELECT n.nspname, c.relname,
                   CASE c.relkind WHEN 'v' THEN 'view' WHEN 'm' THEN 'view' ELSE 'table' END,
                   obj_description(c.oid, 'pg_class'),
                   pg_get_userbyid(c.relowner) = 'intuimetra_author' AND c.relname LIKE 'ud\_%',
                   a.attname, format_type(a.atttypid, a.atttypmod), col_description(c.oid, a.attnum)
            FROM pg_class c
            JOIN pg_namespace n ON n.oid = c.relnamespace
            JOIN pg_attribute a ON a.attrelid = c.oid AND a.attnum > 0 AND NOT a.attisdropped
            WHERE n.nspname IN ('report', 'core') AND c.relkind IN ('r', 'p', 'v', 'm', 'f')
              AND NOT c.relispartition
              AND has_table_privilege(c.oid, 'SELECT')
            ORDER BY CASE n.nspname WHEN 'report' THEN 0 ELSE 1 END, c.relname, a.attnum
            """, c);
        using var r = cmd.ExecuteReader();
        var list = new List<CatalogObject>();
        CatalogObject? cur = null;
        List<CatalogColumn>? cols = null;
        while (r.Read())
        {
            var schema = r.GetString(0); var name = r.GetString(1);
            if (cur is null || cur.Schema != schema || cur.Name != name)
            {
                cols = [];
                cur = new CatalogObject(schema, name, r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3), r.GetBoolean(4), cols);
                list.Add(cur);
            }
            cols!.Add(new CatalogColumn(r.GetString(5), r.GetString(6), r.IsDBNull(7) ? null : r.GetString(7)));
        }
        return list;
    }

    // ---- the site's own views: report.ud_* ----

    public sealed record UdView(string Name, string ViewName, string? Description, string Sql, string MadeBy, DateTime? ModifiedLocal, bool ReadOnly = false);

    /// <summary>The site's own views (owned by the author login), name shown without the prefix.</summary>
    public IReadOnlyList<UdView> UdViews()
    {
        var own = new List<(string View, string Def, string? Comment)>();
        using (var c = new NpgsqlConnection(scope.Reporting()))
        {
            c.Open();
            using var cmd = new NpgsqlCommand("""
                SELECT c.relname, pg_get_viewdef(c.oid, true), obj_description(c.oid, 'pg_class')
                FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
                WHERE n.nspname = 'report' AND c.relkind = 'v' AND c.relname LIKE 'ud\_%'
                  AND pg_get_userbyid(c.relowner) = 'intuimetra_author'
                ORDER BY c.relname
                """, c);
            using var r = cmd.ExecuteReader();
            while (r.Read()) own.Add((r.GetString(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2)));
        }
        var saved = new Dictionary<string, (string Sql, string MadeBy, DateTime Modified, bool ReadOnly)>();
        using (var c = new NpgsqlConnection(settings.MetadataConnection))
        {
            c.Open();
            using var cmd = new NpgsqlCommand("SELECT view_name, sql_text, made_by, modified_local, read_only FROM metra.ud_view", c);
            using var r = cmd.ExecuteReader();
            while (r.Read()) saved[r.GetString(0)] = (r.GetString(1), r.GetString(2), r.GetDateTime(3), r.GetBoolean(4));
        }
        return own.Select(v => saved.TryGetValue(v.View, out var s)
                ? new UdView(v.View[Prefix.Length..], v.View, v.Comment, s.Sql, s.MadeBy, s.Modified, s.ReadOnly)
                : new UdView(v.View[Prefix.Length..], v.View, v.Comment, v.Def.Trim(), "user", null))
            .ToList();
    }

    /// <summary>"Sales by week" or "ud_sales_by_week" becomes ud_sales_by_week; null if it can't be a name.</summary>
    public static string? ViewName(string? name)
    {
        var n = Regex.Replace((name ?? "").Trim().ToLowerInvariant(), @"[\s\-]+", "_");
        if (n.StartsWith(Prefix, StringComparison.Ordinal)) n = n[Prefix.Length..];
        return Regex.IsMatch(n, "^[a-z][a-z0-9_]{0,59}$") ? Prefix + n : null;
    }

    /// <summary>
    /// Saves SQL as report.ud_name (Save as view, M48). The SQL is checked by running it read-only
    /// first, so errors point into it. An existing view is replaced only when asked; when its columns
    /// change, PostgreSQL needs it dropped first, which is refused while a Custom View or another
    /// view uses it.
    /// </summary>
    public UdView SaveView(string? name, string? sql, string? description, bool replace, string madeBy, string? userId)
    {
        var view = ViewName(name) ?? throw new Problem("A view name starts with a letter and has only letters, digits and underscores (up to 60).");
        if (SqlText.CheckSingle(sql, out var body) is { } bad) throw new Problem(bad);
        if (DateRanges.Uses(body))
            throw new Problem("A view can't take a date range, because PostgreSQL views have no parameters. Leave the dates out of the view (keep the date column) and choose them where it's used, or save this as an Explore view instead.");
        EnsureNotReadOnly(view);
        Run(body, 0);   // checks it as a query, as the dashboards will read it

        using var c = new NpgsqlConnection(scope.Authoring());
        c.Open();
        using var tx = c.BeginTransaction();
        var exists = Scalar<bool>(c, tx,
            "SELECT EXISTS (SELECT 1 FROM pg_views WHERE schemaname = 'report' AND viewname = @v)", ("v", view));
        if (exists && !replace) throw new Problem($"There's already a view called {view[Prefix.Length..]}.", 409);
        var create = $"CREATE OR REPLACE VIEW report.{view} AS\n{body}";
        try
        {
            using (var sp = new NpgsqlCommand("SAVEPOINT replace_view", c, tx)) sp.ExecuteNonQuery();
            Exec(c, tx, create);
        }
        catch (PostgresException pg) when (exists && pg.SqlState is "42P16" or "42804")
        {
            // Columns renamed, removed or retyped: PostgreSQL can only drop and re-create.
            Exec(c, tx, "ROLLBACK TO SAVEPOINT replace_view");
            if (views.UsingReportView(view) is { Count: > 0 } users)
                throw new Problem($"Its columns changed, and {Names(users)} use{(users.Count == 1 ? "s" : "")} it. Save it under a new name, or keep the columns as they were.", 409);
            try { Exec(c, tx, $"DROP VIEW report.{view}"); }
            catch (PostgresException dep) when (dep.SqlState == "2BP01")
            { throw new Problem($"Its columns changed, and other views use it: {dep.Detail ?? dep.MessageText}", 409); }
            Exec(c, tx, $"CREATE VIEW report.{view} AS\n{body}");
        }
        catch (PostgresException pg) when (pg.SqlState == "42501")
        {
            throw new Problem(pg.MessageText.Contains("read-only") ? pg.MessageText : $"{view} comes with IntuiMetra, so it can't be changed. Use Save as my view… to copy it.", 403);
        }
        catch (Exception ex) { throw Translate(ex, $"CREATE OR REPLACE VIEW report.{view} AS\n".Length); }
        var comment = string.IsNullOrWhiteSpace(description) ? "NULL" : "'" + description.Trim().Replace("'", "''") + "'";
        Exec(c, tx, $"COMMENT ON VIEW report.{view} IS {comment}");
        tx.Commit();

        using (var m = new NpgsqlConnection(settings.MetadataConnection))
        {
            m.Open();
            using var up = new NpgsqlCommand("""
                INSERT INTO metra.ud_view (view_name, sql_text, description, made_by, created_by, modified_by)
                VALUES (@v, @s, @d, @m, @u, @u)
                ON CONFLICT (view_name) DO UPDATE SET sql_text = EXCLUDED.sql_text, description = EXCLUDED.description,
                    made_by = EXCLUDED.made_by, modified_by = EXCLUDED.modified_by, modified_local = localtimestamp(0)
                """, m);
            up.Parameters.AddWithValue("v", view);
            up.Parameters.AddWithValue("s", body.Trim());
            up.Parameters.AddWithValue("d", (object?)description?.Trim() ?? DBNull.Value);
            up.Parameters.AddWithValue("m", madeBy);
            up.Parameters.AddWithValue("u", (object?)userId ?? DBNull.Value);
            up.ExecuteNonQuery();
        }
        log.LogInformation("Explore: {User} saved view report.{View} ({MadeBy})", userId, view, madeBy);
        return UdViews().First(v => v.ViewName == view);
    }

    /// <summary>
    /// Save as for a view that isn't the site's own, e.g. one IntuiMetra ships (M49, §5.6a): it can't
    /// be saved over, only copied to report.ud_name, whose SQL can then be worked on in Explore. The
    /// definition is read with an empty search path, so every name in it is schema-qualified.
    /// </summary>
    public UdView CopyView(string? source, string? name, string? description, string? userId)
    {
        var src = (source ?? "").Trim();
        if (src.StartsWith("report.", StringComparison.OrdinalIgnoreCase)) src = src["report.".Length..];
        if (!Regex.IsMatch(src, "^[a-z_][a-z0-9_]{0,62}$")) throw new Problem("No such view.", 404);
        string def; string? comment; string owner;
        using (var c = new NpgsqlConnection(scope.Reporting()))
        {
            c.Open();
            using var tx = c.BeginTransaction();
            Exec(c, tx, "SET LOCAL search_path = pg_catalog");
            using var cmd = new NpgsqlCommand("""
                SELECT pg_catalog.pg_get_viewdef(c.oid, true), pg_catalog.obj_description(c.oid, 'pg_class'), pg_catalog.pg_get_userbyid(c.relowner)
                FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
                WHERE n.nspname = 'report' AND c.relkind = 'v' AND c.relname = @v
                """, c, tx);
            cmd.Parameters.AddWithValue("v", src);
            using var r = cmd.ExecuteReader();
            if (!r.Read()) throw new Problem("No such view.", 404);
            def = r.GetString(0); comment = r.IsDBNull(1) ? null : r.GetString(1); owner = r.GetString(2);
        }
        if (owner == "intuimetra_author" && src.StartsWith(Prefix, StringComparison.Ordinal))
            throw new Problem("That's one of this site's own views: choose it in My views, and use Save as view… there.");
        var saved = SaveView(name, def.Trim().TrimEnd(';').Trim(), string.IsNullOrWhiteSpace(description) ? comment : description, false, "user", userId);
        log.LogInformation("Explore: {User} copied report.{Source} to report.{View}", userId, src, saved.ViewName);
        return saved;
    }

    /// <summary>Drops one of the site's own views, unless a Custom View or another view uses it.</summary>
    public void DropView(string? name, string? userId)
    {
        var view = ViewName(name) ?? throw new Problem("No such view.", 404);
        EnsureNotReadOnly(view);
        if (views.UsingReportView(view) is { Count: > 0 } users)
            throw new Problem($"{Names(users)} use{(users.Count == 1 ? "s" : "")} it. Change or delete {(users.Count == 1 ? "that view" : "those views")} first.", 409);
        using (var c = new NpgsqlConnection(scope.Authoring()))
        {
            c.Open();
            try { Exec(c, null, $"DROP VIEW report.{view}"); }
            catch (PostgresException pg) when (pg.SqlState == "42P01") { throw new Problem("No such view.", 404); }
            catch (PostgresException pg) when (pg.SqlState == "42501") { throw new Problem(pg.MessageText.Contains("read-only") ? pg.MessageText : $"{view} comes with IntuiMetra, so it can't be deleted.", 403); }
            catch (PostgresException pg) when (pg.SqlState == "2BP01") { throw new Problem($"Other views use it: {pg.Detail ?? pg.MessageText}", 409); }
        }
        using (var m = new NpgsqlConnection(settings.MetadataConnection))
        {
            m.Open();
            using var del = new NpgsqlCommand("DELETE FROM metra.ud_view WHERE view_name = @v", m);
            del.Parameters.AddWithValue("v", view);
            del.ExecuteNonQuery();
        }
        log.LogInformation("Explore: {User} dropped view report.{View}", userId, view);
    }

    /// <summary>Refuses a change to a view a designer set read-only (M49). The database refuses it too.</summary>
    private void EnsureNotReadOnly(string view)
    {
        using var m = new NpgsqlConnection(settings.MetadataConnection);
        m.Open();
        using var cmd = new NpgsqlCommand("SELECT read_only FROM metra.ud_view WHERE view_name = @v", m);
        cmd.Parameters.AddWithValue("v", view);
        if (cmd.ExecuteScalar() is true)
            throw new Problem($"{view[Prefix.Length..]} is set read-only. Set it back first (Read-only, beside My views), or save under a new name.", 403);
    }

    /// <summary>
    /// A designer sets one of the site's own views read-only, or back (M49). Logged. A view made
    /// outside Explore (no metra.ud_view row yet) gets one, with PostgreSQL's text of its SQL.
    /// </summary>
    public UdView SetViewReadOnly(string? name, bool readOnly, string? userId, string? userName)
    {
        var view = ViewName(name) ?? throw new Problem("No such view.", 404);
        var own = UdViews().FirstOrDefault(v => v.ViewName == view) ?? throw new Problem("No such view of this site's own.", 404);
        if (own.ReadOnly == readOnly) return own;
        using (var m = new NpgsqlConnection(settings.MetadataConnection))
        {
            m.Open();
            using var tx = m.BeginTransaction();
            using (var up = new NpgsqlCommand("""
                INSERT INTO metra.ud_view (view_name, sql_text, description, read_only, created_by, modified_by)
                VALUES (@v, @s, @d, @r, @u, @u)
                ON CONFLICT (view_name) DO UPDATE SET read_only = EXCLUDED.read_only
                """, m, tx))
            {
                up.Parameters.AddWithValue("v", view);
                up.Parameters.AddWithValue("s", own.Sql);
                up.Parameters.AddWithValue("d", (object?)own.Description ?? DBNull.Value);
                up.Parameters.AddWithValue("r", readOnly);
                up.Parameters.AddWithValue("u", (object?)userId ?? DBNull.Value);
                up.ExecuteNonQuery();
            }
            CustomViewStore.LogReadOnly(m, tx, "view", view, readOnly, userId, userName);
            tx.Commit();
        }
        log.LogInformation("Explore: {User} set report.{View} {State}", userName, view, readOnly ? "read-only" : "editable");
        return UdViews().First(v => v.ViewName == view);
    }

    private static string Names(IReadOnlyList<CustomViewInfo> list) =>
        string.Join(", ", list.Take(5).Select(v => "\u201C" + v.Name + "\u201D")) + (list.Count > 5 ? $" and {list.Count - 5} more" : "");

    private static void Exec(NpgsqlConnection c, NpgsqlTransaction? tx, string sql)
    {
        using var cmd = new NpgsqlCommand(sql, c, tx) { CommandTimeout = TimeoutSeconds };
        cmd.ExecuteNonQuery();
    }

    private static T Scalar<T>(NpgsqlConnection c, NpgsqlTransaction tx, string sql, params (string, object)[] ps)
    {
        using var cmd = new NpgsqlCommand(sql, c, tx);
        foreach (var (n, v) in ps) cmd.Parameters.AddWithValue(n, v);
        return (T)cmd.ExecuteScalar()!;
    }
}
