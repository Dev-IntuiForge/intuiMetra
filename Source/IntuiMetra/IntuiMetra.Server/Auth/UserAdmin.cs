using Npgsql;

namespace IntuiMetra.Server.Auth;

/// <summary>
/// User management for Options (M16, M46): users, groups and group members in
/// <c>metra.app_user</c>, <c>metra.user_group</c> and <c>metra.user_group_member</c>, and their
/// owner names (<c>metra.owner</c>, unique across users, groups and locations). Locations and brands
/// come from the datastore and are only read here.
/// <para>Rules that keep the site usable: there is always an active administrator; administrators
/// can't deactivate, demote or delete themselves; a user or group that owns Custom Views isn't
/// deleted (its views would become public: a view with no owners is published), it is made
/// inactive instead.</para>
/// </summary>
public sealed class UserAdmin(ServerSettings settings, UserStore users, IntuiMetra.Server.Translations.Words words)
{
    /// <summary>ScopeSites: the sites the user sees from their own and their groups' scopes (M50); null = every site.</summary>
    public sealed record UserRow(string Id, string Login, string DisplayName, string AccessLevel, string UserKind, string? SiteId, int? BrandId,
        bool Active, bool HasPassword, string[] Groups, int OwnsViews, Dictionary<string, string[]> Scope, string[]? ScopeSites, string? Language);
    public sealed record GroupRow(string Id, string Code, string Name, string? Description, bool Active, string[] Members, int OwnsViews,
        Dictionary<string, string[]> Scope);
    public sealed record Pick(string Id, string Code, string Name);
    /// <summary>One identifier of the data scope (M50) and the values to check.</summary>
    public sealed record ScopeIdentifier(string Key, string Caption, Pick[] Values);
    /// <summary>A site and its place in the hierarchy, so checking it can check its related identifiers.</summary>
    public sealed record ScopeSite(string Id, Dictionary<string, string?> Related);
    public sealed record Directory(UserRow[] Users, GroupRow[] Groups, Pick[] Sites, Pick[] Brands, string? Me,
        ScopeIdentifier[] Identifiers, ScopeSite[] ScopeSites, string? HereSiteId, IReadOnlyList<IntuiMetra.Server.Translations.Words.Language> Languages);

    /// <summary>Scope: null leaves it as it is; empty = no scope (every site, unless a group narrows it).</summary>
    public sealed record UserEdit(string? Login, string? DisplayName, string? AccessLevel, string? SiteId, int? BrandId,
        bool Active, string[]? Groups, string? Password, Dictionary<string, string[]>? Scope = null, string? Language = null);
    public sealed record GroupEdit(string? Code, string? Name, string? Description, bool Active, string[]? Members, Dictionary<string, string[]>? Scope = null);

    /// <summary>The data scope's identifiers (M50, §7.3c): the site hierarchy (D68) and two site classifications.
    /// Key = metra.data_scope.identifier; the site column; the list of values.</summary>
    public static readonly (string Key, string Caption, string SiteColumn, string Sql)[] ScopeIdentifiers =
    [
        ("corporation", "Corporation", "corporation_id", "SELECT id::text, code, name FROM core.corporation WHERE is_active ORDER BY name"),
        ("subsidiary", "Company", "subsidiary_id", "SELECT id::text, code, name FROM core.subsidiary WHERE is_active ORDER BY name"),
        ("country", "Country", "country_id", "SELECT id::text, code, name FROM core.country WHERE is_active ORDER BY name"),
        ("brand", "Brand", "brand_id", "SELECT id::text, code, name FROM core.brand WHERE is_active ORDER BY name"),
        ("region", "Region", "region_id", "SELECT id::text, code, name FROM core.region WHERE is_active AND level = 1 ORDER BY name"),
        ("sector", "Sector", "sector_id", "SELECT id::text, code, name FROM core.region WHERE is_active AND level = 2 ORDER BY name"),
        ("channel", "Channel", "channel_id", "SELECT id::text, code, name FROM core.channel WHERE is_active ORDER BY name"),
        ("site_type", "Location type", "site_type_id", "SELECT id::text, code, name FROM core.site_type WHERE is_active ORDER BY name"),
        ("site", "Location", "id", "SELECT id, site_code, name FROM core.site WHERE is_active ORDER BY site_code"),
    ];

