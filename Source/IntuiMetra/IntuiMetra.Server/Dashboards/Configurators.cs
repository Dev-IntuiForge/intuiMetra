using System.Xml.Linq;
using DevExpress.DashboardWeb;
using DevExpress.DataAccess.ConnectionParameters;
using DevExpress.DataAccess.Web;
using IntuiMetra.Server.Storage;

namespace IntuiMetra.Server.Dashboards;

/// <summary>Designer: edits Custom View drafts; one connection, no custom SQL.</summary>
public sealed class DesignerConfigurator : DashboardConfigurator
{
    public DesignerConfigurator(CustomViewStore store, ServerSettings settings)
    {
        SetDashboardStorage(new DesignerStorage(store));
        SetConnectionStringsProvider(new IntuiMetraConnectionProvider(settings));
        // Custom SQL allowed: it runs as the read-only reporting login, which sees only the
        // report views, and DevExpress's own validator still accepts SELECT statements only.
        AllowExecutingCustomSql = true;
        LockDown.Apply(this, settings);
    }
}

/// <summary>Viewer: published Custom Views only; nothing can be saved (§7.2).</summary>
public sealed class ViewerConfigurator : DashboardConfigurator
{
    public ViewerConfigurator(CustomViewStore store, ServerSettings settings, IntuiMetra.Server.Refresh.DataVersions versions)
    {
        // The view's data version is part of the cache key (M36): after an agent changes its
        // data, the next request makes a new cache record; other views' caches are untouched.
        DataSourceCacheKeyCreated += (_, e) =>
            e.Key.CustomData["intuimetra-data"] = versions.Get(e.Key.DashboardId).ToString();
        SetDashboardStorage(new ViewerStorage(store));
        SetConnectionStringsProvider(new IntuiMetraConnectionProvider(settings));
        AllowExecutingCustomSql = true;
        LockDown.Apply(this, settings);
    }
}

internal sealed class DesignerStorage(CustomViewStore store) : IEditableDashboardStorage
{
    public IEnumerable<DashboardInfo> GetAvailableDashboardsInfo() =>
        store.List(false).Select(v => new DashboardInfo { ID = v.Code, Name = v.Name });

    public XDocument LoadDashboard(string dashboardID) =>
        store.Load(dashboardID)
        ?? EmptyDashboard(store.Get(dashboardID)?.Name ?? dashboardID);

    public void SaveDashboard(string dashboardID, XDocument dashboard)
    {
        DashboardPolicy.EnsureAllowed(dashboard, dashboardID);
        store.Save(dashboardID, dashboard);
    }

    public string AddDashboard(XDocument dashboard, string dashboardName)
    {
        DashboardPolicy.EnsureAllowed(dashboard, dashboardName);
        return store.Create(dashboardName, null, dashboard);
    }

    private static XDocument EmptyDashboard(string title) =>
        XDocument.Parse($"<Dashboard><Title Text=\"{System.Security.SecurityElement.Escape(title)}\" /></Dashboard>");
}

internal sealed class ViewerStorage(CustomViewStore store) : IDashboardStorage
{
    public IEnumerable<DashboardInfo> GetAvailableDashboardsInfo() =>
        store.List(true).Select(v => new DashboardInfo { ID = v.Code, Name = v.Name });

    public XDocument LoadDashboard(string dashboardID)
    {
        if (store.Get(dashboardID) is not { IsPublished: true }) throw new KeyNotFoundException($"'{dashboardID}' is not published");
        var d = store.Load(dashboardID) ?? throw new KeyNotFoundException($"'{dashboardID}' has no saved design");
        DashboardPolicy.EnsureAllowed(d, dashboardID);
        return d;
    }

    public void SaveDashboard(string dashboardID, XDocument dashboard) =>
        throw new InvalidOperationException("The web viewer cannot save dashboards");
}

/// <summary>
/// Resolves only the connection named <c>IntuiMetra</c> (M6a). The connection string never
/// leaves the server; the designer's wizard only sees the name.
/// </summary>
internal sealed class IntuiMetraConnectionProvider(ServerSettings settings) : IDataSourceWizardConnectionStringsProvider
{
    public Dictionary<string, string> GetConnectionDescriptions() =>
        new() { [ServerSettings.DashboardConnectionName] = "IntuiMetra reporting views" };

    public DataConnectionParametersBase? GetDataConnectionParameters(string name)
    {
        if (!string.Equals(name, ServerSettings.DashboardConnectionName, StringComparison.OrdinalIgnoreCase))
            return null;
        // Passed through as-is, so a connection string without a password lets Npgsql read pgpass.conf.
        return new CustomStringConnectionParameters($"XpoProvider=Postgres;{settings.ReportingConnection}");
    }
}

/// <summary>
/// Server-side limits shared by the designer and viewer, whatever the browser sends:
/// every connection a dashboard opens is the server's own IntuiMetra connection (inline
/// connection details in a dashboard are replaced, any other name is refused).
/// </summary>
internal static class LockDown
{
    public static void Apply(DashboardConfigurator configurator, ServerSettings settings)
    {
        var provider = new IntuiMetraConnectionProvider(settings);
        configurator.ConfigureDataConnection += (_, e) =>
        {
            if (!string.Equals(e.ConnectionName, ServerSettings.DashboardConnectionName, StringComparison.OrdinalIgnoreCase))
                throw new DashboardPolicyException($"Connection '{e.ConnectionName}' is not allowed; dashboards use '{ServerSettings.DashboardConnectionName}' only");
            e.ConnectionParameters = provider.GetDataConnectionParameters(ServerSettings.DashboardConnectionName);
        };
    }
}
