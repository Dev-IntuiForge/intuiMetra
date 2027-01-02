using System.Xml.Linq;
using DevExpress.DashboardWeb;
using DevExpress.DataAccess.ConnectionParameters;
using DevExpress.DataAccess.Web;
using IntuiMetra.Server.Storage;
using static IntuiMetra.Server.Translations.Words;

namespace IntuiMetra.Server.Dashboards;

/// <summary>Designer: edits Custom View drafts; one connection, no custom SQL.</summary>
public sealed class DesignerConfigurator : DashboardConfigurator
{
    public DesignerConfigurator(CustomViewStore store, ServerSettings settings, IntuiMetra.Server.Scope.ScopeService scope)
    {
        SetDashboardStorage(new DesignerStorage(store));
        // The data scope (M50) is part of the cache key: one scope is never served another's data.
        DataSourceCacheKeyCreated += (_, e) =>
        {
            e.Key.CustomData["intuimetra-scope"] = scope.Current() + "|" + scope.AppName();
            e.Key.CustomData["intuimetra-day"] = DateTime.Today.ToString("yyyyMMdd");   // M59: "Today" is other data tomorrow
        };
        SetConnectionStringsProvider(new IntuiMetraConnectionProvider(settings, scope));
        // Custom SQL allowed: it runs as the read-only reporting login, which reads the report
        // views and core (M47) and can't write, and DevExpress's own validator accepts SELECT only.
        AllowExecutingCustomSql = true;
        LockDown.Apply(this, settings, scope);
        PdfOutput.Apply(this, code => store.Get(code)?.Name, (code, period) => DateRanges.Printed(store.Load(code), period, settings.ReportingConnection));
    }
}

/// <summary>Viewer: published Custom Views only; nothing can be saved (§7.2).</summary>
public sealed class ViewerConfigurator : DashboardConfigurator
{
    public ViewerConfigurator(CustomViewStore store, ServerSettings settings, IntuiMetra.Server.Refresh.DataVersions versions,
        IHttpContextAccessor http, IntuiMetra.Server.Auth.UserStore users, IntuiMetra.Server.Scope.ScopeService scope, Captions captions)
    {
        // The view's data version is part of the cache key (M36): after an agent changes its
        // data, the next request makes a new cache record; other views' caches are untouched.
        DataSourceCacheKeyCreated += (_, e) =>
        {
            e.Key.CustomData["intuimetra-data"] = versions.Get(e.Key.DashboardId).ToString();
            e.Key.CustomData["intuimetra-scope"] = scope.Current() + "|" + scope.AppName();   // M50: per scope and session
            e.Key.CustomData["intuimetra-day"] = DateTime.Today.ToString("yyyyMMdd");   // M59: "Today" is other data tomorrow
        };
        // Each request sees only the views its user may see (M45); the public PC session sees published ones.
        SetDashboardStorage(new ViewerStorage(store, captions, () => http.HttpContext is { } c ? IntuiMetra.Server.Auth.Session.User(c, users) : null));
        SetConnectionStringsProvider(new IntuiMetraConnectionProvider(settings, scope));
        AllowExecutingCustomSql = true;
        LockDown.Apply(this, settings, scope);
        PdfOutput.Apply(this, code => store.Get(code)?.Name, (code, period) => DateRanges.Printed(store.Load(code), period, settings.ReportingConnection));
    }
}

internal sealed class DesignerStorage(CustomViewStore store) : IEditableDashboardStorage
{
    public IEnumerable<DashboardInfo> GetAvailableDashboardsInfo() =>
        store.List(false).Where(v => !v.IsExplore).Select(v => new DashboardInfo { ID = v.Code, Name = v.Name });

    public XDocument LoadDashboard(string dashboardID)
    {
        if (store.Get(dashboardID) is { IsExplore: true } explore)
            throw new InvalidOperationException($"{explore.Name} is a Data Set: open it in Data Sets");
        // The date parameters are there to use in any dashboard, however old (M59); kept when it's saved.
        // Our own settings stay out of it, and SaveDesign puts them back (M56).
        return store.Load(dashboardID) is { } saved ? DateRanges.Complete(ViewSettings.Without(saved)) : NewDashboard.Create(store.Get(dashboardID)?.Name ?? dashboardID);
    }

