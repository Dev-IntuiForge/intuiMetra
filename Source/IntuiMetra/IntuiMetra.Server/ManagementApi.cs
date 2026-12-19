using System.Xml;
using System.Xml.Linq;
using IntuiMetra.Server.Dashboards;
using IntuiMetra.Server.Storage;

namespace IntuiMetra.Server;

/// <summary>
/// The management API IntuiMetra Central uses (M4), like IFMonitor with HermesServer.
/// Spike scope: list, create and publish Custom Views, and read or replace a view's draft
/// dashboard XML (hand edits, and data sources written by an AI agent, §4.4).
/// </summary>
public static class ManagementApi
{
    public sealed record CreateRequest(string Name, string? Folder);
    public sealed record XmlProblem(string Message, int? Line, int? Column);

    public static void Map(WebApplication app)
    {
        var api = app.MapGroup("/api/manage");

        api.MapGet("/views", (CustomViewStore store) => store.List(publishedOnly: false));

        api.MapPost("/views", (CreateRequest req, CustomViewStore store) =>
        {
            if (string.IsNullOrWhiteSpace(req.Name)) return Results.BadRequest("A name is required");
            var code = store.Create(req.Name.Trim(), string.IsNullOrWhiteSpace(req.Folder) ? null : req.Folder.Trim(), null);
            return Results.Ok(new { code });
        });

        api.MapPost("/views/{code}/publish", (string code, CustomViewStore store) =>
            store.Publish(code) ? Results.Ok() : Results.BadRequest("Nothing to publish: the view has no saved design yet"));

        // Draft dashboard XML as text. An empty draft comes back as a minimal dashboard.
        api.MapGet("/views/{code}/xml", (string code, CustomViewStore store) =>
        {
            var view = store.List(false).FirstOrDefault(v => string.Equals(v.Code, code, StringComparison.OrdinalIgnoreCase));
            if (view is null) return Results.NotFound($"Custom View '{code}' does not exist");
            var xml = store.Load(view.Code, published: false)
                      ?? new XDocument(new XElement("Dashboard", new XElement("Title", new XAttribute("Text", view.Name))));
            return Results.Text(xml.ToString(), "application/xml");
        });

        // Replace the draft with edited XML, after the same checks the designer's save gets
        // plus a load through DevExpress, so a broken dashboard never reaches the designer.
        api.MapPut("/views/{code}/xml", async (string code, HttpRequest request, CustomViewStore store) =>
        {
            using var reader = new StreamReader(request.Body);
            var text = await reader.ReadToEndAsync();
            var problem = Validate(text, code, out var doc);
            if (problem is not null) return Results.UnprocessableEntity(problem);
            try { store.SaveDraft(code, doc!); }
            catch (KeyNotFoundException ex) { return Results.NotFound(ex.Message); }
            return Results.Ok();
        });

        // Check only, for Central's Validate button.
        api.MapPost("/views/{code}/xml/validate", async (string code, HttpRequest request) =>
        {
            using var reader = new StreamReader(request.Body);
            var problem = Validate(await reader.ReadToEndAsync(), code, out _);
            return problem is null ? Results.Ok() : Results.UnprocessableEntity(problem);
        });
    }

    private static XmlProblem? Validate(string text, string code, out XDocument? doc)
    {
        doc = null;
        try { doc = XDocument.Parse(text, LoadOptions.SetLineInfo); }
        catch (XmlException ex) { return new XmlProblem($"Not valid XML: {ex.Message}", ex.LineNumber, ex.LinePosition); }

        if (doc.Root?.Name.LocalName != "Dashboard")
            return new XmlProblem("The root element must be <Dashboard>.", 1, 1);

        var policy = DashboardPolicy.Check(doc);
        if (policy is not null) return new XmlProblem($"Not allowed: {policy}.", null, null);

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
        return null;
    }
}
