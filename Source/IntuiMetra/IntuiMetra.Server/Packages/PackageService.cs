using System.Text.Json;
using System.Text.RegularExpressions;
using IntuiMetra.Server.Explore;
using IntuiMetra.Server.Storage;
using Npgsql;

namespace IntuiMetra.Server.Packages;

/// <summary>
/// Custom View packages (M34, §5.6, with M49 §5.6a): export the site's user defined Custom Views
/// and views to a .impkg file, and install one. Only user defined items travel (UD_ codes, ud_
/// views); IntuiMetra's own are at every site already. An install is checked first (a preview):
/// what's new, what replaces an unchanged earlier install, and what the site changed or made itself
/// under the same name, where it chooses keep, take or (Custom Views) keep both. Views are created
/// in a rolled-back transaction first, so a missing core table or column is reported before
/// anything is installed.
/// </summary>
public sealed class PackageService(ServerSettings settings, CustomViewStore store, ExploreService explore, IntuiMetra.Server.Automation.DestinationStore destinations, ILogger<PackageService> log)
{
    private static readonly SemaphoreSlim Gate = new(1, 1);

    // ---- what this site has ----

    /// <summary>A view of the site's own, with its definition schema-qualified (read with an empty search path).</summary>
    private sealed record OwnView(string Name, string Definition, string? Comment, bool ReadOnly);

    private Dictionary<string, OwnView> OwnViews()
    {
        var readOnly = new HashSet<string>(StringComparer.Ordinal);
        using (var m = new NpgsqlConnection(settings.MetadataConnection))
        {
            m.Open();
            using var cmd = new NpgsqlCommand("SELECT view_name FROM metra.ud_view WHERE read_only", m);
            using var r = cmd.ExecuteReader();
            while (r.Read()) readOnly.Add(r.GetString(0));
        }
        var list = new Dictionary<string, OwnView>(StringComparer.Ordinal);
        using var c = new NpgsqlConnection(settings.ReportingConnection);
        c.Open();
        using var tx = c.BeginTransaction();
        using (var sp = new NpgsqlCommand("SET LOCAL search_path = pg_catalog", c, tx)) sp.ExecuteNonQuery();
        using (var cmd = new NpgsqlCommand("""
            SELECT c.relname, pg_catalog.pg_get_viewdef(c.oid, true), pg_catalog.obj_description(c.oid, 'pg_class')
            FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = 'report' AND c.relkind = 'v' AND c.relname ~ '^(ud|det)_'
              AND pg_catalog.pg_get_userbyid(c.relowner) = 'intuimetra_author'
            """, c, tx))
        using (var r = cmd.ExecuteReader())
            while (r.Read())
                list[r.GetString(0)] = new OwnView(r.GetString(0), Body(r.GetString(1)), r.IsDBNull(2) ? null : r.GetString(2), readOnly.Contains(r.GetString(0)));
        return list;
    }

    private static string Body(string definition) => definition.Trim().TrimEnd(';').Trim();