    /// <summary>A refusal the page shows as it is.</summary>
    public sealed class Refused(string message) : Exception(message);

    private static readonly string[] Levels = ["ADMIN", "DESIGNER", "VIEWER"];

    private NpgsqlConnection Open()
    {
        var c = new NpgsqlConnection(settings.MetadataConnection);
        c.Open();
        return c;
    }

    public Directory Load(string? me, string? here = null)
    {
        using var c = Open();
        var members = new List<(string Group, string User)>();
        using (var cmd = new NpgsqlCommand("SELECT user_group_id, app_user_id FROM metra.user_group_member", c))
        using (var r = cmd.ExecuteReader())
            while (r.Read()) members.Add((r.GetString(0), r.GetString(1)));

        var owns = new Dictionary<(string, string), int>();
        using (var cmd = new NpgsqlCommand(
            "SELECT o.owner_type, o.ref_id, count(*)::int FROM metra.custom_view_owner v JOIN metra.owner o ON o.id = v.owner_id GROUP BY 1, 2", c))
        using (var r = cmd.ExecuteReader())
            while (r.Read()) owns[(r.GetString(0), r.GetString(1))] = r.GetInt32(2);

        // The data scope rows (M50), per principal.
        var scopes = new Dictionary<(string, string), Dictionary<string, List<string>>>();
        using (var cmd = new NpgsqlCommand("SELECT principal_type, principal_id, identifier, value FROM metra.data_scope ORDER BY identifier, value", c))
        using (var r = cmd.ExecuteReader())
            while (r.Read())
            {
                var key = (r.GetString(0), r.GetString(1));
                if (!scopes.TryGetValue(key, out var d)) scopes[key] = d = [];
                if (!d.TryGetValue(r.GetString(2), out var l)) d[r.GetString(2)] = l = [];
                l.Add(r.GetString(3));
            }
        Dictionary<string, string[]> ScopeOf(string type, string id) =>
            scopes.TryGetValue((type, id), out var d) ? d.ToDictionary(x => x.Key, x => x.Value.ToArray()) : [];
        var siteCounts = new Dictionary<string, string[]?>();
        using (var cmd = new NpgsqlCommand("SELECT id, metra.user_scope_sites(id) FROM metra.app_user", c))
        using (var r = cmd.ExecuteReader())
            while (r.Read()) siteCounts[r.GetString(0)] = r.IsDBNull(1) ? null : r.GetFieldValue<string[]>(1);

        var languages = users.All().ToDictionary(u => u.Id, u => u.Language);
        var userRows = new List<UserRow>();
        using (var cmd = new NpgsqlCommand(
            "SELECT id, login_name, display_name, access_level, user_kind, site_id, brand_id, is_active, has_password FROM metra.v_app_user ORDER BY lower(login_name)", c))
        using (var r = cmd.ExecuteReader())
            while (r.Read())
            {
                var id = r.GetString(0);
                userRows.Add(new UserRow(id, r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5),
                    r.IsDBNull(6) ? null : r.GetInt32(6), r.GetBoolean(7), r.GetBoolean(8),
                    members.Where(m => m.User == id).Select(m => m.Group).ToArray(), owns.GetValueOrDefault(("user", id)),
                    ScopeOf("user", id), siteCounts.GetValueOrDefault(id), languages.GetValueOrDefault(id)));
            }

