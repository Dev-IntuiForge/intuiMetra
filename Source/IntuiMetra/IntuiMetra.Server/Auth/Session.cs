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
    public const string CentralAgent = "IntuiMetraCentral";
    private static readonly ConcurrentDictionary<string, (string Name, DateTime At)> Names = new();

    /// <summary>The signed-in user, re-read so a deactivated user stops at once.</summary>
    public static AppUser? User(HttpContext http, UserStore users)
    {
        if (http.User.Identity?.IsAuthenticated != true) return null;
        var id = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (id is null) return null;
        if (http.Items.TryGetValue("im-user", out var cached)) return cached as AppUser;
        var u = users.Get(id) is { Active: true } found ? found : null;
        http.Items["im-user"] = u;
        return u;
    }

    public static async Task<Viewer> CurrentAsync(HttpContext http, UserStore users) => new(User(http, users), await PcNameAsync(http));

    /// <summary>IntuiMetra Central marks its requests (its WebView2 user agent). Until the admin port
    /// and client certificate (M41) a browser could copy the mark.</summary>
    public static bool IsCentral(HttpContext http) => http.Request.Headers.UserAgent.ToString().Contains(CentralAgent, StringComparison.Ordinal);

    /// <summary>
    /// Whether this page must have a signed-in user (M45). Central always (only ADMIN and DESIGNER
    /// users), except during first setup; a browser only when Options require it.
    /// </summary>
    public static bool MustSignIn(HttpContext http, UserStore users) =>
        IsCentral(http) ? !users.FirstSetup : users.RequireSignIn;

    /// <summary>Who may set passwords and the sign-in option: a signed-in administrator, or
    /// anyone during first setup (no administrator has a password yet).</summary>
    public static bool MayManageUsers(HttpContext http, UserStore users) =>
        users.FirstSetup || User(http, users) is { IsAdmin: true };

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

    public static ClaimsPrincipal Principal(AppUser u) => new(new ClaimsIdentity(
    [
        new Claim(ClaimTypes.NameIdentifier, u.Id),
        new Claim(ClaimTypes.Name, u.Login),
    ], "IntuiMetra"));
}
