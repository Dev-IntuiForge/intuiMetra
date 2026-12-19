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
        AllowExecutingCustomSql = false;   // data sources are queries over the reporting views (§4.3)
    }
}

/// <summary>Viewer: published Custom Views only; nothing can be saved (§7.2).</summary>
public sealed class ViewerConfigurator : DashboardConfigurator
{
    public ViewerConfigurator(CustomViewStore store, ServerSettings settings)
    {
        SetDashboardStorage(new ViewerStorage(store));
        SetConnectionStringsProvider(new IntuiMetraConnectionProvider(settings));
        AllowExecutingCustomSql = false;
    }
}

internal sealed class DesignerStorage(CustomViewStore store) : IEditableDashboardStorage
{
    public IEnumerable<DashboardInfo> GetAvailableDashboardsInfo() =>
        store.List(false).Select(v => new DashboardInfo { ID = v.Code, Name = v.Name });

    public XDocument LoadDashboard(string dashboardID) =>
        store.Load(dashboardID, published: false)
        ?? EmptyDashboard(store.List(false).FirstOrDefault(v => v.Code == dashboardID)?.Name ?? dashboardID);

    public void SaveDashboard(string dashboardID, XDocument dashboard) => store.SaveDraft(dashboardID, dashboard);

    public string AddDashboard(XDocument dashboard, string dashboardName) => store.Create(dashboardName, null, dashboard);

    private static XDocument EmptyDashboard(string title) =>
        XDocument.Parse($"<Dashboard><Title Text=\"{System.Security.SecurityElement.Escape(title)}\" /></Dashboard>");
}

internal sealed class ViewerStorage(CustomViewStore store) : IDashboardStorage
{
    public IEnumerable<DashboardInfo> GetAvailableDashboardsInfo() =>
        store.List(true).Select(v => new DashboardInfo { ID = v.Code, Name = v.Name });

    public XDocument LoadDashboard(string dashboardID) =>
        store.Load(dashboardID, published: true) ?? throw new KeyNotFoundException($"'{dashboardID}' is not published");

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
