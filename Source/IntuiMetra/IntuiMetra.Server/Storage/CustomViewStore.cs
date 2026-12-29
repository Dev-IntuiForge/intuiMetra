using System.Xml.Linq;
using IntuiMetra.Server.Explore;
using Npgsql;

namespace IntuiMetra.Server.Storage;

/// <summary>A Custom View. Owners limit who sees it (M11); no owners means published, visible
/// to all users. Owners are named entries in metra.owner (users, user groups and locations);
/// names are unique across all three, so a name alone identifies the owner.</summary>
public sealed record CustomViewInfo(string Code, string Name, string? Folder, IReadOnlyList<string> Owners, DateTime ModifiedLocal,
    string RefreshMode = "off", int? RefreshMinutes = null, string Kind = CustomViewKind.Dashboard, bool ReadOnly = false)
{
    public bool IsPublished => Owners.Count == 0;
    /// <summary>A Data Set (M48, M68): a view or SQL with grid layouts, no dashboard XML.</summary>
    public bool IsExplore => Kind == CustomViewKind.Explore;
    /// <summary>
    /// User defined (M49, §5.6a): made at the site, by an AI agent, or contracted and delivered in
    /// a package; its code starts UD_. Any other view came with IntuiMetra: it can be opened, run
    /// and copied (Save as), and its owners and refresh changed, but not saved over, renamed or deleted.
    /// </summary>
    public bool IsUserDefined => Code.StartsWith(CustomViewStore.UserDefinedPrefix, StringComparison.OrdinalIgnoreCase);
    /// <summary>Can be saved over, renamed and deleted: user defined and not set read-only (M49).</summary>
    public bool IsEditable => IsUserDefined && !ReadOnly;
}

/// <summary>A change refused because the Custom View came with IntuiMetra, or is set read-only (M49).</summary>
public sealed class LockedViewException(CustomViewInfo view)
    : InvalidOperationException(view.IsUserDefined
        ? $"\u201C{view.Name}\u201D is set read-only. A designer can set it back in its Settings, or use Save as… to make a copy."
        : $"\u201C{view.Name}\u201D comes with IntuiMetra, so it can't be changed. Use Save as… to make your own copy.")
{
    public CustomViewInfo View { get; } = view;
}

public static class CustomViewKind
{
    public const string Dashboard = "dashboard";
    public const string Explore = "explore";
}

/// <summary>Someone or somewhere that can own a Custom View. Key is the unique owner name;
/// Name describes it; Kind is user, group or location.</summary>
public sealed record OwnerChoice(string Key, string Name, string Kind);

public sealed class CustomViewStore(ServerSettings settings, IntuiMetra.Server.Refresh.DataVersions versions)
{
    /// <summary>The code prefix of user defined Custom Views (M49); codes are upper case.</summary>
    public const string UserDefinedPrefix = "UD_";

    /// <summary>Throws if the view came with IntuiMetra or is set read-only (M49). Unknown codes pass, for the caller's own not-found answer.</summary>
    public CustomViewInfo? EnsureEditable(string code)
    {
        var v = Get(code);
        if (v is { IsEditable: false }) throw new LockedViewException(v);
        return v;
    }

    private NpgsqlConnection Open()
    {
        var c = new NpgsqlConnection(settings.MetadataConnection);
        c.Open();
        return c;
    }

