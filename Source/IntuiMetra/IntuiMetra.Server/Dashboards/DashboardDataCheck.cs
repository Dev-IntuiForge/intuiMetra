using System.Xml.Linq;
using DevExpress.DashboardCommon;

namespace IntuiMetra.Server.Dashboards;

/// <summary>
/// Binds a dashboard's data the way the viewer does, without a viewer: DevExpress's own exporter
/// runs each data source's query and builds each item's data, and reports what fails (a column that
/// doesn't exist, SQL PostgreSQL refuses, a data item used twice in one item, a measure with nothing
/// to bind). Loading the XML alone catches none of these; they showed only in the viewer.
/// The queries run with the request's data scope (M50); with nobody's (the drop folder) they return
/// no rows, which still binds every item.
/// </summary>
public sealed class DashboardDataCheck(ServerSettings settings, IntuiMetra.Server.Scope.ScopeService scope, ILogger<DashboardDataCheck> log)
{
    /// <summary>The problems found, item by item; empty when every item binds.</summary>
    public List<string> Check(XDocument doc)
    {
        var problems = new List<string>();
        using var dashboard = new Dashboard();
        // The date parameters are filled in when it is opened (M59), so a design without them is not a fault.
        dashboard.LoadFromXDocument(DateRanges.UsedBy(doc) ? DateRanges.Complete(new XDocument(doc)) : doc);
        var provider = new IntuiMetraConnectionProvider(settings, scope);
        var exporter = new DashboardExporter();
        // The same connection rule as the viewer and designer (LockDown): only the IntuiMetra connection.
        exporter.ConfigureDataConnection += (_, e) =>
        {
            if (!string.Equals(e.ConnectionName, ServerSettings.DashboardConnectionName, StringComparison.OrdinalIgnoreCase))
                throw new DashboardPolicyException($"Connection '{e.ConnectionName}' is not allowed; dashboards use '{ServerSettings.DashboardConnectionName}' only");
            e.ConnectionParameters = provider.GetDataConnectionParameters(ServerSettings.DashboardConnectionName);
        };
        exporter.ValidateCustomSqlQuery += (_, e) => DashboardSql.Validate(e);   // as the viewer
        exporter.ConnectionError += (_, e) => { problems.Add($"Couldn't connect for {e.DataSourceName}: {e.Exception?.Message}"); e.Handled = true; e.Cancel = true; };
        exporter.DataLoadingError += (_, e) =>
        {
            foreach (var er in e.Errors) problems.Add($"{er.DataSourceName}: {Clean(er.Error)}");
            e.Handled = true;
        };
        exporter.DashboardItemDataLoadingError += (_, e) =>
        {
            foreach (var er in e.Errors) problems.Add($"{ItemName(dashboard, er.DashboardItemName)}: {Clean(er.Error)}");
        };
        var started = DateTime.Now;
        try
        {
            using var sink = new MemoryStream();
            exporter.ExportToExcel(dashboard, sink, new DashboardState(), new DashboardExcelExportOptions());
        }
        catch (DashboardPolicyException ex) { problems.Add(ex.Message); }
        catch (Exception ex) { problems.Add($"DevExpress couldn't build its data: {Clean(ex.Message)}"); }
        log.LogInformation("Dashboard data check: {Count} problem(s) in {Ms} ms", problems.Count, (int)(DateTime.Now - started).TotalMilliseconds);
        return problems.Distinct().ToList();
    }

    /// <summary>The item's caption, as the designer shows it, with its component name.</summary>
    private static string ItemName(Dashboard d, string component)
    {
        var item = d.Items.FirstOrDefault(i => i.ComponentName == component);
        return item is null || string.IsNullOrEmpty(item.Name) || item.Name == component ? component : $"{item.Name} ({component})";
    }

    private static string Clean(string? message)
    {
        var m = (message ?? "").Replace("The following errors occur during data binding:", "").Trim().Trim('"').Trim();
        m = System.Text.RegularExpressions.Regex.Replace(m, @"\s+", " ");
        return m.Length > 600 ? m[..600] + "…" : m;
    }
}
