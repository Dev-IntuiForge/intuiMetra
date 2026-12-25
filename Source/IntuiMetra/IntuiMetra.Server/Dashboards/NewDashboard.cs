using System.Xml.Linq;

namespace IntuiMetra.Server.Dashboards;

/// <summary>
/// What a new Custom View opens as: its name as the title and the one data source, with no
/// queries yet (and the date parameters, hidden: <see cref="DateRanges"/>), so a designer is never asked for one (M57). Add element puts its queries there;
/// <c>element.js</c> knows it by <see cref="DataSource"/>.
/// </summary>
internal static class NewDashboard
{
    public const string DataSource = "intuiMetraData";
    /// <summary>Its name until it's saved under a name of its own (/design without a code).</summary>
    public const string Name = "New Custom View";

    public static XDocument Create(string title) => DateRanges.Complete(new(new XElement("Dashboard",
        new XElement("Title", new XAttribute("Text", title)),
        new XElement("DataSources",
            new XElement("SqlDataSource", new XAttribute("Name", "IntuiMetra"), new XAttribute("ComponentName", DataSource),
                new XElement("Connection", new XAttribute("Name", ServerSettings.DashboardConnectionName), new XAttribute("FromAppConfig", "true")),
                new XElement("ConnectionOptions", new XAttribute("CloseConnection", "true")))))));
}
