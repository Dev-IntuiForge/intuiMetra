using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace IntuiMetra.Server.Explore;

/// <summary>One of a Data Set's layouts: the grid's and pivot's state and the dates it opens with, as JSON text.</summary>
public sealed record DataSetLayout(int Id, string Name, string? Layout);

/// <summary>
/// A Data Set's named layouts (M68, §4.9a), kept together in layout_json. An id is never used again, so a task
/// keeps pointing at the right one. Beside them, the type it is usually exported as (M75). What was saved before there were names is the one layout, called Default.
/// </summary>
public sealed class DataSetLayouts
{
    public const string FirstName = "Default";
    private int _next = 2;
    private readonly List<DataSetLayout> _all = [];
    public IReadOnlyList<DataSetLayout> All => _all;
    public int DefaultId { get; private set; } = 1;
    /// <summary>What the page can export.</summary>
    public static readonly string[] ExportTypes = ["xlsx", "csv", "xml", "json"];
    /// <summary>What Export on the page makes, and what a new task's file starts as. Shared by all the layouts.</summary>
    public string ExportType { get; private set; } = ExportTypes[0];
    public DataSetLayout Default => _all.First(l => l.Id == DefaultId);
    public DataSetLayout? Get(int id) => _all.FirstOrDefault(l => l.Id == id);
    public DataSetLayout? Named(string? name) => _all.FirstOrDefault(l => string.Equals(l.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether it's saved as named layouts, rather than the one layout from before them.</summary>
    public static bool HasNames(string? json) => !string.IsNullOrWhiteSpace(json) && JsonNode.Parse(json) is JsonObject o && o["layouts"] is JsonArray;

    public static DataSetLayouts Read(string? json)
    {
        var d = new DataSetLayouts();
        if (!string.IsNullOrWhiteSpace(json) && JsonNode.Parse(json) is JsonObject o && o["layouts"] is JsonArray list)
        {
            foreach (var x in list.OfType<JsonObject>())
                if ((int?)x["id"] is { } id && d.Get(id) is null && (string?)x["name"] is { Length: > 0 } name) d._all.Add(new(id, name, x["layout"]?.ToJsonString()));
            if (d._all.Count > 0)
            {
                d._next = Math.Max((int?)o["nextId"] ?? 1, d._all.Max(l => l.Id) + 1);
                if (o["exportType"]?.ToString() is { } type && ExportTypes.Contains(type)) d.ExportType = type;
                d.DefaultId = (int?)o["default"] is { } def && d.Get(def) is not null ? def : d._all[0].Id;
                return d;
            }
            json = null;
        }
        d._all.Add(new(1, FirstName, string.IsNullOrWhiteSpace(json) ? null : json));
        return d;
    }

    public override string ToString()
    {
        var o = new JsonObject { ["nextId"] = _next, ["default"] = DefaultId };
        if (ExportType != ExportTypes[0]) o["exportType"] = ExportType;   // only when chosen, so a package's contents don't look changed
        o["layouts"] = new JsonArray([.. _all.Select(l => (JsonNode)new JsonObject { ["id"] = l.Id, ["name"] = l.Name, ["layout"] = Parse(l.Layout) })]);
        return o.ToJsonString();
    }

    private static JsonNode? Parse(string? layout)
    {
        if (string.IsNullOrWhiteSpace(layout)) return null;
        try { return JsonNode.Parse(layout) as JsonObject ?? throw new ExploreService.Problem("That isn't a layout."); }
        catch (JsonException) { throw new ExploreService.Problem("That isn't a layout."); }
    }

    private static readonly ExploreService.Problem Gone = new("That layout has been deleted. Use Save layout as… to keep this one.", 409);

    public void Set(int id, string? layout)
    {
        var at = _all.FindIndex(l => l.Id == id);
        if (at < 0) throw Gone;
        _all[at] = _all[at] with { Layout = layout };
    }

    public int Add(string? name, string? layout)
    {
        var n = Free(name, null);
        if (_all.Count >= 100) throw new ExploreService.Problem("A Data Set can have up to 100 layouts.");
        _all.Add(new(_next, n, layout));
        return _next++;
    }

    public void Rename(int id, string? name)
    {
        var at = _all.FindIndex(l => l.Id == id);
        if (at < 0) throw Gone;
        _all[at] = _all[at] with { Name = Free(name, id) };
    }

    public void SetExportType(string? type) => ExportType = ExportTypes.Contains(type) ? type! : throw new ExploreService.Problem("A Data Set can be exported as Excel, CSV, XML or JSON.");

    public void MakeDefault(int id) => DefaultId = Get(id)?.Id ?? throw Gone;

    public void Remove(int id)
    {
        if (Get(id) is not { } l) return;
        if (_all.Count == 1) throw new ExploreService.Problem("A Data Set keeps at least one layout.");
        _all.Remove(l);
        if (DefaultId == id) DefaultId = _all[0].Id;
    }

    private string Free(string? name, int? but)
    {
        var n = name?.Trim();
        if (string.IsNullOrEmpty(n)) throw new ExploreService.Problem("Give the layout a name.");
        if (n.Length > 60) throw new ExploreService.Problem("A layout's name can be up to 60 characters.");
        if (Named(n) is { } used && used.Id != but) throw new ExploreService.Problem($"There's already a layout called \u201C{used.Name}\u201D.", 409);
        return n;
    }
}

/// <summary>
/// A Data Set as saved: the view it reads (MainView, in report), or its own SQL when that can't be a view; the
/// column its dates apply to; its layouts and our settings (<see cref="Storage.ViewSettings"/>, as XML text).
/// </summary>
public sealed record ExploreContent(string? Sql, string? Layout, string? Settings = null, string? MainView = null, string? DateColumn = null, string? Details = null)
{
    public static bool IsViewName(string? name) => name is not null && Regex.IsMatch(name, "^[a-z_][a-z0-9_]{0,62}$");

    /// <summary>What is run: the view as it is now, or the SQL.</summary>
    public string Query => MainView is null ? Sql ?? "" : IsViewName(MainView) ? $"SELECT * FROM report.{MainView}" : throw new ExploreService.Problem("The Data Set's view has a name that can't be used.");
    public DataSetLayouts Layouts => DataSetLayouts.Read(Layout);
    public IReadOnlyList<DataSetDetail> DetailList => DataSetDetails.Read(Details);
}
