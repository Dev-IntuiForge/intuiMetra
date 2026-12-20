using System.Collections.Concurrent;
using Npgsql;

namespace IntuiMetra.Server.Auth;

/// <summary>
/// Sign-in sessions (M50; Jeff 2026-12-21: "once signed out, any active connections should be
/// terminated"). Each sign-in is a <c>metra.app_session</c> row and the auth cookie carries its id.
/// Signing out closes the row, so that cookie (and any copy of it) stops working at once, and
/// terminates the database connections opened for the session, running queries included: they
/// carry <c>IntuiMetra s:{id}</c> as their application name (<see cref="Scope.ScopeService"/>).
/// </summary>
public sealed class SessionStore(ServerSettings settings, ILogger<SessionStore> log)
{
    public const string Claim = "im_sid";
    private readonly ConcurrentDictionary<string, (bool Open, DateTime At)> _open = new(StringComparer.Ordinal);
    private static readonly TimeSpan Keep = TimeSpan.FromSeconds(30);

    /// <summary>The application name of a session's database connections.</summary>
    public static string AppName(string sessionId) => "IntuiMetra s:" + sessionId;

    public string Start(AppUser user, string pc, bool central)
    {
        var id = Guid.NewGuid().ToString("N");
        using var c = Open();
        using var cmd = new NpgsqlCommand(
            "INSERT INTO metra.app_session (id, app_user_id, login_name, pc_name, central) VALUES (@id, @u, @l, @pc, @c)", c);
        cmd.Parameters.AddWithValue("id", id);
        cmd.Parameters.AddWithValue("u", user.Id);
        cmd.Parameters.AddWithValue("l", user.Login);
        cmd.Parameters.AddWithValue("pc", pc);
        cmd.Parameters.AddWithValue("c", central);
        cmd.ExecuteNonQuery();
        _open[id] = (true, DateTime.Now);
        return id;
    }

    /// <summary>Whether the session is still signed in. This server ends sessions itself, so its own
    /// cache is exact; the short expiry only matters if another process closes rows.</summary>
    public bool IsOpen(string id)
    {
        if (_open.TryGetValue(id, out var o) && (!o.Open || DateTime.Now - o.At < Keep)) return o.Open;
        using var c = Open();
        using var cmd = new NpgsqlCommand("SELECT ended_local IS NULL FROM metra.app_session WHERE id = @id", c);
        cmd.Parameters.AddWithValue("id", id);
        var open = cmd.ExecuteScalar() is true;
        _open[id] = (open, DateTime.Now);
        return open;
    }

    /// <summary>Signs the session out everywhere and terminates its database connections.</summary>
    public void End(string id, string how)
    {
        _open[id] = (false, DateTime.Now);
        try
        {
            using var c = Open();
            using (var cmd = new NpgsqlCommand(
                "UPDATE metra.app_session SET ended_local = localtimestamp, ended_how = @h WHERE id = @id AND ended_local IS NULL", c))
            {
                cmd.Parameters.AddWithValue("id", id);
                cmd.Parameters.AddWithValue("h", how);
                cmd.ExecuteNonQuery();
            }
            using var end = new NpgsqlCommand("SELECT metra.end_session_connections(@id)", c);
            end.Parameters.AddWithValue("id", id);
            var n = end.ExecuteScalar();
            log.LogInformation("Session {Session} ended ({How}): {Count} database connection(s) terminated", id, how, n);
        }
        catch (Exception e) { log.LogWarning("Session {Session}: couldn't end it in the database: {Message}", id, e.Message); }
    }

    private NpgsqlConnection Open()
    {
        var c = new NpgsqlConnection(settings.MetadataConnection);
        c.Open();
        return c;
    }
}
