using IntuiMetra.Server.Licensing;
using IntuiMetra.Server.Translations;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using static IntuiMetra.Server.Translations.Words;

namespace IntuiMetra.Server.Auth;

/// <summary>
/// Sign-in (§7.3, M45):
/// <list type="bullet">
/// <item><c>GET /api/session</c>: who is using the page, and whether sign-in is required.</item>
/// <item><c>POST /api/session/signin</c>, <c>/signout</c>: the page's seat moves with the identity.</item>
/// <item><c>/api/manage/signin</c>: Options (Central). Users and groups: <see cref="UserAdminApi"/>.</item>
/// </list>
/// With sign-in required, anonymous browsers get no views, no dashboards and no seat. Central is
/// exempt so its Options can always turn the setting off.
/// </summary>
public static class SessionApi
{
    public sealed record ScopeOverride(bool AllData);
    public sealed record SignInRequest(string? Login, string? Password, string? Confirm = null);
    public sealed record RequireRequest(bool Required, string? Language = null);
    public sealed record LanguageRequest(string? Language);
    public sealed record PasswordRequest(string? Password);

    public static void Map(WebApplication app)
    {
        app.MapGet("/api/session", async (HttpContext http, UserStore users, Words words) =>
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
                language = v.User?.Language,
                languages = words.Languages,
            });
        });

        // A person's own language (M77), in the sign-in window. The public session has the site's.
        app.MapPut("/api/session/language", (LanguageRequest req, HttpContext http, UserStore users, Words words) =>
        {
            if (Session.User(http, users) is not { } u) return Results.Json(new { error = T("Sign in to use IntuiMetra.") }, statusCode: 401);
            try { users.SetLanguage(u.Id, words.Chosen(req.Language)); return Results.NoContent(); }
            catch (UserAdmin.Refused r) { return Results.BadRequest(new { error = T(r.Message) }); }
        });

        app.MapPost("/api/session/signin", async (SignInRequest req, HttpContext http, UserStore users, LicenceService licences, IntuiMetra.Server.Scope.ScopeService scope, SessionStore sessions, ILogger<UserStore> log) =>
        {
            var (user, ok) = users.Check(req.Login ?? "", req.Password ?? "");
            // A new installation's admin has no password: Central signs in with it blank, then sets one
            // (M45). Only until some administrator has a password, so a later passwordless admin row
            // isn't an open door.
            if (user is { IsAdmin: true, HasPassword: false } && string.IsNullOrEmpty(req.Password) && Session.IsCentral(http) && users.FirstSetup) ok = true;
            if (user is null || !ok || !user.Active)
            {
                log.LogWarning("Sign-in refused for {Login} from {Pc}", req.Login, await Session.PcNameAsync(http));
                return Results.Json(new { error = T("That user name and password don't match.") }, statusCode: 401);
            }
            if (Session.IsCentral(http) && !Session.MayUseCentral(user))
                return Results.Json(new { error = $"{user.DisplayName} can't use IntuiMetra Central (it needs Designer or Administrator access)." }, statusCode: 403);
            scope.ClearOverride(user.Id);   // All data is off at every sign-in (M50)
            // Signing in again ends the session this browser had (and its connections).
            if (Session.SessionId(http) is { } previous) sessions.End(previous, "signed in again");
            var sid = sessions.Start(user, await Session.PcNameAsync(http), Session.IsCentral(http));
            await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, Session.Principal(user, sid));
            // The device's public seat goes now; the page takes the user's seat on its next heartbeat.
            await licences.ReleaseAsync(Product.Viewer, LicenceApi.ViewerClientId(http, null));
            log.LogInformation("Signed in: {Login} on {Pc}", user.Login, await Session.PcNameAsync(http));
            return Results.Ok(new { name = user.DisplayName });
        });

        // The administrator's override (M50): Central only, administrators only. Compliance first:
        // off at sign-in, visible on the status bar while on, every switch logged.
        app.MapGet("/api/session/scope", (HttpContext http, UserStore users, IntuiMetra.Server.Scope.ScopeService scope) =>
        {
            var u = Session.User(http, users);
            var sites = u is null ? null : scope.Sites(u.Id);
            return Results.Ok(new
            {
                canOverride = u is { IsAdmin: true } && Session.IsCentral(http),
                allData = u is not null && Session.IsCentral(http) && u.IsAdmin && scope.OverrideOn(u.Id),
                restricted = sites is not null,
                siteCount = sites?.Length,
            });
        });
        app.MapPut("/api/session/scope", (ScopeOverride req, HttpContext http, UserStore users, IntuiMetra.Server.Scope.ScopeService scope) =>
        {
            if (!Session.IsCentral(http) || Session.User(http, users) is not { IsAdmin: true } u)
                return Results.Json(new { error = "Only an administrator, in IntuiMetra Central, can see all data." }, statusCode: 403);
            scope.SetOverride(u, req.AllData);
            return Results.Ok(new { allData = req.AllData });
        });

        app.MapPost("/api/session/signout", async (HttpContext http, UserStore users, LicenceService licences, IntuiMetra.Server.Scope.ScopeService scope, SessionStore sessions) =>
        {
            if (Session.User(http, users) is { } u)
            {
                await licences.ReleaseAsync(Product.Viewer, LicenceApi.ViewerClientId(http, u.Login));
                scope.ClearOverride(u.Id);
            }
            // Signing out ends the session everywhere and terminates its database connections (M50).
            if (Session.SessionId(http) is { } sid) sessions.End(sid, "signed out");
            await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.NoContent();
        });

        // Users and the sign-in option: a signed-in administrator, or first setup (M45).
        var manage = app.MapGroup("/api/manage").AddEndpointFilter(async (ctx, next) =>
            Session.MayManageUsers(ctx.HttpContext, ctx.HttpContext.RequestServices.GetRequiredService<UserStore>())
                ? await next(ctx)
                : Results.Json(new { error = "Sign in to IntuiMetra Central as an administrator to manage users and sign-in." }, statusCode: 403));
        manage.MapGet("/signin", (UserStore users, Words words) => Results.Ok(new
        {
            required = users.RequireSignIn,
            language = words.Site,
            languages = words.Languages,
            firstSetup = users.FirstSetup,
            users = users.All().Select(u => new { u.Login, u.DisplayName, u.AccessLevel, u.Active, u.HasPassword }),
        }));
        manage.MapPut("/signin", (RequireRequest req, UserStore users, Words words) =>
        {
            // Never lock everyone out: someone must be able to sign in first.
            if (req.Required && !users.All().Any(u => u.Active && u.HasPassword))
                return Results.BadRequest(new { error = "Give a user a password before requiring sign-in: without one nobody could sign in in a browser." });
            if (req.Language is not null)
                try { words.SetSite(req.Language); } catch (UserAdmin.Refused r) { return Results.BadRequest(new { error = r.Message }); }
            users.SetRequireSignIn(req.Required);
            return Results.NoContent();
        });

        // Sign-in needed (Central always, browsers when required): no dashboards until signed in.
        app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Path.StartsWithSegments("/api/viewer"))
            {
                var users = ctx.RequestServices.GetRequiredService<UserStore>();
                if (Session.Blocked(ctx, users))
                {
                    ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    await ctx.Response.WriteAsJsonAsync(new { error = T("Sign in to use IntuiMetra.") });
                    return;
                }
            }
            await next();
        });
    }
}
