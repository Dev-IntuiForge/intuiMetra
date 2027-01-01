using IntuiMetra.Server.Explore;
using IntuiMetra.Server.Scope;
using Npgsql;

namespace IntuiMetra.Server.Picker;

/// <summary>
/// The field picker (M54, §4.10): the canned queries an unskilled user chooses from, their fields in
/// plain words, and the default captions a user saves. The page builds the data source and grid; this
/// only describes what there is. Canned queries are rows in metra.canned_query over a report view; the
/// site's own ud_ views are offered too, described from their columns.
/// </summary>
public sealed class PickerService(ServerSettings settings, ScopeService scope)
{
    public const string OwnFolder = "My views";

    public sealed record Condition(string Column, string Operator, string Value, bool Numeric);
    /// <summary>Caption is null when no default is set: the page falls back to the field name.</summary>
    public sealed record Field(string Name, string? Caption, string? Description, string? Group, string Role, string Type, string? Format, string Summary);
    public sealed record Query(string Code, string Name, string? Folder, string? Description, string View, Condition? Filter, IReadOnlyList<Field> Fields);
    public sealed record NewCaption(string? Column, string? Caption);

    private sealed record ViewColumn(string Name, string Type, string? Comment);
    private sealed record FieldInfo(string? Group, string Role, string? Format, string Summary, int Order);

    private NpgsqlConnection Metadata()
    {
        var c = new NpgsqlConnection(settings.MetadataConnection);
        c.Open();
        return c;
    }

