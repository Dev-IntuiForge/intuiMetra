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
    /// <summary>A Data Set's detail (M68): only its link, line number and own columns, so dashboards aren't offered it.</summary>
    public const string DetailPrefix = "det_";
    public static bool IsDetail(string view) => view.StartsWith(DetailPrefix, StringComparison.Ordinal);
    /// <summary>How the site's own views are listed: ud_ is left off, and det_ isn't, or two could look the same.</summary>
    public static string Label(string view) => view.StartsWith(Prefix, StringComparison.Ordinal) && !IsDetail(view[Prefix.Length..]) ? view[Prefix.Length..] : view;
    public const int DefaultRows = 10_000, MaxRows = 100_000;
    /// <summary>For a file (M62). Past this a task fails: a file is never cut short.</summary>
    public const int FileRows = 1_000_000;
    public const int TimeoutSeconds = 120;
    private const string WrapStart = "SELECT * FROM (\n";

    /// <summary>A refusal or a PostgreSQL error, for the page. Position is 1-based in the SQL as sent.</summary>
    public sealed class Problem(string message, int status = 400, int? position = null, string? detail = null, string? hint = null, bool confirm = false) : Exception(message)
    {
        /// <summary>It can be done anyway, once the person has read this.</summary>
        public bool Confirm { get; } = confirm;
        /// <summary>The detail it is about (its id), when the page has several.</summary>
        public string? Level { get; init; }
        public Problem At(string level) => new(Message, Status, Position, Detail, Hint, Confirm) { Level = level };
        public int Status { get; } = status;
        public int? Position { get; } = position;
        public string? Detail { get; } = detail;
        public string? Hint { get; } = hint;
    }

    public sealed record Match(string? Column, string? Value);
    public sealed record Among(string Column, IReadOnlyCollection<string> Values);

    /// <summary>One view of the data for several queries, so a load that finishes in between can't give an invoice
    /// without its new lines (M68). Reads only.</summary>
    public sealed class Snapshot : IDisposable
    {
        internal NpgsqlConnection Connection { get; }
        internal NpgsqlTransaction Transaction { get; }
        internal Snapshot(string connection)
        {
            Connection = new NpgsqlConnection(connection);
            try
            {
                Connection.Open();
                Transaction = Connection.BeginTransaction(System.Data.IsolationLevel.RepeatableRead);
                using var ro = new NpgsqlCommand("SET TRANSACTION READ ONLY", Connection, Transaction);
                ro.ExecuteNonQuery();
            }
            catch { Connection.Dispose(); throw; }
        }
        public void Dispose() { Transaction.Dispose(); Connection.Dispose(); }
    }
    public Snapshot Begin() => new(scope.Reporting());
    public sealed record Column(string Name, string Type, string DataType);
    public sealed record Result(IReadOnlyList<Column> Columns, IReadOnlyList<object?[]> Rows, bool Truncated, long Milliseconds);

    // ---- running SQL ----

    /// <summary>
    /// Runs one SELECT as the read-only dashboard login, inside a read-only transaction, wrapped as
    /// a subquery so only a query can run and the row count is capped. The time limit is a cancel
    /// from Npgsql, which the SQL itself can't turn off. DateColumn (M68): only rows dated in the period.
    /// Matches: only a detail's rows for one row above it. Among: for many of them at once. Within: read as part of
    /// something larger, from the data as it was when that began.
    /// </summary>
    public Result Run(string? sql, int? maxRows = null, Period? period = null, bool forFile = false, string? dateColumn = null, IReadOnlyList<Match>? matches = null,
        IReadOnlyList<Among>? among = null, Snapshot? within = null)
    {
        if (SqlText.CheckSingle(sql, out var body) is { } bad) throw new Problem(bad);
        var limit = forFile ? FileRows : Math.Clamp(maxRows ?? DefaultRows, 0, MaxRows);   // 0: check the query and its columns only
        // Dates (M59). Without a period the SQL can only be checked.
        var bound = DateRanges.Bind(body);
        if (bound.UsesDates && period is null && limit > 0) throw new Problem("This SQL uses the date range (@DateRange), so choose one with Dates first.");
        period ??= new(DateRanges.Default);
        // Every date: no condition, or rows without a date would go.
        var dated = !string.IsNullOrWhiteSpace(dateColumn) && !DateRanges.IsEvery(period);
        var column = $"explore.{Quoted(dateColumn ?? "")}";
        List<string> conditions = dated ? [$"{column} >= report.period_start($1, $2, $3, $4, $5) AND {column} < report.period_end($1, $2, $3, $4, $5) + 1"] : [];
        var after = bound.UsesDates || dated ? 5 : 0;
        conditions.AddRange((matches ?? []).Select((m, i) => $"explore.{Quoted(m.Column ?? "")} = ${after + i + 1}"));
        after += matches?.Count ?? 0;
        // One list for each column, not a join: the detail's own ORDER BY holds, and an index still helps.
        conditions.AddRange((among ?? []).Select((m, i) => $"explore.{Quoted(m.Column)} = ANY (${after + i + 1})"));
        var linked = (matches ?? []).Select(m => m.Column).Concat((among ?? []).Select(m => m.Column)).ToList();
        var where = conditions.Count == 0 ? "" : " WHERE " + string.Join(" AND ", conditions);
        var watch = Stopwatch.StartNew();
        using var own = within is null ? Begin() : null;
        var (c, tx) = ((within ?? own!).Connection, (within ?? own!).Transaction);
        using var cmd = new NpgsqlCommand($"{WrapStart}{bound.Sql}\n) AS explore{where} LIMIT {(limit == 0 ? 0 : limit + 1)}", c, tx) { CommandTimeout = TimeoutSeconds };
        if (bound.UsesDates || dated) foreach (var p in DateRanges.Values(period)) cmd.Parameters.Add(p);
        // Untyped, so PostgreSQL reads each value as its column's type and an index still helps.
        foreach (var m in matches ?? []) cmd.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Unknown, Value = (object?)m.Value ?? DBNull.Value });
        foreach (var m in among ?? []) cmd.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Unknown, Value = "{" + string.Join(',', m.Values.Select(v => "\"" + v.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"")) + "}" });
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
        catch (PostgresException pg) when (linked.Count > 0 && (pg.Position > WrapStart.Length + bound.Sql.Length || pg.SqlState.StartsWith("22")))
        {
            throw new Problem($"The rows can't be found by {string.Join(" and ", linked)}: {pg.MessageText}. Check the columns that link them.");
        }
        catch (PostgresException pg) when (dated && pg.Position > WrapStart.Length + bound.Sql.Length)
        {
            throw new Problem($"The dates can't be applied to {dateColumn}: {(pg.SqlState == "42703" ? "there is no such column any more" : "it doesn't hold dates")}. Choose the date column again with Dates\u2026");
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
                   pg_get_userbyid(c.relowner) = 'intuimetra_author' AND c.relname ~ '^(ud|det)_',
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

    // ---- the site's own views: report.ud_*, and report.det_* for a Data Set's details ----

    public sealed record UdView(string Name, string ViewName, string? Description, string Sql, string MadeBy, DateTime? ModifiedLocal, bool ReadOnly = false, bool ShowInDashboards = true);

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
                WHERE n.nspname = 'report' AND c.relkind = 'v' AND c.relname ~ '^(ud|det)_'
                  AND pg_get_userbyid(c.relowner) = 'intuimetra_author'
                ORDER BY c.relname
                """, c);
            using var r = cmd.ExecuteReader();
            while (r.Read()) own.Add((r.GetString(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2)));
        }
        var saved = new Dictionary<string, (string Sql, string MadeBy, DateTime Modified, bool ReadOnly, bool Show)>();
        using (var c = new NpgsqlConnection(settings.MetadataConnection))
        {
            c.Open();
            using var cmd = new NpgsqlCommand("SELECT view_name, sql_text, made_by, modified_local, read_only, show_in_dashboards FROM metra.ud_view", c);
            using var r = cmd.ExecuteReader();
            while (r.Read()) saved[r.GetString(0)] = (r.GetString(1), r.GetString(2), r.GetDateTime(3), r.GetBoolean(4), r.GetBoolean(5));
        }
        return own.Select(v => saved.TryGetValue(v.View, out var s)
                ? new UdView(Label(v.View), v.View, v.Comment, s.Sql, s.MadeBy, s.Modified, s.ReadOnly, s.Show)
                : new UdView(Label(v.View), v.View, v.Comment, v.Def.Trim(), "user", null, ShowInDashboards: !IsDetail(v.View)))
            .ToList();
    }

    /// <summary>"Sales by week" or "ud_sales_by_week" becomes ud_sales_by_week; null if it can't be a name.</summary>
    public static string? ViewName(string? name)
    {
        var n = Regex.Replace((name ?? "").Trim().ToLowerInvariant(), @"[\s\-]+", "_");
        if (n.StartsWith(Prefix, StringComparison.Ordinal)) n = n[Prefix.Length..];
        return Regex.IsMatch(n, "^[a-z][a-z0-9_]{0,59}$") ? Prefix + n : null;
    }

    /// <summary>The name of a view there is already: det_items as well as ud_sales_by_week or sales_by_week.</summary>
    public static string? KnownName(string? name) => Regex.IsMatch((name ?? "").Trim(), "^det_[a-z0-9_]{1,59}$") ? name!.Trim() : ViewName(name);

    /// <summary>A view name for a Data Set or one of its details, from its name, that nothing in report has yet, nor
    /// <paramref name="alsoTaken"/>.</summary>
    public string FreeViewName(string name, string prefix = Prefix, IEnumerable<string>? alsoTaken = null)
    {
        var plain = Regex.Replace(name.Trim().ToLowerInvariant(), "[^a-z0-9]+", "_").Trim('_');
        if (plain.StartsWith(prefix, StringComparison.Ordinal)) plain = plain[prefix.Length..];
        if (plain.Length == 0 || !char.IsAsciiLetter(plain[0])) plain = ("set_" + plain).Trim('_');
        if (plain.Length > 50) plain = plain[..50].Trim('_');
        var taken = Catalog().Where(o => o.Schema == "report").Select(o => o.Name).Concat(alsoTaken ?? []).ToHashSet();
        var free = prefix + plain;
        for (var n = 2; taken.Contains(free); n++) free = $"{prefix}{plain}_{n}";
        return free;
    }

    /// <summary>Saves SQL as report.ud_name (M48, M68); see <see cref="SaveViews"/>.</summary>
    public UdView SaveView(string? name, string? sql, string? description, bool replace, string madeBy, string? userId,
        string? forCode = null, bool confirmed = false, bool? show = null)
    {
        var view = ViewName(name) ?? throw new Problem("A view name starts with a letter and has only letters, digits and underscores (up to 60).");
        SaveViews([new(view, sql, description, replace, madeBy, show)], userId, forCode, confirmed);
        return UdViews().First(v => v.ViewName == view);
    }

    /// <summary>One view to save. Level: the detail it's for, if any.</summary>
    public sealed record ViewChange(string View, string? Sql, string? Description, bool Replace, string MadeBy, bool? Show = null, string? Level = null);

    /// <summary>
    /// Saves the site's own views, all of them or none. Each one's SQL is checked by running it read-only first, so
    /// errors point into it. An existing view is replaced only when asked. When other Custom Views than
    /// <paramref name="forCode"/> use one, the person is told which, and which columns they'd lose, and has to
    /// confirm, once for all of them and whatever <paramref name="also"/> asks. The site's own views that read one,
    /// such as flat views, are made again as they were when its columns change, or stop the save if they can't be.
    /// </summary>
    public void SaveViews(IReadOnlyList<ViewChange> changes, string? userId, string? forCode, bool confirmed, IReadOnlyList<string>? also = null)
    {
        if (changes.Count == 0 && (confirmed || also is not { Count: > 0 })) return;
        var there = Catalog().Where(o => o.Schema == "report").Select(o => o.Name).ToHashSet();
        var known = UdViews().ToDictionary(v => v.ViewName);
        var ready = new List<(ViewChange Change, string Body, bool Exists, IReadOnlyList<CustomViewInfo> Users)>();
        var asks = new List<string>(also ?? []);
        var further = new HashSet<string>();   // dashboards that use a view through another
        foreach (var x in changes)
        {
            var view = x.View;
            Problem Bad(string message, int status = 400) => new(message, status) { Level = x.Level };
            if (SqlText.CheckSingle(x.Sql, out var body) is { } bad) throw Bad(bad);
            if (DateRanges.Uses(body))
                throw Bad("A view can't take a date range, because PostgreSQL views have no parameters. Leave the dates out of the view (keep the date column) and choose them where it's used, or save this as a Data Set, which keeps such SQL.");
            try { EnsureNotReadOnly(view); } catch (Problem p) { throw Bad(p.Message, p.Status); }
            IReadOnlyList<Column> columns;   // checks it as a query, as the dashboards will read it
            try { columns = Run(body, 0).Columns; }
            catch (Problem p) when (x.Level is not null) { throw p.At(x.Level); }
            if (columns.GroupBy(c => c.Name).FirstOrDefault(g => g.Count() > 1) is { } twice)
                throw Bad($"Two columns are called {twice.Key}, which a view can't have. Give one another name with AS, such as {twice.Key} AS {twice.Key}_2.");
            var exists = there.Contains(view);
            if (exists && !x.Replace) throw Bad($"There's already a view called {Label(view)}.", 409);
            var users = exists ? views.UsingReportView(view).Where(v => !string.Equals(v.Code, forCode, StringComparison.OrdinalIgnoreCase)).ToList() : [];
            var same = known.TryGetValue(view, out var was) && was.Sql.Trim() == body.Trim();
            foreach (var reader in exists && !same ? ReadersOf(view) : [])
            {
                var through = views.UsingReportView(reader).Where(v => !string.Equals(v.Code, forCode, StringComparison.OrdinalIgnoreCase)).ToList();
                if (through.Count == 0) continue;
                asks.Add(through.Count == 1 ? $"{Names(through)} uses the view {reader}, which reads {view}, and will change too." : $"{Names(through)} use the view {reader}, which reads {view}, and will change too.");
                foreach (var v in through.Where(v => !v.IsExplore)) further.Add(v.Code);
            }
            if (users.Count > 0 && !same)
            {
                var lost = Run($"SELECT * FROM report.{view}", 0).Columns.Where(o => !columns.Any(n => n.Name == o.Name && n.Type == o.Type)).Select(o => o.Name).ToList();
                asks.Add(users.Count == 1 ? $"{Names(users)} also uses the view {view}, and will change too." : $"{Names(users)} also use the view {view}, and will change too.");
                if (lost.Count == 1) asks.Add($"This column is removed, renamed or of another type: {lost[0]}. Anything there that shows it will stop working.");
                if (lost.Count > 1) asks.Add($"These columns are removed, renamed or of another type: {string.Join(", ", lost)}. Anything there that shows them will stop working.");
            }
            ready.Add((x, body, exists, users));
        }
        if (asks.Count > 0 && !confirmed) throw new Problem(string.Join(" ", asks), 409, confirm: true);

        using (var c = new NpgsqlConnection(scope.Authoring()))
        {
            c.Open();
            using var tx = c.BeginTransaction();
            var again = new List<Reader>();   // taken away so that a view they read could change
            foreach (var (x, body, exists, _) in ready)
            {
                try { Create(c, tx, x.View, body, x.Description, exists, again); }
                catch (Problem p) when (x.Level is not null) { throw p.At(x.Level); }
                again.RemoveAll(r => r.Name == x.View);
            }
            foreach (var r in again)
            {
                try { Exec(c, tx, $"CREATE VIEW report.{r.Name} AS\n{r.Definition}"); }
                catch (PostgresException pg)
                {
                    throw new Problem($"The view {r.Name} reads what this changes, and wouldn't work any more: {pg.MessageText}. Change or delete {r.Name} first, or keep the column.", 409);
                }
                Comment(c, tx, r.Name, r.Comment);
            }
            tx.Commit();
        }
        using (var m = new NpgsqlConnection(settings.MetadataConnection))
        {
            m.Open();
            using var tx = m.BeginTransaction();
            foreach (var (x, body, _, _) in ready)
            {
                using var up = new NpgsqlCommand("""
                    INSERT INTO metra.ud_view (view_name, sql_text, description, made_by, created_by, modified_by, show_in_dashboards)
                    VALUES (@v, @s, @d, @m, @u, @u, coalesce(@show, true))
                    ON CONFLICT (view_name) DO UPDATE SET sql_text = EXCLUDED.sql_text, description = EXCLUDED.description,
                        made_by = EXCLUDED.made_by, modified_by = EXCLUDED.modified_by, modified_local = localtimestamp(0),
                        show_in_dashboards = coalesce(@show, metra.ud_view.show_in_dashboards)
                    """, m, tx);
                up.Parameters.Add(new NpgsqlParameter("show", NpgsqlTypes.NpgsqlDbType.Boolean) { Value = (object?)(IsDetail(x.View) ? false : x.Show) ?? DBNull.Value });
                up.Parameters.AddWithValue("v", x.View);
                up.Parameters.AddWithValue("s", body.Trim());
                up.Parameters.AddWithValue("d", (object?)x.Description?.Trim() ?? DBNull.Value);
                up.Parameters.AddWithValue("m", x.MadeBy);
                up.Parameters.AddWithValue("u", (object?)userId ?? DBNull.Value);
                up.ExecuteNonQuery();
            }
            tx.Commit();
        }
        foreach (var code in ready.SelectMany(r => r.Users).Where(v => !v.IsExplore).Select(v => v.Code).Concat(further).Distinct()) views.DashboardChanged(code);   // or they'd keep what the old view gave
        foreach (var (x, _, _, _) in ready) log.LogInformation("Explore: {User} saved view report.{View} ({MadeBy})", userId, x.View, x.MadeBy);
    }

    private sealed record Reader(string Name, bool Own, string Definition, string? Comment);

    /// <summary>The views that read this one, directly or through others, a view before those that read it. The
    /// definitions name every table's schema, so the search path must be pg_catalog alone.</summary>
    private static List<Reader> Readers(NpgsqlConnection c, NpgsqlTransaction tx, string view)
    {
        string path;
        using (var was = new NpgsqlCommand("SELECT current_setting('search_path')", c, tx)) path = (string)was.ExecuteScalar()!;
        void Path(string to) { using var set = new NpgsqlCommand("SELECT pg_catalog.set_config('search_path', $1, true)", c, tx) { Parameters = { new() { Value = to } } }; set.ExecuteNonQuery(); }
        Path("pg_catalog");
        var list = new List<Reader>();
        using (var cmd = new NpgsqlCommand("""
            WITH RECURSIVE r(oid, depth) AS (
                SELECT c.oid, 0 FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace WHERE n.nspname = 'report' AND c.relname = $1
              UNION
                SELECT rw.ev_class, r.depth + 1 FROM r
                JOIN pg_depend d ON d.refclassid = 'pg_class'::regclass AND d.refobjid = r.oid AND d.classid = 'pg_rewrite'::regclass
                JOIN pg_rewrite rw ON rw.oid = d.objid
                WHERE rw.ev_class <> r.oid)
            SELECT c.relname, n.nspname = 'report' AND c.relkind = 'v' AND c.relname ~ '^(ud|det)_' AND pg_get_userbyid(c.relowner) = 'intuimetra_author',
                   pg_get_viewdef(c.oid, true), obj_description(c.oid, 'pg_class')
            FROM (SELECT oid, max(depth) AS depth FROM r GROUP BY oid) r JOIN pg_class c ON c.oid = r.oid JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE r.depth > 0 ORDER BY r.depth, c.relname
            """, c, tx) { Parameters = { new() { Value = view } } })
        using (var r = cmd.ExecuteReader())
            while (r.Read()) list.Add(new(r.GetString(0), r.GetBoolean(1), r.GetString(2).Trim().TrimEnd(';'), r.IsDBNull(3) ? null : r.GetString(3)));
        Path(path);
        return list;
    }

    /// <summary>The site's own views that read this one, directly or through others.</summary>
    public IReadOnlyList<string> ReadersOf(string view)
    {
        using var c = new NpgsqlConnection(scope.Reporting());
        c.Open();
        using var tx = c.BeginTransaction();
        return Readers(c, tx, view).Where(r => r.Own).Select(r => r.Name).ToList();
    }

    private static void Create(NpgsqlConnection c, NpgsqlTransaction tx, string view, string body, string? description, bool exists, List<Reader> again)
    {
        try
        {
            using (var sp = new NpgsqlCommand("SAVEPOINT replace_view", c, tx)) sp.ExecuteNonQuery();
            Exec(c, tx, $"CREATE OR REPLACE VIEW report.{view} AS\n{body}");
        }
        catch (PostgresException pg) when (exists && pg.SqlState is "42P16" or "42804")
        {
            // Columns renamed, removed or retyped: PostgreSQL can only drop and re-create.
            Exec(c, tx, "ROLLBACK TO SAVEPOINT replace_view");
            var readers = Readers(c, tx, view);
            if (readers.FirstOrDefault(r => !r.Own) is { } other) throw new Problem($"Its columns changed, and the view {other.Name} reads it, which isn't one of this site's own.", 409);
            foreach (var r in Enumerable.Reverse(readers))
            {
                try { Exec(c, tx, $"DROP VIEW report.{r.Name}"); }
                catch (PostgresException locked) when (locked.SqlState == "42501") { throw new Problem($"Its columns changed, and the view {r.Name}, which reads it, is set read-only. Set that back first (right-click it in the list of views).", 403); }
            }
            again.InsertRange(0, readers);   // ahead of those taken away before, which may read them
            Exec(c, tx, $"DROP VIEW report.{view}");
            try { Exec(c, tx, $"CREATE VIEW report.{view} AS\n{body}"); }
            catch (PostgresException none) when (none.SqlState == "42P01") { throw ReadsItself(view); }
        }
        catch (PostgresException pg) when (pg.SqlState == "42501")
        {
            throw new Problem(pg.MessageText.Contains("read-only") ? pg.MessageText : $"{view} comes with IntuiMetra, so it can't be changed. Right-click it and choose Copy as my view\u2026 to have one you can change.", 403);
        }
        catch (Exception ex) { throw Translate(ex, $"CREATE OR REPLACE VIEW report.{view} AS\n".Length); }
        try { Exec(c, tx, $"SELECT * FROM report.{view} LIMIT 0"); }
        catch (PostgresException pg) when (pg.SqlState == "42P17") { throw ReadsItself(view); }
        Comment(c, tx, view, description);
    }

    private static void Comment(NpgsqlConnection c, NpgsqlTransaction tx, string view, string? text) =>
        Exec(c, tx, $"COMMENT ON VIEW report.{view} IS {(string.IsNullOrWhiteSpace(text) ? "NULL" : "'" + text.Trim().Replace("'", "''") + "'")}");

    private static string Quoted(string name) => "\"" + name.Replace("\"", "\"\"") + "\"";

    /// <summary>A join of a level and its detail that returns nothing: PostgreSQL then says whether the columns are
    /// there and can be compared.</summary>
    public static string LinkSql(string above, string detail, IReadOnlyList<DetailLink> links) =>
        $"SELECT 1 FROM (\n{above}\n) AS above JOIN (\n{detail}\n) AS detail ON {string.Join(" AND ", links.Select(l => $"above.{Quoted(l.From)} = detail.{Quoted(l.To)}"))} LIMIT 0";

    /// <summary>Stops a detail whose links can't find its rows. Both are SQL that has been checked already.</summary>
    public void CheckLinks(string above, string detail, IReadOnlyList<DetailLink> links, string level, string name)
    {
        Problem Bad(string message) => new(message) { Level = level };
        // PostgreSQL's join ignores the spaces that fill a fixed-length code; looking one up in text doesn't.
        static bool Fixed(string type) => type == "character" || type.StartsWith("character(");
        var (up, down) = (Run(above, 0).Columns, Run(detail, 0).Columns);
        if (links.FirstOrDefault(l => up.Any(c => c.Name == l.From && Fixed(c.Type)) && down.Any(c => c.Name == l.To && !Fixed(c.Type))) is { } padded)
            throw Bad($"{name} can't be linked by {padded.From}, because it has a fixed length there and not in {name}. Cast it to text in the SQL: {padded.From}::text AS {padded.From}.");
        foreach (var (sql, columns, where) in new[] { (above, links.Select(l => l.From), "the rows it belongs to"), (detail, links.Select(l => l.To), name) })
        {
            var has = Run(sql, 0).Columns;
            foreach (var column in columns)
            {
                var found = has.FirstOrDefault(h => h.Name == column) ?? throw Bad($"{name} is linked by {column}, which isn't in {where}. Choose the columns again.");
                if (has.Count(h => h.Name == column) > 1) throw Bad($"Two columns are called {column}. Give one another name with AS, such as {column} AS {column}_2.");
                if (found.DataType == "datetime") throw Bad($"{name} can't be linked by {column}, because it holds a time. Link it by a number or code, such as document_id.");
            }
        }
        var bound = DateRanges.Bind(LinkSql(above, detail, links));
        using var c = new NpgsqlConnection(scope.Reporting());
        c.Open();
        using var cmd = new NpgsqlCommand(bound.Sql, c) { CommandTimeout = TimeoutSeconds };
        if (bound.UsesDates) foreach (var p in DateRanges.Values(new(DateRanges.Default))) cmd.Parameters.Add(p);
        try { cmd.ExecuteNonQuery(); }
        catch (PostgresException pg) { throw Bad($"{name} can't be linked by {string.Join(" and ", links.Select(l => l.From == l.To ? l.From : $"{l.From} = {l.To}"))}: {pg.MessageText}."); }
    }

    private static Problem ReadsItself(string view) => new($"The SQL reads {view}, the view it would replace. Read from the views and tables that one was made from.");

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
            throw new Problem("That's one of this site's own views: open it, and save it as a Data Set of another name.");
        var saved = SaveView(name, def.Trim().TrimEnd(';').Trim(), string.IsNullOrWhiteSpace(description) ? comment : description, false, "user", userId);
        log.LogInformation("Explore: {User} copied report.{Source} to report.{View}", userId, src, saved.ViewName);
        return saved;
    }

    /// <summary>Whether the designer's Add element offers one of the site's own views (M68). A view made outside
    /// Data Sets has no metra.ud_view row yet, and gets one.</summary>
    public void ShowInDashboards(string? name, bool show)
    {
        var view = KnownName(name) ?? throw new Problem("No such view.", 404);
        var own = UdViews().FirstOrDefault(v => v.ViewName == view) ?? throw new Problem("No such view of this site's own.", 404);
        if (IsDetail(view)) throw new Problem($"{view} is a Data Set's detail, which dashboards aren't offered. Save its SQL as a view of its own to use it there.");
        using var m = new NpgsqlConnection(settings.MetadataConnection);
        m.Open();
        using var cmd = new NpgsqlCommand("""
            INSERT INTO metra.ud_view (view_name, sql_text, description, made_by, show_in_dashboards) VALUES (@v, @s, @d, 'user', @w)
            ON CONFLICT (view_name) DO UPDATE SET show_in_dashboards = EXCLUDED.show_in_dashboards
            """, m);
        cmd.Parameters.AddWithValue("v", view);
        cmd.Parameters.AddWithValue("s", own.Sql);
        cmd.Parameters.AddWithValue("d", (object?)own.Description ?? DBNull.Value);
        cmd.Parameters.AddWithValue("w", show);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Drops one of the site's own views, unless a Custom View or another view uses it.</summary>
    public void DropView(string? name, string? userId)
    {
        var view = KnownName(name) ?? throw new Problem("No such view.", 404);
        EnsureNotReadOnly(view);
        if (views.UsingReportView(view) is { Count: > 0 } users)
            throw new Problem(users.Count == 1 ? $"{Names(users)} uses it. Change or delete that view first." : $"{Names(users)} use it. Change or delete those views first.", 409);
        using (var c = new NpgsqlConnection(scope.Authoring()))
        {
            c.Open();
            try { Exec(c, null, $"DROP VIEW report.{view}"); }
            catch (PostgresException pg) when (pg.SqlState == "42P01") { throw new Problem("No such view.", 404); }
            catch (PostgresException pg) when (pg.SqlState == "42501") { throw new Problem(pg.MessageText.Contains("read-only") ? pg.MessageText : $"{view} comes with IntuiMetra, so it can't be deleted.", 403); }
            catch (PostgresException pg) when (pg.SqlState == "2BP01")
            {
                var readers = ReadersOf(view);
                throw new Problem($"Other views use it: {(readers.Count == 0 ? pg.MessageText : string.Join(", ", readers))}", 409);
            }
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
            throw new Problem($"{Label(view)} is set read-only. Set it back first (right-click it in the list of views), or use Save as…", 403);
    }

    /// <summary>
    /// A designer sets one of the site's own views read-only, or back (M49). Logged. A view made
    /// outside Explore (no metra.ud_view row yet) gets one, with PostgreSQL's text of its SQL.
    /// </summary>
    public UdView SetViewReadOnly(string? name, bool readOnly, string? userId, string? userName)
    {
        var view = KnownName(name) ?? throw new Problem("No such view.", 404);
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
        string.Join(", ", list.Take(5).Select(v => "\u201C" + v.Name + "\u201D")) is var names && list.Count > 5 ? $"{names} and {list.Count - 5} more" : names;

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
