namespace IntuiMetra.Server;

/// <summary>
/// Database connections the server uses. Neither is ever sent to a client.
/// <list type="bullet">
/// <item><c>Metadata</c>: reads and writes Custom Views (metra.custom_view).</item>
/// <item><c>Reporting</c>: the single dashboard connection named <c>IntuiMetra</c> (M6a),
/// a read-only role that reads the report views and core (M47); Explore runs on it too.</item>
/// <item><c>Authoring</c>: the author login that saves report.ud_* views (M47, M48); it reads
/// core and report and may only create, comment on and drop its own views.</item>
/// </list>
/// Passwords are not kept in appsettings: as a service they come from <see cref="Hosting.DatabasePasswords"/>;
/// without that file Npgsql reads %APPDATA%\postgresql\pgpass.conf.
/// </summary>
public sealed record ServerSettings(string MetadataConnection, string ReportingConnection, string AuthoringConnection)
{
    public const string DashboardConnectionName = "IntuiMetra";

    public static ServerSettings From(IConfiguration config) => new(
        config.GetConnectionString("Metadata")
            ?? throw new InvalidOperationException("ConnectionStrings:Metadata is not set"),
        config.GetConnectionString("Reporting")
            ?? throw new InvalidOperationException("ConnectionStrings:Reporting is not set"),
        config.GetConnectionString("Authoring")
            ?? throw new InvalidOperationException("ConnectionStrings:Authoring is not set"));
}
