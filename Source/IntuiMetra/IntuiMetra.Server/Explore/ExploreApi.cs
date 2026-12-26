using IntuiMetra.Server.Auth;
using IntuiMetra.Server.Storage;

namespace IntuiMetra.Server.Explore;

/// <summary>
/// Explore's API (M48, §4.9): IntuiMetra Central only, for a signed-in ADMIN or DESIGNER (DesignGate,
/// Program.cs): the dashboard login reads all of core (M47), so running SQL is a designer's tool.
/// Explore views are not shown in the viewer. AI agents use the same routes (made by "ai").
/// </summary>
public static class ExploreApi
{
    public sealed record RunRequest(string? Sql, int? MaxRows, IntuiMetra.Server.Dashboards.Period? Period = null);
    public sealed record ViewRequest(string? Name, string? Sql, string? Description, bool Replace = false, string? MadeBy = "user");
    public sealed record ReadOnlyRequest(bool ReadOnly);
    public sealed record CopyRequest(string? Source, string? Name, string? Description);
    public sealed record ExploreRequest(string? Name, string? Folder, string? Sql, string? Layout, string[]? Owners = null, string? TasksFrom = null);

    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/api/explore");   // PortGate admits Central designers only
        g.AddEndpointFilter(async (ctx, next) =>
        {
            try { return await next(ctx); }
            catch (LockedViewException ex) { return Results.Json(new { error = ex.Message }, statusCode: StatusCodes.Status403Forbidden); }
        });

        static string? Me(HttpContext http) => Session.User(http, http.RequestServices.GetRequiredService<UserStore>())?.Id;
        static IResult Do(Func<object?> action)
        {
            try { return action() is { } v ? Results.Ok(v) : Results.NoContent(); }
            catch (ExploreService.Problem p)
            {
                return Results.Json(new { error = p.Message, position = p.Position, detail = p.Detail, hint = p.Hint }, statusCode: p.Status);
            }
        }

        g.MapPost("/run", (RunRequest req, ExploreService x) => Do(() => x.Run(req.Sql, req.MaxRows, req.Period)));
        g.MapGet("/catalog", (ExploreService x) => Results.Ok(x.Catalog()));

        // The site's own views, report.ud_* (names without the prefix).
        g.MapGet("/views", (ExploreService x) => Results.Ok(x.UdViews()));
        g.MapPut("/views", (ViewRequest req, HttpContext http, ExploreService x) => Do(() =>
            x.SaveView(req.Name, req.Sql, req.Description, req.Replace, req.MadeBy == "ai" ? "ai" : "user", Me(http))));
        // Save as for a view IntuiMetra ships (M49): copied to a ud_ view, never saved over.
        g.MapPost("/views/copy", (CopyRequest req, HttpContext http, ExploreService x) => Do(() =>
            x.CopyView(req.Source, req.Name, req.Description, Me(http))));
        // A designer's read-only setting on one of the site's own views (M49).
        g.MapPut("/views/{name}/readonly", (string name, ReadOnlyRequest req, HttpContext http, ExploreService x, UserStore users) => Do(() =>
        {
            var me = Session.User(http, users);
            return x.SetViewReadOnly(name, req.ReadOnly, me?.Id, me?.Login);
        }));
        g.MapDelete("/views/{name}", (string name, HttpContext http, ExploreService x) => Do(() => { x.DropView(name, Me(http)); return null; }));

        // Explore Custom Views: the SQL and grid layout, in the same list, folders and owners as dashboards.
        g.MapGet("/cv", (HttpContext http, CustomViewStore store, UserStore users) =>
            Results.Ok(store.VisibleTo(Session.User(http, users)).Where(v => v.IsExplore)));
        g.MapGet("/cv/{code}", (string code, CustomViewStore store) =>
            store.Get(code) is { IsExplore: true } v && store.LoadExplore(v.Code) is { } content
                ? Results.Ok(new { view = v, content.Sql, content.Layout })
                : Results.NotFound(new { error = $"Explore view {code} not found" }));
        g.MapPost("/cv", (ExploreRequest req, CustomViewStore store) => Do(() =>
        {
            if (string.IsNullOrWhiteSpace(req.Name)) throw new ExploreService.Problem("A name is required.");
            if (SqlText.CheckSingle(req.Sql, out _) is { } bad) throw new ExploreService.Problem(bad);
            var owners = (req.Owners ?? []).Where(o => !string.IsNullOrWhiteSpace(o)).ToList();
            var known = store.Owners().Select(o => o.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (owners.FirstOrDefault(o => !known.Contains(o)) is { } unknown) throw new ExploreService.Problem($"Unknown owner: {unknown}");
            var code = store.CreateExplore(req.Name.Trim(), Folder(req.Folder), new ExploreContent(req.Sql!.Trim(), req.Layout, req.TasksFrom is { } from ? store.LoadExplore(from)?.Settings : null), owners);
            return new { code };
        }));
        g.MapPut("/cv/{code}", (string code, ExploreRequest req, CustomViewStore store) => Do(() =>
        {
            if (store.Get(code) is not { IsExplore: true } v) throw new ExploreService.Problem($"Explore view {code} not found", 404);
            if (SqlText.CheckSingle(req.Sql, out _) is { } bad) throw new ExploreService.Problem(bad);
            store.SaveExplore(v.Code, new ExploreContent(req.Sql!.Trim(), req.Layout));
            if (!string.IsNullOrWhiteSpace(req.Name) && (req.Name.Trim() != v.Name || Folder(req.Folder) != v.Folder))
                store.UpdateSettings(v.Code, req.Name.Trim(), Folder(req.Folder), v.Owners, v.RefreshMode, v.RefreshMinutes);
            return null;
        }));
        g.MapDelete("/cv/{code}", (string code, CustomViewStore store) =>
            store.Get(code) is { IsExplore: true } v && store.Delete(v.Code) ? Results.NoContent() : Results.NotFound(new { error = $"Explore view {code} not found" }));
    }

    private static string? Folder(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return null;
        var parts = folder.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length == 0 ? null : string.Join('/', parts);
    }
}
