using System.Xml.Linq;

namespace IntuiMetra.Server.Dashboards;

/// <summary>
/// What a Custom View's dashboard may contain (§4.3, M6a): SQL data sources on the
/// <c>IntuiMetra</c> connection only, built as queries over the reporting views (query builder or SELECT
/// SQL), never stored procedures, inline connection details, or JSON, OLAP, Excel, object,
/// Entity Framework, XPO, MongoDB or federation sources. Checked when the designer saves
/// and again when the viewer loads, so a hand-edited or imported dashboard can't get
/// round the wizard's limits.
/// </summary>
public static class DashboardPolicy
{
    public static void EnsureAllowed(XDocument dashboard, string dashboardId)
    {
        var problem = Check(dashboard);
        if (problem is not null)
            throw new DashboardPolicyException($"Custom View '{dashboardId}' was refused: {problem}");
    }

    public static string? Check(XDocument dashboard)
    {
        var sources = dashboard.Root?.Element("DataSources");
        if (sources is null) return null;

        foreach (var source in sources.Elements())
        {
            var name = (string?)source.Attribute("Name") ?? source.Name.LocalName;
            if (source.Name.LocalName != "SqlDataSource")
                return $"data source '{name}' is a {source.Name.LocalName}; only database queries on the IntuiMetra connection are allowed";

            var connections = source.Elements("Connection").ToList();
            if (connections.Count != 1)
                return $"data source '{name}' must have exactly one connection";
            var c = connections[0];
            if (!string.Equals((string?)c.Attribute("Name"), ServerSettings.DashboardConnectionName, StringComparison.OrdinalIgnoreCase))
                return $"data source '{name}' uses connection '{(string?)c.Attribute("Name")}'; only '{ServerSettings.DashboardConnectionName}' is allowed";
            if (c.HasElements || c.Attributes().Any(a => a.Name.LocalName is not ("Name" or "FromAppConfig")))
                return $"data source '{name}' carries its own connection details";

            foreach (var q in source.Elements("Query"))
            {
                var type = (string?)q.Attribute("Type");
                if (type is not ("SelectQuery" or "CustomSqlQuery"))
                    return $"data source '{name}' has a {type ?? "untyped"} query; only SELECT queries are allowed";
            }
        }
        return null;
    }
}

public sealed class DashboardPolicyException(string message) : InvalidOperationException(message);
