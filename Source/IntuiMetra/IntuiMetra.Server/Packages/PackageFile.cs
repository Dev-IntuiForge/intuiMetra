using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using IntuiMetra.Server.Explore;

namespace IntuiMetra.Server.Packages;

/// <summary>
/// A Custom View package (M34, §5.6) as a file: a zip, extension .impkg, holding manifest.json and
/// one file per item. Views come first, in the order they install (a view before the views that
/// read it); then Custom Views. Spike format (O-M12 is open): no signing.
/// </summary>
public sealed class PackageFile
{
    public const string Format = "intuimetra-package";
    /// <summary>2: Data Sets over a view, with named layouts (M68). 3: with details. A package is written as the lowest that has what it needs.</summary>
    public const int FormatVersion = 3;
    public const string Extension = ".impkg";
    private const long MaxBytes = 20 * 1024 * 1024, MaxEntry = 10 * 1024 * 1024;
    private const int MaxItems = 500;

    public static readonly string[] AuthorKinds = ["intuiforge", "partner", "head_office", "customer"];

    public sealed record Author(string Name, string Kind);

    /// <summary>One item. Kind: view, dashboard or explore. Key: the view's name (ud_… or det_…) or the Custom
    /// View's code (UD_…), the same at every site. File: its content in the zip.</summary>
    public sealed record Item(string Kind, string Key, string Name, string? Folder, string? Description,
        bool ReadOnly, string? RefreshMode, int? RefreshMinutes, string File,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? ShowInDashboards = null);

    public sealed record Manifest(string Format, int FormatVersion, Guid Id, string Name, string Version, Author Author,
        string? Description, DateTime Created, List<Item> Items);

    /// <summary>A Data Set's content file. Settings (its tasks, M60), its view and date column (M68) only when it has them.</summary>
    public sealed record ExploreBody(string? Sql, string? Layout,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Settings = null,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? MainView = null,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? DateColumn = null,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Details = null);

    public required Manifest Info { get; init; }
    public required IReadOnlyDictionary<string, string> Files { get; init; }

