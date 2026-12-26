using System.Xml;
using System.Xml.Linq;
using IntuiMetra.Server.Dashboards;
using IntuiMetra.Server.Storage;

namespace IntuiMetra.Server;

/// <summary>
/// The management API IntuiMetra Central uses (M4), like IFMonitor with HermesServer.
/// Spike scope: list, create, change settings of and delete Custom Views, and read or
/// replace a view's dashboard XML (hand edits, and XML written by an AI agent, §4.7).
/// </summary>
public static class ManagementApi
{
    /// <summary>Owners by their unique owner name (users, groups, locations). None = published.</summary>
    /// <summary>TasksFrom: Save as, whose copy keeps the view's automation tasks.</summary>
    public sealed record CreateRequest(string Name, string? Folder, string[]? Owners = null, string? TasksFrom = null);
    /// <summary>RefreshMode: off, changes (when its data changes, M36) or interval (every RefreshMinutes).</summary>
    /// <summary>ReadOnly (M49): a designer's setting on a user defined view; null leaves it as it is.</summary>
    public sealed record SettingsRequest(string Name, string? Folder, string[]? Owners, string? RefreshMode = "off", int? RefreshMinutes = null, bool? ReadOnly = null);
    public sealed record XmlProblem(string Message, int? Line, int? Column);

    public static void Map(WebApplication app)
    {
        var api = app.MapGroup("/api/manage");
        // IntuiMetra's own Custom Views can't be saved over, renamed or deleted (M49): 403 with the reason.
        api.AddEndpointFilter(async (ctx, next) =>
        {
            try { return await next(ctx); }
            catch (LockedViewException ex) { return Results.Text(ex.Message, "text/plain", System.Text.Encoding.UTF8, StatusCodes.Status403Forbidden); }
        });

        api.MapGet("/views", (CustomViewStore store) => store.List(publishedOnly: false));

        api.MapPost("/views", (CreateRequest req, CustomViewStore store) =>
        {
            if (string.IsNullOrWhiteSpace(req.Name)) return Results.BadRequest("A name is required");
            if (CheckOwners(req.Owners, store, out var owners) is { } bad) return bad;
            // The designer saves the design straight after this, which keeps the settings already there.
            System.Xml.Linq.XDocument? start = null;
            if (req.TasksFrom is { } from && store.Get(from) is { IsExplore: false } source && store.Settings(source.Code) is { } settings)
                ViewSettings.Put(start = NewDashboard.Create(req.Name.Trim()), new XElement(settings));
            var code = store.Create(req.Name.Trim(), NormaliseFolder(req.Folder), start, owners);
            return Results.Ok(new { code });
        });

        api.MapGet("/views/{code}", (string code, CustomViewStore store) =>
            store.Get(code) is { } v ? Results.Ok(v) : Results.NotFound($"Custom View '{code}' does not exist"));

        api.MapGet("/owners", (CustomViewStore store) => store.Owners());

        // The designer's Settings: name, folder (Category/Subcategory) and owner.
        api.MapPut("/views/{code}/settings", (string code, SettingsRequest req, HttpContext http, CustomViewStore store, IntuiMetra.Server.Auth.UserStore users) =>
        {
            if (string.IsNullOrWhiteSpace(req.Name)) return Results.BadRequest("A name is required");
            if (CheckOwners(req.Owners, store, out var owners) is { } bad) return bad;
            var mode = (req.RefreshMode ?? "off").Trim().ToLowerInvariant();
            if (mode is not ("off" or "changes" or "interval")) return Results.BadRequest("Refresh must be off, changes or interval");
            if (mode == "interval" && req.RefreshMinutes is not (>= 1 and <= 1440))
                return Results.BadRequest("Refresh every 1 to 1440 minutes");
            var me = IntuiMetra.Server.Auth.Session.User(http, users);
            return store.UpdateSettings(code, req.Name.Trim(), NormaliseFolder(req.Folder), owners, mode, req.RefreshMinutes, req.ReadOnly, me?.Id, me?.Login)
                ? Results.Ok() : Results.NotFound($"Custom View '{code}' does not exist");
        });

        api.MapDelete("/views/{code}", (string code, CustomViewStore store) =>
            store.Delete(code) ? Results.Ok() : Results.NotFound($"Custom View '{code}' does not exist"));

        // Dashboard XML as text. A view with nothing saved comes back as a minimal dashboard.
        api.MapGet("/views/{code}/xml", (string code, CustomViewStore store) =>
        {
            var view = store.Get(code);
            if (view is null) return Results.NotFound($"Custom View '{code}' does not exist");
            if (view.IsExplore) return Results.BadRequest($"{view.Name} is an Explore view, with SQL rather than dashboard XML");
            var xml = store.Load(view.Code)
                      ?? IntuiMetra.Server.Dashboards.NewDashboard.Create(view.Name);
            return Results.Text(xml.ToString(), "application/xml");
        });

        // Replace the dashboard with edited XML, after the same checks the designer's save gets
        // plus a load through DevExpress, so a broken dashboard never reaches the designer.
        api.MapPut("/views/{code}/xml", async (string code, HttpRequest request, CustomViewStore store, IntuiMetra.Server.Dashboards.DashboardDataCheck data) =>
        {
            using var reader = new StreamReader(request.Body);
            var text = await reader.ReadToEndAsync();
            if (store.Get(code) is { IsExplore: true } explore)
                return Results.BadRequest($"{explore.Name} is an Explore view, with SQL rather than dashboard XML");
            var problem = Validate(text, code, out var doc, data);
            if (problem is not null) return Results.UnprocessableEntity(problem);
            try { store.Save(code, doc!); }
            catch (KeyNotFoundException ex) { return Results.NotFound(ex.Message); }
            return Results.Ok();
        });

        // Check only, for the XML editor's Validate button.
        api.MapPost("/views/{code}/xml/validate", async (string code, HttpRequest request, IntuiMetra.Server.Dashboards.DashboardDataCheck data) =>
        {
            using var reader = new StreamReader(request.Body);
            var problem = Validate(await reader.ReadToEndAsync(), code, out _, data);
            return problem is null ? Results.Ok() : Results.UnprocessableEntity(problem);
        });
    }

