using System.Xml.Linq;

namespace IntuiMetra.Server.Storage;

/// <summary>
/// IntuiMetra's own settings in a Custom View's definition (M56, §5.1a): a <c>Custom</c> node inside the
/// dashboard's <c>UserData</c>. DevExpress never sees it: the dashboard storages take it out on load, and
/// the store puts it back on save. An Explore view keeps the same node in its own column.
/// </summary>
public static class ViewSettings
{
    private const string UserData = "UserData", Custom = "Custom";

    public static XElement New() => new(Custom, new XAttribute("version", "1"));

    public static XElement? Read(XDocument? dashboard) => dashboard?.Root?.Element(UserData)?.Element(Custom);

    /// <summary>Takes our settings out of a dashboard. Anything else in UserData stays.</summary>
    public static XElement? Take(XDocument dashboard)
    {
        XElement? first = null;
        foreach (var data in dashboard.Root?.Elements(UserData).ToList() ?? [])
        {
            foreach (var c in data.Elements(Custom).ToList()) { c.Remove(); first ??= c; }
            if (!data.HasElements && !data.HasAttributes && string.IsNullOrWhiteSpace(data.Value)) data.Remove();
        }
        return first;
    }

    /// <summary>The dashboard as DevExpress gets it.</summary>
    public static XDocument Without(XDocument dashboard) { Take(dashboard); return dashboard; }

    public static void Put(XDocument dashboard, XElement? settings)
    {
        Take(dashboard);
        if (settings is null) return;
        var data = dashboard.Root!.Element(UserData);
        if (data is null) dashboard.Root.Add(data = new XElement(UserData));
        data.Add(settings);
    }

    /// <summary>What the server refuses, wherever settings come from (Edit XML, a package): a definition can be
    /// read by any designer and travels to other sites. Anything else it doesn't know is kept.</summary>
    public static string? Problem(XElement? settings)
    {
        static bool Secret(XName n) => n.LocalName.Contains("password", StringComparison.OrdinalIgnoreCase) || n.LocalName.Contains("pwd", StringComparison.OrdinalIgnoreCase);
        var found = settings?.DescendantsAndSelf().SelectMany(e => e.Attributes().Select(a => a.Name).Append(e.Name)).FirstOrDefault(Secret);
        return found is null ? null : $"the settings have \u201C{found.LocalName}\u201D: passwords are kept with the site's FTP sites, never in a Custom View";
    }

    /// <summary>Settings text from a package.</summary>
    public static XElement Parse(string text)
    {
        XElement x;
        try { x = XElement.Parse(text); }
        catch (System.Xml.XmlException ex) { throw new InvalidOperationException("its settings aren't valid XML: " + ex.Message); }
        if (x.Name != Custom) throw new InvalidOperationException("its settings must be a <Custom> node");
        return Problem(x) is { } bad ? throw new InvalidOperationException(bad) : x;
    }
}