    public void SaveDashboard(string dashboardID, XDocument dashboard)
    {
        DashboardPolicy.EnsureAllowed(dashboard, dashboardID);
        store.SaveDesign(dashboardID, DateRanges.Complete(dashboard));   // whatever the designer did to the date parameters (M59)
    }

    public string AddDashboard(XDocument dashboard, string dashboardName)
    {
        DashboardPolicy.EnsureAllowed(dashboard, dashboardName);
        return store.Create(dashboardName, null, DateRanges.Complete(ViewSettings.Without(dashboard)));
    }
}

internal sealed class ViewerStorage(CustomViewStore store, Captions captions, Func<IntuiMetra.Server.Auth.AppUser?> user) : IDashboardStorage
{
    public IEnumerable<DashboardInfo> GetAvailableDashboardsInfo() =>
        store.VisibleTo(user()).Where(v => !v.IsExplore).Select(v => new DashboardInfo { ID = v.Code, Name = v.Name });

    public XDocument LoadDashboard(string dashboardID)
    {
        if (!store.VisibleTo(user()).Any(v => string.Equals(v.Code, dashboardID, StringComparison.OrdinalIgnoreCase)))
            throw new KeyNotFoundException(T($"'{dashboardID}' isn't available to this user"));
        var d = store.Load(dashboardID) ?? throw new KeyNotFoundException(T($"'{dashboardID}' has no saved design"));
        ViewSettings.Take(d);   // tasks aren't the viewer's business (M60)
        DashboardPolicy.EnsureAllowed(d, dashboardID);
        return captions.Show(DateRanges.UsedBy(d) ? DateRanges.Complete(d) : d);   // what is saved keeps its field names (M37)
    }

    public void SaveDashboard(string dashboardID, XDocument dashboard) =>
        throw new InvalidOperationException("The web viewer cannot save dashboards");
}

/// <summary>
/// Resolves only the connection named <c>IntuiMetra</c> (M6a). The connection string never
/// leaves the server; the designer's wizard only sees the name.
/// </summary>
internal sealed class IntuiMetraConnectionProvider(ServerSettings settings, IntuiMetra.Server.Scope.ScopeService scope) : IDataSourceWizardConnectionStringsProvider
{
    public Dictionary<string, string> GetConnectionDescriptions() =>
        new() { [ServerSettings.DashboardConnectionName] = "IntuiMetra reporting views" };

    public DataConnectionParametersBase? GetDataConnectionParameters(string name)
    {
        if (!string.Equals(name, ServerSettings.DashboardConnectionName, StringComparison.OrdinalIgnoreCase))
            return null;
        // Passed through as-is, so a connection string without a password lets Npgsql read pgpass.conf.
        // Carries the request's signed data scope (M50): PostgreSQL shows only the user's sites.
        return new CustomStringConnectionParameters($"XpoProvider=Postgres;{scope.Reporting()}");
    }
}

/// <summary>
/// Server-side limits shared by the designer and viewer, whatever the browser sends:
/// every connection a dashboard opens is the server's own IntuiMetra connection (inline
/// connection details in a dashboard are replaced, any other name is refused).
/// </summary>
internal static class LockDown
{
    public static void Apply(DashboardConfigurator configurator, ServerSettings settings, IntuiMetra.Server.Scope.ScopeService scope)
    {
        var provider = new IntuiMetraConnectionProvider(settings, scope);
        configurator.ConfigureDataConnection += (_, e) =>
        {
            if (!string.Equals(e.ConnectionName, ServerSettings.DashboardConnectionName, StringComparison.OrdinalIgnoreCase))
                throw new DashboardPolicyException($"Connection '{e.ConnectionName}' is not allowed; dashboards use '{ServerSettings.DashboardConnectionName}' only");
            e.ConnectionParameters = provider.GetDataConnectionParameters(ServerSettings.DashboardConnectionName);
        };
        // A dashboard's own SQL: IntuiMetra's rule (one query, comments and WITH allowed), not DevExpress's first-line SELECT.
        configurator.ValidateCustomSqlQuery += (_, e) => DashboardSql.Validate(e);
    }
}