    public string Text(Item item) => Files[item.File];

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static byte[] Write(Manifest manifest, IReadOnlyDictionary<string, string> files)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, "manifest.json", JsonSerializer.Serialize(manifest, Json));
            foreach (var (path, text) in files) Add(zip, path, text);
        }
        return ms.ToArray();
    }

    private static void Add(ZipArchive zip, string path, string text)
    {
        var e = zip.CreateEntry(path, CompressionLevel.Optimal);
        using var w = new StreamWriter(e.Open(), new UTF8Encoding(false));
        w.Write(text);
    }

    public static string ExploreText(ExploreContent e) => JsonSerializer.Serialize(new ExploreBody(e.MainView is null ? e.Sql ?? "" : null, e.Layout, e.Settings, e.MainView, e.DateColumn, e.Details), Json);
    /// <summary>A Data Set's hash. Without settings, a view or a date column it's what it was before they existed, so
    /// those installed earlier still count as unchanged.</summary>
    public static string ExploreHash(ExploreContent e) =>
        Hash(e.Sql + "\n\u0000\n" + (e.Layout ?? "") + (e.Settings is null ? "" : "\n\u0000\n" + e.Settings)
            + (e.MainView is null ? "" : "\n\u0000view\n" + e.MainView) + (e.DateColumn is null ? "" : "\n\u0000date\n" + e.DateColumn) + (e.Details is null ? "" : "\n\u0000details\n" + e.Details));
    public static ExploreContent ReadExplore(string text)
    {
        var b = JsonSerializer.Deserialize<ExploreBody>(text, Json) ?? throw new PackageException("A Data Set's file is empty.");
        if (b.MainView is not null && !ExploreContent.IsViewName(b.MainView)) throw new PackageException("A Data Set's view has a name that can't be used.");
        _ = DataSetLayouts.Read(b.Layout);   // throws if it can't be read
        var details = DataSetDetails.ToText(DataSetDetails.Read(b.Details));
        return new(b.MainView is null ? b.Sql?.Trim() ?? "" : null, b.Layout, b.Settings, b.MainView, b.MainView is null ? null : b.DateColumn, details);
    }

    /// <summary>Reads and checks a package. Anything wrong is a PackageException with the reason.</summary>
    public static PackageFile Read(byte[] bytes)
    {
        if (bytes.Length == 0) throw new PackageException("The file is empty.");
        if (bytes.Length > MaxBytes) throw new PackageException("The file is larger than a package can be (20 MB).");
        ZipArchive zip;
        try { zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read); }
        catch (InvalidDataException) { throw new PackageException($"It isn't an IntuiMetra package ({Extension}): not a zip file."); }
        using (zip)
        {
            if (zip.Entries.Count > MaxItems + 1) throw new PackageException("The package has too many files.");
            var files = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var e in zip.Entries)
            {
                if (e.FullName.EndsWith('/')) continue;
                if (e.Length > MaxEntry) throw new PackageException($"{e.FullName} is too large.");
                using var s = e.Open();
                using var limited = new MemoryStream();
                var buffer = new byte[81920];
                int n; long total = 0;
                while ((n = s.Read(buffer, 0, buffer.Length)) > 0)
                {
                    total += n;
                    if (total > MaxEntry) throw new PackageException($"{e.FullName} is too large.");
                    limited.Write(buffer, 0, n);
                }
                files[e.FullName] = Encoding.UTF8.GetString(limited.ToArray());
            }
            if (!files.TryGetValue("manifest.json", out var mtext)) throw new PackageException("It isn't an IntuiMetra package: manifest.json is missing.");
            Manifest? m;
            try { m = JsonSerializer.Deserialize<Manifest>(mtext, Json); }
            catch (JsonException ex) { throw new PackageException($"manifest.json can't be read: {ex.Message}"); }
            if (m is null || m.Format != Format) throw new PackageException("It isn't an IntuiMetra package: the manifest's format is wrong.");
            if (m.FormatVersion > FormatVersion) throw new PackageException($"The package was made by a newer IntuiMetra (format {m.FormatVersion}). Update IntuiMetra first.");
            if (m.Id == Guid.Empty || string.IsNullOrWhiteSpace(m.Name) || m.Name.Length > 100) throw new PackageException("The package has no id or name.");
            if (!ValidVersion(m.Version)) throw new PackageException($"The package version \"{m.Version}\" isn't valid (use e.g. 1.0 or 1.2.3).");
            if (m.Author is null || string.IsNullOrWhiteSpace(m.Author.Name) || !AuthorKinds.Contains(m.Author.Kind))
                throw new PackageException("The package's author is missing or of an unknown kind.");
            if (m.Items is null || m.Items.Count == 0) throw new PackageException("The package has no items.");
            if (m.Items.Count > MaxItems) throw new PackageException("The package has too many items.");
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var i in m.Items)
            {
                var kind = i.Kind is "view" ? "view" : i.Kind is "dashboard" or "explore" ? "custom_view" : null;
                if (kind is null) throw new PackageException($"Unknown kind of item: {i.Kind}.");
                if (!keys.Add(kind + ":" + i.Key)) throw new PackageException($"{i.Key} is in the package twice.");
                if (!files.ContainsKey(i.File ?? "")) throw new PackageException($"The file for {i.Key} is missing.");
                if (string.IsNullOrWhiteSpace(i.Name) || i.Name.Length > 100) throw new PackageException($"{i.Key} has no name.");
            }
            return new PackageFile { Info = m, Files = files };
        }
    }

    public static bool ValidVersion(string? v) => v is not null && Regex.IsMatch(v, @"^\d{1,6}(\.\d{1,6}){0,3}$");

    /// <summary>Compares versions numerically, part by part (1.10 is newer than 1.9).</summary>
    public static int CompareVersions(string a, string b)
    {
        var pa = a.Split('.').Select(int.Parse).ToArray();
        var pb = b.Split('.').Select(int.Parse).ToArray();
        for (var i = 0; i < Math.Max(pa.Length, pb.Length); i++)
        {
            var c = (i < pa.Length ? pa[i] : 0).CompareTo(i < pb.Length ? pb[i] : 0);
            if (c != 0) return c;
        }
        return 0;
    }

    /// <summary>SHA-256 of an item as stored, line endings and outer white space ignored.</summary>
    public static string Hash(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.Replace("\r\n", "\n").Trim()))).ToLowerInvariant();
}

/// <summary>A package that can't be read, exported or installed, with the reason for the person.</summary>
public sealed class PackageException(string message, int status = 400) : Exception(message)
{
    public int Status { get; } = status;
}
