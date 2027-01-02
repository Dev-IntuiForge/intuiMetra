using Npgsql;

namespace IntuiMetra.Server.Auth;

/// <summary>A user in <c>metra.app_user</c> (D54). The public PC session is not a user.</summary>
public sealed record AppUser(string Id, string Login, string DisplayName, string AccessLevel, string? SiteId, bool Active, bool HasPassword, string? Language = null)
{
    public bool IsAdmin => AccessLevel == "ADMIN";
}

/// <summary>Users and the sign-in settings (in <c>metra.app_setting</c>).</summary>
public sealed class UserStore(ServerSettings settings)
{
    public const string RequireKey = "signin.required";
    private (bool Value, DateTime At) _require = (false, DateTime.MinValue);

    private NpgsqlConnection Open()
    {
        var c = new NpgsqlConnection(settings.MetadataConnection);
        c.Open();
        return c;
    }

    private const string Columns = "id, login_name, display_name, access_level, site_id, is_active, credential, language";

    private static AppUser Read(NpgsqlDataReader r) => new(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3),
        r.IsDBNull(4) ? null : r.GetString(4), r.GetBoolean(5), !r.IsDBNull(6), r.IsDBNull(7) ? null : r.GetString(7));

    public IReadOnlyList<AppUser> All()
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand($"SELECT {Columns} FROM metra.app_user ORDER BY lower(login_name)", c);
        using var r = cmd.ExecuteReader();
        var list = new List<AppUser>();
        while (r.Read()) list.Add(Read(r));
        return list;
    }

    /// <summary>The user with this login (any case) and whether the password matches.</summary>
    public (AppUser? User, bool PasswordOk) Check(string login, string password)
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand($"SELECT {Columns} FROM metra.app_user WHERE lower(login_name) = lower(@l)", c);
        cmd.Parameters.AddWithValue("l", login.Trim());
        using var r = cmd.ExecuteReader();
        if (!r.Read()) { Passwords.Verify(password, Dummy); return (null, false); }   // same work either way
        var user = Read(r);
        return (user, Passwords.Verify(password, r.IsDBNull(6) ? null : r.GetString(6)));
    }

    public AppUser? Get(string id)
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand($"SELECT {Columns} FROM metra.app_user WHERE id = @i", c);
        cmd.Parameters.AddWithValue("i", id);
        using var r = cmd.ExecuteReader();
        return r.Read() ? Read(r) : null;
    }

    /// <summary>A user's own choice of language (M77); null = the site's.</summary>
    public void SetLanguage(string id, string? language)
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand("UPDATE metra.app_user SET language = $1, row_version = row_version + 1, modified_by = id, modified_local = localtimestamp(0) WHERE id = $2", c)
            { Parameters = { new() { Value = (object?)language ?? DBNull.Value, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Varchar }, new() { Value = id } } };
        cmd.ExecuteNonQuery();
    }

    private (bool Value, DateTime At) _anyPassword = (false, DateTime.MinValue);

    /// <summary>First setup: no active administrator has a password yet. A new database ships with
    /// an <c>admin</c> user and no password (Jeff, 2026-12-20); Central signs in as admin with the
    /// password left blank, and admin then sets passwords in Users.</summary>
    public bool FirstSetup => !AdminHasPassword;

    private bool AdminHasPassword
    {
        get
        {
            if (DateTime.Now - _anyPassword.At < TimeSpan.FromSeconds(10)) return _anyPassword.Value;
            var v = All().Any(u => u.Active && u.HasPassword && u.IsAdmin);
            _anyPassword = (v, DateTime.Now);
            return v;
        }
    }

    /// <summary>After users change (UserAdmin): first setup is worked out afresh.</summary>
    public void Invalidate() => _anyPassword = (false, DateTime.MinValue);

    /// <summary>Whether everyone must sign in (Options). Read at most every 10 seconds.</summary>
    public bool RequireSignIn
    {
        get
        {
            if (DateTime.Now - _require.At < TimeSpan.FromSeconds(10)) return _require.Value;
            using var c = Open();
            using var cmd = new NpgsqlCommand("SELECT value FROM metra.app_setting WHERE key = @k", c);
            cmd.Parameters.AddWithValue("k", RequireKey);
            var v = string.Equals(cmd.ExecuteScalar() as string, "true", StringComparison.OrdinalIgnoreCase);
            _require = (v, DateTime.Now);
            return v;
        }
    }

    public void SetRequireSignIn(bool on)
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand(
            "INSERT INTO metra.app_setting (key, value, modified_local) VALUES (@k, @v, now()) " +
            "ON CONFLICT (key) DO UPDATE SET value = excluded.value, modified_local = excluded.modified_local", c);
        cmd.Parameters.AddWithValue("k", RequireKey);
        cmd.Parameters.AddWithValue("v", on ? "true" : "false");
        cmd.ExecuteNonQuery();
        _require = (on, DateTime.Now);
    }

    private static readonly string Dummy = Passwords.Hash(Guid.NewGuid().ToString());
}
