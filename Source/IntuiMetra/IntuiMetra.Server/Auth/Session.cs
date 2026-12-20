using System.Collections.Concurrent;
using System.Net;
using System.Security.Claims;

namespace IntuiMetra.Server.Auth;

/// <summary>
/// Who is using a page (§7.3, M45). Signed in: a user from <c>metra.app_user</c>. Otherwise the
/// public PC session: named after the PC, not a user (no row, no password), public Custom Views
/// only. It still takes a seat. A browser doesn't reveal its PC's name, so the server looks the
/// client's address up in DNS (once, briefly); failing that it shows the address.
/// </summary>
public sealed record Viewer(AppUser? User, string PcName)
{
    public bool SignedIn => User is not null;
    public string Name => User?.DisplayName ?? PcName;
}

public static class Session
{
    private static readonly ConcurrentDictionary<string, (string Name, DateTime At)> Names = new();

    /// <summary>The signed-in user, re-read so a deactivated user stops at once. On the admin port only
    /// a Central user (ADMIN or DESIGNER) counts as signed in: the cookie is the host's, not the
    /// port's, so a viewer-level user's browser sign-in must not carry over to Central (M41).</summary>
    public static AppUser? User(HttpContext http, UserStore users)
    {
        if (http.User.Identity?.IsAuthenticated != true) return null;
        var id = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (id is null) return null;
        if (http.Items.TryGetValue("im-user", out var cached)) return cached as AppUser;
        // A signed-out session stops everywhere at once, copies of its cookie included (M50).
        var sid = SessionId(http);
        var u = sid is not null && http.RequestServices.GetRequiredService<SessionStore>().IsOpen(sid)
            && users.Get(id) is { Active: true } found && (MayUseCentral(found) || !IsCentral(http)) ? found : null;
        http.Items["im-user"] = u;
        return u;
    }

    public static async Task<Viewer> CurrentAsync(HttpContext http, UserStore users) => new(User(http, users), await PcNameAsync(http));

/// <summary>IntuiMetra Central: the request came in on the admin port, with its client certificate
    /// and the admin key (M41, PortGate).</summary>
    public static bool IsCentral(HttpContext http) => http.RequestServices.GetRequiredService<AdminPort>().Is(http);

    /// <summary>
    /// Whether this page must have a signed-in user (M45). Central always (only ADMIN and DESIGNER
    /// users); a browser only when Options require it.
    /// </summary>
    public static bool MustSignIn(HttpContext http, UserStore users) =>
        IsCentral(http) || users.RequireSignIn;

    /// <summary>Who may manage users and the sign-in option: a signed-in administrator.</summary>
    public static bool MayManageUsers(HttpContext http, UserStore users) => User(http, users) is { IsAdmin: true };

    /// <summary>Signed out where sign-in is needed: no views, no dashboards, no seat.</summary>
    public static bool Blocked(HttpContext http, UserStore users) => MustSignIn(http, users) && User(http, users) is null;

    public static bool MayUseCentral(AppUser u) => u.AccessLevel is "ADMIN" or "DESIGNER";

    public static async Task<string> PcNameAsync(HttpContext http)
    {
        var ip = http.Connection.RemoteIpAddress;
        if (ip is null) return "Unknown PC";
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip)) return Environment.MachineName;
        var key = ip.ToString();
        if (Names.TryGetValue(key, out var n) && DateTime.Now - n.At < TimeSpan.FromHours(1)) return n.Name;
        var name = key;
        try
        {
            var lookup = Dns.GetHostEntryAsync(ip);
            if (await Task.WhenAny(lookup, Task.Delay(1000)) == lookup && lookup.Result.HostName is { Length: > 0 } h && h != key)
                name = h.Split('.')[0].ToUpperInvariant();
        }
        catch { }
        Names[key] = (name, DateTime.Now);
        return name;
    }

    /// <summary>The sign-in session the cookie names (M50); null when signed out.</summary>
    public static string? SessionId(HttpContext http) =>
        http.User.Identity?.IsAuthenticated == true ? http.User.FindFirstValue(SessionStore.Claim) : null;

    public static ClaimsPrincipal Principal(AppUser u, string sessionId) => new(new ClaimsIdentity(
    [
        new Claim(ClaimTypes.NameIdentifier, u.Id),
        new Claim(SessionStore.Claim, sessionId),
        new Claim(ClaimTypes.Name, u.Login),
    ], "IntuiMetra"));
}
