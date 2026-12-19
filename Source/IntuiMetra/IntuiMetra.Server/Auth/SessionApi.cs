using IntuiMetra.Server.Licensing;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace IntuiMetra.Server.Auth;

/// <summary>
/// Sign-in (§7.3, M45):
/// <list type="bullet">
/// <item><c>GET /api/session</c>: who is using the page, and whether sign-in is required.</item>
/// <item><c>POST /api/session/signin</c>, <c>/signout</c>: the page's seat moves with the identity.</item>
/// <item><c>/api/manage/signin</c>, <c>/api/manage/users</c>: Options (Central).</item>
/// </list>
/// With sign-in required, anonymous browsers get no views, no dashboards and no seat. Central is
/// exempt so its Options can always turn the setting off.
/// </summary>
public static class SessionApi
{
    public sealed record SignInRequest(string? Login, string? Password, string? Confirm = null);
    public sealed record RequireRequest(bool Required);
    public sealed record PasswordRequest(string? Password);
    public sealed record RenameRequest(string? Login);

    public static void Map(WebApplication app)
    {
        app.MapGet("/api/session", async (HttpContext http, UserStore users) =>
        {
            var v = await Session.CurrentAsync(http, users);
            return Results.Ok(new
            {
                signedIn = v.SignedIn,
                name = v.Name,
                login = v.User?.Login,
                accessLevel = v.User?.AccessLevel,
                pc = v.PcName,
                requireSignIn = users.RequireSignIn,
                mustSignIn = Session.MustSignIn(http, users),
                central = Session.IsCentral(http),
                firstSetup = users.FirstSetup,
                noPassword = v.User is { HasPassword: false },
            });
        });

        app.MapPost("/api/session/signin", async (SignInRequest req, HttpContext http, UserStore users, LicenceService licences, ILogger<UserStore> log) =>
        {
            var (user, ok) = users.Check(req.Login ?? "", req.Password ?? "");
            // A new installation's admin has no password: Central signs in with it blank, then sets one
            // (M45). Only until some administrator has a password, so a later passwordless admin row
            // isn't an open door.
            if (user is { IsAdmin: true, HasPassword: false } && string.IsNullOrEmpty(req.Password) && Session.IsCentral(http) && users.FirstSetup) ok = true;
            if (user is null || !ok || !user.Active)
            {
                log.LogWarning("Sign-in refused for {Login} from {Pc}", req.Login, await Session.PcNameAsync(http));
                return Results.Json(new { error = "That user name and password don't match." }, statusCode: 401);
            }
            if (Session.IsCentral(http) && !Session.MayUseCentral(user))
                return Results.Json(new { error = $"{user.DisplayName} can't use IntuiMetra Central (it needs Designer or Administrator access)." }, statusCode: 403);
            await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, Session.Principal(user));
            // The device's public seat goes now; the page takes the user's seat on its next heartbeat.
            await licences.ReleaseAsync(Product.Viewer, LicenceApi.ViewerClientId(http, null));
            log.LogInformation("Signed in: {Login} on {Pc}", user.Login, await Session.PcNameAsync(http));
            return Results.Ok(new { name = user.DisplayName });
        });

        app.MapPost("/api/session/signout", async (HttpContext http, UserStore users, LicenceService licences) =>
        {
            if (Session.User(http, users) is { } u)
                await licences.ReleaseAsync(Product.Viewer, LicenceApi.ViewerClientId(http, u.Login));
            await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.NoContent();
        });

        // Users and the sign-in option: a signed-in administrator, or first setup (M45).
        var manage = app.MapGroup("/api/manage").AddEndpointFilter(async (ctx, next) =>
            Session.MayManageUsers(ctx.HttpContext, ctx.HttpContext.RequestServices.GetRequiredService<UserStore>())
                ? await next(ctx)
                : Results.Json(new { error = "Sign in to IntuiMetra Central as an administrator to manage users and sign-in." }, statusCode: 403));
        manage.MapGet("/signin", (UserStore users) => Results.Ok(new
        {
            required = users.RequireSignIn,
            firstSetup = users.FirstSetup,
            users = users.All().Select(u => new { u.Login, u.DisplayName, u.AccessLevel, u.Active, u.HasPassword }),
        }));
        manage.MapPut("/signin", (RequireRequest req, UserStore users) =>
        {
            // Never lock everyone out: someone must be able to sign in first.
            if (req.Required && !users.All().Any(u => u.Active && u.HasPassword))
                return Results.BadRequest(new { error = "Give a user a password before requiring sign-in: without one nobody could sign in in a browser." });
            users.SetRequireSignIn(req.Required);
            return Results.NoContent();
        });
        manage.MapPut("/users/{login}/login", (string login, RenameRequest req, UserStore users) =>
            users.Rename(login, req.Login ?? "") is { } problem ? Results.BadRequest(new { error = problem }) : Results.NoContent());
        manage.MapPut("/users/{login}/password", (string login, PasswordRequest req, UserStore users) =>
            Passwords.Problem(req.Password) is { } problem ? Results.BadRequest(new { error = problem })
            : users.SetPassword(login, req.Password!) ? Results.NoContent()
            : Results.NotFound(new { error = $"No user {login}" }));

        // Sign-in needed (Central always, browsers when required): no dashboards until signed in.
        app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Path.StartsWithSegments("/api/viewer"))
            {
                var users = ctx.RequestServices.GetRequiredService<UserStore>();
                if (Session.Blocked(ctx, users))
                {
                    ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    await ctx.Response.WriteAsJsonAsync(new { error = "Sign in to use IntuiMetra." });
                    return;
                }
            }
            await next();
        });
    }
}