        var groupRows = new List<GroupRow>();
        using (var cmd = new NpgsqlCommand("SELECT id, code, name, description, is_active FROM metra.user_group ORDER BY lower(code)", c))
        using (var r = cmd.ExecuteReader())
            while (r.Read())
            {
                var id = r.GetString(0);
                groupRows.Add(new GroupRow(id, r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3), r.GetBoolean(4),
                    members.Where(m => m.Group == id).Select(m => m.User).ToArray(), owns.GetValueOrDefault(("group", id)),
                    ScopeOf("group", id)));
            }

        return new Directory(userRows.ToArray(), groupRows.ToArray(),
            Picks(c, "SELECT id, site_code, name FROM core.site WHERE is_active ORDER BY site_code"),
            Picks(c, "SELECT id::text, code, name FROM core.brand WHERE is_active ORDER BY name"), me,
            ScopeIdentifiers.Select(i => new ScopeIdentifier(i.Key, i.Caption, Picks(c, i.Sql))).ToArray(),
            ScopeSiteList(c), here, words.Languages);
    }

    private static ScopeSite[] ScopeSiteList(NpgsqlConnection c)
    {
        var cols = ScopeIdentifiers.Where(i => i.Key != "site").ToArray();
        using var cmd = new NpgsqlCommand($"SELECT id, {string.Join(", ", cols.Select(i => i.SiteColumn + "::text"))} FROM core.site WHERE is_active", c);
        using var r = cmd.ExecuteReader();
        var list = new List<ScopeSite>();
        while (r.Read())
            list.Add(new ScopeSite(r.GetString(0), cols.Select((i, n) => (i.Key, Value: r.IsDBNull(n + 1) ? null : r.GetString(n + 1)))
                .ToDictionary(x => x.Key, x => x.Value)));
        return list.ToArray();
    }

    /// <summary>The location of the PC Options is open on, if a workstation there has its name: the
    /// default scope for a new user (Jeff: "default would be current location").</summary>
    public static string? HereSite(ServerSettings settings, string? pc)
    {
        if (string.IsNullOrWhiteSpace(pc)) return null;
        try
        {
            using var c = new NpgsqlConnection(settings.MetadataConnection);
            c.Open();
            using var cmd = new NpgsqlCommand("SELECT site_id FROM core.workstation WHERE is_active AND upper(workstation_code) = upper(@pc) LIMIT 1", c);
            cmd.Parameters.AddWithValue("pc", pc.Split('.')[0]);
            return cmd.ExecuteScalar() as string;
        }
        catch (PostgresException) { return null; }   // a default only
    }

    /// <summary>Replaces a user's or group's data scope (M50). Unknown identifiers or values are refused.</summary>
    private static void CheckScope(NpgsqlConnection c, NpgsqlTransaction tx, Dictionary<string, string[]>? scope)
    {
        foreach (var (key, values) in scope ?? [])
        {
            var ident = ScopeIdentifiers.FirstOrDefault(i => i.Key == key);
            if (ident.Key is null) throw new Refused($"There's no data scope identifier {key}.");
            var known = Picks(c, tx, ident.Sql).Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
            if ((values ?? []).FirstOrDefault(v => !known.Contains(v)) is not null)
                throw new Refused($"{ident.Caption}: a value isn't in the list (it may have been made inactive). Reopen the dialog.");
        }
    }

    private static void SetScope(NpgsqlConnection c, NpgsqlTransaction tx, string type, string id, Dictionary<string, string[]>? scope)
    {
        if (scope is null) return;
        Exec(c, tx, "DELETE FROM metra.data_scope WHERE principal_type = @t AND principal_id = @id", ("t", type), ("id", id));
        foreach (var (key, values) in scope)
        {
            foreach (var v in (values ?? []).Distinct())
            {
                Exec(c, tx, "INSERT INTO metra.data_scope (principal_type, principal_id, identifier, value) VALUES (@t, @id, @k, @v)",
                    ("t", type), ("id", id), ("k", key), ("v", v));
            }
        }
    }

    /// <summary>The single site (or brand) of a user's own scope, kept in app_user for older readers.</summary>
    private static string? Single(Dictionary<string, string[]>? scope, string key, string? fallback) =>
        scope is null ? fallback : scope.TryGetValue(key, out var v) && v.Length == 1 ? v[0] : null;

    private static Pick[] Picks(NpgsqlConnection c, NpgsqlTransaction tx, string sql)
    {
        using var cmd = new NpgsqlCommand(sql, c, tx);
        using var r = cmd.ExecuteReader();
        var list = new List<Pick>();
        while (r.Read()) list.Add(new Pick(r.GetString(0), r.GetString(1), r.GetString(2)));
        return list.ToArray();
    }

    private static Pick[] Picks(NpgsqlConnection c, string sql)
    {
        using var cmd = new NpgsqlCommand(sql, c);
        using var r = cmd.ExecuteReader();
        var list = new List<Pick>();
        while (r.Read()) list.Add(new Pick(r.GetString(0), r.GetString(1), r.GetString(2)));
        return list.ToArray();
    }

    // ---- users ------------------------------------------------------------------------------

    public string CreateUser(UserEdit e, string? me)
    {
        var login = Name(e.Login, "A user name needs 1 to 40 characters and no spaces.");
        var display = Text(e.DisplayName);
        var level = Level(e.AccessLevel);
        var language = words.Chosen(e.Language);
        if (e.Password is { Length: > 0 } && Passwords.Problem(e.Password) is { } problem) throw new Refused(problem);
        using var c = Open();
        using var tx = c.BeginTransaction();
        CheckScope(c, tx, e.Scope);
        NameFree(c, tx, login, null);
        var id = Scalar<string>(c, tx, "SELECT core.new_id()");
        Exec(c, tx, """
            INSERT INTO metra.app_user (id, login_name, display_name, access_level, site_id, brand_id, is_active, language, credential, created_by, modified_by)
            VALUES (@id, @l, @d, @a, @s, @b, @act, @lang, @cred, @me, @me)
            """, ("id", id), ("lang", Nullable(language)), ("l", login), ("d", display), ("a", level), ("s", Nullable(Single(e.Scope, "site", e.SiteId))), ("b", Single(e.Scope, "brand", e.BrandId?.ToString()) is { } b1 ? (object)int.Parse(b1) : DBNull.Value),
            ("act", e.Active), ("cred", e.Password is { Length: > 0 } ? Passwords.Hash(e.Password) : DBNull.Value), ("me", Nullable(me)));
        Exec(c, tx, "INSERT INTO metra.owner (owner_type, name, ref_id) VALUES ('user', @n, @id)", ("n", login), ("id", id));
        SetGroups(c, tx, id, e.Groups);
        SetScope(c, tx, "user", id, e.Scope);
        tx.Commit();
        users.Invalidate();
        return id;
    }

    public void UpdateUser(string id, UserEdit e, string? me)
    {
        var login = Name(e.Login, "A user name needs 1 to 40 characters and no spaces.");
        var display = Text(e.DisplayName);
        var level = Level(e.AccessLevel);
        var language = words.Chosen(e.Language);
        using var c = Open();
        using var tx = c.BeginTransaction();
        var before = Scalar<string?>(c, tx, "SELECT access_level FROM metra.app_user WHERE id = @id", ("id", id)) ?? throw new Refused("That user no longer exists.");
        if (id == me && (level != "ADMIN" || !e.Active))
            throw new Refused("You can't take away your own administrator access or make yourself inactive. Another administrator can.");
        CheckScope(c, tx, e.Scope);
        NameFree(c, tx, login, ("user", id));
        Exec(c, tx, """
            UPDATE metra.app_user SET login_name = @l, display_name = @d, access_level = @a, site_id = @s, brand_id = @b, is_active = @act, language = @lang,
                   modified_by = @me, row_version = row_version + 1, modified_local = localtimestamp(0)
            WHERE id = @id
            """, ("id", id), ("lang", Nullable(language)), ("l", login), ("d", display), ("a", level), ("s", Nullable(Single(e.Scope, "site", e.SiteId))), ("b", Single(e.Scope, "brand", e.BrandId?.ToString()) is { } b1 ? (object)int.Parse(b1) : DBNull.Value),
            ("act", e.Active), ("me", Nullable(me)));
        Exec(c, tx, "UPDATE metra.owner SET name = @n WHERE owner_type = 'user' AND ref_id = @id", ("n", login), ("id", id));
        SetGroups(c, tx, id, e.Groups);
        SetScope(c, tx, "user", id, e.Scope);
        if (before == "ADMIN") KeepAnAdmin(c, tx);
        tx.Commit();
        users.Invalidate();
    }

    public void DeleteUser(string id, string? me)
    {
        if (id == me) throw new Refused("You can't delete yourself.");
        using var c = Open();
        using var tx = c.BeginTransaction();
        var login = Scalar<string?>(c, tx, "SELECT login_name FROM metra.app_user WHERE id = @id", ("id", id)) ?? throw new Refused("That user no longer exists.");
        OwnsNothing(c, tx, "user", id, login);
        Exec(c, tx, "DELETE FROM metra.owner WHERE owner_type = 'user' AND ref_id = @id", ("id", id));
        Exec(c, tx, "DELETE FROM metra.data_scope WHERE principal_type = 'user' AND principal_id = @id", ("id", id));
        try { Exec(c, tx, "DELETE FROM metra.app_user WHERE id = @id", ("id", id)); }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        {
            throw new Refused($"{login} still owns designer items, so it can't be deleted. Make it inactive instead.");
        }
        KeepAnAdmin(c, tx);
        tx.Commit();
        users.Invalidate();
    }

    /// <summary>Sets a password, or removes it (null): a user with none can't sign in, except a
    /// new installation's admin in Central (M45).</summary>
    public void SetPassword(string id, string? password, string? me)
    {
        if (password is null && id == me) throw new Refused("You can't remove your own password.");
        if (password is not null && Passwords.Problem(password) is { } problem) throw new Refused(problem);
        using var c = Open();
        using var tx = c.BeginTransaction();
        var n = Exec(c, tx, """
            UPDATE metra.app_user SET credential = @h, modified_by = @me, row_version = row_version + 1, modified_local = localtimestamp(0)
            WHERE id = @id
            """, ("id", id), ("h", password is null ? DBNull.Value : Passwords.Hash(password)), ("me", Nullable(me)));
        if (n == 0) throw new Refused("That user no longer exists.");
        tx.Commit();
        users.Invalidate();
    }

    // ---- groups -----------------------------------------------------------------------------

    public string CreateGroup(GroupEdit e, string? me)
    {
        var code = Name(e.Code, "A group code needs 1 to 40 characters and no spaces.");
        var name = Text(e.Name);
        using var c = Open();
        using var tx = c.BeginTransaction();
        CheckScope(c, tx, e.Scope);
        NameFree(c, tx, code, null);
        var id = Scalar<string>(c, tx, "SELECT core.new_id()");
        Exec(c, tx, """
            INSERT INTO metra.user_group (id, code, name, description, is_active, created_by, modified_by)
            VALUES (@id, @c, @n, @d, @act, @me, @me)
            """, ("id", id), ("c", code), ("n", name), ("d", Nullable(e.Description)), ("act", e.Active), ("me", Nullable(me)));
        Exec(c, tx, "INSERT INTO metra.owner (owner_type, name, ref_id) VALUES ('group', @n, @id)", ("n", code), ("id", id));
        SetMembers(c, tx, id, e.Members);
        SetScope(c, tx, "group", id, e.Scope);
        tx.Commit();
        return id;
    }

    public void UpdateGroup(string id, GroupEdit e, string? me)
    {
        var code = Name(e.Code, "A group code needs 1 to 40 characters and no spaces.");
        var name = Text(e.Name);
        using var c = Open();
        using var tx = c.BeginTransaction();
        CheckScope(c, tx, e.Scope);
        NameFree(c, tx, code, ("group", id));
        var n = Exec(c, tx, """
            UPDATE metra.user_group SET code = @c, name = @n, description = @d, is_active = @act,
                   modified_by = @me, row_version = row_version + 1, modified_local = localtimestamp(0)
            WHERE id = @id
            """, ("id", id), ("c", code), ("n", name), ("d", Nullable(e.Description)), ("act", e.Active), ("me", Nullable(me)));
        if (n == 0) throw new Refused("That group no longer exists.");
        Exec(c, tx, "UPDATE metra.owner SET name = @n WHERE owner_type = 'group' AND ref_id = @id", ("n", code), ("id", id));
        SetMembers(c, tx, id, e.Members);
        SetScope(c, tx, "group", id, e.Scope);
        tx.Commit();
    }

    public void DeleteGroup(string id)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        var code = Scalar<string?>(c, tx, "SELECT code FROM metra.user_group WHERE id = @id", ("id", id)) ?? throw new Refused("That group no longer exists.");
        OwnsNothing(c, tx, "group", id, code);
        Exec(c, tx, "DELETE FROM metra.owner WHERE owner_type = 'group' AND ref_id = @id", ("id", id));
        Exec(c, tx, "DELETE FROM metra.data_scope WHERE principal_type = 'group' AND principal_id = @id", ("id", id));
        try { Exec(c, tx, "DELETE FROM metra.user_group WHERE id = @id", ("id", id)); }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        {
            throw new Refused($"{code} still owns designer items, so it can't be deleted. Make it inactive instead.");
        }
        tx.Commit();
    }

    // ---- rules ------------------------------------------------------------------------------

    private static string Name(string? value, string rule)
    {
        var v = (value ?? "").Trim();
        if (v.Length is 0 or > 40 || v.Any(char.IsWhiteSpace)) throw new Refused(rule);
        return v;
    }

    private static string Text(string? value)
    {
        var v = (value ?? "").Trim();
        if (v.Length == 0 || v.Length > 100) throw new Refused("A name needs 1 to 100 characters.");
        return v;
    }

    private static string Level(string? value) =>
        Levels.FirstOrDefault(l => string.Equals(l, value, StringComparison.OrdinalIgnoreCase)) ?? throw new Refused("Choose Administrator, Designer or Viewer.");

    private static object Nullable(string? v) => string.IsNullOrWhiteSpace(v) ? DBNull.Value : v.Trim();

    /// <summary>Owner names are unique across users, groups and locations (case ignored, M11).</summary>
    private static void NameFree(NpgsqlConnection c, NpgsqlTransaction tx, string name, (string Type, string Id)? self)
    {
        var taken = Scalar<string?>(c, tx, """
            SELECT owner_type FROM metra.owner WHERE lower(name) = lower(@n) AND NOT (owner_type = @t AND ref_id = @i)
            UNION ALL SELECT 'user' FROM metra.app_user WHERE lower(login_name) = lower(@n) AND NOT (@t = 'user' AND id = @i)
            UNION ALL SELECT 'group' FROM metra.user_group WHERE lower(code) = lower(@n) AND NOT (@t = 'group' AND id = @i)
            LIMIT 1
            """, ("n", name), ("t", self?.Type ?? ""), ("i", self?.Id ?? ""));
        if (taken is not null) throw new Refused(taken switch
        {
            "user" => $"{name} is already the name of a user: users, groups and locations each need their own name.",
            "group" => $"{name} is already the name of a group: users, groups and locations each need their own name.",
            _ => $"{name} is already the name of a location: users, groups and locations each need their own name.",
        });
    }

    private static void OwnsNothing(NpgsqlConnection c, NpgsqlTransaction tx, string type, string id, string name)
    {
        var views = Scalar<long>(c, tx, """
            SELECT count(*) FROM metra.custom_view_owner v JOIN metra.owner o ON o.id = v.owner_id WHERE o.owner_type = @t AND o.ref_id = @i
            """, ("t", type), ("i", id));
        if (views == 1)
            throw new Refused($"{name} owns a Custom View. Deleting it would make the view public; make it inactive instead, or change the view's owners first.");
        if (views > 1)
            throw new Refused($"{name} owns {views} Custom Views. Deleting it would make them public; make it inactive instead, or change the views' owners first.");
    }

    private static void KeepAnAdmin(NpgsqlConnection c, NpgsqlTransaction tx)
    {
        if (Scalar<long>(c, tx, "SELECT count(*) FROM metra.app_user WHERE access_level = 'ADMIN' AND is_active") == 0)
            throw new Refused("There must always be an active administrator.");
    }

    private static void SetGroups(NpgsqlConnection c, NpgsqlTransaction tx, string userId, string[]? groups)
    {
        if (groups is null) return;
        Exec(c, tx, "DELETE FROM metra.user_group_member WHERE app_user_id = @u AND NOT (user_group_id = ANY(@g))", ("u", userId), ("g", groups));
        Exec(c, tx, """
            INSERT INTO metra.user_group_member (user_group_id, app_user_id)
            SELECT g.id, @u FROM metra.user_group g WHERE g.id = ANY(@g) ON CONFLICT DO NOTHING
            """, ("u", userId), ("g", groups));
    }

    private static void SetMembers(NpgsqlConnection c, NpgsqlTransaction tx, string groupId, string[]? members)
    {
        if (members is null) return;
        Exec(c, tx, "DELETE FROM metra.user_group_member WHERE user_group_id = @g AND NOT (app_user_id = ANY(@m))", ("g", groupId), ("m", members));
        Exec(c, tx, """
            INSERT INTO metra.user_group_member (user_group_id, app_user_id)
            SELECT @g, u.id FROM metra.app_user u WHERE u.id = ANY(@m) ON CONFLICT DO NOTHING
            """, ("g", groupId), ("m", members));
    }

    private static int Exec(NpgsqlConnection c, NpgsqlTransaction tx, string sql, params (string Name, object? Value)[] ps)
    {
        using var cmd = Command(c, tx, sql, ps);
        return cmd.ExecuteNonQuery();
    }

    private static T Scalar<T>(NpgsqlConnection c, NpgsqlTransaction tx, string sql, params (string Name, object? Value)[] ps)
    {
        using var cmd = Command(c, tx, sql, ps);
        var v = cmd.ExecuteScalar();
        return v is null or DBNull ? default! : (T)v;
    }

    private static NpgsqlCommand Command(NpgsqlConnection c, NpgsqlTransaction tx, string sql, (string Name, object? Value)[] ps)
    {
        var cmd = new NpgsqlCommand(sql, c, tx);
        foreach (var (n, v) in ps) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        return cmd;
    }
}

