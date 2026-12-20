namespace IntuiMetra.Server.Auth;

/// <summary>
/// Designing is IntuiMetra Central's (M9, §7.2): the designer page and its dashboard endpoint, and
/// Explore with its API (M48), answer only Central with a signed-in ADMIN or DESIGNER. Browsers
/// get the viewer. Central is recognised by its WebView2 mark until the admin port and client
/// certificate (M41) make that firm; the sign-in check is firm now.
/// </summary>
public static class DesignGate
{
    private static readonly string[] Paths = ["/design", "/api/designer", "/explore", "/api/explore"];

    public static bool Covers(PathString path) => Paths.Any(p => path.StartsWithSegments(p, StringComparison.OrdinalIgnoreCase));

    public static void Use(WebApplication app) => app.Use(async (http, next) =>
    {
        if (!Covers(http.Request.Path)) { await next(); return; }
        var users = http.RequestServices.GetRequiredService<UserStore>();
        var user = Session.User(http, users);
        var (status, message) =
            !Session.IsCentral(http) ? (403, "Designing and Explore are in IntuiMetra Central. A browser shows the viewer.")
            : user is null ? (401, "Sign in to IntuiMetra Central as a designer or administrator.")
            : !Session.MayUseCentral(user) ? (403, "Designing and Explore need designer access (a designer or administrator).")
            : (0, "");
        if (status == 0) { await next(); return; }

        http.Response.StatusCode = status;
        if (http.Request.Path.StartsWithSegments("/api"))
        {
            await http.Response.WriteAsJsonAsync(new { error = message });
            return;
        }
        http.Response.ContentType = "text/html; charset=utf-8";
        await http.Response.WriteAsync($$"""
            <!DOCTYPE html><html lang="en"><head><meta charset="utf-8"><title>IntuiMetra</title>
            <style>body{font:14px "Segoe UI",sans-serif;color:#1b2a3a;display:grid;place-items:center;height:100vh;margin:0;text-align:center}a{color:#13294b}</style></head>
            <body><div><img src="/img/intuimetra-logo.png" alt="IntuiMetra" width="225" height="150"><p>{{System.Net.WebUtility.HtmlEncode(message)}}</p><p><a href="/">Open the viewer</a></p></div></body></html>
            """);
    });
}
