using System.Drawing;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using DevExpress.DashboardCommon;
using IntuiMetra.Server.Dashboards;
using IntuiMetra.Server.Scope;
using IntuiMetra.Server.Storage;

namespace IntuiMetra.Server.Automation;

/// <summary>
/// A dashboard, or one element of it, as a file with nobody looking (M62). DevExpress's own exporter, given the
/// saved design: the same connection rule, SQL rule and PDF footer as the viewer. It reports a query that fails,
/// which the viewer's exporter doesn't (it would put the error in the file), so the task stops instead.
/// </summary>
public sealed class DashboardFiles : IDisposable
{
    private static readonly Size Screen = new(1280, 800);
    private readonly XDocument _design;
    private readonly string _name;
    private readonly Dashboard _dashboard = new();   // what Excel and CSV are made from: field names stay as they were saved
    private readonly Dashboard _shown = new();       // what a PDF or picture is made from, captioned as on screen (M37)
    private Dashboard? _counting;
    private readonly DashboardExporter _exporter = new();
    private readonly List<string> _problems = [];

    public DashboardFiles(XDocument design, string name, ServerSettings settings, ScopeService scope, IReadOnlyList<Captions.Caption> captions)
    {
        _design = DateRanges.UsedBy(design) ? DateRanges.Complete(new XDocument(design)) : new XDocument(design);
        _name = name;
        _dashboard.LoadFromXDocument(_design);
        _shown.LoadFromXDocument(Captions.Put(new XDocument(_design), captions));
        var provider = new IntuiMetraConnectionProvider(settings, scope);
        var dates = DateRanges.Printed(_design, DateRanges.Starts(_design), settings.ReportingConnection);
        _exporter.ConfigureDataConnection += (_, e) =>
        {
            if (!string.Equals(e.ConnectionName, ServerSettings.DashboardConnectionName, StringComparison.OrdinalIgnoreCase))
                throw new DashboardPolicyException($"Connection '{e.ConnectionName}' is not allowed; dashboards use '{ServerSettings.DashboardConnectionName}' only");
            e.ConnectionParameters = provider.GetDataConnectionParameters(ServerSettings.DashboardConnectionName);
        };
        _exporter.ValidateCustomSqlQuery += (_, e) => DashboardSql.Validate(e);
        _exporter.ConnectionError += (_, e) => { _problems.Add($"Couldn't connect for {e.DataSourceName}: {e.Exception?.Message}"); e.Handled = true; e.Cancel = true; };
        _exporter.DataLoadingError += (_, e) =>
        {
            foreach (var er in e.Errors) _problems.Add($"{er.DataSourceName}: {er.Error}");
            e.Handled = true;
        };
        _exporter.DashboardItemDataLoadingError += (_, e) =>
        {
            foreach (var er in e.Errors) _problems.Add($"{_dashboard.Items.FirstOrDefault(i => i.ComponentName == er.DashboardItemName)?.Name ?? er.DashboardItemName}: {er.Error}");
        };
        _exporter.CustomExport += (_, e) =>
        {
            if (e.ExportAction == DashboardExportAction.ExportToPdf && e.Report is DevExpress.XtraReports.UI.XtraReport report) PdfOutput.Finish(report, _name, dates);
        };
    }

    /// <summary>Makes one file. Element: null for the whole dashboard.</summary>
    public byte[] Make(string format, TaskElement? element)
    {
        if (format == "html") return Html(element);
        if (format == "pdf" && element is null && PdfOutput.OnlyTable(_design) is { } table)   // as the viewer prints it
            return Export(to => _exporter.ExportDashboardItemToPdf(_shown, table.Item, to, Screen, new DashboardState(), table.Options));
        return Export(to =>
        {
            switch (format, element)
            {
                case ("pdf", null): _exporter.ExportToPdf(_shown, to, Screen, new DashboardState(), PdfOutput.WholeDashboard()); break;
                case ("pdf", { } e): _exporter.ExportDashboardItemToPdf(_shown, e.Ref, to, Screen, new DashboardState(), PdfOutput.Element(Item(e))); break;
                case ("png", null): _exporter.ExportToImage(_shown, to, Screen, new DashboardState(), Image()); break;
                case ("png", { } e): _exporter.ExportDashboardItemToImage(_shown, e.Ref, to, Screen, new DashboardState(), Image()); break;
                case ("xlsx" or "csv", { } e): _exporter.ExportDashboardItemToExcel(_dashboard, e.Ref, to, new DashboardState(), Data(format)); break;
                default: throw new InvalidOperationException(element is null ? $"A whole dashboard can't be made as {format.ToUpperInvariant()}." : $"{element.Caption} can't be made as {format.ToUpperInvariant()}.");
            }
        });
    }

    /// <summary>How many rows an element's data has, without its heading.</summary>
    public int Rows(TaskElement element) => Math.Max(0, Plain(element).Count - 1);

