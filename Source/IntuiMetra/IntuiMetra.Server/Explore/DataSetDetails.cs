using System.Text.Json;
using System.Text.RegularExpressions;

namespace IntuiMetra.Server.Explore;

/// <summary>From: the column in the level above. To: the detail's own.</summary>
public sealed record DetailLink(string From, string To);

/// <summary>One detail of a Data Set, such as an invoice's items (M68). Parent: the detail it's inside, or null for the main rows.</summary>
public sealed record DataSetDetail(string Id, string Name, string View, string? Parent, IReadOnlyList<DetailLink> Links)
{
    public string Query => $"SELECT * FROM report.{View}";
}

/// <summary>
/// A Data Set's details, kept in details_json. The page makes each id, and never uses one again, because layouts
/// keep a detail's columns by it.
/// </summary>
public static class DataSetDetails
{
    public const int Most = 20;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static IReadOnlyList<DataSetDetail> Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        var list = JsonSerializer.Deserialize<List<DataSetDetail>>(json, Json) ?? [];
        foreach (var d in list) if (!ExploreContent.IsViewName(d.View)) throw new ExploreService.Problem("One of the Data Set's details has a view with a name that can't be used.");
        Check(list.Select(d => (d.Id, d.Name, d.Parent, d.Links)).ToList());
        return list;
    }

    public static string? ToText(IReadOnlyList<DataSetDetail> details) => details.Count == 0 ? null : JsonSerializer.Serialize(details, Json);

    /// <summary>What can be checked without the database: names, where each belongs, and that it's linked.</summary>
    public static void Check(IReadOnlyList<(string? Id, string? Name, string? Parent, IReadOnlyList<DetailLink>? Links)> details)
    {
        if (details.Count > Most) throw new ExploreService.Problem($"A Data Set can have up to {Most} details.");
        foreach (var d in details)
        {
            if (d.Id is null || !Regex.IsMatch(d.Id, "^[a-z0-9]{1,20}$") || details.Count(x => x.Id == d.Id) > 1) throw new ExploreService.Problem("A detail's id is missing or used twice.");
            if (string.IsNullOrWhiteSpace(d.Name)) throw Bad(d.Id, "Give the detail a name, such as Items.");
            if (d.Name.Trim().Length > 60) throw Bad(d.Id, "A detail's name can be up to 60 characters.");
            if (details.Count(x => string.Equals(x.Name?.Trim(), d.Name.Trim(), StringComparison.OrdinalIgnoreCase)) > 1) throw Bad(d.Id, $"Two details are called {d.Name.Trim()}.");
            if (d.Links is not { Count: > 0 } || d.Links.Any(l => string.IsNullOrWhiteSpace(l?.From) || string.IsNullOrWhiteSpace(l.To)))
                throw Bad(d.Id, $"Choose the columns that link {d.Name.Trim()} to the rows it belongs to.");
            var seen = new HashSet<string>();
            for (var at = d.Id; !string.IsNullOrEmpty(at); at = details.First(x => x.Id == at).Parent)
            {
                if (!details.Any(x => x.Id == at)) throw Bad(d.Id, $"{d.Name.Trim()} is inside a detail that has been removed. Choose where it belongs.");
                if (!seen.Add(at)) throw Bad(d.Id, $"{d.Name.Trim()} is inside itself.");
            }
        }
    }

    public static ExploreService.Problem Bad(string? level, string message) => new(message) { Level = level };
}
