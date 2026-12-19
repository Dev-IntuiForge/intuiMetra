namespace IntuiMetra.Server.Appearance;

/// <summary>One DevExpress theme the dashboard can use: its DevExtreme, analytics and dashboard
/// style sheets, all of the same name (M38).</summary>
public sealed record Theme(string Id, string Label, bool Dark, string DevExtremeCss, string AnalyticsCss, string DashboardCss);

/// <summary>
/// The themes the installed DevExpress files support, found at start-up: a theme is offered
/// only when all three of its style sheets are present in wwwroot/lib, so a DevExpress update
/// that drops or adds one is picked up without code changes.
/// </summary>
public sealed class ThemeCatalog
{
    public const string Standard = "light";
    // Generic themes, then Material (the dashboard ships Material in compact size only).
    private static readonly string[] Order =
    [
        "light", "softblue", "carmine", "greenmist", "dark", "darkmoon", "darkviolet", "contrast",
        .. from tone in new[] { "light", "dark" }
           from colour in new[] { "blue", "lime", "orange", "purple", "teal" }
           select $"material.{colour}.{tone}",
    ];
    private static bool IsDark(string name) => name is "darkmoon" or "darkviolet" or "contrast" || name.Split('.').Contains("dark");

    public IReadOnlyList<Theme> Themes { get; }
    private readonly Dictionary<string, Theme> _byId;

    public ThemeCatalog(IWebHostEnvironment env)
    {
        var lib = Path.Combine(env.WebRootPath, "lib");
        string? Find(string folder, string name)
        {
            foreach (var file in new[] { name.Replace(".css", ".min.css"), name })
                if (File.Exists(Path.Combine(lib, folder, file))) return $"/lib/{folder.Replace('\\', '/')}/{file}";
            return null;
        }
        var themes = new List<Theme>();
        foreach (var name in Order)
            foreach (var compact in new[] { false, true })
            {
                var id = compact ? name + ".compact" : name;
                var dx = Find("devextreme", $"dx.{id}.css");
                var an = Find(Path.Combine("analytics-core", "css"), $"dx-analytics.{id}.css");
                var db = Find(Path.Combine("dashboard", "css"), $"dx-dashboard.{id}.css");
                if (dx is null || an is null || db is null) continue;
                var label = Title(name) + (compact ? " (compact)" : "");
                themes.Add(new Theme(id, label, IsDark(name), dx, an, db));
            }
        Themes = themes;
        _byId = themes.ToDictionary(t => t.Id, StringComparer.OrdinalIgnoreCase);
    }

    public Theme? Find(string? id) => id is not null && _byId.TryGetValue(id, out var t) ? t : null;
    public Theme Resolve(string? id) => Find(id) ?? _byId.GetValueOrDefault(Standard) ?? Themes[0];

    private static string Title(string name) => name.StartsWith("material.")
        ? "Material " + string.Join(' ', name.Split('.').Skip(1))      // Material blue light
        : name switch
    {
        "softblue" => "Soft blue",
        "greenmist" => "Green mist",
        "darkmoon" => "Dark moon",
        "darkviolet" => "Dark violet",
        "contrast" => "High contrast",
        _ => char.ToUpperInvariant(name[0]) + name[1..],
    };
}
