using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Xml;
using DevExpress.Export.Xl;
using IntuiMetra.Server.Dashboards;
using IntuiMetra.Server.Explore;

namespace IntuiMetra.Server.Automation;

/// <summary>
/// A Data Set's rows as files (M60): the columns, order, sorting, grouping and filter of its saved grid.
/// In XML and JSON the grouping makes the nodes (Jeff, 2026-12-27): each grouped column is a node, named after
/// the column, holding the next; a view that isn't grouped gives a plain list. SQL that returns one JSON or XML
/// column is the other way, for a layout someone else has set: the document is the file, exactly as the SQL
/// built it (json_build_object, json_agg, xmlelement, xmlagg). Anything saved in the layout that
/// can't be followed here stops the task: a file must never hold rows the view leaves out.
/// Each row can hold its details, such as an invoice's items, and theirs in turn (M68, <see cref="DetailRows"/>).
/// </summary>
public sealed class ExploreFiles
{
    /// <summary>Holds: json or xml when the column's values are that, and so go in a file of the same kind as nodes, not as text.</summary>
    public sealed record Field(string Name, string Caption, string Type, int At, string? Holds = null);

    public required IReadOnlyList<Field> Groups { get; init; }
    public required IReadOnlyList<Field> Fields { get; init; }   // without the grouped ones
    public required IReadOnlyList<object?[]> Rows { get; init; }
    /// <summary>Every column the SQL returns, hidden ones too.</summary>
    public required IReadOnlyList<Field> Columns { get; init; }
    /// <summary>json, jsonb or xml when that is all the SQL returns.</summary>
    private string? Document { get; init; }
    /// <summary>How many rows there are to send. A document that came back empty (an aggregate of nothing) is none.</summary>
    public int Count => Document is null ? Rows.Count : Rows.Count(r => r[0] is not null);
    private IEnumerable<Field> All => Groups.Concat(Fields);

    /// <summary>One detail: its columns, its rows for each row above it, found by the row itself, and the columns that link the two.</summary>
    public sealed record Part(string Id, ExploreFiles Files, IReadOnlyDictionary<object?[], List<object?[]>> Of, IReadOnlyList<Field> From, IReadOnlyList<Field> To);
    public IReadOnlyList<Part> Parts { get; set; } = [];
    /// <summary>Only the first of its rows were read, for a preview.</summary>
    public bool Partly { get; set; }

    /// <summary>When IntuiMetra last wrote a row (M67), the column that says whether it has changed.</summary>
    public const string Written = "loaded_local";

    /// <summary>What identifies each row, by the columns chosen for it. Stops the task when they can't.</summary>
    public List<SeenRow> Keys(IReadOnlyList<string> keys, bool changed)
    {
        if (Document is not null) throw new InvalidOperationException("The SQL returns one finished JSON or XML document, so there are no rows to look through for new ones.");
        Field Column(string name) => Columns.FirstOrDefault(f => f.Name == name) ?? throw new InvalidOperationException($"The view no longer returns the column \u201C{name}\u201D, which this task uses to tell its rows apart. Edit the task.");
        var by = keys.Select(Column).ToList();
        var written = !changed ? null : Columns.FirstOrDefault(f => f.Name == Written && f.Type == "datetime")
            ?? throw new InvalidOperationException($"To find changed rows the view has to return {Written}, the time IntuiMetra last wrote the row. Add it to the SQL.");
        var seen = new HashSet<Guid>();
        return Rows.Select(r =>
        {
            if (by.All(f => r[f.At] is null)) throw new InvalidOperationException($"A row has nothing in {string.Join(" or ", keys)}, so it can't be told apart. Choose other columns in the task.");
            var key = SentRows.Key(keys, by.Select(f => r[f.At]));
            if (!seen.Add(key)) throw new InvalidOperationException($"Two rows have the same {string.Join(" and ", keys)} ({string.Join(", ", by.Select(f => Plain(r[f.At])))}), so new ones can't be told apart. Tick more columns in the task.");
            return new SeenRow(key, written is not null && r[written.At] is string s ? DateTime.Parse(s, CultureInfo.InvariantCulture) : null);
        }).ToList();
    }

    /// <summary>The same view with only some of its rows.</summary>
    public ExploreFiles Only(IReadOnlyList<object?[]> rows) => new() { Groups = Groups, Fields = Fields, Rows = rows, Columns = Columns, Document = Document };