    /// <summary>What identifies each of a grid's rows (M67): the columns that aren't totals.</summary>
    public List<SeenRow> Keys(TaskElement element)
    {
        var item = Item(element);
        var keys = TaskList.KeyColumns(item);
        var rows = Plain(element);
        if (rows.Count == 0) return [];
        // Headings come out in the order of the grid's columns. If they ever don't match, better to stop than to take the wrong column.
        if (rows[0].Count != item.Element("GridColumns")!.Elements().Count()) throw new InvalidOperationException($"New rows can't be looked for in \u201C{element.Caption}\u201D: it has a kind of column whose data is laid out differently.");
        var names = keys.Select(k => k.Name).ToList();
        var seen = new HashSet<Guid>();
        return rows.Skip(1).Select(r =>
        {
            var values = keys.Select(k => k.At < r.Count ? r[k.At] : "").ToList();
            var key = SentRows.Key(names, values);
            if (!seen.Add(key)) throw new InvalidOperationException($"Two rows of \u201C{element.Caption}\u201D look the same ({string.Join(", ", values)}), so new ones can't be told apart. Add a column to the grid that tells them apart.");
            return new SeenRow(key, null);
        }).ToList();
    }

    /// <summary>An element's data without a grid's totals, which are there even when nothing else is, or its merged cells.</summary>
    private List<List<string>> Plain(TaskElement element)
    {
        if (_counting is null)
        {
            var plain = new XDocument(_design);
            plain.Descendants("Totals").Remove();
            plain.Descendants("GridOptions").Attributes("AllowCellMerge").Remove();
            _counting = new Dashboard();
            _counting.LoadFromXDocument(plain);
        }
        return Csv(Text(Export(to => _exporter.ExportDashboardItemToExcel(_counting, element.Ref, to, new DashboardState(), Data("csv")))));
    }

    private static string Text(byte[] csv) => Encoding.UTF8.GetString(csv).TrimStart('\uFEFF');

    /// <summary>A grid's rows for a web page, which people read: captioned as on screen.</summary>
    private List<List<string>> Table(TaskElement element) => Csv(Text(Export(to => _exporter.ExportDashboardItemToExcel(_shown, element.Ref, to, new DashboardState(), Data("csv")))));

    private XElement Item(TaskElement e) => _design.Root!.Element("Items")!.Elements().First(i => (string?)i.Attribute("ComponentName") == e.Ref);

    private static DashboardImageExportOptions Image() => new() { Format = DashboardExportImageFormat.Png, ShowTitle = DevExpress.Utils.DefaultBoolean.True };
    private static DashboardExcelExportOptions Data(string format) => new()
    { Format = format == "csv" ? ExcelFormat.Csv : ExcelFormat.Xlsx, CsvValueSeparator = ",", ExportFilters = false, ExportParameters = false };

    /// <summary>A grid as a table, so every row can be read; anything else as a picture.</summary>
    private byte[] Html(TaskElement? element)
    {
        using var ms = new MemoryStream();
        using (var w = new StreamWriter(ms, new UTF8Encoding(false), leaveOpen: true))
        {
            var title = element?.Caption ?? _name;
            if (element is { Type: "Grid" })
            {
                var rows = Table(element);
                WebPage.Table(w, title, rows.FirstOrDefault() ?? [], rows.Skip(1), (rows.FirstOrDefault() ?? []).Select((_, i) => rows.Skip(1).Any() && rows.Skip(1).All(r => i < r.Count && Regex.IsMatch(r[i], @"^[^\p{L}]*\d[^\p{L}]*$|^$"))).ToList());
            }
            else WebPage.Picture(w, title, Make("png", element));
        }
        return ms.ToArray();
    }

    private byte[] Export(Action<Stream> write)
    {
        _problems.Clear();
        using var ms = new MemoryStream();
        try { write(ms); }
        catch (Exception ex) when (_problems.Count > 0) { throw new InvalidOperationException(Problems(), ex); }
        if (_problems.Count > 0) throw new InvalidOperationException(Problems());
        if (ms.Length == 0) throw new InvalidOperationException("DevExpress made an empty file.");
        return ms.ToArray();
    }

    private string Problems()
    {
        var all = string.Join(" ", _problems.Distinct().Select(p => Regex.Replace(p.Replace("The following errors occur during data binding:", ""), @"\s+", " ").Trim()));
        return all.Length > 800 ? all[..800] + "…" : all;
    }

    private static List<List<string>> Csv(string s)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (quoted) { if (c != '"') cell.Append(c); else if (i + 1 < s.Length && s[i + 1] == '"') { cell.Append('"'); i++; } else quoted = false; }
            else if (c == '"') quoted = true;
            else if (c == ',') { row.Add(cell.ToString()); cell.Clear(); }
            else if (c == '\n') { row.Add(cell.ToString()); cell.Clear(); if (row.Any(x => x.Length > 0)) rows.Add(row); row = []; }
            else if (c != '\r') cell.Append(c);
        }
        row.Add(cell.ToString());
        if (row.Any(x => x.Length > 0)) rows.Add(row);
        return rows;
    }

    public void Dispose() { _dashboard.Dispose(); _shown.Dispose(); _counting?.Dispose(); }
}
