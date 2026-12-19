using IntuiMetra.Server.Storage;

namespace IntuiMetra.Server;

/// <summary>
/// The management API IntuiMetra Central uses (M4), like IFMonitor with HermesServer.
/// Spike scope: list, create and publish Custom Views.
/// </summary>
public static class ManagementApi
{
    public sealed record CreateRequest(string Name, string? Folder);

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
    }
}
