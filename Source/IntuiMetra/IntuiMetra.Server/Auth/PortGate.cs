namespace IntuiMetra.Server.Auth;

/// <summary>
/// Which port serves what (M41, §7.2, §8.2a).
/// <list type="bullet">
/// <item><b>Main port</b> (browsers): the viewer. Central's pages and APIs are not found there.</item>
/// <item><b>Admin port</b> (IntuiMetra Central and the automation tray app): everything, behind the
/// client certificate (checked by Kestrel) and the admin key. Central's pages (designer, Explore,
/// Options, the schedule) also need a signed-in ADMIN or DESIGNER; the management API and the tray app's
/// status and printing are called by the programs themselves, which hold the certificate and key but no user
/// (printing only from the server's own PC).</item>
/// </list>
/// </summary>
public static class PortGate
{
    /// <summary>Central's pages and APIs: on the admin port only.</summary>
    private static readonly string[] AdminOnly =
        ["/design", "/api/designer", "/explore", "/api/explore", "/api/picker", "/translations", "/api/translations", "/options", "/automation", "/packages", "/api/packages", "/api/tasks", "/api/manage", "/api/automation", "/api/admin"];
    /// <summary>Of those, the ones a person uses in Central's windows: a signed-in designer too.</summary>
    private static readonly string[] Designers = ["/design", "/api/designer", "/explore", "/api/explore", "/api/picker", "/translations", "/api/translations", "/options", "/automation", "/packages", "/api/packages", "/api/tasks"];
    /// <summary>The schedule window is a program of its own, so its page has the sign-in form when nobody is signed in.</summary>
    private const string SchedulePage = "/automation";
    private const string LocalKeyPath = "/api/admin/localkey";
    /// <summary>Under /api/manage, what stays open without a usable Central licence: applying one.</summary>
    private const string ApplyLicencePath = "/api/manage/licence";

    private static bool Under(PathString path, string[] list) => list.Any(p => path.StartsWithSegments(p, StringComparison.OrdinalIgnoreCase));

    public static void Use(WebApplication app) => app.Use(async (http, next) =>
    {
        var admin = http.RequestServices.GetRequiredService<AdminPort>();
        var path = http.Request.Path;
        if (!admin.Is(http))
        {
            // The main port: Central's routes don't exist here (HermesServer does the same).
            if (Under(path, AdminOnly)) { http.Response.StatusCode = 404; return; }
            await next();
            return;
        }

        // The admin port: the certificate has passed. Central and the tray app on the server's own PC
        // fetch the key here; on other PCs the installer gives it to them.
        if (path.Equals(LocalKeyPath, StringComparison.OrdinalIgnoreCase))
        {
            if (!AdminPort.IsLoopback(http)) { await Refuse(http, 403, "The admin key is only given out on the server's own PC."); return; }
            await http.Response.WriteAsJsonAsync(new { adminKey = admin.Key });
            return;
        }
        if (!admin.KeyMatches(http)) { await Refuse(http, 401, "The admin key is missing or wrong."); return; }

        // Enforce with no usable Central licence (§8.2a): Central's pages and management refused; sign-in,
        // the viewer (which shows the licence notice), About and Apply licence stay, and so does what the
        // tray app shows. The schedule checks the licence itself, so its missed runs are still recorded.
        var licences = http.RequestServices.GetRequiredService<IntuiMetra.Server.Licensing.LicenceService>();
        if (!licences.Allowed(IntuiMetra.Server.Licensing.Product.Central)
            && (Under(path, Designers) || path.StartsWithSegments("/api/manage", StringComparison.OrdinalIgnoreCase) && !path.StartsWithSegments(ApplyLicencePath, StringComparison.OrdinalIgnoreCase)))
        {
            await Refuse(http, 403, "IntuiMetra Central needs a valid IntuiMetra Central licence: " + licences.Status(IntuiMetra.Server.Licensing.Product.Central).Message + ". Apply one in About.");
            return;
        }

        if (Under(path, Designers))
        {
            var user = Session.User(http, http.RequestServices.GetRequiredService<UserStore>());
            if (user is null && path.Equals(SchedulePage, StringComparison.OrdinalIgnoreCase)) { await next(); return; }
            if (user is null) { await Refuse(http, 401, "Sign in to IntuiMetra Central as a designer or administrator."); return; }
            if (!Session.MayUseCentral(user)) { await Refuse(http, 403, "Designing and Data Sets need designer access (a designer or administrator)."); return; }
        }
        await next();
    });

    private static async Task Refuse(HttpContext http, int status, string message)
    {
        http.Response.StatusCode = status;
        if (http.Request.Path.StartsWithSegments("/api"))
        {
            await http.Response.WriteAsJsonAsync(new { error = message });
            return;
        }
        http.Response.ContentType = "text/html; charset=utf-8";
        await http.Response.WriteAsync($$"""
            <!DOCTYPE html><html lang="en"><head><meta charset="utf-8"><title>IntuiMetra</title>
            <style>body{font:14px "Segoe UI",sans-serif;color:#1b2a3a;display:grid;place-items:center;height:100vh;margin:0;text-align:center}</style></head>
            <body><div><p>{{System.Net.WebUtility.HtmlEncode(message)}}</p></div></body></html>
            """);
    }
}
