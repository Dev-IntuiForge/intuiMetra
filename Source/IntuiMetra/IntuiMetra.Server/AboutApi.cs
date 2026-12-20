using System.Reflection;
using IntuiMetra.Server.Licensing;
using Npgsql;

namespace IntuiMetra.Server;

/// <summary>
/// About (M39): the version, server, database and licence details the status bar's info and
/// key icons show, in a browser and in Central. Never a password: the database is host and name
/// only. Licences: IntuiMetra and IntuiMetra Central (§8.1), as the Licence Server last reported (M44).
/// </summary>
public static class AboutApi
{
    public sealed record LicenceInfo(string Product, string Status, string Detail, object Licence);

    public static void Map(WebApplication app)
    {
        app.MapGet("/api/about", (ServerSettings settings, LicenceService licences, LicenceServerClient ls, IntuiMetra.Server.Auth.AdminPort admin) =>
        {
            var asm = typeof(AboutApi).Assembly;
            var version = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
                          ?? asm.GetName().Version?.ToString() ?? "?";
            var db = new NpgsqlConnectionStringBuilder(settings.MetadataConnection);
            var dx = typeof(DevExpress.DashboardWeb.DashboardConfigurator).Assembly.GetName().Version;
            return Results.Ok(new
            {
                Product = "IntuiMetra",
                Version = version + " (spike)",
                Server = Environment.MachineName,
                Ports = new { Main = admin.MainPort, Admin = admin.Port },
                Database = $"{db.Database} on {db.Host}:{db.Port}",
                DevExpress = dx is null ? "?" : $"{dx.Major}.{dx.Minor}.{dx.Build}",
                LicenceServer = ls.App.GetLeftPart(UriPartial.Authority),
                LicenceMode = licences.Options.Enforce ? "Enforce" : "Report",
                Licences = new[]
                {
                    Info(licences.Status(Product.Viewer), "Viewer seats", licences.Options),
                    Info(licences.Status(Product.Central), "Central seats; includes automation", licences.Options),
                },
            });
        });
    }

    private static LicenceInfo Info(LicenceStatus s, string what, LicensingOptions o)
    {
        var status = s.State switch
        {
            LicenceState.Valid => "Valid",
            LicenceState.Expiring => "Expires soon",
            LicenceState.NotApplied => "Not applied",
            LicenceState.Invalid => "Not valid",
            LicenceState.Unreachable => s.LastValidLocal is null || s.Usable(o.Grace) ? "Can't check" : "Can't check (grace over)",
            _ => "Not checked",
        };
        var parts = new List<string>();
        if (s.LicenceId is { } id) parts.Add($"Licence {id}");
        parts.Add(what + (s.Floating ? " (floating)" : ""));
        if (s.Quantity is { } q) parts.Add($"{s.InUse ?? 0} of {q} in use");
        if (s.ExpiresLocal is { } e) parts.Add($"expires {e:d MMM yyyy}");
        if (s.State is not (LicenceState.Valid)) parts.Add(s.Message);
        if (s.State == LicenceState.Unreachable && s.LastValidLocal is { } v) parts.Add($"last valid {v:d MMM HH:mm}");
        return new LicenceInfo(s.ProductName, status, string.Join(". ", parts) + ".", LicenceApi.Describe(s, o));
    }
}
