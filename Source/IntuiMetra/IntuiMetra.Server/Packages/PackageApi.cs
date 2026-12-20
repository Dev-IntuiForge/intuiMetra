using IntuiMetra.Server.Auth;

namespace IntuiMetra.Server.Packages;

/// <summary>
/// Packages in IntuiMetra Central (M34, §5.6): export, preview an install, install, and the list
/// of installed packages. Signed-in designers on the admin port only (PortGate), so each export
/// and install records who did it. The server's drop folder (PackageDropFolder) installs without
/// Central.
/// </summary>
public static class PackageApi
{
    public sealed record FileRequest(string? File, Dictionary<string, string>? Decisions);
    public sealed record InstallRequest(string? File, Dictionary<string, string>? Decisions, string[]? Owners);

    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/api/packages");
        g.AddEndpointFilter(async (ctx, next) =>
        {
            try { return await next(ctx); }
            catch (PackageException ex) { return Results.Json(new { error = ex.Message }, statusCode: ex.Status); }
        });

        g.MapGet("/exportable", (PackageService p) => Results.Ok(p.Exportable()));
        g.MapGet("/installed", (PackageService p) => Results.Ok(p.InstalledPackages()));

        g.MapPost("/export", (PackageService.ExportRequest req, HttpContext http, PackageService p, UserStore users) =>
        {
            var (bytes, name) = p.Export(req, Me(http, users)?.Login ?? "IntuiMetra Central");
            return Results.File(bytes, "application/zip", name);
        });

        g.MapPost("/preview", (FileRequest req, PackageService p) => Results.Ok(p.Check(Read(req.File), req.Decisions)));

        g.MapPost("/install", (InstallRequest req, HttpContext http, PackageService p, UserStore users) =>
        {
            var me = Me(http, users);
            var owners = (req.Owners ?? []).Where(o => !string.IsNullOrWhiteSpace(o)).ToList();
            // Explore views read all of core: with no owners chosen they belong to the installer, not everyone.
            IReadOnlyList<string> exploreOwners = me is null ? p.DefaultExploreOwners() : [me.Login];
            return Results.Ok(p.Install(Read(req.File), req.Decisions, owners, exploreOwners, me?.Login ?? "IntuiMetra Central", me?.Id));
        });
    }

    private static AppUser? Me(HttpContext http, UserStore users) => Session.User(http, users);

    private static PackageFile Read(string? base64)
    {
        if (string.IsNullOrEmpty(base64)) throw new PackageException("Choose a package file.");
        byte[] bytes;
        try { bytes = Convert.FromBase64String(base64); }
        catch (FormatException) { throw new PackageException("The file didn't arrive whole: try again."); }
        return PackageFile.Read(bytes);
    }
}