    /// <summary>The dates a layout opens with, saved in its layout (M59).</summary>
    public static Period Dates(string? layout, bool byColumn = false)
    {
        // Saved before the Data Set had a date column (M68), a layout has no dates of its own: it keeps every row.
        Period usual = new(byColumn ? "Undefined Date Range" : DateRanges.Default);
        if (!string.IsNullOrEmpty(layout) && JsonDocument.Parse(layout).RootElement.TryGetProperty("period", out var p) && p.ValueKind == JsonValueKind.Object)
            return p.Deserialize<Period>(new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? usual;
        return usual;
    }

    /// <summary>The columns, with the captions this part of the layout gives them. The site's default captions aren't
    /// used: a file's headings change only when its own layout does (§5.14).</summary>
    private static List<Field> FieldsOf(ExploreService.Result data, JsonElement part)
    {
        var captions = part.ValueKind == JsonValueKind.Object && part.TryGetProperty("captions", out var c0) && c0.ValueKind == JsonValueKind.Object ? c0 : default;
        // Field names as explore-grid.js makes them: a repeated column gets a suffix.
        var seen = new Dictionary<string, int>();
        return data.Columns.Select((c, i) =>
        {
            var n = seen[c.Name] = seen.GetValueOrDefault(c.Name) + 1;
            var name = n == 1 ? c.Name : $"{c.Name}_{n}";
            return new Field(name, captions.ValueKind == JsonValueKind.Object && Text(captions, name) is { Length: > 0 } own ? own : name, c.DataType, i, c.Type switch { "json" or "jsonb" => "json", "xml" => "xml", _ => null });
        }).ToList();
    }

    public static ExploreFiles Shape(ExploreService.Result data, string? layout)
    {
        var fields = FieldsOf(data, string.IsNullOrEmpty(layout) ? default : JsonDocument.Parse(layout).RootElement);
        var document = data.Columns is [{ Type: "json" or "jsonb" or "xml" } only] ? only.Type : null;
        // The rows go as the grid has them, even when the view opens on its pivot; a filter set on the pivot itself has no place there.
        if (!string.IsNullOrEmpty(layout) && JsonDocument.Parse(layout).RootElement is var all && Text(all, "mode") == "pivot" && all.TryGetProperty("pivot", out var pivot) && pivot.ValueKind == JsonValueKind.Object
            && pivot.TryGetProperty("fields", out var pf) && pf.ValueKind == JsonValueKind.Array && pf.EnumerateArray().Any(x => Has(x, "filterValues")))
            throw CantFilter("the pivot's own filters");
        var grid = string.IsNullOrEmpty(layout) ? default : JsonDocument.Parse(layout).RootElement.TryGetProperty("grid", out var g) && g.ValueKind == JsonValueKind.Object ? g : default;
        if (grid.ValueKind != JsonValueKind.Object) return new() { Groups = [], Fields = fields, Rows = data.Rows, Document = document, Columns = fields };
        return Fit(fields, data.Rows, grid, document);
    }

    /// <summary>A detail's rows, by its part of the layout. The columns that link it start hidden, as on screen.</summary>
    public static ExploreFiles ShapeDetail(ExploreService.Result data, string? layout, DataSetDetail detail)
    {
        var state = !string.IsNullOrEmpty(layout) && JsonDocument.Parse(layout).RootElement.TryGetProperty("details", out var all) && all.ValueKind == JsonValueKind.Object
            && all.TryGetProperty(detail.Id, out var found) && found.ValueKind == JsonValueKind.Object ? found : default;
        var fields = FieldsOf(data, state);
        var links = detail.Links.Select(l => l.To).ToHashSet();
        return state.ValueKind == JsonValueKind.Object && state.TryGetProperty("columns", out _)
            ? Fit(fields, data.Rows, state, null) : new() { Groups = [], Fields = fields.Where(f => !links.Contains(f.Name)).ToList(), Rows = data.Rows, Columns = fields };
    }

    private static ExploreFiles Fit(List<Field> fields, IReadOnlyList<object?[]> data, JsonElement grid, string? document)
    {
        if (Text(grid, "searchText") is { Length: > 0 }) throw new InvalidOperationException("The layout has something in its search box, which only Excel exported from the page can follow. Clear it or use a filter. For a task, then save the layout.");
        var states = grid.TryGetProperty("columns", out var cs) && cs.ValueKind == JsonValueKind.Array
            ? cs.EnumerateArray().Where(c => Text(c, "dataField") is not null).GroupBy(c => Text(c, "dataField")!).ToDictionary(x => x.Key, x => x.First()) : [];
        int? Number(Field f, string name) => states.TryGetValue(f.Name, out var s) && s.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;
        // The view and its layouts change apart from each other (M68): what a layout doesn't know is left out, and
        // what it shows, groups or sorts by has to be there, or a file would change without anyone choosing it.
        if (states.Where(s => !fields.Any(f => f.Name == s.Key) && (!(s.Value.TryGetProperty("visible", out var v) && v.ValueKind == JsonValueKind.False)
                || Text(s.Value, "sortOrder") is not null || s.Value.TryGetProperty("groupIndex", out var at) && at.ValueKind == JsonValueKind.Number && at.GetInt32() >= 0)).Select(s => s.Key).ToList() is { Count: > 0 } gone)
            throw new InvalidOperationException($"The layout uses {string.Join(", ", gone.Select(n => $"\u201C{n}\u201D"))}, which the view no longer returns. Open the Data Set, put the layout right and save it.");
        bool Hidden(Field f) => states.Count > 0 && !states.ContainsKey(f.Name) || states.TryGetValue(f.Name, out var s) && s.TryGetProperty("visible", out var v) && v.ValueKind == JsonValueKind.False;
        bool Down(Field f) => states.TryGetValue(f.Name, out var s) && Text(s, "sortOrder") == "desc";

        IEnumerable<object?[]> rows = data;
        // The filter panel's tick box: unticked, the filter is kept but not used.
        var off = grid.TryGetProperty("filterPanel", out var panel) && panel.ValueKind == JsonValueKind.Object && panel.TryGetProperty("filterEnabled", out var on) && on.ValueKind == JsonValueKind.False;
        if (off) { }
        else if (grid.TryGetProperty("filterValue", out var filter) && filter.ValueKind == JsonValueKind.Array && filter.GetArrayLength() > 0)
            rows = rows.Where(Filter(filter, fields.ToDictionary(f => f.Name)));
        else if (states.Values.Any(c => Has(c, "filterValues") || Has(c, "filterValue"))) throw CantFilter("a column's own filter");   // the grid keeps its main filter in step with these

        var groups = fields.Where(f => Number(f, "groupIndex") is >= 0).OrderBy(f => Number(f, "groupIndex")).ToList();
        var by = groups.Concat(fields.Except(groups).Where(f => states.TryGetValue(f.Name, out var s) && Text(s, "sortOrder") is not null).OrderBy(f => Number(f, "sortIndex") ?? int.MaxValue)).ToList();
        if (by.Count > 0)
        {
            IOrderedEnumerable<object?[]>? sorted = null;
            foreach (var f in by)
                sorted = (sorted, Down(f)) switch
                {
                    (null, false) => rows.OrderBy(r => r[f.At], Values), (null, true) => rows.OrderByDescending(r => r[f.At], Values),
                    (_, false) => sorted!.ThenBy(r => r[f.At], Values), _ => sorted!.ThenByDescending(r => r[f.At], Values),
                };
            rows = sorted!;
        }
        var shown = fields.Except(groups).Where(f => !Hidden(f)).OrderBy(f => Number(f, "visibleIndex") ?? int.MaxValue).ThenBy(f => f.At).ToList();
        if (shown.Count + groups.Count == 0) throw new InvalidOperationException("The layout was saved with every column hidden, so there's nothing to send.");
        if (groups.Concat(shown).GroupBy(f => f.Caption, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } same && same.Any(f => f.Caption != f.Name))
            throw new InvalidOperationException($"Two columns of the file would both be called \u201C{same.Key}\u201D ({string.Join(" and ", same.Select(f => f.Name))}). Change one's caption in the Data Set and save the layout.");
        return new() { Groups = groups, Fields = shown, Rows = rows.ToList(), Document = document, Columns = fields };
    }

    private static bool Has(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind switch { JsonValueKind.Array => v.GetArrayLength() > 0, JsonValueKind.Null or JsonValueKind.Undefined => false, _ => true };
    private static string? Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    // ---- the saved filter (DevExtreme's filter expression) ----

    private static readonly Comparer<object?> Values = Comparer<object?>.Create(Compare);

    private static int Compare(object? a, object? b) => (a, b) switch
    {
        (null, null) => 0, (null, _) => -1, (_, null) => 1,
        (string x, string y) => string.Compare(x, y, StringComparison.CurrentCultureIgnoreCase),
        (bool x, bool y) => x.CompareTo(y),
        _ when IsNumber(a) && IsNumber(b) => ToNumber(a!).CompareTo(ToNumber(b!)),
        _ => string.Compare(Plain(a), Plain(b), StringComparison.OrdinalIgnoreCase),
    };

    private static bool IsNumber(object? v) => v is short or int or long or decimal or float or double;
    private static decimal ToNumber(object v)
    {
        try { return Convert.ToDecimal(v, CultureInfo.InvariantCulture); }
        catch (OverflowException) { return Convert.ToDouble(v) < 0 ? decimal.MinValue : decimal.MaxValue; }
    }

    private static Exception CantFilter(string what) =>
        new InvalidOperationException($"The layout's filter uses {what}, which only Excel exported from the page can follow. Change the filter, or put it in the SQL. For a task, then save the layout.");

    private static Func<object?[], bool> Filter(JsonElement e, Dictionary<string, Field> fields)
    {
        if (e.ValueKind != JsonValueKind.Array || e.GetArrayLength() == 0) throw CantFilter("something unexpected");
        var parts = e.EnumerateArray().ToList();
        if (parts[0].ValueKind == JsonValueKind.String && parts[0].GetString() is { } first)
        {
            if (first == "!") { var not = Filter(parts[1], fields); return r => !not(r); }
            if (parts.Count < 2 || !fields.TryGetValue(first, out var f)) throw CantFilter($"the column \u201C{first}\u201D, which the SQL no longer returns");
            return parts.Count == 2 ? Test(f, "=", parts[1]) : Test(f, parts[1].GetString() ?? "", parts[2]);
        }
        // [a, "and", b, "and", c]; a missing word means and.
        var tests = parts.Where(p => p.ValueKind == JsonValueKind.Array).Select(p => Filter(p, fields)).ToList();
        var words = parts.Where(p => p.ValueKind == JsonValueKind.String).Select(p => p.GetString()!.ToLowerInvariant()).Distinct().ToList();
        if (words.Count > 1 || words is [not ("and" or "or")]) throw CantFilter("\u201Cand\u201D and \u201Cor\u201D together without brackets");
        return words is ["or"] ? r => tests.Any(t => t(r)) : r => tests.All(t => t(r));
    }

    private static Func<object?[], bool> Test(Field f, string op, JsonElement value)
    {
        var at = f.At;
        Func<object?[], bool> Text(Func<string, string, bool> test)
        {
            if (value.ValueKind != JsonValueKind.String || f.Type is "date" or "datetime") throw CantFilter($"\u201C{op}\u201D on {f.Caption}");
            var v = value.GetString()!;
            return r => r[at] is { } x && test(Plain(x), v);
        }
        List<object?> Many() => value.ValueKind == JsonValueKind.Array ? value.EnumerateArray().Select(x => Value(f, x)).ToList() : throw CantFilter($"\u201C{op}\u201D on {f.Caption}");
        switch (op.ToLowerInvariant())
        {
            case "contains": return Text((x, v) => x.Contains(v, StringComparison.CurrentCultureIgnoreCase));
            case "notcontains": var has = Text((x, v) => x.Contains(v, StringComparison.CurrentCultureIgnoreCase)); return r => !has(r);
            case "startswith": return Text((x, v) => x.StartsWith(v, StringComparison.CurrentCultureIgnoreCase));
            case "endswith": return Text((x, v) => x.EndsWith(v, StringComparison.CurrentCultureIgnoreCase));
            case "isblank": return r => r[at] is null or "";
            case "isnotblank": return r => r[at] is not (null or "");
            case "anyof": var any = Many(); return r => any.Any(v => Compare(r[at], v) == 0);
            case "noneof": var none = Many(); return r => none.All(v => Compare(r[at], v) != 0);
            case "between":
                if (Many() is not [var from, var to]) throw CantFilter($"\u201Cbetween\u201D on {f.Caption}");
                return r => r[at] is { } x && (from is null || Compare(x, from) >= 0) && (to is null || Compare(x, to) <= 0);
        }
        var one = Value(f, value);
        return op switch
        {
            "=" => one is null ? r => r[at] is null or "" : r => Compare(r[at], one) == 0,
            "<>" => one is null ? r => r[at] is not (null or "") : r => Compare(r[at], one) != 0,
            "<" => r => r[at] is not null && Compare(r[at], one) < 0, "<=" => r => r[at] is not null && Compare(r[at], one) <= 0,
            ">" => r => r[at] is not null && Compare(r[at], one) > 0, ">=" => r => r[at] is not null && Compare(r[at], one) >= 0,
            _ => throw CantFilter($"\u201C{op}\u201D"),
        };
    }

    /// <summary>A filter's value in the column's own kind. The browser saves dates in UTC; the rows hold local ones as text.</summary>
    private static object? Value(Field f, JsonElement v)
    {
        if (v.ValueKind == JsonValueKind.Null) return null;
        if (f.Type is "date" or "datetime")
        {
            if (v.ValueKind != JsonValueKind.String || !DateTimeOffset.TryParseExact(v.GetString(), ["yyyy-MM-dd'T'HH:mm:ss.fffK", "yyyy-MM-dd'T'HH:mm:ssK", "yyyy-MM-dd"], CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var d))
                throw CantFilter($"a date picked from {f.Caption}'s list");
            // A date was midnight where the browser was, which may not be this server's midnight: the nearest one.
            return f.Type == "date" ? d.LocalDateTime.AddHours(12).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : d.LocalDateTime.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
        }
        return v.ValueKind switch
        {
            JsonValueKind.Number when f.Type == "number" => v.GetDecimal(),
            JsonValueKind.True => true, JsonValueKind.False => false,
            JsonValueKind.String when f.Type == "string" => v.GetString(),
            _ => throw CantFilter($"a value that isn't {f.Caption}'s kind"),
        };
    }

    // ---- writing ----

    /// <summary>A value as text, the same on any PC: dates as yyyy-MM-dd, a point in numbers.</summary>
    public static string Plain(object? v) => v switch { null => "", bool b => b ? "true" : "false", IFormattable x => x.ToString(null, CultureInfo.InvariantCulture), _ => v.ToString() ?? "" };

    /// <summary>The main rows, or one detail's, as a table of their own (M75). Detail: its id, null for the main rows.</summary>
    public sealed record Table(string? Detail, string? Name, IReadOnlyList<Field> Fields, IReadOnlyList<object?[]> Rows, IReadOnlySet<Field> Links);

    /// <summary>
    /// The main rows, then each detail the file holds, a table each. The columns that link one to the next are in
    /// both, even when the layout hides them, or nobody could tell which rows belong together. A detail's rows go in the
    /// order of the rows they belong to, and once, though two rows above may share them.
    /// </summary>
    public List<Table> Tables(TaskOutput o)
    {
        var tables = new List<Table>();
        void Add(string? id, string? name, ExploreFiles files, IReadOnlyList<object?[]> rows, IReadOnlyList<Field> to)
        {
            var held = files.Parts.Select(p => (Part: p, Level: o.Levels?.FirstOrDefault(l => l.Id == p.Id))).Where(x => x.Level is not null).ToList();
            var shown = files.All.ToList();
            var from = held.SelectMany(x => x.Part.From).Distinct().ToList();
            List<Field> fields = [.. to.Distinct().Except(shown), .. shown, .. from.Except(shown).Except(to)];
            if (fields.Count > shown.Count && fields.GroupBy(f => f.Caption, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } same && same.Any(f => f.Caption != f.Name))
                throw new InvalidOperationException($"Two columns of {name ?? "the main rows"} would both be called \u201C{same.Key}\u201D ({string.Join(" and ", same.Select(f => f.Name))}), because the columns that link the details are always there. Change one's caption in the Data Set and save the layout.");
            tables.Add(new(id, name, fields, rows, to.Concat(from).ToHashSet()));
            foreach (var (part, level) in held)
            {
                var once = new HashSet<object>(ReferenceEqualityComparer.Instance);
                Add(part.Id, level!.List?.Trim(), part.Files, rows.Select(r => part.Of.GetValueOrDefault(r)).Where(x => x is not null && once.Add(x)).SelectMany(x => x!).ToList(), part.To);
            }
        }
        Add(null, null, this, Rows, []);
        return tables;
    }

    /// <summary>What an output makes: one file, and with CSV another for each detail it holds.</summary>
    public IEnumerable<(string? Detail, int Rows, Action<Stream> Write)> Files(TaskOutput o, string title) =>
        o.Format == "csv" ? Tables(o).Select(t => (t.Detail, t.Detail is null ? Count : t.Rows.Count, (Action<Stream>)(to => Csv(t, to)))) : [(null, Count, to => Write(o, title, to))];

    /// <summary>One file. CSV: the main rows only, as its details are files of their own. With Nest, the grid's grouping makes the nodes in XML and JSON.</summary>
    public void Write(TaskOutput o, string title, Stream to)
    {
        var format = o.Format!;
        if (Document is not null && format is ("xml" or "json"))
        {
            if (Document.StartsWith("json") != (format == "json")) throw new InvalidOperationException($"The SQL builds {(format == "json" ? "XML" : "JSON")}, so it can't be saved as {format.ToUpperInvariant()}. Change the file's format.");
            Built(format, to);
            return;
        }
        if (Groups.Count > 0 && !o.Nest && format is ("xml" or "json")) { new ExploreFiles { Groups = [], Fields = All.ToList(), Rows = Rows, Columns = Columns, Parts = Parts }.Write(o, title, to); return; }
        switch (format)
        {
            case "csv": Csv(Tables(o)[0], to); break;
            case "xlsx": Excel(Tables(o), title, to); break;
            case "xml": Xml(o, to); break;
            case "json": Json(o, to); break;
            case "html":
                using (var w = new StreamWriter(to, new UTF8Encoding(false), leaveOpen: true))
                    WebPage.Table(w, title, All.Select(f => f.Caption).ToList(), Rows.Select(r => All.Select(f => Plain(r[f.At])).ToList()), All.Select(f => f.Type == "number").ToList());
                break;
            default: throw new InvalidOperationException($"An Explore view can't be made as {format.ToUpperInvariant()}.");
        }
    }

    /// <summary>XML without its first line, to go inside other XML.</summary>
    private static string Body(string x) => System.Text.RegularExpressions.Regex.Replace(x, @"^\s*<\?xml[^>]*\?>\s*", "");

    /// <summary>The document the SQL built. One row is the file as it is; several go in a JSON array, or in one
    /// Data element, because a file holds one document.</summary>
    private void Built(string format, Stream to)
    {
        var parts = Rows.Where(r => r[0] is not null).Select(r => (string)r[0]!).ToList();
        using var w = new StreamWriter(to, new UTF8Encoding(false), leaveOpen: true);
        if (format == "json") { w.Write(parts is [var one] ? one : $"[{string.Join(",\n", parts)}]"); return; }
        var xml = parts is [var single] ? Body(single) : $"<Data>{string.Join("\n", parts.Select(Body))}</Data>";
        // PostgreSQL's xml may be several elements side by side, which isn't a file anyone can read.
        try { using var r = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit }); while (r.Read()) { } }
        catch (XmlException ex) { throw new InvalidOperationException($"The SQL's XML isn't one complete document, so nothing could read it: put it all inside one xmlelement(). ({ex.Message})"); }
        w.Write("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" + xml);
    }

