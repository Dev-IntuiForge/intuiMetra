using Npgsql;

namespace IntuiMetra.Server.Auth;

/// <summary>A user in <c>metra.app_user</c> (D54). The public PC session is not a user.</summary>
public sealed record AppUser(string Id, string Login, string DisplayName, string AccessLevel, string? SiteId, bool Active, bool HasPassword)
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

    private const string Columns = "id, login_name, display_name, access_level, site_id, is_active, credential";

    private static AppUser Read(NpgsqlDataReader r) => new(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3),
        r.IsDBNull(4) ? null : r.GetString(4), r.GetBoolean(5), !r.IsDBNull(6));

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

    /// <summary>Renames a user's login, and its owner name with it (owners are named, M11).
    /// Null when done, otherwise why not.</summary>
    public string? Rename(string login, string newLogin)
    {
        newLogin = newLogin.Trim();
        if (newLogin.Length is 0 or > 40 || newLogin.Any(char.IsWhiteSpace)) return "A user name needs 1 to 40 characters and no spaces.";
        using var c = Open();
        using var tx = c.BeginTransaction();
        using (var taken = new NpgsqlCommand("SELECT 1 FROM metra.app_user WHERE lower(login_name) = lower(@n) AND lower(login_name) <> lower(@l)", c, tx))
        {
            taken.Parameters.AddWithValue("n", newLogin);
            taken.Parameters.AddWithValue("l", login);
            if (taken.ExecuteScalar() is not null) return $"{newLogin} is already a user.";
        }
        using var cmd = new NpgsqlCommand(
            "UPDATE metra.app_user SET login_name = @n, row_version = row_version + 1, modified_local = localtimestamp(0) " +
            "WHERE lower(login_name) = lower(@l) RETURNING id", c, tx);
        cmd.Parameters.AddWithValue("l", login);
        cmd.Parameters.AddWithValue("n", newLogin);
        try
        {
            if (cmd.ExecuteScalar() is not string id) return $"No user {login}";
            using var own = new NpgsqlCommand("UPDATE metra.owner SET name = @n WHERE owner_type = 'user' AND ref_id = @i", c, tx);
            own.Parameters.AddWithValue("n", newLogin);
            own.Parameters.AddWithValue("i", id);
            own.ExecuteNonQuery();
            tx.Commit();
            return null;
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return $"{newLogin} is already the name of a user, group or location.";
        }
    }

    public bool SetPassword(string login, string password)
    {
        _anyPassword = (false, DateTime.MinValue);
        using var c = Open();
        using var cmd = new NpgsqlCommand(
            "UPDATE metra.app_user SET credential = @h, row_version = row_version + 1, modified_local = localtimestamp(0) WHERE lower(login_name) = lower(@l)", c);
        cmd.Parameters.AddWithValue("l", login);
        cmd.Parameters.AddWithValue("h", Passwords.Hash(password));
        return cmd.ExecuteNonQuery() == 1;
    }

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