    /// <summary>For each of the site's own views, the other own views it reads directly (pg_depend).</summary>
    private Dictionary<string, HashSet<string>> ViewDependencies()
    {
        var deps = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        using var c = new NpgsqlConnection(settings.ReportingConnection);
        c.Open();
        using var cmd = new NpgsqlCommand("""
            SELECT DISTINCT v.relname, ref.relname
            FROM pg_class v
            JOIN pg_namespace n ON n.oid = v.relnamespace
            JOIN pg_rewrite rw ON rw.ev_class = v.oid
            JOIN pg_depend d ON d.classid = 'pg_rewrite'::regclass AND d.objid = rw.oid AND d.refclassid = 'pg_class'::regclass
            JOIN pg_class ref ON ref.oid = d.refobjid
            JOIN pg_namespace rn ON rn.oid = ref.relnamespace
            WHERE n.nspname = 'report' AND v.relname ~ '^(ud|det)_' AND rn.nspname = 'report' AND ref.relname ~ '^(ud|det)_' AND ref.oid <> v.oid
            """, c);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            if (!deps.TryGetValue(r.GetString(0), out var set)) deps[r.GetString(0)] = set = new(StringComparer.Ordinal);
            set.Add(r.GetString(1));
        }
        return deps;
    }

    /// <summary>The views (of those given) a Custom View's XML or SQL names.</summary>
    private static IEnumerable<string> Named(string? text, IEnumerable<string> views) =>
        string.IsNullOrEmpty(text) ? [] :
        views.Where(v => Regex.IsMatch(text, $@"(?<![A-Za-z0-9_]){Regex.Escape(v)}(?![A-Za-z0-9_])", RegexOptions.IgnoreCase));

    /// <summary>The views given and every own view they read, a view before the views that read it.</summary>
    private static List<string> InstallOrder(IEnumerable<string> start, Dictionary<string, HashSet<string>> deps)
    {
        var order = new List<string>();
        var done = new HashSet<string>(StringComparer.Ordinal);
        void Visit(string v, HashSet<string> path)
        {
            if (done.Contains(v) || !path.Add(v)) return;
            foreach (var d in deps.GetValueOrDefault(v) ?? []) Visit(d, path);
            path.Remove(v);
            done.Add(v);
            order.Add(v);
        }
        foreach (var s in start.Distinct().OrderBy(x => x, StringComparer.Ordinal)) Visit(s, new(StringComparer.Ordinal));
        return order;
    }

    private string? CustomViewText(CustomViewInfo v) =>
        v.IsExplore ? store.LoadExplore(v.Code) is { } e ? e.Query + "\n" + e.Details : null : store.Load(v.Code)?.ToString();

    private string CustomViewHash(CustomViewInfo v)
    {
        if (v.IsExplore)
        {
            var e = store.LoadExplore(v.Code);
            return PackageFile.ExploreHash(e ?? new("", null));
        }
        return PackageFile.Hash(store.Load(v.Code)?.ToString() ?? "");
    }

    // ---- export ----

    public sealed record ExportPick(string Key, bool? ReadOnly = null);
    public sealed record ExportRequest(Guid? Id, string? Name, string? Version, string? AuthorName, string? AuthorKind,
        string? Description, List<ExportPick>? CustomViews, List<ExportPick>? Views);

    /// <summary>What Export offers: the site's user defined Custom Views and views, what each one
    /// brings with it, and the packages exported before (to make a new version of one).</summary>
    public object Exportable()
    {
        var own = OwnViews();
        var deps = ViewDependencies();
        var customViews = store.List(false).Where(v => v.IsUserDefined).Select(v =>
        {
            var uses = InstallOrder(Named(CustomViewText(v), own.Keys), deps);
            return new { v.Code, v.Name, v.Folder, v.Kind, v.ReadOnly, Uses = uses };
        }).ToList();
        var views = own.Values.OrderBy(v => v.Name).Select(v => new
        {
            v.Name, Label = ExploreService.Label(v.Name), Description = v.Comment, v.ReadOnly,
            Uses = InstallOrder(deps.GetValueOrDefault(v.Name) ?? [], deps),
        }).ToList();
        var exported = new List<object>();
        using (var c = new NpgsqlConnection(settings.MetadataConnection))
        {
            c.Open();
            using var cmd = new NpgsqlCommand("SELECT id, name, version, author_name, author_kind, description, items, exported_by, exported_local FROM metra.package_export ORDER BY exported_local DESC", c);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                exported.Add(new
                {
                    Id = r.GetGuid(0), Name = r.GetString(1), Version = r.GetString(2), AuthorName = r.GetString(3), AuthorKind = r.GetString(4),
                    Description = r.IsDBNull(5) ? null : r.GetString(5), Items = JsonSerializer.Deserialize<JsonElement>(r.GetString(6)),
                    ExportedBy = r.GetString(7), Exported = r.GetDateTime(8),
                });
        }
        return new { customViews, views, exported };
    }

    public (byte[] Bytes, string FileName) Export(ExportRequest req, string user)
    {
        var name = req.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 100) throw new PackageException("Give the package a name (up to 100 characters).");
        var version = req.Version?.Trim();
        if (!PackageFile.ValidVersion(version)) throw new PackageException("Give a version such as 1.0 or 1.2.3.");
        var authorName = req.AuthorName?.Trim();
        if (string.IsNullOrEmpty(authorName) || authorName.Length > 100) throw new PackageException("Give the author's name.");
        if (!PackageFile.AuthorKinds.Contains(req.AuthorKind)) throw new PackageException("Choose what kind of author this is.");
        var cvPicks = req.CustomViews ?? [];
        var viewPicks = req.Views ?? [];
        if (cvPicks.Count == 0 && viewPicks.Count == 0) throw new PackageException("Choose at least one Custom View or view.");

        var id = req.Id ?? Guid.NewGuid();
        if (req.Id is { } earlierId)
        {
            if (LastExport(earlierId) is { } last && PackageFile.CompareVersions(version!, last) <= 0)
                throw new PackageException($"This package was last exported as version {last}: give a newer version.");
            if (InstalledVersion(earlierId) is { } have && PackageFile.CompareVersions(version!, have) <= 0)
                throw new PackageException($"Version {have} of this package is installed here: give a newer version.");
        }

        var own = OwnViews();
        var deps = ViewDependencies();
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        var cvItems = new List<PackageFile.Item>();
        var needed = new List<string>();
        var format = 1;   // older servers can read it, until something needs more
        foreach (var pick in cvPicks)
        {
            var v = store.Get(pick.Key) ?? throw new PackageException($"There's no Custom View {pick.Key}.");
            if (!v.IsUserDefined) throw new PackageException($"\u201C{v.Name}\u201D comes with IntuiMetra: only user defined Custom Views are exported.");
            string file, text;
            if (v.IsExplore)
            {
                var e = store.LoadExplore(v.Code) ?? throw new PackageException($"{v.Name} has nothing saved.");
                file = $"custom-views/{v.Code}.json";
                text = PackageFile.ExploreText(e);
                needed.AddRange(Named(e.Query + "\n" + e.Details, own.Keys));
                format = Math.Max(format, e.Details is not null ? 3 : e.MainView is not null || DataSetLayouts.HasNames(e.Layout) ? 2 : 1);
            }
            else
            {
                var xml = store.Load(v.Code)?.ToString() ?? throw new PackageException($"\u201C{v.Name}\u201D has no saved design yet.");
                file = $"custom-views/{v.Code}.xml";
                text = xml;
                needed.AddRange(Named(xml, own.Keys));
            }
            files[file] = text;
            cvItems.Add(new PackageFile.Item(v.Kind, v.Code, v.Name, v.Folder, null, pick.ReadOnly ?? v.ReadOnly,
                v.RefreshMode, v.RefreshMinutes, file));
        }
        foreach (var pick in viewPicks)
        {
            var key = ExploreService.KnownName(pick.Key);
            if (key is null || !own.ContainsKey(key)) throw new PackageException($"There's no view of this site's own called {pick.Key}.");
            needed.Add(key);
        }
        var viewReadOnly = viewPicks.Where(p => p.ReadOnly is not null)
            .ToDictionary(p => ExploreService.KnownName(p.Key)!, p => p.ReadOnly!.Value, StringComparer.Ordinal);
        var items = new List<PackageFile.Item>();
        var hidden = explore.UdViews().Where(v => !v.ShowInDashboards).Select(v => v.ViewName).ToHashSet();
        foreach (var key in InstallOrder(needed, deps))
        {
            if (ExploreService.IsDetail(key)) format = 3;   // an older server refuses the name
            var v = own[key];
            var file = $"views/{key}.sql";
            files[file] = v.Definition;
            items.Add(new PackageFile.Item("view", key, ExploreService.Label(key), null, v.Comment,
                viewReadOnly.TryGetValue(key, out var ro) ? ro : v.ReadOnly, null, null, file, hidden.Contains(key) ? false : null));
        }
        items.AddRange(cvItems);

        var manifest = new PackageFile.Manifest(PackageFile.Format, format, id, name!, version!,
            new PackageFile.Author(authorName!, req.AuthorKind!), string.IsNullOrWhiteSpace(req.Description) ? null : req.Description.Trim(),
            DateTime.Now, items);
        var bytes = PackageFile.Write(manifest, files);

        using (var c = new NpgsqlConnection(settings.MetadataConnection))
        {
            c.Open();
            using var up = new NpgsqlCommand("""
                INSERT INTO metra.package_export (id, name, version, author_name, author_kind, description, items, exported_by)
                VALUES (@id, @n, @v, @an, @ak, @d, @i, @u)
                ON CONFLICT (id) DO UPDATE SET name = EXCLUDED.name, version = EXCLUDED.version, author_name = EXCLUDED.author_name,
                    author_kind = EXCLUDED.author_kind, description = EXCLUDED.description, items = EXCLUDED.items,
                    exported_by = EXCLUDED.exported_by, exported_local = localtimestamp(0)
                """, c);
            up.Parameters.AddWithValue("id", id);
            up.Parameters.AddWithValue("n", name!);
            up.Parameters.AddWithValue("v", version!);
            up.Parameters.AddWithValue("an", authorName!);
            up.Parameters.AddWithValue("ak", req.AuthorKind!);
            up.Parameters.AddWithValue("d", (object?)manifest.Description ?? DBNull.Value);
            up.Parameters.AddWithValue("i", JsonSerializer.Serialize(new
            {
                customViews = cvPicks.Select(p => new { key = p.Key, readOnly = p.ReadOnly }),
                views = viewPicks.Select(p => new { key = p.Key, readOnly = p.ReadOnly }),
            }));
            up.Parameters.AddWithValue("u", user);
            up.ExecuteNonQuery();
        }
        log.LogInformation("Packages: {User} exported {Name} {Version} ({Items} items)", user, name, version, items.Count);
        var safe = Regex.Replace(name!, @"[^A-Za-z0-9 _\-]+", "").Trim();
        return (bytes, $"{(safe.Length == 0 ? "package" : safe)} {version}{PackageFile.Extension}");
    }

    private string? LastExport(Guid id)
    {
        using var c = new NpgsqlConnection(settings.MetadataConnection);
        c.Open();
        using var cmd = new NpgsqlCommand("SELECT version FROM metra.package_export WHERE id = @id", c);
        cmd.Parameters.AddWithValue("id", id);
        return cmd.ExecuteScalar() as string;
    }

    // ---- preview ----

    public sealed record ItemPreview(string Kind, string Key, string Name, string Type, string Status, string[] Choices,
        string Choice, string Note, bool ReadOnly);
    public sealed record Preview(Guid Id, string Name, string Version, string AuthorName, string AuthorKind, string? Description,
        string? InstalledVersion, string? Warning, List<ItemPreview> Items, List<string> Problems);

    private sealed record Installed(Guid PackageId, string Version, string Hash);

    private static string ItemKind(PackageFile.Item i) => i.Kind == "view" ? "view" : "custom_view";
    private static string DecisionKey(PackageFile.Item i) => ItemKind(i) + ":" + i.Key;

    private Dictionary<string, Installed> InstalledItems()
    {
        var map = new Dictionary<string, Installed>(StringComparer.OrdinalIgnoreCase);
        using var c = new NpgsqlConnection(settings.MetadataConnection);
        c.Open();
        using var cmd = new NpgsqlCommand("SELECT item_kind, item, package_id, version, content_hash FROM metra.package_item", c);
        using var r = cmd.ExecuteReader();
        while (r.Read()) map[r.GetString(0) + ":" + r.GetString(1)] = new Installed(r.GetGuid(2), r.GetString(3), r.GetString(4));
        return map;
    }

    public string? InstalledVersionOf(Guid id) => InstalledVersion(id);

    private string? InstalledVersion(Guid id)
    {
        using var c = new NpgsqlConnection(settings.MetadataConnection);
        c.Open();
        using var cmd = new NpgsqlCommand("SELECT version FROM metra.package_install WHERE id = @id", c);
        cmd.Parameters.AddWithValue("id", id);
        return cmd.ExecuteScalar() as string;
    }

    /// <summary>Views named ud_… in report that the author login doesn't own (none should exist).</summary>
    private HashSet<string> ForeignUdViews()
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        using var c = new NpgsqlConnection(settings.ReportingConnection);
        c.Open();
        using var cmd = new NpgsqlCommand("""
            SELECT c.relname FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = 'report' AND c.relname ~ '^(ud|det)_' AND pg_get_userbyid(c.relowner) <> 'intuimetra_author'
            """, c);
        using var r = cmd.ExecuteReader();
        while (r.Read()) set.Add(r.GetString(0));
        return set;
    }

    /// <summary>What installing the package would do, with the choices for each item, and anything
    /// that stops it installing. Nothing is changed.</summary>
    public Preview Check(PackageFile p, IReadOnlyDictionary<string, string>? decisions = null)
    {
        var m = p.Info;
        var installedVersion = InstalledVersion(m.Id);
        string? warning = null;
        if (installedVersion is not null)
        {
            var cmp = PackageFile.CompareVersions(m.Version, installedVersion);
            warning = cmp < 0 ? $"Version {installedVersion} of this package is installed; this is an older version ({m.Version})."
                : cmp == 0 ? $"Version {m.Version} of this package is installed already." : null;
        }
        var own = OwnViews();
        var foreign = ForeignUdViews();
        var installed = InstalledItems();
        var items = new List<ItemPreview>();
        var known = destinations.Known();
        foreach (var i in m.Items)
        {
            var dkey = DecisionKey(i);
            string status, note; string[] choices;
            var type = i.Kind switch { "view" => "View", "explore" => "Data Set", _ => "Dashboard" };
            installed.TryGetValue(dkey, out var inst);
            if (i.Kind == "view")
            {
                if (ExploreService.KnownName(i.Key) != i.Key || foreign.Contains(i.Key))
                { status = "refused"; choices = []; note = $"{i.Key} isn't a user defined view name (ud_… or det_…), so it can't be installed."; }
                else if (!own.TryGetValue(i.Key, out var local))
                { status = "new"; choices = ["install"]; note = "New view."; }
                else (status, choices, note) = Compare(inst, m, PackageFile.Hash(local.Definition), isView: true, kindMatches: true);
            }
            else
            {
                if (!Regex.IsMatch(i.Key, "^UD_[A-Z0-9_]{1,37}$"))
                { status = "refused"; choices = []; note = $"{i.Key} isn't a user defined Custom View code (UD_…), so it can't be installed."; }
                else if (store.Get(i.Key) is not { } local)
                { status = "new"; choices = ["install"]; note = "New Custom View."; }
                else (status, choices, note) = Compare(inst, m, CustomViewHash(local), isView: false, kindMatches: local.Kind == i.Kind);
            }
            var choice = choices.Length == 0 ? "none"
                : decisions?.TryGetValue(dkey, out var d) == true && choices.Contains(d) ? d : choices[0];
            if (choice is "install" or "take" or "both") note += MissingNames(p, i, known);
            items.Add(new ItemPreview(ItemKind(i), i.Key, i.Name, type, status, choices, choice, note, i.ReadOnly));
        }
        var problems = Validate(p, items);
        return new Preview(m.Id, m.Name, m.Version, m.Author.Name, m.Author.Kind, m.Description, installedVersion, warning, items, problems);
    }

    /// <summary>The email lists, FTP sites and folders a Custom View's tasks name that this site hasn't set up:
    /// it installs, and those tasks wait until they exist.</summary>
    private static string MissingNames(PackageFile p, PackageFile.Item i, Func<string, string, bool> known)
    {
        if (i.Kind == "view") return "";
        try
        {
            var settings = i.Kind == "explore" ? PackageFile.ReadExplore(p.Text(i)).Settings is { } s ? ViewSettings.Parse(s) : null : ViewSettings.Read(System.Xml.Linq.XDocument.Parse(p.Text(i)));
            var missing = IntuiMetra.Server.Automation.TaskList.Read(settings).SelectMany(t => t.Steps ?? [])
                .Where(s => s.Kind is "email" or "ftp" or "folder" && !string.IsNullOrWhiteSpace(s.To) && !known(s.Kind, s.To))
                .Select(s => $"{s.Kind switch { "email" => "email list", "ftp" => "FTP site", _ => "folder" }} \u201C{s.To}\u201D").Distinct().ToList();
            return missing.Count == 0 ? "" : $" Its automation tasks need names this site hasn't set up yet: {string.Join(", ", missing)}.";
        }
        catch (Exception ex) when (ex is PackageException or JsonException or InvalidOperationException or System.Xml.XmlException or ExploreService.Problem) { return ""; }   // Validate says what's wrong
    }

    /// <summary>An item the site has under the same name: from this package and unchanged since it
    /// installed (replaced without asking), changed since, or the site's own.</summary>
    private static (string, string[], string) Compare(Installed? inst, PackageFile.Manifest m, string localHash, bool isView, bool kindMatches)
    {
        string[] decide = isView ? ["keep", "take"] : kindMatches ? ["keep", "take", "both"] : ["keep", "both"];
        if (inst is null || inst.PackageId != m.Id)
            return ("clash", decide, inst is null
                ? isView ? "This site has its own with the same name. Keep it, or take the package's." : "This site has its own with the same name. Keep it, or take the package's (or keep both: the package's gets a new code)."
                : isView ? "Another package installed one with the same name. Keep it, or take this package's." : "Another package installed one with the same name. Keep it, or take this package's (or keep both).");
        if (inst.Hash != localHash)
            return ("changed", decide, isView ? $"Changed here since version {inst.Version} installed it. Keep the local changes, or take the package's." : $"Changed here since version {inst.Version} installed it. Keep the local changes, or take the package's (or keep both).");
        if (PackageFile.CompareVersions(m.Version, inst.Version) == 0)
            return ("up_to_date", ["skip"], "Installed already, unchanged.");
        return ("update", ["take"], $"Unchanged since version {inst.Version}: replaced.");
    }

    /// <summary>
    /// Creates the views that would install, in order, in one transaction as the author login, then
    /// rolls it back: errors (a missing core table or column, a view that reads a missing view) are
    /// found before anything is installed. Data Sets are checked in the same transaction, after the
    /// views; dashboard XML as Edit XML checks it.
    /// </summary>
    private List<string> Validate(PackageFile p, List<ItemPreview> items)
    {
        var problems = new List<string>();
        var choice = items.ToDictionary(i => i.Kind + ":" + i.Key, i => i.Choice, StringComparer.OrdinalIgnoreCase);
        bool Installs(PackageFile.Item i) => choice.TryGetValue(DecisionKey(i), out var c) && c is "install" or "take" or "both";
        using var c = new NpgsqlConnection(settings.AuthoringConnection);
        c.Open();
        using var tx = c.BeginTransaction();
        Exec(c, tx, "SET LOCAL intuimetra.package_install = 'preview'");
        var recreated = p.Info.Items.Where(i => i.Kind == "view" && Installs(i)).Select(i => i.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var i in p.Info.Items.Where(i => i.Kind == "view" && Installs(i)))
        {
            try { CreateView(c, tx, i.Key, p.Text(i), recreated); }
            catch (PackageException ex) { problems.Add($"View {i.Key}: {ex.Message}"); }
        }
        foreach (var i in p.Info.Items.Where(i => i.Kind != "view" && Installs(i)))
        {
            if (i.Kind == "explore")
            {
                try
                {
                    var e = PackageFile.ReadExplore(p.Text(i));
                    if (SqlText.CheckSingle(e.Query, out var body) is { } bad) { problems.Add($"{i.Name}: {bad}"); continue; }
                    if (e.Settings is { } own) ViewSettings.Parse(own);
                    Exec(c, tx, "SAVEPOINT cv");
                    var bound = IntuiMetra.Server.Dashboards.DateRanges.Bind(body);   // any dates will do for a check (M59)
                    try { Exec(c, tx, $"SELECT * FROM (\n{bound.Sql}\n) AS x{(e.DateColumn is null ? "" : $" WHERE x.\"{e.DateColumn.Replace("\"", "\"\"")}\" < current_date")} LIMIT 0", bound.UsesDates ? IntuiMetra.Server.Dashboards.DateRanges.Values(new(IntuiMetra.Server.Dashboards.DateRanges.Default)) : []); 
                        var parts = e.DetailList;
                        foreach (var d in parts)
                        {
                            var link = IntuiMetra.Server.Dashboards.DateRanges.Bind(ExploreService.LinkSql(d.Parent is null ? body : parts.First(x => x.Id == d.Parent).Query, d.Query, d.Links));
                            Exec(c, tx, link.Sql, link.UsesDates ? IntuiMetra.Server.Dashboards.DateRanges.Values(new(IntuiMetra.Server.Dashboards.DateRanges.Default)) : []);
                        }
                        Exec(c, tx, "RELEASE SAVEPOINT cv"); }
                    catch (PostgresException pg) { Exec(c, tx, "ROLLBACK TO SAVEPOINT cv"); problems.Add($"{i.Name}: {pg.MessageText}"); }
                }
                catch (Exception ex) when (ex is PackageException or JsonException or InvalidOperationException or ExploreService.Problem) { problems.Add($"{i.Name}: {ex.Message}"); }
            }
            else if (ManagementApi.Validate(p.Text(i), i.Key, out _) is { } bad)
                problems.Add($"{i.Name}: {bad.Message}");
        }
        tx.Rollback();
        return problems;
    }

    /// <summary>CREATE OR REPLACE; if its columns changed, PostgreSQL needs it dropped first. Views
    /// that read it are dropped with it when the package recreates every one of them (they come
    /// later in the install order); otherwise it's refused, naming them.</summary>
    private static void CreateView(NpgsqlConnection c, NpgsqlTransaction tx, string view, string body, IReadOnlySet<string> recreated)
    {
        if (SqlText.CheckSingle(body, out var sql) is { } bad) throw new PackageException(bad);
        Exec(c, tx, "SAVEPOINT pkg_view");
        try { Exec(c, tx, $"CREATE OR REPLACE VIEW report.{view} AS\n{sql}"); Exec(c, tx, "RELEASE SAVEPOINT pkg_view"); return; }
        catch (PostgresException pg) when (pg.SqlState is "42P16" or "42804")
        {
            Exec(c, tx, "ROLLBACK TO SAVEPOINT pkg_view");
            var readers = Readers(c, tx, view);
            var others = readers.Where(r => !recreated.Contains(r)).ToList();
            if (others.Count > 0)
                throw new PackageException(others.Count == 1 ? $"its columns change, and {others[0]} reads it. Install a version of the package that includes that view, or change it first."
                    : $"its columns change, and {string.Join(", ", others)} read it. Install a version of the package that includes those views, or change them first.");
            Exec(c, tx, $"DROP VIEW report.{view}{(readers.Count > 0 ? " CASCADE" : "")}");
        }
        catch (PostgresException pg) { Exec(c, tx, "ROLLBACK TO SAVEPOINT pkg_view"); throw new PackageException(pg.MessageText); }
        try { Exec(c, tx, $"CREATE VIEW report.{view} AS\n{sql}"); Exec(c, tx, "RELEASE SAVEPOINT pkg_view"); }
        catch (PostgresException pg) { Exec(c, tx, "ROLLBACK TO SAVEPOINT pkg_view"); throw new PackageException(pg.MessageText); }
    }

    /// <summary>Every view that reads the given one, directly or through others.</summary>
    private static List<string> Readers(NpgsqlConnection c, NpgsqlTransaction tx, string view)
    {
        using var cmd = new NpgsqlCommand("""
            WITH RECURSIVE r(oid) AS (
                SELECT ('report.' || @v::text)::regclass::oid
              UNION
                SELECT rw.ev_class FROM r
                JOIN pg_catalog.pg_depend d ON d.refclassid = 'pg_catalog.pg_class'::regclass AND d.refobjid = r.oid
                                           AND d.classid = 'pg_catalog.pg_rewrite'::regclass
                JOIN pg_catalog.pg_rewrite rw ON rw.oid = d.objid
                WHERE rw.ev_class <> r.oid)
            SELECT DISTINCT n.nspname || '.' || c.relname, c.relname, n.nspname
            FROM r JOIN pg_catalog.pg_class c ON c.oid = r.oid JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
            WHERE c.relname <> @v OR n.nspname <> 'report'
            """, c, tx);
        cmd.Parameters.AddWithValue("v", view);
        var list = new List<string>();
        using var rd = cmd.ExecuteReader();
        while (rd.Read()) list.Add(rd.GetString(2) == "report" ? rd.GetString(1) : rd.GetString(0));
        return list;
    }

    // ---- install ----

    public sealed record InstallResult(Guid Id, string Name, string Version, List<string> Lines);

    /// <summary>
    /// Installs a package with the site's choices (none given: the defaults, which keep anything the
    /// site changed or made itself). New Custom Views get the owners given (none = published);
    /// Data Sets, which can read all of core, get <paramref name="exploreOwners"/> if no owners are
    /// given. Views install first in one author transaction, then the Custom Views and the records
    /// in one metra transaction: not one transaction, so a failure in the second leaves the views.
    /// </summary>
    public InstallResult Install(PackageFile p, IReadOnlyDictionary<string, string>? decisions, IReadOnlyList<string>? owners,
        IReadOnlyList<string> exploreOwners, string user, string? userId)
    {
        Gate.Wait();
        try
        {
            var preview = Check(p, decisions);
            if (preview.Problems.Count > 0)
                throw new PackageException("Nothing was installed: " + string.Join(" ", preview.Problems));
            var m = p.Info;
            var byKey = preview.Items.ToDictionary(i => i.Kind + ":" + i.Key, StringComparer.OrdinalIgnoreCase);
            ItemPreview Of(PackageFile.Item i) => byKey[DecisionKey(i)];
            var lines = new List<string>();

            // 1. Views, as the author, in order.
            var views = m.Items.Where(i => i.Kind == "view" && Of(i).Choice is "install" or "take").ToList();
            if (views.Count > 0)
            {
                using var c = new NpgsqlConnection(settings.AuthoringConnection);
                c.Open();
                using var tx = c.BeginTransaction();
                Exec(c, tx, "SET LOCAL intuimetra.package_install = 'install'");
                var recreated = views.Select(i => i.Key).ToHashSet(StringComparer.Ordinal);
                foreach (var i in views)
                {
                    try { CreateView(c, tx, i.Key, p.Text(i), recreated); }
                    catch (PackageException ex) { throw new PackageException($"Nothing was installed: view {i.Key}: {ex.Message}"); }
                    var comment = string.IsNullOrWhiteSpace(i.Description) ? "NULL" : "'" + i.Description.Trim().Replace("'", "''") + "'";
                    Exec(c, tx, $"COMMENT ON VIEW report.{i.Key} IS {comment}");
                }
                tx.Commit();
            }
            var own = views.Count > 0 ? OwnViews() : [];

            // 2. Custom Views and the records, in metra.
            using (var c = new NpgsqlConnection(settings.MetadataConnection))
            {
                c.Open();
                using var tx = c.BeginTransaction();
                using (var up = new NpgsqlCommand("""
                    INSERT INTO metra.package_install (id, name, version, author_name, author_kind, description, installed_by)
                    VALUES (@id, @n, @v, @an, @ak, @d, @u)
                    ON CONFLICT (id) DO UPDATE SET name = EXCLUDED.name, version = EXCLUDED.version, author_name = EXCLUDED.author_name,
                        author_kind = EXCLUDED.author_kind, description = EXCLUDED.description, installed_by = EXCLUDED.installed_by,
                        installed_local = localtimestamp(0)
                    """, c, tx))
                {
                    up.Parameters.AddWithValue("id", m.Id);
                    up.Parameters.AddWithValue("n", m.Name);
                    up.Parameters.AddWithValue("v", m.Version);
                    up.Parameters.AddWithValue("an", m.Author.Name);
                    up.Parameters.AddWithValue("ak", m.Author.Kind);
                    up.Parameters.AddWithValue("d", (object?)m.Description ?? DBNull.Value);
                    up.Parameters.AddWithValue("u", user);
                    up.ExecuteNonQuery();
                }
                foreach (var i in m.Items)
                {
                    var pv = Of(i);
                    string Installed(string? choice, string code) => choice switch
                    {
                        "install" => $"{pv.Type} {i.Name}: installed.",
                        "both" => $"{pv.Type} {i.Name}: installed beside this site's own, as {code}.",
                        _ => $"{pv.Type} {i.Name}: replaced.",
                    } + (i.ReadOnly ? " It's read-only." : "");
                    if (pv.Choice is "keep" or "skip" or "none")
                    {
                        lines.Add(pv.Choice switch
                        {
                            "keep" => $"{pv.Type} {i.Name}: kept as it is here.",
                            "skip" => $"{pv.Type} {i.Name}: installed already, unchanged.",
                            _ => $"{pv.Type} {i.Name}: not installed: {pv.Note}",
                        });
                        continue;
                    }
                    if (i.Kind == "view")
                    {
                        InstallViewRecord(c, tx, i, p.Text(i), userId, user);
                        RecordItem(c, tx, "view", i.Key, m, PackageFile.Hash(own[i.Key].Definition));
                        lines.Add(Installed(pv.Choice, ""));
                    }
                    else
                    {
                        var (code, hash) = InstallCustomView(c, tx, i, p.Text(i), pv.Choice, owners, exploreOwners, userId, user, m.Version);
                        if (pv.Choice != "both") RecordItem(c, tx, "custom_view", code, m, hash);
                        lines.Add(Installed(pv.Choice, code));
                    }
                }
                using (var logCmd = new NpgsqlCommand(
                    "INSERT INTO metra.package_log (package_id, name, version, installed_by, result) VALUES (@id, @n, @v, @u, @r)", c, tx))
                {
                    logCmd.Parameters.AddWithValue("id", m.Id);
                    logCmd.Parameters.AddWithValue("n", m.Name);
                    logCmd.Parameters.AddWithValue("v", m.Version);
                    logCmd.Parameters.AddWithValue("u", user);
                    logCmd.Parameters.AddWithValue("r", string.Join("\n", lines));
                    logCmd.ExecuteNonQuery();
                }
                tx.Commit();
            }
            log.LogInformation("Packages: {User} installed {Name} {Version}: {Result}", user, m.Name, m.Version, string.Join(" ", lines));
            return new InstallResult(m.Id, m.Name, m.Version, lines);
        }
        finally { Gate.Release(); }
    }

    private static void InstallViewRecord(NpgsqlConnection c, NpgsqlTransaction tx, PackageFile.Item i, string body, string? userId, string user)
    {
        bool? before;
        using (var q = new NpgsqlCommand("SELECT read_only FROM metra.ud_view WHERE view_name = @v", c, tx))
        {
            q.Parameters.AddWithValue("v", i.Key);
            before = q.ExecuteScalar() as bool?;
        }
        using (var up = new NpgsqlCommand("""
            INSERT INTO metra.ud_view (view_name, sql_text, description, made_by, read_only, created_by, modified_by, show_in_dashboards)
            VALUES (@v, @s, @d, 'user', @r, @u, @u, @show)
            ON CONFLICT (view_name) DO UPDATE SET sql_text = EXCLUDED.sql_text, description = EXCLUDED.description,
                read_only = EXCLUDED.read_only, modified_by = EXCLUDED.modified_by, modified_local = localtimestamp(0)
            """, c, tx))
        {
            up.Parameters.AddWithValue("show", i.ShowInDashboards ?? !ExploreService.IsDetail(i.Key));
            up.Parameters.AddWithValue("v", i.Key);
            up.Parameters.AddWithValue("s", body.Trim());
            up.Parameters.AddWithValue("d", (object?)i.Description ?? DBNull.Value);
            up.Parameters.AddWithValue("r", i.ReadOnly);
            up.Parameters.AddWithValue("u", (object?)userId ?? DBNull.Value);
            up.ExecuteNonQuery();
        }
        if ((before ?? false) != i.ReadOnly) CustomViewStore.LogReadOnly(c, tx, "view", i.Key, i.ReadOnly, userId, user + " (package)");
    }

    private (string Code, string Hash) InstallCustomView(NpgsqlConnection c, NpgsqlTransaction tx, PackageFile.Item i, string text,
        string choice, IReadOnlyList<string>? owners, IReadOnlyList<string> exploreOwners, string? userId, string user, string version)
    {
        string? xml = null, own = null;
        ExploreContent? set = null;
        if (i.Kind == "explore")
        {
            var e = PackageFile.ReadExplore(text);
            own = e.Settings is null ? null : ViewSettings.Parse(e.Settings).ToString();
            set = e with { Settings = own };
        }
        else
        {
            if (ManagementApi.Validate(text, i.Key, out var doc) is { } bad) throw new PackageException($"{i.Name}: {bad.Message}");
            xml = doc!.ToString();
        }
        var refresh = i.RefreshMode is "off" or "changes" or "interval" ? i.RefreshMode : "off";
        int? minutes = refresh == "interval" && i.RefreshMinutes is >= 1 and <= 1440 ? i.RefreshMinutes : refresh == "interval" ? 15 : null;
        var code = i.Key;
        var name = i.Name;
        if (choice == "take")
        {
            bool before;
            using (var q = new NpgsqlCommand("SELECT read_only FROM metra.custom_view WHERE code = @c", c, tx))
            {
                q.Parameters.AddWithValue("c", code);
                before = q.ExecuteScalar() is true;
            }
            using var up = new NpgsqlCommand("""
                UPDATE metra.custom_view SET name = @n, folder = @f, kind = @k, dashboard_xml = @x, sql_text = @s, layout_json = @l, main_view = @v, date_column = @d, details_json = @e, settings_xml = @set,
                    refresh_mode = @rm, refresh_minutes = @rmin, read_only = @ro, modified_local = localtimestamp(0)
                WHERE code = @c
                """, c, tx);
            Params(up);
            up.ExecuteNonQuery();
            store.DashboardChanged(code);   // viewers mustn't keep the replaced dashboard's cached data
            if (before != i.ReadOnly) CustomViewStore.LogReadOnly(c, tx, "custom_view", code, i.ReadOnly, userId, user + " (package)");
        }
        else
        {
            if (choice == "both") { code = store.MakeCode(i.Name); name = $"{i.Name} ({version})"; }
            using (var ins = new NpgsqlCommand("""
                INSERT INTO metra.custom_view (code, name, folder, kind, dashboard_xml, sql_text, layout_json, main_view, date_column, details_json, settings_xml, refresh_mode, refresh_minutes, read_only)
                VALUES (@c, @n, @f, @k, @x, @s, @l, @v, @d, @e, @set, @rm, @rmin, @ro)
                """, c, tx))
            {
                Params(ins);
                ins.ExecuteNonQuery();
            }
            var who = owners is { Count: > 0 } ? owners : i.Kind == "explore" ? exploreOwners : [];
            foreach (var owner in who.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                using var o = new NpgsqlCommand(
                    "INSERT INTO metra.custom_view_owner (custom_view_code, owner_id) SELECT @c, id FROM metra.owner WHERE lower(name) = lower(@o)", c, tx);
                o.Parameters.AddWithValue("c", code);
                o.Parameters.AddWithValue("o", owner);
                o.ExecuteNonQuery();
            }
            if (i.ReadOnly) CustomViewStore.LogReadOnly(c, tx, "custom_view", code, true, userId, user + " (package)");
        }
        var hash = i.Kind == "explore" ? PackageFile.ExploreHash(set!) : PackageFile.Hash(xml!);
        return (code, hash);

        void Params(NpgsqlCommand cmd)
        {
            cmd.Parameters.AddWithValue("c", code);
            cmd.Parameters.AddWithValue("n", name);
            cmd.Parameters.AddWithValue("f", (object?)i.Folder ?? DBNull.Value);
            cmd.Parameters.AddWithValue("k", i.Kind == "explore" ? CustomViewKind.Explore : CustomViewKind.Dashboard);
            cmd.Parameters.AddWithValue("x", (object?)xml ?? DBNull.Value);
            CustomViewStore.ExploreParameters(cmd, set ?? new(null, null));
            cmd.Parameters.AddWithValue("set", (object?)own ?? DBNull.Value);
            cmd.Parameters.AddWithValue("rm", refresh!);
            cmd.Parameters.AddWithValue("rmin", (object?)minutes ?? DBNull.Value);
            cmd.Parameters.AddWithValue("ro", i.ReadOnly);
        }
    }

    private static void RecordItem(NpgsqlConnection c, NpgsqlTransaction tx, string kind, string item, PackageFile.Manifest m, string hash)
    {
        using var up = new NpgsqlCommand("""
            INSERT INTO metra.package_item (item_kind, item, package_id, version, content_hash)
            VALUES (@k, @i, @p, @v, @h)
            ON CONFLICT (item_kind, item) DO UPDATE SET package_id = EXCLUDED.package_id, version = EXCLUDED.version,
                content_hash = EXCLUDED.content_hash, installed_local = localtimestamp(0)
            """, c, tx);
        up.Parameters.AddWithValue("k", kind);
        up.Parameters.AddWithValue("i", item);
        up.Parameters.AddWithValue("p", m.Id);
        up.Parameters.AddWithValue("v", m.Version);
        up.Parameters.AddWithValue("h", hash);
        up.ExecuteNonQuery();
    }

    // ---- installed ----

    /// <summary>The packages installed here, each with its items and the latest install's result.</summary>
    public object InstalledPackages()
    {
        using var c = new NpgsqlConnection(settings.MetadataConnection);
        c.Open();
        var items = new Dictionary<Guid, List<object>>();
        using (var cmd = new NpgsqlCommand("SELECT package_id, item_kind, item, version, installed_local FROM metra.package_item ORDER BY item", c))
        using (var r = cmd.ExecuteReader())
            while (r.Read())
            {
                if (!items.TryGetValue(r.GetGuid(0), out var list)) items[r.GetGuid(0)] = list = [];
                list.Add(new { Kind = r.GetString(1), Item = r.GetString(2), Version = r.GetString(3), Installed = r.GetDateTime(4) });
            }
        var packages = new List<object>();
        using (var cmd = new NpgsqlCommand("""
            SELECT p.id, p.name, p.version, p.author_name, p.author_kind, p.description, p.installed_by, p.installed_local,
                   (SELECT l.result FROM metra.package_log l WHERE l.package_id = p.id ORDER BY l.id DESC LIMIT 1)
            FROM metra.package_install p ORDER BY p.name
            """, c))
        using (var r = cmd.ExecuteReader())
            while (r.Read())
                packages.Add(new
                {
                    Id = r.GetGuid(0), Name = r.GetString(1), Version = r.GetString(2), AuthorName = r.GetString(3), AuthorKind = r.GetString(4),
                    Description = r.IsDBNull(5) ? null : r.GetString(5), InstalledBy = r.GetString(6), Installed = r.GetDateTime(7),
                    LastResult = r.IsDBNull(8) ? null : r.GetString(8), Items = items.GetValueOrDefault(r.GetGuid(0)) ?? [],
                });
        return packages;
    }

    /// <summary>An owner for Explore views a package installs with nobody to ask (the drop folder):
    /// the first active administrator, so they aren't published to everyone.</summary>
    public IReadOnlyList<string> DefaultExploreOwners()
    {
        using var c = new NpgsqlConnection(settings.MetadataConnection);
        c.Open();
        using var cmd = new NpgsqlCommand("""
            SELECT o.name FROM metra.app_user u JOIN metra.owner o ON o.owner_type = 'user' AND o.ref_id = u.id
            WHERE u.access_level = 'ADMIN' AND u.is_active ORDER BY u.login_name LIMIT 1
            """, c);
        return cmd.ExecuteScalar() is string s ? [s] : [];
    }

    private static void Exec(NpgsqlConnection c, NpgsqlTransaction tx, string sql, IEnumerable<NpgsqlParameter>? parameters = null)
    {
        using var cmd = new NpgsqlCommand(sql, c, tx) { CommandTimeout = 120 };
        foreach (var p in parameters ?? []) cmd.Parameters.Add(p);
        cmd.ExecuteNonQuery();
    }
}