    public IReadOnlyList<Query> Queries()
    {
        var views = Views();
        var list = new List<Query>();
        using var c = Metadata();
        try
        {
            var details = new Dictionary<(string View, string Column), FieldInfo>();
            using (var cmd = new NpgsqlCommand("SELECT view_name, column_name, field_group, role, format, default_summary, sort_order FROM metra.view_field", c))
            using (var r = cmd.ExecuteReader())
                while (r.Read())
                    details[(r.GetString(0), r.GetString(1))] = new FieldInfo(Text(r, 2), r.GetString(3), Text(r, 4), r.GetString(5), r.GetInt32(6));

            // The default language only, so far. A caption for this view wins over one for every view.
            var captions = new Dictionary<(string View, string Column), string>();
            using (var cmd = new NpgsqlCommand("SELECT coalesce(view_name, ''), column_name, caption FROM metra.column_caption WHERE language_code IS NULL", c))
            using (var r = cmd.ExecuteReader())
                while (r.Read()) captions[(r.GetString(0), r.GetString(1))] = r.GetString(2);

            IReadOnlyList<Field> Fields(string view) => views[view].Columns
                .Select((col, i) =>
                {
                    var known = details.TryGetValue((view, col.Name), out var d);
                    d ??= Guess(col);
                    var caption = captions.TryGetValue((view, col.Name), out var own) ? own : captions.GetValueOrDefault(("", col.Name));
                    return (Order: known ? d.Order : 1000 + i, Field: new Field(col.Name, caption, col.Comment, d.Group, d.Role, Kind(col.Type), d.Format, d.Summary));
                })
                .OrderBy(x => x.Order).Select(x => x.Field).ToList();

            using (var cmd = new NpgsqlCommand("""
                SELECT code, name, folder, description, view_name, filter_column, filter_operator, filter_value
                FROM metra.canned_query WHERE is_active ORDER BY sort_order, name
                """, c))
            using (var r = cmd.ExecuteReader())
                while (r.Read())
                {
                    var view = r.GetString(4);
                    if (!views.TryGetValue(view, out var v)) continue;   // its view isn't in this database (or can't be read)
                    Condition? filter = null;
                    if (Text(r, 5) is { } column)
                    {
                        // Without its condition a query would show the wrong rows, so leave it out instead.
                        if (v.Columns.FirstOrDefault(x => x.Name == column) is not { } on) continue;
                        filter = new Condition(column, r.GetString(6), r.GetString(7), Kind(on.Type) == "number");
                    }
                    list.Add(new Query(r.GetString(0), r.GetString(1), Text(r, 2), Text(r, 3), view, filter, Fields(view)));
                }

            var hidden = new HashSet<string>();   // Show in dashboards unticked (M68)
            using (var cmd = new NpgsqlCommand("SELECT view_name FROM metra.ud_view WHERE NOT show_in_dashboards", c))
            using (var r = cmd.ExecuteReader()) while (r.Read()) hidden.Add(r.GetString(0));
            foreach (var (name, v) in views.Where(v => v.Key.StartsWith(ExploreService.Prefix, StringComparison.Ordinal) && !hidden.Contains(v.Key) && list.All(q => q.View != v.Key)))
                list.Add(new Query(name.ToUpperInvariant(), name[ExploreService.Prefix.Length..], OwnFolder, v.Comment, name, null, Fields(name)));
        }
        catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.UndefinedTable or PostgresErrorCodes.InsufficientPrivilege)
        {
            throw new ExploreService.Problem("The field picker's tables aren't in this database yet. Run Database/field_picker.sql, then try again.", 503);
        }
        return list;
    }

    /// <summary>Saves default captions by field name, for every view (Jeff: against the field name).
    /// They fill a caption in the next time the field is picked, and the viewer and Data Sets use them wherever a field has none of its own (M37); nothing saved changes.</summary>
    public void SaveCaptions(IReadOnlyList<NewCaption>? captions, string? by)
    {
        if (captions is not { Count: > 0 }) return;
        var known = Views().Values.SelectMany(v => v.Columns).Select(x => x.Name).ToHashSet();
        foreach (var x in captions)
        {
            if (string.IsNullOrWhiteSpace(x.Column) || !known.Contains(x.Column)) throw new ExploreService.Problem($"There is no field called “{x.Column}”.");
            if (string.IsNullOrWhiteSpace(x.Caption)) throw new ExploreService.Problem($"Enter a caption for “{x.Column}”.");
            if (x.Caption.Trim().Length > 100) throw new ExploreService.Problem("A caption can be up to 100 characters.");
        }
        using var c = Metadata();
        using var tx = c.BeginTransaction();
        foreach (var x in captions)
        {
            using var cmd = new NpgsqlCommand("""
                INSERT INTO metra.column_caption (column_name, caption, modified_by) VALUES ($1, $2, $3)
                ON CONFLICT (column_name, view_name, language_code)
                DO UPDATE SET caption = EXCLUDED.caption, modified_by = EXCLUDED.modified_by, modified_local = localtimestamp(0)
                """, c, tx);
            cmd.Parameters.AddWithValue(x.Column!);
            cmd.Parameters.AddWithValue(x.Caption!.Trim());
            cmd.Parameters.AddWithValue((object?)by ?? DBNull.Value);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    /// <summary>The report views the dashboard login can read.</summary>
    private Dictionary<string, (string? Comment, List<ViewColumn> Columns)> Views()
    {
        using var c = new NpgsqlConnection(scope.Reporting());
        c.Open();
        using var cmd = new NpgsqlCommand("""
            SELECT c.relname, obj_description(c.oid, 'pg_class'), a.attname, format_type(a.atttypid, NULL), col_description(c.oid, a.attnum)
            FROM pg_class c
            JOIN pg_namespace n ON n.oid = c.relnamespace
            JOIN pg_attribute a ON a.attrelid = c.oid AND a.attnum > 0 AND NOT a.attisdropped
            WHERE n.nspname = 'report' AND c.relkind IN ('v', 'm') AND has_table_privilege(c.oid, 'SELECT')
            ORDER BY c.relname, a.attnum
            """, c);
        using var r = cmd.ExecuteReader();
        var views = new Dictionary<string, (string? Comment, List<ViewColumn> Columns)>();
        while (r.Read())
        {
            if (!views.TryGetValue(r.GetString(0), out var v)) views[r.GetString(0)] = v = (Text(r, 1), []);
            v.Columns.Add(new ViewColumn(r.GetString(2), r.GetString(3), Text(r, 4)));
        }
        return views;
    }

    /// <summary>A field nobody has described: decimals are amounts; whole numbers too, unless named as a number of something (document_no, site_id).</summary>
    private static FieldInfo Guess(ViewColumn c)
    {
        var number = Kind(c.Type) == "number" && !c.Name.EndsWith("_id") && !c.Name.EndsWith("_no") && !c.Name.EndsWith("_code");
        return new FieldInfo(null, number ? "measure" : "dimension", null, "Sum", 0);
    }

    private static string Kind(string type) => type switch
    {
        "smallint" or "integer" or "bigint" or "numeric" or "real" or "double precision" => "number",
        "date" => "date",
        _ when type.StartsWith("timestamp") => "datetime",
        "boolean" => "boolean",
        _ => "text",
    };

    private static string? Text(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
}
