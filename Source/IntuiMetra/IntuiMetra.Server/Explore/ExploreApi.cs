using IntuiMetra.Server.Auth;
using IntuiMetra.Server.Storage;

namespace IntuiMetra.Server.Explore;

/// <summary>
/// The Data Sets page's API (M48, M68, §4.9): IntuiMetra Central only, for a signed-in ADMIN or DESIGNER (DesignGate,
/// Program.cs): the dashboard login reads all of core (M47), so running SQL is a designer's tool.
/// Data Sets are not shown in the viewer. AI agents use the same routes (made by "ai").
/// </summary>
public static class ExploreApi
{
    public sealed record RunRequest(string? Sql, int? MaxRows, IntuiMetra.Server.Dashboards.Period? Period = null, string? DateColumn = null, ExploreService.Match[]? Matches = null);
    public sealed record ViewRequest(string? Name, string? Sql, string? Description, bool Replace = false, string? MadeBy = "user", bool Confirmed = false);
    public sealed record ReadOnlyRequest(bool ReadOnly);
    public sealed record CopyRequest(string? Source, string? Name, string? Description);
    public sealed record ShowRequest(bool Show);
    public sealed record LayoutRequest(string? Name, string? Layout, bool MakeDefault = false);

    public sealed record ExportTypeRequest(string? Type);

    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/api/explore");   // PortGate admits Central designers only
        g.AddEndpointFilter(async (ctx, next) =>
        {
            try { return await next(ctx); }
            catch (LockedViewException ex) { return Results.Json(new { error = ex.Message }, statusCode: StatusCodes.Status403Forbidden); }
            catch (KeyNotFoundException ex) { return Results.Json(new { error = ex.Message }, statusCode: StatusCodes.Status404NotFound); }
        });

        static string? Me(HttpContext http) => Session.User(http, http.RequestServices.GetRequiredService<UserStore>())?.Id;
        static IResult Do(Func<object?> action)
        {
            try { return action() is { } v ? Results.Ok(v) : Results.NoContent(); }
            catch (ExploreService.Problem p)
            {
                return Results.Json(new { error = p.Message, position = p.Position, detail = p.Detail, hint = p.Hint, confirm = p.Confirm, level = p.Level }, statusCode: p.Status);
            }
        }

        g.MapPost("/run", (RunRequest req, ExploreService x) => Do(() => x.Run(req.Sql, req.MaxRows, req.Period, dateColumn: req.DateColumn, matches: req.Matches)));
        // The details of the rows the page puts in Excel (M75).
        g.MapPost("/export/details", (DataSets.DetailsRequest req, DataSets sets) => Do(() => sets.Sheets(req)));
        // The rows on the page as a CSV, XML or JSON file (M75). X-Rows: how many.
        g.MapPost("/export", (DataSets.ExportRequest req, HttpContext http, DataSets sets) =>
        {
            IResult? file = null;
            var refused = Do(() =>
            {
                var (made, rows) = sets.Export(req);
                http.Response.Headers["X-Rows"] = rows.ToString(System.Globalization.CultureInfo.InvariantCulture);
                file = Results.File(made, "application/octet-stream");
                return null;
            });
            return file ?? refused;
        });
        g.MapPut("/cv/{code}/export-type", (string code, ExportTypeRequest req, DataSets sets) => Do(() => { sets.SetExportType(code, req.Type); return null; }));
        g.MapGet("/catalog", (ExploreService x) => Results.Ok(x.Catalog()));

        // The site's own views, report.ud_* (names without the prefix) and report.det_*.
        g.MapGet("/views", (ExploreService x) => Results.Ok(x.UdViews()));
        g.MapPut("/views", (ViewRequest req, HttpContext http, ExploreService x) => Do(() =>
            x.SaveView(req.Name, req.Sql, req.Description, req.Replace, req.MadeBy == "ai" ? "ai" : "user", Me(http), confirmed: req.Confirmed)));
        // Save as for a view IntuiMetra ships (M49): copied to a ud_ view, never saved over.
        g.MapPost("/views/copy", (CopyRequest req, HttpContext http, ExploreService x) => Do(() =>
            x.CopyView(req.Source, req.Name, req.Description, Me(http))));
        // A designer's read-only setting on one of the site's own views (M49).
        g.MapPut("/views/{name}/readonly", (string name, ReadOnlyRequest req, HttpContext http, ExploreService x, UserStore users) => Do(() =>
        {
            var me = Session.User(http, users);
            return x.SetViewReadOnly(name, req.ReadOnly, me?.Id, me?.Login);
        }));
        // Whether the designer's Add element offers it (M68).
        g.MapPut("/views/{name}/show", (string name, ShowRequest req, ExploreService x) => Do(() => { x.ShowInDashboards(name, req.Show); return null; }));
        g.MapDelete("/views/{name}", (string name, HttpContext http, ExploreService x) => Do(() => { x.DropView(name, Me(http)); return null; }));

        // Data Sets, in the same list, folders and owners as dashboards.
        g.MapGet("/cv", (HttpContext http, CustomViewStore store, UserStore users) =>
            Results.Ok(store.VisibleTo(Session.User(http, users)).Where(v => v.IsExplore)));
        g.MapGet("/cv/{code}", (string code, DataSets sets) => Do(() => sets.Get(code)));
        g.MapPost("/cv", (DataSets.NewRequest req, HttpContext http, DataSets sets) => Do(() => new { code = sets.Create(req, Me(http)) }));
        g.MapPut("/cv/{code}", (string code, DataSets.SaveRequest req, HttpContext http, DataSets sets) => Do(() => { sets.Save(code, req, Me(http)); return sets.Get(code); }));
        g.MapDelete("/cv/{code}", (string code, bool? withView, HttpContext http, DataSets sets) => Do(() => new { view = sets.Delete(code, withView == true, Me(http)) }));

        // Flat views made from it (M68): the join is written on the server, from what is ticked.
        g.MapGet("/cv/{code}/flat", (string code, FlatViews flat) => Do(() => flat.Get(code)));
        g.MapPost("/cv/{code}/flat/preview", (string code, FlatViews.FlatRequest req, FlatViews flat) => Do(() => flat.Preview(code, req)));
        g.MapPost("/cv/{code}/flat", (string code, FlatViews.FlatRequest req, HttpContext http, FlatViews flat) => Do(() => new { view = flat.Save(code, req, Me(http)) }));

        // Its layouts, saved apart from its SQL.
        g.MapPost("/cv/{code}/layouts", (string code, LayoutRequest req, DataSets sets) => Do(() => new { id = sets.AddLayout(code, req.Name, req.Layout) }));
        g.MapPut("/cv/{code}/layouts/{id:int}", (string code, int id, LayoutRequest req, DataSets sets) => Do(() => { sets.ChangeLayout(code, id, req.Name, req.MakeDefault); return null; }));
        g.MapDelete("/cv/{code}/layouts/{id:int}", (string code, int id, bool? confirmed, DataSets sets) => Do(() => { sets.DeleteLayout(code, id, confirmed == true); return null; }));
    }
}