    public IReadOnlyList<CustomViewInfo> List(bool publishedOnly)
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand(
            "SELECT v.code, v.name, v.folder, " +
            "       COALESCE((SELECT array_agg(o.name ORDER BY o.name) FROM metra.custom_view_owner vo " +
            "                 JOIN metra.owner o ON o.id = vo.owner_id WHERE vo.custom_view_code = v.code), '{}'), " +
            "       v.modified_local, v.refresh_mode, v.refresh_minutes, v.kind, v.read_only " +
            "FROM metra.custom_view v " +
            "WHERE (@p = false OR NOT EXISTS (SELECT 1 FROM metra.custom_view_owner o WHERE o.custom_view_code = v.code)) " +
            "ORDER BY v.folder NULLS FIRST, v.name", c);
        cmd.Parameters.AddWithValue("p", publishedOnly);
        using var r = cmd.ExecuteReader();
        var list = new List<CustomViewInfo>();
        while (r.Read())
            list.Add(new CustomViewInfo(r.GetString(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2),
                r.GetFieldValue<string[]>(3), r.GetDateTime(4), r.GetString(5), r.IsDBNull(6) ? null : r.GetInt16(6), r.GetString(7), r.GetBoolean(8)));
        return list;
    }

    /// <summary>
    /// The views someone may see (M45): published views (no owners) for everyone, including the
    /// public PC session (<paramref name="user"/> null); a signed-in user also sees views owned
    /// by them, their groups or a location in their data scope (M50); an administrator sees every view.
    /// </summary>
    public IReadOnlyList<CustomViewInfo> VisibleTo(IntuiMetra.Server.Auth.AppUser? user)
    {
        if (user is null) return List(publishedOnly: true);
        if (user.IsAdmin) return List(publishedOnly: false);
        using var c = Open();
        using var cmd = new NpgsqlCommand(
            "SELECT DISTINCT vo.custom_view_code FROM metra.custom_view_owner vo JOIN metra.owner o ON o.id = vo.owner_id " +
            "WHERE (o.owner_type = 'user' AND o.ref_id = @u) " +
            "   OR (o.owner_type = 'location' AND o.ref_id = ANY(metra.user_scope_sites(@u))) " +
            "   OR (o.owner_type = 'group' AND EXISTS (SELECT 1 FROM metra.user_group_member m WHERE m.app_user_id = @u AND m.user_group_id = o.ref_id))", c);
        cmd.Parameters.AddWithValue("u", user.Id);
        var owned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var r = cmd.ExecuteReader()) while (r.Read()) owned.Add(r.GetString(0));
        return List(false).Where(v => v.IsPublished || owned.Contains(v.Code)).ToList();
    }

    public CustomViewInfo? Get(string code) =>
        List(false).FirstOrDefault(v => string.Equals(v.Code, code, StringComparison.OrdinalIgnoreCase));

    /// <summary>The saved dashboard, our settings included (packages and Edit XML carry them), or null if none
    /// has been saved yet. DevExpress gets it <see cref="ViewSettings.Without"/> them.</summary>
    public XDocument? Load(string code)
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand("SELECT dashboard_xml FROM metra.custom_view WHERE code = @c", c);
        cmd.Parameters.AddWithValue("c", code);
        var xml = cmd.ExecuteScalar() as string;
        return string.IsNullOrEmpty(xml) ? null : XDocument.Parse(xml);
    }

    public void Save(string code, XDocument dashboard)
    {
        EnsureEditable(code);
        using var c = Open();
        using var cmd = new NpgsqlCommand(
            "UPDATE metra.custom_view SET dashboard_xml = @x, modified_local = localtimestamp(0) WHERE code = @c", c);
        cmd.Parameters.AddWithValue("c", code);
        cmd.Parameters.AddWithValue("x", dashboard.ToString());
        if (cmd.ExecuteNonQuery() == 0)
            throw new KeyNotFoundException($"Custom View '{code}' does not exist");
        DashboardChanged(code);
    }

    /// <summary>Saves a design from the designer, which never has our settings: the stored ones are kept,
    /// and their links to its elements brought up to date.</summary>
    public void SaveDesign(string code, XDocument dashboard)
    {
        EnsureEditable(code);
        using var c = Open();
        using var tx = c.BeginTransaction();
        var before = Row(c, tx, code) is { Dashboard: { } xml } ? XDocument.Parse(xml) : null;
        var settings = ViewSettings.Read(before) is { } s ? new XElement(s) : null;
        IntuiMetra.Server.Automation.TaskList.Relink(settings, before, dashboard);
        ViewSettings.Put(dashboard, settings);
        Write(c, tx, code, "dashboard_xml", dashboard.ToString());
        tx.Commit();
        DashboardChanged(code);
    }

    /// <summary>Our settings in a view's definition, or null.</summary>
    public XElement? Settings(string code)
    {
        using var c = Open();
        return SettingsOf(Row(c, null, code));
    }

    /// <summary>Changes a view's settings, leaving its design as it is. The change gets the settings and the
    /// saved dashboard (null for an Explore view), and may throw to save nothing.</summary>
    public void EditSettings(string code, Action<XElement, XDocument?> change)
    {
        EnsureEditable(code);
        using var c = Open();
        using var tx = c.BeginTransaction();
        var row = Row(c, tx, code);
        var settings = SettingsOf(row) is { } s ? new XElement(s) : ViewSettings.New();
        if (row.Explore)
        {
            change(settings, null);
            Write(c, tx, code, "settings_xml", settings.ToString());
        }
        else
        {
            var dashboard = XDocument.Parse(row.Dashboard ?? throw new InvalidOperationException("Design and save this Custom View first."));
            change(settings, dashboard);
            ViewSettings.Put(dashboard, settings);
            Write(c, tx, code, "dashboard_xml", dashboard.ToString());   // the design is the same, so viewers' cached data stays
        }
        tx.Commit();
    }

    /// <summary>Every view that has settings of ours.</summary>
    public List<(CustomViewInfo View, XElement Settings)> WithSettings()
    {
        var found = new Dictionary<string, XElement>();
        using (var c = Open())
        using (var cmd = new NpgsqlCommand("SELECT code, kind = 'explore', dashboard_xml, settings_xml FROM metra.custom_view WHERE settings_xml IS NOT NULL OR strpos(dashboard_xml, '<Custom') > 0", c))
        using (var r = cmd.ExecuteReader())
            while (r.Read())
                if (SettingsOf((r.GetBoolean(1), r.IsDBNull(2) ? null : r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3))) is { } s) found[r.GetString(0)] = s;
        return found.Count == 0 ? [] : List(false).Where(v => found.ContainsKey(v.Code)).Select(v => (v, found[v.Code])).ToList();
    }

    private static XElement? SettingsOf((bool Explore, string? Dashboard, string? Settings) row) =>
        row.Explore ? row.Settings is null ? null : XElement.Parse(row.Settings)
            : string.IsNullOrEmpty(row.Dashboard) ? null : ViewSettings.Read(XDocument.Parse(row.Dashboard));

    /// <summary>A view's stored definition, locked until the transaction ends when there is one.</summary>
    private static (bool Explore, string? Dashboard, string? Settings) Row(NpgsqlConnection c, NpgsqlTransaction? tx, string code)
    {
        using var cmd = new NpgsqlCommand("SELECT kind = 'explore', dashboard_xml, settings_xml FROM metra.custom_view WHERE code = @c" + (tx is null ? "" : " FOR UPDATE"), c, tx);
        cmd.Parameters.AddWithValue("c", code);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) throw new KeyNotFoundException($"Custom View '{code}' does not exist");
        return (r.GetBoolean(0), r.IsDBNull(1) || r.GetString(1).Length == 0 ? null : r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2));
    }

    private static void Write(NpgsqlConnection c, NpgsqlTransaction tx, string code, string column, string text)
    {
        using var cmd = new NpgsqlCommand($"UPDATE metra.custom_view SET {column} = @x, modified_local = localtimestamp(0) WHERE code = @c", c, tx);
        cmd.Parameters.AddWithValue("c", code);
        cmd.Parameters.AddWithValue("x", text);
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// A view's dashboard was replaced: its viewers' cached data is dropped (a new data version in
    /// the cache key, M36), since the new dashboard may read columns or SQL the cache doesn't have.
    /// </summary>
    public void DashboardChanged(string code) => versions.Bump(code);

    /// <summary>A Data Set's view or SQL, and its layouts, or null if it isn't one.</summary>
    public ExploreContent? LoadExplore(string code)
    {
        using var c = Open();
        return Content(c, null, code);
    }

    private static ExploreContent? Content(NpgsqlConnection c, NpgsqlTransaction? tx, string code)
    {
        using var cmd = new NpgsqlCommand("SELECT sql_text, layout_json, settings_xml, main_view, date_column, details_json FROM metra.custom_view WHERE code = @c AND kind = 'explore'" + (tx is null ? "" : " FOR UPDATE"), c, tx);
        cmd.Parameters.AddWithValue("c", code);
        using var r = cmd.ExecuteReader();
        string? Text(int i) => r.IsDBNull(i) ? null : r.GetString(i);
        return r.Read() ? new ExploreContent(Text(0), Text(1), Text(2), Text(3), Text(4), Text(5)) : null;
    }

    /// <summary>Changes a Data Set from what is saved now, so two people's layouts don't undo each other. Its
    /// settings are left as they are.</summary>
    public void EditExplore(string code, Func<ExploreContent, ExploreContent> change)
    {
        EnsureEditable(code);
        using var c = Open();
        using var tx = c.BeginTransaction();
        var now = change(Content(c, tx, code) ?? throw new KeyNotFoundException($"Data Set '{code}' does not exist"));
        using var cmd = new NpgsqlCommand(
            "UPDATE metra.custom_view SET sql_text = @s, layout_json = @l, main_view = @v, date_column = @d, details_json = @e, modified_local = localtimestamp(0) WHERE code = @c", c, tx);
        cmd.Parameters.AddWithValue("c", code);
        ExploreParameters(cmd, now);
        cmd.ExecuteNonQuery();
        tx.Commit();
    }

    public static void ExploreParameters(NpgsqlCommand cmd, ExploreContent content)
    {
        cmd.Parameters.AddWithValue("s", (object?)content.Sql ?? DBNull.Value);
        cmd.Parameters.AddWithValue("l", (object?)content.Layout ?? DBNull.Value);
        cmd.Parameters.AddWithValue("v", (object?)content.MainView ?? DBNull.Value);
        cmd.Parameters.AddWithValue("d", (object?)content.DateColumn ?? DBNull.Value);
        cmd.Parameters.AddWithValue("e", (object?)content.Details ?? DBNull.Value);
    }

    /// <summary>Creates a Data Set (M48). Codes share one name space with dashboards.</summary>
    public string CreateExplore(string name, string? folder, ExploreContent content, IReadOnlyList<string>? owners = null)
    {
        var code = MakeCode(name);
        using var c = Open();
        using var tx = c.BeginTransaction();
        using (var cmd = new NpgsqlCommand(
            "INSERT INTO metra.custom_view (code, name, folder, kind, sql_text, layout_json, settings_xml, main_view, date_column, details_json) VALUES (@c, @n, @f, 'explore', @s, @l, @x, @v, @d, @e)", c, tx))
        {
            cmd.Parameters.AddWithValue("x", (object?)content.Settings ?? DBNull.Value);
            cmd.Parameters.AddWithValue("c", code);
            cmd.Parameters.AddWithValue("n", name);
            cmd.Parameters.AddWithValue("f", (object?)folder ?? DBNull.Value);
            ExploreParameters(cmd, content);
            cmd.ExecuteNonQuery();
        }
        WriteOwners(c, tx, code, owners ?? []);
        tx.Commit();
        return code;
    }

    /// <summary>Custom Views that use the given report view, in dashboard XML or as a Data Set's view or SQL (M48: before it's changed or dropped).</summary>
    public IReadOnlyList<CustomViewInfo> UsingReportView(string viewName)
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand(
            "SELECT code FROM metra.custom_view WHERE dashboard_xml ~* @p OR sql_text ~* @p OR main_view = @v OR details_json ~* @p", c);
        cmd.Parameters.AddWithValue("v", viewName);
        cmd.Parameters.AddWithValue("p", @"\m(report\.)?" + System.Text.RegularExpressions.Regex.Escape(viewName) + @"\M");
        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var r = cmd.ExecuteReader()) while (r.Read()) codes.Add(r.GetString(0));
        return codes.Count == 0 ? [] : List(false).Where(v => codes.Contains(v.Code)).ToList();
    }

    /// <summary>Creates a Custom View. The code is the stable identifier used in URLs (§5.5).</summary>
    public string Create(string name, string? folder, XDocument? dashboard, IReadOnlyList<string>? owners = null)
    {
        var code = MakeCode(name);
        using var c = Open();
        using var tx = c.BeginTransaction();
        using (var cmd = new NpgsqlCommand(
            "INSERT INTO metra.custom_view (code, name, folder, dashboard_xml) VALUES (@c, @n, @f, @x)", c, tx))
        {
            cmd.Parameters.AddWithValue("c", code);
            cmd.Parameters.AddWithValue("n", name);
            cmd.Parameters.AddWithValue("f", (object?)folder ?? DBNull.Value);
            cmd.Parameters.AddWithValue("x", (object?)dashboard?.ToString() ?? DBNull.Value);
            cmd.ExecuteNonQuery();
        }
        WriteOwners(c, tx, code, owners ?? []);
        tx.Commit();
        return code;
    }

    /// <summary>Name, folder, owners and automatic refresh. The code never changes, so links keep working.</summary>
    public bool UpdateSettings(string code, string name, string? folder, IReadOnlyList<string> owners,
        string refreshMode = "off", int? refreshMinutes = null, bool? readOnly = null, string? userId = null, string? userName = null)
    {
        // IntuiMetra's own, and a read-only view staying read-only (M49): owners and refresh are the
        // site's choice; name and folder aren't. Setting read-only back allows a rename at the same time.
        var current = Get(code);
        if (current is not null)
        {
            if (readOnly is not null && readOnly != current.ReadOnly && !current.IsUserDefined)
                throw new LockedViewException(current);
            var lockedAfter = !current.IsUserDefined || (current.ReadOnly && (readOnly ?? true));
            if (lockedAfter && (current.Name != name || current.Folder != folder)) throw new LockedViewException(current);
        }
        using var c = Open();
        using var tx = c.BeginTransaction();
        if (current is not null && readOnly is { } ro && ro != current.ReadOnly)
        {
            using (var set = new NpgsqlCommand("UPDATE metra.custom_view SET read_only = @r WHERE code = @c", c, tx))
            {
                set.Parameters.AddWithValue("r", ro);
                set.Parameters.AddWithValue("c", code);
                set.ExecuteNonQuery();
            }
            LogReadOnly(c, tx, "custom_view", current.Code, ro, userId, userName);
        }
        using (var cmd = new NpgsqlCommand(
            "UPDATE metra.custom_view SET name = @n, folder = @f, refresh_mode = @rm, refresh_minutes = @rmin, " +
            "modified_local = localtimestamp(0) WHERE code = @c", c, tx))
        {
            cmd.Parameters.AddWithValue("rm", refreshMode);
            cmd.Parameters.AddWithValue("rmin", refreshMode == "interval" ? refreshMinutes! : DBNull.Value);
            cmd.Parameters.AddWithValue("c", code);
            cmd.Parameters.AddWithValue("n", name);
            cmd.Parameters.AddWithValue("f", (object?)folder ?? DBNull.Value);
            if (cmd.ExecuteNonQuery() == 0) return false;
        }
        WriteOwners(c, tx, code, owners);
        tx.Commit();
        return true;
    }

    /// <summary>Records a change of the read-only setting (M49): who, when, on or off.</summary>
    public static void LogReadOnly(NpgsqlConnection c, NpgsqlTransaction? tx, string kind, string item, bool readOnly, string? userId, string? userName)
    {
        using var log = new NpgsqlCommand(
            "INSERT INTO metra.read_only_change (item_kind, item, read_only, changed_by, changed_by_name) VALUES (@k, @i, @r, @u, @n)", c, tx);
        log.Parameters.AddWithValue("k", kind);
        log.Parameters.AddWithValue("i", item);
        log.Parameters.AddWithValue("r", readOnly);
        log.Parameters.AddWithValue("u", (object?)userId ?? DBNull.Value);
        log.Parameters.AddWithValue("n", string.IsNullOrWhiteSpace(userName) ? "IntuiMetra Central" : userName);
        log.ExecuteNonQuery();
    }

    private static void WriteOwners(NpgsqlConnection c, NpgsqlTransaction tx, string code, IReadOnlyList<string> owners)
    {
        using (var del = new NpgsqlCommand("DELETE FROM metra.custom_view_owner WHERE custom_view_code = @c", c, tx))
        {
            del.Parameters.AddWithValue("c", code);
            del.ExecuteNonQuery();
        }
        foreach (var owner in owners.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            using var ins = new NpgsqlCommand(
                "INSERT INTO metra.custom_view_owner (custom_view_code, owner_id) " +
                "SELECT @c, id FROM metra.owner WHERE lower(name) = lower(@o)", c, tx);
            ins.Parameters.AddWithValue("c", code);
            ins.Parameters.AddWithValue("o", owner);
            ins.ExecuteNonQuery();
        }
    }

    public bool Delete(string code)
    {
        EnsureEditable(code);
        using var c = Open();
        using var cmd = new NpgsqlCommand("DELETE FROM metra.custom_view WHERE code = @c", c);
        cmd.Parameters.AddWithValue("c", code);
        return cmd.ExecuteNonQuery() == 1;
    }

    /// <summary>Owners whose user, group or location is active, for the owner list. New users,
    /// groups and sites are registered first (metra.sync_owners), each under a unique name.</summary>
    public IReadOnlyList<OwnerChoice> Owners()
    {
        using var c = Open();
        using (var sync = new NpgsqlCommand("SELECT metra.sync_owners()", c)) sync.ExecuteNonQuery();
        using var cmd = new NpgsqlCommand(
            "SELECT o.name, COALESCE(g.name, s.name, u.display_name, o.name), o.owner_type " +
            "FROM metra.owner o " +
            "LEFT JOIN metra.user_group g ON o.owner_type = 'group' AND g.id = o.ref_id " +
            "LEFT JOIN core.site s ON o.owner_type = 'location' AND s.id = o.ref_id " +
            "LEFT JOIN metra.app_user u ON o.owner_type = 'user' AND u.id = o.ref_id " +
            "WHERE (o.owner_type = 'group' AND g.is_active) " +
            "   OR (o.owner_type = 'location' AND s.id IS NOT NULL AND (s.close_date IS NULL OR s.close_date > current_date)) " +
            "   OR (o.owner_type = 'user' AND u.is_active) " +
            "ORDER BY CASE o.owner_type WHEN 'group' THEN 1 WHEN 'location' THEN 2 ELSE 3 END, lower(o.name)", c);
        using var r = cmd.ExecuteReader();
        var list = new List<OwnerChoice>();
        while (r.Read()) list.Add(new OwnerChoice(r.GetString(0), r.GetString(1), r.GetString(2)));
        return list;
    }

    /// <summary>
    /// The Custom Views whose dashboards read data the given tables or views feed (M36): the
    /// database traces the entities through views and functions to the reporting views, then
    /// the views whose dashboard XML names one of those reporting views.
    /// </summary>
    public IReadOnlyList<(string Code, string RefreshMode)> ViewsReading(IReadOnlyList<string> entities)
    {
        using var c = Open();
        var reportViews = new List<string>();
        using (var cmd = new NpgsqlCommand("SELECT v FROM metra.report_views_reading(@e) v", c))
        {
            cmd.Parameters.AddWithValue("e", entities.ToArray());
            using var r = cmd.ExecuteReader();
            while (r.Read()) reportViews.Add(r.GetString(0));
        }
        if (reportViews.Count == 0) return [];
        // "report.sales_daily" matches the XML as report.sales_daily or, in hand-written SQL, sales_daily.
        var patterns = reportViews.Select(v => @"\m(report\.)?" + v["report.".Length..] + @"\M").ToArray();
        using var find = new NpgsqlCommand(
            "SELECT code, refresh_mode FROM metra.custom_view WHERE dashboard_xml ~* ANY(@p) OR sql_text ~* ANY(@p) ORDER BY code", c);
        find.Parameters.AddWithValue("p", patterns);
        using var fr = find.ExecuteReader();
        var list = new List<(string, string)>();
        while (fr.Read()) list.Add((fr.GetString(0), fr.GetString(1)));
        return list;
    }

    public string MakeCode(string name)
    {
        // Every view made here is user defined (M49): UD_ + the name, e.g. UD_SALES_BY_WEEK.
        // Each run of other characters (', ' say) becomes one underscore.
        var baseCode = System.Text.RegularExpressions.Regex.Replace(name.ToUpperInvariant(), @"[^\p{L}\p{Nd}]+", "_").Trim('_');
        if (baseCode.StartsWith(UserDefinedPrefix, StringComparison.Ordinal)) baseCode = baseCode[UserDefinedPrefix.Length..].TrimStart('_');
        if (baseCode.Length == 0) baseCode = "VIEW";
        if (baseCode.Length > 32) baseCode = baseCode[..32];
        baseCode = UserDefinedPrefix + baseCode;
        var existing = List(false).Select(v => v.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var code = baseCode;
        for (var i = 2; existing.Contains(code); i++) code = $"{baseCode}_{i}";
        return code;
    }
}
