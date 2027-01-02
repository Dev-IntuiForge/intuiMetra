using System.Globalization;
using System.Xml.Linq;
using IntuiMetra.Server.Explore;

namespace IntuiMetra.Server.Automation;

/// <summary>One file a task makes. Source: dashboard, element (Ref and Caption say which) or explore. For XML and JSON of
/// a Data Set (M68), Root and Row: what the file calls the whole and each main row, or null for the usual; Levels: the
/// details that go with each row. Others stay out, so a feed doesn't change because the Data Set was given another.
/// In Excel each detail is a sheet and in CSV a file, named by its List (M75).</summary>
public sealed record TaskOutput(int? Id, string? Source, string? Ref, string? Caption, string? Format, string? FileName, bool Nest = false,
    string? Root = null, string? Row = null, IReadOnlyList<TaskLevel>? Levels = null)
{
    /// <summary>Details go inside each row, under names the file gives them.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool Shaped => Source == "explore" && Format is "xml" or "json";
    /// <summary>It can hold details: inside each row, on sheets, or in files of their own.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool Holds => Source == "explore" && Format is "xml" or "json" or "xlsx" or "csv";
    /// <summary>The files it makes, by name without the folder: one, and with CSV another for each detail.</summary>
    public IEnumerable<(string? Detail, string Name)> Files(string name) =>
        new (string?, string)[] { (null, $"{name}.{Format}") }.Concat(Holds && Format == "csv" ? (Levels ?? []).Select(l => (l.Id, $"{name} - {l.List?.Trim()}.csv")) : []);
}

/// <summary>A detail in a file: its id (null when this Data Set has none of its name), its name, and what the file calls
/// the list and each of its rows, such as Items and Item. JSON has no name for a row. In Excel the list is the sheet's
/// name, and in CSV the end of the file's.</summary>
public sealed record TaskLevel(string? Id, string? Name, string? List, string? Row);

/// <summary>One thing done with the files once they are made (M62). Kind: email, ftp, folder or printer; To: the
/// name of the site's list, FTP site or folder, or Printer 1 to 3. OnFail: stop (the later steps don't run) or
/// continue.</summary>
public sealed record TaskStep(int? Id, string? Kind, string? To, string? Subject, string? Body, string? OnFail = "stop");

/// <summary>One task (M60, M62): the files to make, then the steps to do with them, in order. When: always,
/// rows, newRows or changedRows, looked for in the file at TestIndex. For new rows (M67), Keys: the columns that
/// identify a Data Set's row; AllRows: its files hold every row, not only the new ones. LayoutId, LayoutName: the Data Set's layout the files
/// follow (M68); neither means its default one, and a name without an id a layout that isn't there.</summary>
public sealed record TaskItem(int? Id, string? Name, string? When, int? TestIndex, IReadOnlyList<TaskOutput>? Outputs, IReadOnlyList<TaskStep>? Steps,
    IReadOnlyList<string>? Keys = null, bool AllRows = false, int? LayoutId = null, string? LayoutName = null)
{
    [System.Text.Json.Serialization.JsonIgnore] public bool OnlyNew => When is "newRows" or "changedRows";
}

/// <summary>An element of a dashboard a task can send. HasData: its rows can go as a data file. HasKeys: its rows
/// can be told apart, so new ones can be looked for.</summary>
public sealed record TaskElement(string Ref, string Caption, string Type, bool HasData, bool HasKeys = false);

/// <summary>
/// A Custom View's automation tasks (M60, §5.2), in the <c>Automation</c> node of its settings. Edits change
/// only what they know, so what a newer IntuiMetra added is kept. A task's, file's or step's id never changes and is
/// never reused (nextId), so a schedule and the run log keep pointing at the right one.
/// </summary>
public static class TaskList
{
    public static readonly string[] Kinds = ["email", "ftp", "folder", "printer"];
    public static readonly string[] Whens = ["always", "rows", "newRows", "changedRows"];
    public static readonly string[] Printers = ["Printer 1", "Printer 2", "Printer 3"];
    private static readonly string[] Pages = ["pdf", "png", "html"];
    private static readonly string[] NotSent = ["ComboBox", "ListBox", "TreeView", "RangeFilter", "DateFilter", "Image", "TextBox", "TabContainer", "Group"];
    private static readonly string[] Tokens = ["{date}", "{time}", "{view}"];

