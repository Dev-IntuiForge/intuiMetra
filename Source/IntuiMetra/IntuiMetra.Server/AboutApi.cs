using System.Reflection;
using Npgsql;

namespace IntuiMetra.Server;

/// <summary>
/// About (M39): the version, server, database and licence details the status bar's info icon
/// shows, in a browser and in Central. Never a password: the database is host and name only.
/// Licences: IntuiMetra and IntuiMetra Central (§8.1) come from the Licence Server, which the
/// spike doesn't connect to yet, so their status says so.
/// </summary>
public static class AboutApi
{
    public sealed record LicenceInfo(string Product, string Status, string Detail);

    public static void Map(WebApplication app)
    {
        app.MapGet("/api/about", (ServerSettings settings) =>
        {
            var asm = typeof(AboutApi).Assembly;
            var version = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
                          ?? asm.GetName().Version?.ToString() ?? "?";
            var db = new NpgsqlConnectionStringBuilder(settings.MetadataConnection);
            var dx = typeof(DevExpress.DashboardWeb.DashboardConfigurator).Assembly.GetName().Version;
            const string notConnected = "The Licence Server connection isn't built in the spike yet (§8).";
            return Results.Ok(new
            {
                Product = "IntuiMetra",
                Version = version + " (spike)",
                Server = Environment.MachineName,
                Database = $"{db.Database} on {db.Host}:{db.Port}",
                DevExpress = dx is null ? "?" : $"{dx.Major}.{dx.Minor}.{dx.Build}",
                Licences = new[]
                {
                    new LicenceInfo("IntuiMetra", "Not checked", "Viewer seats (floating). " + notConnected),
                    new LicenceInfo("IntuiMetra Central", "Not checked", "Central seats (floating); includes automation. " + notConnected),
                },
            });
        });
    }
}