    private static void Csv(Table t, Stream to)
    {
        using var w = new StreamWriter(to, new UTF8Encoding(true), leaveOpen: true) { NewLine = "\r\n" };   // with a mark, so Excel reads it as UTF-8
        static string Cell(string s) => s.AsSpan().IndexOfAny(",\"\r\n") >= 0 ? $"\"{s.Replace("\"", "\"\"")}\"" : s;
        w.WriteLine(string.Join(',', t.Fields.Select(f => Cell(f.Caption))));
        foreach (var r in t.Rows) w.WriteLine(string.Join(',', t.Fields.Select(f => Cell(Plain(r[f.At])))));
    }

    /// <summary>A sheet for each table. The details keep the names they were given, and the main rows' sheet gives way.</summary>
    private static void Excel(List<Table> tables, string title, Stream to)
    {
        foreach (var t in tables)
            if (t.Rows.Count > 1_048_575) throw new InvalidOperationException(t.Name is null ? $"{t.Rows.Count:N0} rows is more than an Excel sheet holds." : $"{t.Name}: {t.Rows.Count:N0} rows is more than an Excel sheet holds.");
        using var doc = XlExport.CreateExporter(XlDocumentFormat.Xlsx).CreateDocument(to);
        doc.Options.Culture = CultureInfo.InvariantCulture;
        var taken = tables.Skip(1).Select(t => t.Name!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var main = SheetName(title);
        for (var n = 2; taken.Contains(main); n++) main = SheetName(title) is var s && $" ({n})" is var end ? s[..Math.Min(s.Length, 31 - end.Length)] + end : s;
        foreach (var t in tables) Sheet(doc, t, t.Name ?? main);
    }

    private static void Sheet(IXlDocument doc, Table t, string name)
    {
        using var sheet = doc.CreateSheet();
        sheet.Name = name;
        sheet.SplitPosition = new XlCellPosition(0, 1);   // the headings stay in view
        var bold = new XlCellFormatting { Font = new XlFont { Bold = true } };
        var date = new XlCellFormatting { NumberFormat = "yyyy-mm-dd" };
        var time = new XlCellFormatting { NumberFormat = "yyyy-mm-dd hh:mm:ss" };
        foreach (var f in t.Fields) { using var col = sheet.CreateColumn(); col.WidthInCharacters = f.Type == "string" ? 24 : f.Type == "datetime" ? 20 : 14; }
        using (var head = sheet.CreateRow()) foreach (var f in t.Fields) { using var cell = head.CreateCell(); cell.Value = f.Caption; cell.ApplyFormatting(bold); }
        foreach (var r in t.Rows)
        {
            using var row = sheet.CreateRow();
            foreach (var f in t.Fields)
            {
                using var cell = row.CreateCell();
                switch (r[f.At])
                {
                    case null: break;
                    case bool b: cell.Value = b; break;
                    case string s when f.Type is "date" or "datetime" && DateTime.TryParse(s, CultureInfo.InvariantCulture, out var d) && d.Year >= 1900:
                        cell.Value = d; cell.ApplyFormatting(f.Type == "date" ? date : time); break;
                    // Excel keeps 15 digits of a number. A longer one that links two sheets is text on both, or it would match others.
                    case var v when IsNumber(v) && t.Links.Contains(f) && Plain(v) is { } exact && exact.Count(char.IsDigit) > 15: cell.Value = exact; break;
                    case var v when IsNumber(v): cell.Value = Convert.ToDouble(v, CultureInfo.InvariantCulture); break;
                    case var v: cell.Value = Plain(v) is { Length: > 32767 } l ? l[..32767] : Plain(v); break;
                }
            }
        }
    }

    private static string SheetName(string s)
    {
        s = string.Concat(s.Select(c => "\\/?*[]:'".Contains(c) ? ' ' : c)).Trim();
        return s.Length == 0 ? "Data" : s.Length > 31 ? s[..31] : s;
    }

    /// <summary>The details that go in this file, with what it calls each, in the Data Set's own order. A name that is
    /// a column's too can't be told apart from it.</summary>
    private List<(Part Part, TaskLevel Level)> Held(TaskOutput o, Func<Field, string> name)
    {
        var held = Parts.Select(p => (Part: p, Level: o.Levels?.FirstOrDefault(l => l.Id == p.Id)!)).Where(x => x.Level is not null).Select(x => (x.Part, x.Level with { List = x.Level.List!.Trim(), Row = x.Level.Row?.Trim() })).ToList();
        foreach (var (_, l) in held)
            if (Fields.Any(f => name(f) == l.List)) throw new InvalidOperationException($"\u201C{l.List}\u201D is the name of a column as well as of a detail in the file. Give {l.Name} another name there, or hide the column.");
        return held;
    }

    private void Xml(TaskOutput o, Stream to)
    {
        var (root, each) = (TaskList.Given(o.Root) ?? "Data", TaskList.Given(o.Row) ?? "Row");
        var names = Names([.. new[] { root, each }.Where(n => n is "Data" or "Row")]);
        using var w = XmlWriter.Create(to, new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false), CloseOutput = false });
        Action<object?[]> Rower(ExploreFiles files, string element, Dictionary<Field, string> names)
        {
            var parts = files.Held(o, f => names[f]).Select(x => (x.Part, x.Level.List, Put: Rower(x.Part.Files, x.Level.Row!, x.Part.Files.Names([])))).ToList();
            return r =>
            {
                w.WriteStartElement(element);
                foreach (var f in files.Fields)
                {
                    if (r[f.At] is not { } v) continue;   // no element: no value
                    if (f.Holds != "xml") { w.WriteElementString(names[f], Clean(Plain(v))); continue; }
                    w.WriteStartElement(names[f]);
                    using (var x = XmlReader.Create(new StringReader(Body(Plain(v))), new XmlReaderSettings { ConformanceLevel = ConformanceLevel.Fragment, DtdProcessing = DtdProcessing.Prohibit, IgnoreWhitespace = true }))
                    {
                        x.Read();
                        while (!x.EOF) w.WriteNode(x, false);
                    }
                    w.WriteEndElement();
                }
                foreach (var (part, list, put) in parts)
                {
                    w.WriteStartElement(list!);
                    foreach (var x in part.Of.GetValueOrDefault(r) ?? []) put(x);
                    w.WriteEndElement();
                }
                w.WriteEndElement();
            };
        }
        var row = Rower(this, each, names);
        w.WriteStartElement(root);
        Level(Rows, 0, (g, key, inside) =>
        {
            w.WriteStartElement(names[g]);
            w.WriteAttributeString("value", Clean(Plain(key)));
            inside();
            w.WriteEndElement();
        }, rows => { foreach (var r in rows) row(r); });
        w.WriteEndElement();
    }

    private void Json(TaskOutput o, Stream to)
    {
        using var w = new Utf8JsonWriter(to, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        void Put(object? v)
        {
            switch (v)
            {
                case null: w.WriteNullValue(); break;
                case bool b: w.WriteBooleanValue(b); break;
                case decimal d: w.WriteNumberValue(d); break;
                case short or int or long: w.WriteNumberValue(Convert.ToInt64(v)); break;
                case double or float when double.IsFinite(Convert.ToDouble(v)): w.WriteNumberValue(Convert.ToDouble(v)); break;
                default: w.WriteStringValue(Plain(v)); break;
            }
        }
        Action<IReadOnlyList<object?[]>> Lister(ExploreFiles files)
        {
            var parts = files.Held(o, f => f.Caption).Select(x => (x.Part, x.Level.List, Put: Lister(x.Part.Files))).ToList();
            return rows =>
            {
                w.WriteStartArray();
                foreach (var r in rows)
                {
                    w.WriteStartObject();
                    foreach (var f in files.Fields) 
                    {
                        w.WritePropertyName(f.Caption);
                        if (f.Holds != "json" || r[f.At] is not { } v) { Put(r[f.At]); continue; }
                        using var inner = JsonDocument.Parse(Plain(v), new JsonDocumentOptions { MaxDepth = 900 });
                        inner.RootElement.WriteTo(w);
                    }
                    foreach (var (part, name, put) in parts) { w.WritePropertyName(name!); put(part.Of.GetValueOrDefault(r) ?? []); }
                    w.WriteEndObject();
                }
                w.WriteEndArray();
            };
        }
        var list = Lister(this);
        void Node(IReadOnlyList<object?[]> rows, int depth)
        {
            // Grouped: { "Brand": [ { "value": "…", "Store": [ … ] } ] }; the last level holds "Rows".
            if (depth < Groups.Count)
            {
                w.WritePropertyName(Groups[depth].Caption);
                w.WriteStartArray();
                foreach (var (key, inside) in Split(rows, Groups[depth]))
                {
                    w.WriteStartObject();
                    w.WritePropertyName("value"); Put(key);
                    Node(inside, depth + 1);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                return;
            }
            w.WritePropertyName("Rows");
            list(rows);
        }
        var root = TaskList.Given(o.Root);
        if (root is not null)
        {
            w.WriteStartObject();
            w.WritePropertyName(root);
        }
        if (Groups.Count == 0) list(Rows);
        else
        {
            w.WriteStartObject();
            Node(Rows, 0);
            w.WriteEndObject();
        }
        if (root is not null) w.WriteEndObject();
    }

    private void Level(IReadOnlyList<object?[]> rows, int depth, Action<Field, object?, Action> group, Action<IReadOnlyList<object?[]>> leaf)
    {
        if (depth == Groups.Count) { leaf(rows); return; }
        foreach (var (key, inside) in Split(rows, Groups[depth])) group(Groups[depth], key, () => Level(inside, depth + 1, group, leaf));
    }

    /// <summary>The rows are sorted by their groups, so each group is one run of rows.</summary>
    private static IEnumerable<(object? Key, IReadOnlyList<object?[]> Rows)> Split(IReadOnlyList<object?[]> rows, Field by)
    {
        for (var i = 0; i < rows.Count;)
        {
            var from = i;
            while (i < rows.Count && Compare(rows[from][by.At], rows[i][by.At]) == 0) i++;
            yield return (rows[from][by.At], rows.Skip(from).Take(i - from).ToList());
        }
    }

    /// <summary>Column names as XML element names: letters, digits, _ - and . only, each once.</summary>
    private Dictionary<Field, string> Names(string[] taken)
    {
        var used = new HashSet<string>(taken, StringComparer.Ordinal);
        return All.ToDictionary(f => f, f =>
        {
            var n = string.Concat(f.Caption.Select(c => char.IsLetterOrDigit(c) || c is '_' or '-' or '.' ? c : '_'));
            if (n.Length == 0 || !(char.IsLetter(n[0]) || n[0] == '_') || n.StartsWith("xml", StringComparison.OrdinalIgnoreCase)) n = "_" + n;
            var free = n;
            for (var i = 2; !used.Add(free); i++) free = $"{n}_{i}";
            return free;
        });
    }

    private static string Clean(string s) => s.All(XmlConvert.IsXmlChar) ? s : string.Concat(s.Where((c, i) =>
        XmlConvert.IsXmlChar(c) || char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]) || char.IsLowSurrogate(c) && i > 0 && char.IsHighSurrogate(s[i - 1])));
}