    public static List<TaskElement> Elements(XDocument? dashboard) =>
        dashboard?.Root?.Element("Items")?.Elements().Where(i => i.Attribute("ComponentName") is not null && !NotSent.Contains(i.Name.LocalName))
            .Select(i => new TaskElement((string)i.Attribute("ComponentName")!, (string?)i.Attribute("Name") ?? (string)i.Attribute("ComponentName")!,
                i.Name.LocalName, i.Name.LocalName is not ("BoundImage" or "CustomItem"), KeyColumns(i).Count > 0)).ToList() ?? [];

    /// <summary>What identifies a grid's row: its columns that aren't totals, because a grid has one row for each
    /// combination of them. At: the column's place. Name: the field, so a new heading doesn't matter.</summary>
    public static List<(int At, string Name)> KeyColumns(XElement item)
    {
        if (item.Name.LocalName != "Grid") return [];
        var data = item.Element("DataItems")?.Elements().Where(d => d.Attribute("DefaultId") is not null).GroupBy(d => (string)d.Attribute("DefaultId")!).ToDictionary(g => g.Key, g => g.First()) ?? [];
        return (item.Element("GridColumns")?.Elements() ?? []).Select((c, at) => (Column: c, At: at)).Where(x => x.Column.Name.LocalName == "GridDimensionColumn")
            .Select(x => (x.At, (string?)x.Column.Element("Dimension")?.Attribute("DefaultId") is { } id && data.TryGetValue(id, out var d)
                ? $"{(string?)d.Attribute("DataMember")}|{(string?)d.Attribute("DateTimeGroupInterval") ?? (string?)d.Attribute("TextGroupInterval")}" : $"#{x.At}")).ToList();
    }

    // ---- reading ----

    public static List<TaskItem> Read(XElement? settings)
    {
        if (settings?.Element("Automation") is not { } saved) return [];
        var a = new XElement(saved);
        Number(a, "Task");
        return a.Elements("Task").Select(t =>
        {
            if (t.Element("Outputs") is { } o) Number(o, "Output");
            var outputs = t.Element("Outputs")?.Elements("Output").Select(x => new TaskOutput(Id(x), (string?)x.Attribute("source"), (string?)x.Attribute("ref"),
                (string?)x.Attribute("caption"), (string?)x.Attribute("format"), (string?)x.Attribute("fileName"), (string?)x.Attribute("nest") == "1",
                (string?)x.Attribute("root"), (string?)x.Attribute("row"), x.Elements("Level").Select(l => new TaskLevel((string?)l.Attribute("detail"), (string?)l.Attribute("name"), (string?)l.Attribute("list"), (string?)l.Attribute("row"))).ToList())).ToList() ?? [];
            var test = outputs.FindIndex(x => x.Id is { } id && Number((string?)t.Attribute("test")) == id);
            if (t.Element("Steps") is { } s) Number(s, "Step");
            var steps = t.Element("Steps")?.Elements("Step").Select(x => new TaskStep(Id(x), (string?)x.Attribute("kind"), (string?)x.Attribute("to"),
                (string?)x.Element("Subject"), (string?)x.Element("Body"), (string?)x.Attribute("onFail") ?? "stop")).ToList() ?? [];
            return new TaskItem(Id(t), (string?)t.Attribute("name"), (string?)t.Attribute("when") ?? "always", test < 0 ? null : test, outputs, steps,
                t.Element("Keys")?.Elements("Key").Select(k => (string?)k.Attribute("column") ?? "").ToList(), (string?)t.Attribute("send") == "all",
                Number((string?)t.Attribute("layout")), (string?)t.Attribute("layoutName"));
        }).ToList();
    }

