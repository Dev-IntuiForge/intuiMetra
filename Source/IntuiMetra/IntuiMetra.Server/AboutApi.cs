using System.Reflection;
using IntuiMetra.Server.Licensing;
using Npgsql;
using static IntuiMetra.Server.Translations.Words;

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
                Database = T($"{db.Database} on {db.Host}:{db.Port}"),
                DevExpress = dx is null ? "?" : $"{dx.Major}.{dx.Minor}.{dx.Build}",
                LicenceServer = ls.App.GetLeftPart(UriPartial.Authority),
                LicenceMode = licences.Options.Enforce ? "Enforce" : "Report",
                Licences = new[]
                {
                    Info(licences.Status(Product.Viewer), T("Viewer seats"), licences.Options),
                    Info(licences.Status(Product.Central), T("Central seats; includes automation"), licences.Options),
                },
            });
        });
    }

    private static LicenceInfo Info(LicenceStatus s, string what, LicensingOptions o)
    {
        var status = s.State switch
        {
            LicenceState.Valid => T("Valid"),
            LicenceState.Expiring => T("Expires soon"),
            LicenceState.NotApplied => T("Not applied"),
            LicenceState.Invalid => T("Not valid"),
            LicenceState.Unreachable => s.LastValidLocal is null || s.Usable(o.Grace) ? T("Can't check") : T("Can't check (grace over)"),
            _ => T("Not checked"),
        };
        var parts = new List<string>();
        if (s.LicenceId is { } id) parts.Add(T($"Licence {id}"));
        parts.Add(s.Floating ? T($"{what} (floating)") : what);
        if (s.Quantity is { } q) parts.Add(T($"{s.InUse ?? 0} of {q} in use"));
        if (s.ExpiresLocal is { } e) parts.Add(T($"expires {Day(DateOnly.FromDateTime(e))}"));
        if (s.State is not (LicenceState.Valid)) parts.Add(LicenceApi.Message(s.Message));
        if (s.State == LicenceState.Unreachable && s.LastValidLocal is { } v) parts.Add(T($"last valid {Day(DateOnly.FromDateTime(v))} {v:HH:mm}"));
        return new LicenceInfo(s.ProductName, status, string.Join(". ", parts) + ".", LicenceApi.Describe(s, o));
    }
}