/// <summary>Options → Users and Groups (M46): signed-in administrators only.</summary>
public static class UserAdminApi
{
    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/api/manage/directory").AddEndpointFilter(async (ctx, next) =>
            Session.MayManageUsers(ctx.HttpContext, ctx.HttpContext.RequestServices.GetRequiredService<UserStore>())
                ? await next(ctx)
                : Results.Json(new { error = "Sign in to IntuiMetra Central as an administrator to manage users and groups." }, statusCode: 403));

        static string? Me(HttpContext http) => Session.User(http, http.RequestServices.GetRequiredService<UserStore>())?.Id;
        var scopeService = app.Services.GetRequiredService<IntuiMetra.Server.Scope.ScopeService>();
        IResult Do(Func<object?> action)
        {
            // Users, groups, members and scopes all decide a user's data scope (M50).
            try { var v = action(); scopeService.Invalidate(); return v is not null ? Results.Ok(v) : Results.NoContent(); }
            catch (UserAdmin.Refused r) { return Results.BadRequest(new { error = r.Message }); }
        }

        g.MapGet("", async (HttpContext http, UserAdmin a, ServerSettings settings) =>
            Results.Ok(a.Load(Me(http), UserAdmin.HereSite(settings, await Session.PcNameAsync(http)))));
        g.MapPost("/users", (UserAdmin.UserEdit e, HttpContext http, UserAdmin a) => Do(() => new { id = a.CreateUser(e, Me(http)) }));
        g.MapPut("/users/{id}", (string id, UserAdmin.UserEdit e, HttpContext http, UserAdmin a) => Do(() => { a.UpdateUser(id, e, Me(http)); return null; }));
        g.MapDelete("/users/{id}", (string id, HttpContext http, UserAdmin a) => Do(() => { a.DeleteUser(id, Me(http)); return null; }));
        g.MapPut("/users/{id}/password", (string id, SessionApi.PasswordRequest req, HttpContext http, UserAdmin a) =>
            Do(() => { a.SetPassword(id, req.Password ?? "", Me(http)); return null; }));
        g.MapDelete("/users/{id}/password", (string id, HttpContext http, UserAdmin a) => Do(() => { a.SetPassword(id, null, Me(http)); return null; }));
        g.MapPost("/groups", (UserAdmin.GroupEdit e, HttpContext http, UserAdmin a) => Do(() => new { id = a.CreateGroup(e, Me(http)) }));
        g.MapPut("/groups/{id}", (string id, UserAdmin.GroupEdit e, HttpContext http, UserAdmin a) => Do(() => { a.UpdateGroup(id, e, Me(http)); return null; }));
        g.MapDelete("/groups/{id}", (string id, UserAdmin a) => Do(() => { a.DeleteGroup(id); return null; }));
    }
}