    /// <summary>The layout a task's files follow, or null when it has been deleted.</summary>
    public static DataSetLayout? Layout(TaskItem t, DataSetLayouts layouts) => t.LayoutId is null && t.LayoutName is null ? layouts.Default : t.LayoutId is { } id ? layouts.Get(id) : null;

    /// <summary>The element an output means: by its component name, else by its caption when only one has it
    /// (editing an element into another kind gives it a new component name).</summary>
    public static TaskElement? Find(TaskOutput o, IReadOnlyList<TaskElement> elements) =>
        (string.IsNullOrEmpty(o.Ref) ? null : elements.FirstOrDefault(e => e.Ref == o.Ref)) ?? ByCaption(o.Caption, elements);

    private static TaskElement? ByCaption(string? caption, IReadOnlyList<TaskElement> elements) =>
        elements.Where(e => string.Equals(e.Caption, caption, StringComparison.OrdinalIgnoreCase)).ToList() is [var one] ? one : null;

    public static string[] Formats(string? source, TaskElement? element) => source switch
    {
        "dashboard" => Pages,
        "element" => element is { HasData: false } ? Pages : [.. Pages, "xlsx", "csv"],
        // XML and JSON come from Data Sets only (Jeff, 2026-12-27): its SQL or its grouping gives them their shape.
        "explore" => ["xlsx", "csv", "xml", "json", "html"],
        _ => [],
    };

    /// <summary>Whether an output has rows to look for (a whole dashboard has no single set).</summary>
    private static bool HasRows(TaskOutput o, TaskElement? e) => o.Source == "explore" || o.Source == "element" && e is { HasData: true };

    /// <summary>Whether a step takes a file (M62): printing takes the PDFs, a web page goes only to folders, and
    /// everything else takes every file.</summary>
    public static bool Takes(string? kind, string? format) => kind switch { "printer" => format == "pdf", "folder" => true, _ => format != "html" };