    /// <summary>Every owner must be a known, active owner name; matched with case ignored.</summary>
    private static IResult? CheckOwners(string[]? requested, CustomViewStore store, out IReadOnlyList<string> owners)
    {
        owners = [];
        var wanted = (requested ?? []).Select(o => o?.Trim()).Where(o => !string.IsNullOrEmpty(o)).ToList();
        if (wanted.Count == 0) return null;
        var known = store.Owners().ToDictionary(o => o.Key, o => o.Key, StringComparer.OrdinalIgnoreCase);
        var unknown = wanted.Where(o => !known.ContainsKey(o!)).ToList();
        if (unknown.Count > 0) return Results.BadRequest($"Unknown owner(s): {string.Join(", ", unknown)}");
        owners = wanted.Select(o => known[o!]).Distinct().ToList();
        return null;
    }

    /// <summary>"Sales / By store " becomes "Sales/By store"; empty becomes null.</summary>
    private static string? NormaliseFolder(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return null;
        var parts = folder.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length == 0 ? null : string.Join('/', parts);
    }

    /// <summary>Checks dashboard XML: well formed, allowed (DashboardPolicy), loads in DevExpress and, given
    /// <paramref name="data"/>, binds every item's data as the viewer would. Packages pass none: their
    /// views are created in a transaction a separate connection can't see yet.</summary>
    internal static XmlProblem? Validate(string text, string code, out XDocument? doc, IntuiMetra.Server.Dashboards.DashboardDataCheck? data = null)
    {
        doc = null;
        try { doc = XDocument.Parse(text, LoadOptions.SetLineInfo); }
        catch (XmlException ex) { return new XmlProblem($"Not valid XML: {ex.Message}", ex.LineNumber, ex.LinePosition); }

        if (doc.Root?.Name.LocalName != "Dashboard")
            return new XmlProblem("The root element must be <Dashboard>.", 1, 1);

        var policy = DashboardPolicy.Check(doc);
        if (policy is not null) return new XmlProblem($"Not allowed: {policy}.", null, null);
        if (ViewSettings.Problem(ViewSettings.Read(doc)) is { } secret) return new XmlProblem($"Not allowed: {secret}.", null, null);

        try
        {
            using var dashboard = new DevExpress.DashboardCommon.Dashboard();
            dashboard.LoadFromXDocument(doc);
            // The web viewer only shows items placed in a layout. Hand-written or AI-written XML
            // often has none, so DevExpress builds a default one (re-saved in its own format).
            if (doc.Root.Element("LayoutTree") is null && doc.Root.Element("Items")?.HasElements == true)
            {
                dashboard.RebuildLayout();
                doc = dashboard.SaveToXDocument();
            }
        }
        catch (Exception ex)
        {
            return new XmlProblem($"DevExpress could not load it as a dashboard: {ex.Message}", null, null);
        }
        if (data?.Check(doc) is { Count: > 0 } problems)
            return new XmlProblem("It loads, but its data doesn't bind: " + string.Join(" · ", problems), null, null);
        return null;
    }
}
