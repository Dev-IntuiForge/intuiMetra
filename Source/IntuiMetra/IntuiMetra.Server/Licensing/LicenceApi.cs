using static IntuiMetra.Server.Translations.Words;
using System.Security.Cryptography;

namespace IntuiMetra.Server.Licensing;

/// <summary>
/// Licence endpoints (§8, M44):
/// <list type="bullet">
/// <item><c>GET /api/licence</c>: both licences' status, for the status bar's key icon.</item>
/// <item><c>POST /api/licence/seat</c>: a page asks for, or keeps, its seat (its heartbeat).</item>
/// <item><c>POST /api/licence/seat/release</c>: the page is closing.</item>
/// <item><c>POST /api/manage/licence/apply</c>: Apply licence (Central).</item>
/// </list>
/// In Enforce mode the viewer's dashboard endpoint answers only devices holding a seat.
/// </summary>
public static class LicenceApi
{
    public const string DeviceCookie = "im_device";

    public sealed record SeatRequest(string? Product, string? User);
    public sealed record ApplyRequest(string? LicenceId, string? Password);

    /// <summary>A licence message for the person reading it. They are made in the background, in English.</summary>
    public static string Message(string message) => Made(message, "The Licence Server at {0} can't be reached", "No {0} licence has been applied");

    public static object Describe(LicenceStatus s, LicensingOptions o) => new
    {
        product = s.ProductName,
        option = s.Option,
        state = s.State.ToString(),
        usable = s.Usable(o.Grace),
        licenceId = s.LicenceId,
        message = Message(s.Message),
        quantity = s.Quantity,
        inUse = s.InUse,
        floating = s.Floating,
        expires = s.ExpiresLocal,
        checkedAt = s.CheckedLocal,
        lastValid = s.LastValidLocal,
    };

    public static void Map(WebApplication app)
    {
        app.MapGet("/api/licence", (LicenceService svc) => Results.Ok(new
        {
            mode = svc.Options.Enforce ? "Enforce" : "Report",
            pageBeatSeconds = (int)LicenceService.PageBeat.TotalSeconds,
            viewer = Describe(svc.Status(Product.Viewer), svc.Options),
            central = Describe(svc.Status(Product.Central), svc.Options),
        }));

        app.MapPost("/api/licence/seat", async (SeatRequest req, HttpContext http, LicenceService svc, IntuiMetra.Server.Auth.UserStore users, CancellationToken ct) =>
        {
            if (Holder(req, http, users) is not var (product, clientId, device)) return Results.BadRequest(new { error = "Central must say which Windows user it is." });
            // Signed out where sign-in is needed: the sign-in screen doesn't take a seat.
            if (IntuiMetra.Server.Auth.Session.Blocked(http, users))
                return Results.Ok(new { granted = false, allowed = false, signIn = true, message = T("Sign in to use IntuiMetra."),
                    mode = svc.Options.Enforce ? "Enforce" : "Report", licence = Describe(svc.Status(product), svc.Options) });
            var r = await svc.SeatAsync(product, clientId, device, ct);
            return Results.Ok(new
            {
                granted = r.Granted,
                allowed = r.Allowed,
                message = Message(r.Message),
                mode = svc.Options.Enforce ? "Enforce" : "Report",
                licence = Describe(r.Status, svc.Options),
            });
        });

        app.MapPost("/api/licence/seat/release", async (SeatRequest req, HttpContext http, LicenceService svc, IntuiMetra.Server.Auth.UserStore users, CancellationToken ct) =>
        {
            if (Holder(req, http, users) is var (product, clientId, _)) await svc.ReleaseAsync(product, clientId, ct);
            return Results.NoContent();
        });

        // The activation password goes to the Licence Server and nowhere else: not logged, not stored.
        app.MapPost("/api/manage/licence/apply", async (ApplyRequest req, LicenceService svc, CancellationToken ct) =>
        {
            var (ok, message, product) = await svc.ApplyAsync(req.LicenceId ?? "", req.Password ?? "", ct);
            return ok ? Results.Ok(new { message, product = product?.ToString() })
                      : Results.BadRequest(new { error = message, product = product?.ToString() });
        });

        // Enforce mode: dashboards only for a device holding a seat (Central's or a viewer's).
        app.Use(async (ctx, next) =>
        {
            var svc = ctx.RequestServices.GetRequiredService<LicenceService>();
            if (svc.Options.Enforce && ctx.Request.Path.StartsWithSegments("/api/viewer")
                && !svc.DeviceHoldsSeat(ctx.Request.Cookies[DeviceCookie]))
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                await ctx.Response.WriteAsJsonAsync(new { error = T("This device has no IntuiMetra seat.") });
                return;
            }
            await next();
        });
    }

    /// <summary>Who holds the seat (§8.2): a viewer is its device, plus the user once signed in
    /// (the public PC session is the device alone); Central is its signed-in user (its Windows
    /// user only before any user has a password). The port decides which (M41): the admin port
    /// takes a Central seat, for viewing too; the main port a viewer seat, whatever the page asks.</summary>
    private static (Product, string, string)? Holder(SeatRequest req, HttpContext http, IntuiMetra.Server.Auth.UserStore users)
    {
        var device = DeviceToken(http);
        if (IntuiMetra.Server.Auth.Session.IsCentral(http))
            return IntuiMetra.Server.Auth.Session.User(http, users) is { } signedIn ? (Product.Central, $"Central:{signedIn.Login}", device)
                 : req.User is { Length: > 0 } u ? (Product.Central, $"Central:{u.Trim()}", device) : null;
        return (Product.Viewer, ViewerClientId(http, IntuiMetra.Server.Auth.Session.User(http, users)?.Login), device);
    }

    /// <summary>The viewer seat's ClientID: <c>Viewer:{device}</c>, or <c>Viewer:{device}:{login}</c> signed in.</summary>
    public static string ViewerClientId(HttpContext http, string? login) =>
        login is null ? $"Viewer:{DeviceToken(http)}" : $"Viewer:{DeviceToken(http)}:{login}";

    /// <summary>The device token cookie (§8.2), made on first use.</summary>
    public static string DeviceToken(HttpContext http)
    {
        if (http.Request.Cookies[DeviceCookie] is { Length: >= 16 } t) return t;
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
        http.Response.Cookies.Append(DeviceCookie, token, new CookieOptions
        {
            HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, IsEssential = true,
            Expires = DateTimeOffset.Now.AddYears(2),
        });
        return token;
    }
}