    /// <summary>Why a task can't run as it is, or null: used before saving one, and to show one that has
    /// stopped working (an element deleted, a list this site hasn't set up).</summary>
    public static string? Problem(TaskItem t, bool explore, IReadOnlyList<TaskElement> elements, Func<string, string, bool> known, DataSetLayouts? layouts = null, IReadOnlyList<DataSetDetail>? details = null)
    {
        if (string.IsNullOrWhiteSpace(t.Name)) return "Give the task a name.";
        if (t.Name.Trim().Length > 100) return "A task's name can be up to 100 characters.";
        if (t.Outputs is not { Count: > 0 } outputs) return "Add a file to make.";
        if (layouts is not null && Layout(t, layouts) is null) return string.IsNullOrEmpty(t.LayoutName) ? "The Data Set no longer has the layout this task uses. Edit the task and choose another." : $"The Data Set has no layout called \u201C{t.LayoutName}\u201D any more. Edit the task and choose another.";
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var o in outputs)
        {
            TaskElement? e = null;
            if (o.Source == "element" && !explore)
            {
                e = Find(o, elements);
                if (e is null) return $"\u201C{o.Caption ?? o.Ref}\u201D is no longer in the dashboard: choose another element, or take it out of the task.";
            }
            else if (o.Source != (explore ? "explore" : "dashboard")) return "Choose what each file is made from.";
            if (!Formats(o.Source, e).Contains(o.Format)) return $"{(e is null ? explore ? "A Data Set" : "A whole dashboard" : $"\u201C{e.Caption}\u201D")} can't be made as {(string.IsNullOrEmpty(o.Format) ? "that" : o.Format.ToUpperInvariant())}.";
            if (FileName(o.FileName) is { } bad) return bad;
            if (LevelProblem(o, details ?? []) is { } level) return level;
            foreach (var (_, file) in o.Files(o.FileName!.Trim()))
                if (!names.Add(file)) return $"Two files are called \u201C{file}\u201D: give each its own name.";
        }
        if (!Whens.Contains(t.When)) return "Choose when to run it.";
        if (t.When != "always" && (t.TestIndex is not { } i || i < 0 || i >= outputs.Count || !HasRows(outputs[i], outputs[i].Source == "element" ? Find(outputs[i], elements) : null)))
            return explore ? "Choose the file to look for rows in." : "Choose the element to look for rows in: a whole dashboard has no single set of rows.";
        if (t.When == "changedRows" && !explore) return "Only a Data Set can look for changed rows: a dashboard's elements show totals, which don't say when they changed.";
        if (t.OnlyNew && explore && (t.Keys is not { Count: > 0 } || t.Keys.Any(string.IsNullOrWhiteSpace))) return "Tick the columns that identify a row, so IntuiMetra can tell which rows are new.";
        if (t.OnlyNew && !explore && Find(outputs[t.TestIndex!.Value], elements) is { HasKeys: false } plain) return $"New rows can only be looked for in a grid with at least one column that isn't a total, and \u201C{plain.Caption}\u201D isn't one.";
        if (t.Steps is not { Count: > 0 } steps) return "Add a step: what to do with the files once they're made.";
        var places = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in steps)
        {
            if (StepProblem(s, known) is { } wrong) return wrong;
            if (!places.Add($"{s.Kind}|{s.To!.Trim()}")) return $"Two steps go to \u201C{s.To.Trim()}\u201D: once is enough.";
            if (!outputs.Any(o => Takes(s.Kind, o.Format)))
                return s.Kind == "printer" ? "Printing takes PDF files, and this task makes none." : s.Kind == "email" ? "A web page only goes in a folder, so this task has nothing to send by email." : "A web page only goes in a folder, so this task has nothing to send by FTP.";
        }
        return outputs.Any(o => o.Format == "html") && steps.All(s => s.Kind != "folder") ? "A web page goes in a folder, where it's replaced each time: add a folder step." : null;
    }

    /// <summary>What's wrong with the details a file holds, or with the names it gives things.</summary>
    public static string? LevelProblem(TaskOutput o, IReadOnlyList<DataSetDetail> details)
    {
        if (!o.Holds) return null;
        string? Bad(string? name, Func<int, string> tooLong) => name is null ? null
            : name.Trim().Length > (o.Format == "xlsx" ? 31 : 60) ? tooLong(o.Format == "xlsx" ? 31 : 60)
            : o.Format == "xlsx" && (name.IndexOfAny(['\\', '/', '?', '*', '[', ']', ':']) >= 0 || name.Trim() is ['\'', ..] or [.., '\'']) ? $"\u201C{name.Trim()}\u201D can't be the name of a sheet: leave out \\ / ? * [ ] : and a ' at either end."
            : o.Format == "csv" && (name.IndexOfAny(['{', '}']) >= 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) ? $"\u201C{name.Trim()}\u201D can't be part of a file name: leave out \\ / : * ? \" < > | {{ }}"
            : o.Format == "xml" && !IsXmlName(name.Trim()) ? $"\u201C{name.Trim()}\u201D can't be a name in XML: use letters, digits, _ - and . without spaces, starting with a letter." : null;
        if (o.Shaped && (Bad(Given(o.Root), n => $"The name for the whole file can be up to {n} characters.") ?? Bad(Given(o.Row), n => $"The name for each row can be up to {n} characters.")) is { } wrong) return wrong;
        var used = new HashSet<string>(o.Shaped ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
        foreach (var l in o.Levels ?? [])
        {
            if (l.Id is null || details.FirstOrDefault(d => d.Id == l.Id) is not { } d) return string.IsNullOrEmpty(l.Name) ? "The Data Set no longer has a detail that a file holds. Edit the task and take it out of the file." : $"The Data Set has no detail called \u201C{l.Name}\u201D any more. Edit the task and take it out of the file.";
            if (o.Levels!.Count(x => x.Id == l.Id) > 1) return $"{d.Name} is in a file twice.";
            if (d.Parent is { } p && o.Levels!.All(x => x.Id != p)) return $"{d.Name} is inside {details.FirstOrDefault(x => x.Id == p)?.Name}, so a file needs both.";
            if (Given(l.List) is null || o.Format == "xml" && Given(l.Row) is null) return o.Format == "xml" ? $"Give {d.Name} its names in the file." : $"Give {d.Name} its name in the file.";
            if ((Bad(l.List, n => $"The name for {d.Name} can be up to {n} characters.") ?? (o.Format == "xml" ? Bad(l.Row, n => $"The name for each row of {d.Name} can be up to {n} characters.") : null)) is { } no) return no;
            if (!used.Add($"{(o.Shaped ? d.Parent : "")}|{l.List!.Trim()}")) return $"Two details in a file are called \u201C{l.List.Trim()}\u201D: give each its own name.";
        }
        return null;
    }

    public static string? Given(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static bool IsXmlName(string s)
    {
        try { return !s.StartsWith("xml", StringComparison.OrdinalIgnoreCase) && System.Xml.XmlConvert.VerifyNCName(s) == s; }
        catch (System.Xml.XmlException) { return false; }
    }

    private static string? StepProblem(TaskStep s, Func<string, string, bool> known)
    {
        if (string.IsNullOrEmpty(s.Kind)) return "Choose what each step does.";
        if (!Kinds.Contains(s.Kind)) return $"This version of IntuiMetra doesn't know the step \u201C{s.Kind}\u201D.";
        if (string.IsNullOrWhiteSpace(s.To)) return s.Kind switch { "email" => "Choose an email list.", "ftp" => "Choose an FTP site.", "folder" => "Choose a folder.", _ => "Choose a printer." };
        if (s.Kind == "printer" ? !Printers.Contains(s.To) : !known(s.Kind, s.To))
            return s.Kind switch { "email" => $"This site has no email list called \u201C{s.To}\u201D.", "ftp" => $"This site has no FTP site called \u201C{s.To}\u201D.",
                "folder" => $"This site has no folder called \u201C{s.To}\u201D.", _ => $"There's no \u201C{s.To}\u201D: choose Printer 1, 2 or 3." };
        if (s.OnFail is not (null or "stop" or "continue")) return "If a step fails, the task stops or carries on.";
        if (s.Kind != "email") return null;
        if (string.IsNullOrWhiteSpace(s.Subject)) return "Give the email a subject.";
        if (s.Subject.Length > 200 || s.Subject.IndexOfAny(['\r', '\n']) >= 0) return "The subject is one line of up to 200 characters.";
        return s.Body is { Length: > 10000 } ? "The message can be up to 10,000 characters." : null;
    }

    private static string? FileName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Give each file a name.";
        var plain = Tokens.Aggregate(name.Trim(), (s, token) => s.Replace(token, "x"));
        if (plain.Length > 120) return "A file name can be up to 120 characters.";
        if (plain.IndexOfAny(['{', '}']) >= 0) return "In a file name, use {date}, {time} or {view}; other text in { } means nothing.";
        return plain.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ? $"\u201C{name.Trim()}\u201D can't be a file name: leave out \\ / : * ? \" < > |" : null;
    }

    // ---- editing ----

    private static XElement Root(XElement settings)
    {
        var a = settings.Element("Automation");
        if (a is null) settings.Add(a = new XElement("Automation"));
        Number(a, "Task");
        return a;
    }

    private static XElement Task(XElement root, int id) =>
        root.Elements("Task").FirstOrDefault(t => Id(t) == id) ?? throw new KeyNotFoundException("That task has been deleted.");

    private static void Unique(XElement root, string name, XElement? but)
    {
        if (root.Elements("Task").Any(t => t != but && string.Equals((string?)t.Attribute("name"), name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"There's already a task called \u201C{name}\u201D.");
    }

    /// <summary>Adds a task, or changes the one with its id. The request has passed <see cref="Problem"/>.</summary>
    public static int Save(XElement settings, TaskItem t, IReadOnlyList<TaskElement> elements, DataSetLayouts? layouts = null, IReadOnlyList<DataSetDetail>? details = null)
    {
        var root = Root(settings);
        var name = t.Name!.Trim();
        var x = t.Id is { } id ? Task(root, id) : null;
        Unique(root, name, x);
        if (x is null) root.Add(x = new XElement("Task", new XAttribute("id", Next(root, "Task"))));
        x.SetAttributeValue("name", name);
        x.SetAttributeValue("when", t.When);
        var layout = layouts is null || t.LayoutId is null ? null : Layout(t, layouts);
        x.SetAttributeValue("layout", layout?.Id);
        x.SetAttributeValue("layoutName", layout?.Name);

        var (box, before) = Box(x, "Outputs", "Output");
        var now = new List<XElement>();
        foreach (var o in t.Outputs!)
        {
            if (o.Id is not { } oid || !before.Remove(oid, out var e)) e = new XElement("Output", new XAttribute("id", Next(box, "Output")));
            var element = o.Source == "element" ? Find(o, elements) : null;
            e.SetAttributeValue("source", o.Source);
            e.SetAttributeValue("ref", element?.Ref);
            e.SetAttributeValue("caption", element?.Caption);
            e.SetAttributeValue("format", o.Format);
            e.SetAttributeValue("fileName", o.FileName!.Trim());
            e.SetAttributeValue("nest", o.Nest && o.Source == "explore" && o.Format is "xml" or "json" ? "1" : null);
            e.SetAttributeValue("root", o.Shaped ? Given(o.Root) : null);
            e.SetAttributeValue("row", o.Shaped && o.Format == "xml" ? Given(o.Row) : null);
            e.Elements("Level").Remove();
            if (o.Holds) e.Add((o.Levels ?? []).Select(l => new XElement("Level", new XAttribute("detail", l.Id!), new XAttribute("name", details?.FirstOrDefault(d => d.Id == l.Id)?.Name ?? l.Name ?? ""),
                new XAttribute("list", l.List!.Trim()), o.Format == "xml" ? new XAttribute("row", l.Row!.Trim()) : null)));
            now.Add(e);
        }
        box.Elements("Output").Remove();
        box.Add(now);
        x.SetAttributeValue("test", t.When == "always" ? null : Id(now[t.TestIndex!.Value]));

        var byColumns = t.OnlyNew && elements.Count == 0 && t.Keys is { Count: > 0 };
        x.SetAttributeValue("send", byColumns && t.AllRows ? "all" : null);
        x.Element("Keys")?.Remove();
        if (byColumns) x.Add(new XElement("Keys", t.Keys!.Distinct().Select(k => new XElement("Key", new XAttribute("column", k)))));

        var (list, had) = Box(x, "Steps", "Step");
        var steps = new List<XElement>();
        foreach (var s in t.Steps!)
        {
            // A step made into another kind is another step: what was kept for the old one goes with it.
            if (s.Id is not { } sid || !had.Remove(sid, out var e) || (string?)e.Attribute("kind") != s.Kind) e = new XElement("Step", new XAttribute("id", Next(list, "Step")));
            e.SetAttributeValue("kind", s.Kind);
            e.SetAttributeValue("to", s.To!.Trim());
            e.SetAttributeValue("onFail", s.OnFail == "continue" ? "continue" : null);
            Text(e, "Subject", s.Kind == "email" ? s.Subject : null);
            Text(e, "Body", s.Kind == "email" ? s.Body : null);
            steps.Add(e);
        }
        list.Elements("Step").Remove();
        list.Add(steps);
        return Id(x)!.Value;
    }

    private static (XElement Box, Dictionary<int, XElement> Before) Box(XElement task, string name, string kind)
    {
        var box = task.Element(name);
        if (box is null) task.Add(box = new XElement(name));
        Number(box, kind);
        return (box, box.Elements(kind).ToDictionary(o => Id(o)!.Value));
    }

    public static void Delete(XElement settings, int id) => Task(Root(settings), id).Remove();   // nextId stays, so its id isn't used again

    public static void Order(XElement settings, IReadOnlyList<int> ids)
    {
        var root = Root(settings);
        var tasks = root.Elements("Task").ToList();
        if (ids.Count != tasks.Count || !tasks.Select(t => Id(t)!.Value).ToHashSet().SetEquals(ids))
            throw new InvalidOperationException("The tasks have changed since this list was opened. Open it again.");
        tasks.ForEach(t => t.Remove());
        root.Add(ids.Select(id => tasks.First(t => Id(t) == id)));
    }

    /// <summary>A copy of a task, from this view or another. From another view an element is matched by its
    /// caption, and a layout or detail by its name; one that isn't here shows as a problem to put right.</summary>
    public static int Copy(XElement settings, XElement? from, int id, bool sameView, IReadOnlyList<TaskElement> elements, DataSetLayouts? layouts = null, IReadOnlyList<DataSetDetail>? details = null)
    {
        var source = new XElement(from?.Element("Automation") ?? throw new KeyNotFoundException("That task has been deleted."));
        Number(source, "Task");
        var x = new XElement(Task(source, id));
        var root = Root(settings);
        var name = (string?)x.Attribute("name") ?? "Task";
        var names = root.Elements("Task").Select(t => (string?)t.Attribute("name")).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var free = name;
        for (var n = 2; names.Contains(free); n++) free = $"{name} ({n})";
        x.SetAttributeValue("id", Next(root, "Task"));
        x.SetAttributeValue("name", free);
        if (!sameView && (string?)x.Attribute("layoutName") is { } wanted) x.SetAttributeValue("layout", layouts?.Named(wanted)?.Id);
        if (!sameView)
            foreach (var l in x.Element("Outputs")?.Elements("Output").Elements("Level") ?? [])
                l.SetAttributeValue("detail", details?.FirstOrDefault(d => string.Equals(d.Name, (string?)l.Attribute("name"), StringComparison.OrdinalIgnoreCase))?.Id);
        if (!sameView)
            foreach (var o in x.Element("Outputs")?.Elements("Output").Where(o => (string?)o.Attribute("source") == "element") ?? [])
                o.SetAttributeValue("ref", ByCaption((string?)o.Attribute("caption"), elements)?.Ref);
        root.Add(x);
        return Id(x)!.Value;
    }

    /// <summary>
    /// Keeps each task's link to its element when the design is saved. A renamed element keeps its component
    /// name, so the task takes the new caption. One that's gone loses its component name, because a later
    /// element may be given the same one and the task would send that instead.
    /// </summary>
    public static void Relink(XElement? settings, XDocument? before, XDocument after)
    {
        var links = settings?.Element("Automation")?.Descendants("Output").Where(o => (string?)o.Attribute("source") == "element").ToList();
        if (links is not { Count: > 0 }) return;
        var had = Elements(before).Select(e => e.Ref).ToHashSet();
        var has = Elements(after);
        foreach (var o in links)
        {
            var link = (string?)o.Attribute("ref");
            var e = (link is not null && had.Contains(link) ? has.FirstOrDefault(x => x.Ref == link) : null) ?? ByCaption((string?)o.Attribute("caption"), has);
            o.SetAttributeValue("ref", e?.Ref);
            if (e is not null) o.SetAttributeValue("caption", e.Caption);
        }
    }

    // ---- ids ----

    private static int? Number(string? s) => int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;
    private static int? Id(XElement x) => Number((string?)x.Attribute("id"));

    private static int Next(XElement box, string kind)
    {
        var next = Math.Max(Number((string?)box.Attribute("nextId")) ?? 1, box.Elements(kind).Max(Id) + 1 ?? 1);
        box.SetAttributeValue("nextId", next + 1);
        return next;
    }

    /// <summary>Hand-written settings may have an id missing or twice: each gets one of its own.</summary>
    private static void Number(XElement box, string kind)
    {
        var seen = new HashSet<int>();
        foreach (var x in box.Elements(kind).ToList())
            if (Id(x) is not { } id || !seen.Add(id)) { x.SetAttributeValue("id", Next(box, kind)); seen.Add(Id(x)!.Value); }
        if (box.Attribute("nextId") is null) box.SetAttributeValue("nextId", (box.Elements(kind).Max(Id) ?? 0) + 1);
    }

    private static void Text(XElement x, string name, string? value)
    {
        var e = x.Element(name);
        if (string.IsNullOrWhiteSpace(value)) { e?.Remove(); return; }
        if (e is null) x.Add(e = new XElement(name));
        e.Value = value.Replace("\r\n", "\n").Trim();
    }
}
