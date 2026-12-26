using System.Collections.Concurrent;
using IntuiMetra.Server.Auth;
using Npgsql;

namespace IntuiMetra.Server.Scope;

/// <summary>
/// A user's data scope (M50, §7.3c). PostgreSQL filters the reader's and author's rows by the
/// signed token in each connection (<c>intuimetra.scope</c>); this service works out whose request
/// it is, which sites they see, and has the database issue the token (only the app login can).
/// <list type="bullet">
/// <item>Signed in: the user's own scope plus their groups' (<c>metra.user_scope_sites</c>); none anywhere = every site.</item>
/// <item>An administrator in IntuiMetra Central who switched the override on: every site (compliance first, off at sign-in, logged).</item>
/// <item>The public PC session (no user, a browser on the main port): every site, in published views (§7.3a; sites that mind require sign-in). Nobody signed in on the admin port: no data.</item>
/// <item>A task the server runs (M62): the scope of whoever asked for it (<see cref="WorkFor"/>).</item>
/// <item>No request (drop folder, packages' checks): no token, so no rows.</item>
/// </list>
/// </summary>
public sealed class ScopeService(ServerSettings settings, IHttpContextAccessor http, UserStore users, ILogger<ScopeService> log)
{
    /// <summary>Set by code that works for someone other than the request's user (an automation job).</summary>
    public const string ItemKey = "intuimetra.scope";

    // Work with no request at all (a task the server runs): its token goes with the work, across threads.
    private static readonly AsyncLocal<string?> Working = new();

    private readonly ConcurrentDictionary<string, (string Token, DateTime Until)> _tokens = new();
    private readonly ConcurrentDictionary<string, bool> _override = new(StringComparer.Ordinal);
    private static readonly TimeSpan Keep = TimeSpan.FromMinutes(1);

    /// <summary>The token for the current request (empty: no data).</summary>
    public string Current()
    {
        if (Working.Value is { } working) return working;
        if (http.HttpContext is not { } ctx) return "";
        if (ctx.Items.TryGetValue(ItemKey, out var set) && set is string given) return given;
        var user = Session.User(ctx, users);
        // The public PC session is a browser on the main port. On the admin port (Central, the runner)
        // nobody signed in means no data: a runner's export names its job (whose user's scope applies).
        if (user is null) return Session.IsCentral(ctx) ? "" : TokenForSites(null, "public");
        if (user.IsAdmin && Session.IsCentral(ctx) && _override.ContainsKey(user.Id)) return TokenForSites(null, "all");
        return TokenFor(user.Id);
    }

    /// <summary>The token for a user's own scope (no override).</summary>
    public string TokenFor(string userId) =>
        Cached("user:" + userId, () => TokenForSitesUncached(Sites(userId)));

    /// <summary>Until disposed, everything this work reads is what the user may see (M62).</summary>
    public IDisposable WorkFor(string userId)
    {
        Working.Value = TokenFor(userId);
        return new Done();
    }
    private sealed class Done : IDisposable { public void Dispose() => Working.Value = null; }

    /// <summary>The token for every site.</summary>
    public string AllSites() => TokenForSites(null, "all");

    /// <summary>The sites a user sees, or null for every site.</summary>
    public string[]? Sites(string userId)
    {
        using var c = new NpgsqlConnection(settings.MetadataConnection);
        c.Open();
        using var cmd = new NpgsqlCommand("SELECT metra.user_scope_sites(@u)", c);
        cmd.Parameters.AddWithValue("u", userId);
        return cmd.ExecuteScalar() as string[];
    }

    private string TokenForSites(string[]? sites, string key) => Cached(key, () => TokenForSitesUncached(sites));

    private string TokenForSitesUncached(string[]? sites)
    {
        using var c = new NpgsqlConnection(settings.MetadataConnection);
        c.Open();
        using var cmd = new NpgsqlCommand("SELECT core.scope_issue(@s)", c);
        cmd.Parameters.Add(new NpgsqlParameter("s", NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Text) { Value = (object?)sites ?? DBNull.Value });
        return (string)cmd.ExecuteScalar()!;
    }

    private string Cached(string key, Func<string> make)
    {
        if (_tokens.TryGetValue(key, out var t) && t.Until > DateTime.UtcNow) return t.Token;
        var token = make();
        _tokens[key] = (token, DateTime.UtcNow + Keep);
        return token;
    }

    /// <summary>After users, groups or scopes change.</summary>
    public void Invalidate() => _tokens.Clear();

    /// <summary>A connection string that carries the token (none: the database shows no rows) and an application name.</summary>
    public static string With(string connection, string token, string appName = "IntuiMetra")
    {
        var b = new NpgsqlConnectionStringBuilder(connection) { ApplicationName = appName };
        if (!string.IsNullOrEmpty(token)) b.Options = $"-c {ItemKey}={token}";
        // Npgsql pools by connection string, so each scope has its own pool: keep each small and let
        // idle connections go after a minute, or a chain of store logins would hold PostgreSQL's
        // connections (max_connections, 100 by default).
        b.MaxPoolSize = Math.Min(b.MaxPoolSize, 10);
        b.ConnectionIdleLifetime = Math.Min(b.ConnectionIdleLifetime, 60);
        return b.ConnectionString;
    }

    /// <summary>Dashboards and Explore read through it: read-only besides having no write rights.</summary>
    public string Reporting() => ReadOnly(With(settings.ReportingConnection, Current(), AppName()));
    public string Authoring() => With(settings.AuthoringConnection, Current(), AppName());

    private static string ReadOnly(string connection)
    {
        var b = new NpgsqlConnectionStringBuilder(connection);
        b.Options = ((b.Options ?? "") + " -c default_transaction_read_only=on").Trim();
        return b.ConnectionString;
    }

    /// <summary>The connection's application name: a signed-in session's id, so signing out can
    /// terminate its connections (SessionStore); each session has its own small pool.</summary>
    public string AppName() =>
        Working.Value is null && http.HttpContext is { } ctx && !ctx.Items.ContainsKey(ItemKey) && Session.SessionId(ctx) is { } sid && Session.User(ctx, users) is not null
            ? SessionStore.AppName(sid) : "IntuiMetra";

    // ---- the administrator's override (Central only) ----

    public bool OverrideOn(string userId) => _override.ContainsKey(userId);

    public void SetOverride(AppUser user, bool on)
    {
        if (on) _override[user.Id] = true; else _override.TryRemove(user.Id, out _);
        using var c = new NpgsqlConnection(settings.MetadataConnection);
        c.Open();
        using var cmd = new NpgsqlCommand("INSERT INTO metra.scope_override_log (app_user_id, login_name, all_data) VALUES (@u, @l, @a)", c);
        cmd.Parameters.AddWithValue("u", user.Id);
        cmd.Parameters.AddWithValue("l", user.Login);
        cmd.Parameters.AddWithValue("a", on);
        cmd.ExecuteNonQuery();
        log.LogInformation("Scope: {User} switched All data {State}", user.Login, on ? "on" : "off");
    }

    /// <summary>Off at every sign-in and sign-out.</summary>
    public void ClearOverride(string? userId) { if (userId is not null) _override.TryRemove(userId, out _); }
}
