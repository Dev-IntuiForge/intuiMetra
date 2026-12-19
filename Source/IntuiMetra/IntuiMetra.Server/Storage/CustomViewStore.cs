using System.Xml.Linq;
using Npgsql;

namespace IntuiMetra.Server.Storage;

public sealed record CustomViewInfo(string Code, string Name, string? Folder, bool IsPublished, DateTime ModifiedLocal);

/// <summary>
/// Custom Views in metra.custom_view (spike table: code, name, folder, dashboard XML,
/// draft/published). The designer edits the draft; the viewer only ever sees the
/// published copy (§5.4 versioning).
/// </summary>
public sealed class CustomViewStore(ServerSettings settings)
{
    private NpgsqlConnection Open()
    {
        var c = new NpgsqlConnection(settings.MetadataConnection);
        c.Open();
        return c;
    }

    public IReadOnlyList<CustomViewInfo> List(bool publishedOnly)
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand(
            "SELECT code, name, folder, published_xml IS NOT NULL, modified_local " +
            "FROM metra.custom_view WHERE (@p = false OR published_xml IS NOT NULL) ORDER BY folder NULLS FIRST, name", c);
        cmd.Parameters.AddWithValue("p", publishedOnly);
        using var r = cmd.ExecuteReader();
        var list = new List<CustomViewInfo>();
        while (r.Read())
            list.Add(new CustomViewInfo(r.GetString(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.GetBoolean(3), r.GetDateTime(4)));
        return list;
    }

    public XDocument? Load(string code, bool published)
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand(
            $"SELECT {(published ? "published_xml" : "draft_xml")} FROM metra.custom_view WHERE code = @c", c);
        cmd.Parameters.AddWithValue("c", code);
        var xml = cmd.ExecuteScalar() as string;
        return string.IsNullOrEmpty(xml) ? null : XDocument.Parse(xml);
    }

    public void SaveDraft(string code, XDocument dashboard)
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand(
            "UPDATE metra.custom_view SET draft_xml = @x, modified_local = localtimestamp(0) WHERE code = @c", c);
        cmd.Parameters.AddWithValue("c", code);
        cmd.Parameters.AddWithValue("x", dashboard.ToString());
        if (cmd.ExecuteNonQuery() == 0)
            throw new KeyNotFoundException($"Custom View '{code}' does not exist");
    }

    /// <summary>Creates a Custom View. The code is the stable identifier used in URLs (§5.5).</summary>
    public string Create(string name, string? folder, XDocument? dashboard)
    {
        var code = MakeCode(name);
        using var c = Open();
        using var cmd = new NpgsqlCommand(
            "INSERT INTO metra.custom_view (code, name, folder, draft_xml) VALUES (@c, @n, @f, @x)", c);
        cmd.Parameters.AddWithValue("c", code);
        cmd.Parameters.AddWithValue("n", name);
        cmd.Parameters.AddWithValue("f", (object?)folder ?? DBNull.Value);
        cmd.Parameters.AddWithValue("x", (object?)dashboard?.ToString() ?? DBNull.Value);
        cmd.ExecuteNonQuery();
        return code;
    }

    /// <summary>Copies the draft to the published version, which the viewer and automation use.</summary>
    public bool Publish(string code)
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand(
            "UPDATE metra.custom_view SET published_xml = draft_xml, published_local = localtimestamp(0) " +
            "WHERE code = @c AND draft_xml IS NOT NULL", c);
        cmd.Parameters.AddWithValue("c", code);
        return cmd.ExecuteNonQuery() == 1;
    }

    private string MakeCode(string name)
    {
        var baseCode = new string(name.ToUpperInvariant().Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray()).Trim('_');
        if (baseCode.Length == 0) baseCode = "VIEW";
        if (baseCode.Length > 32) baseCode = baseCode[..32];
        var existing = List(false).Select(v => v.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var code = baseCode;
        for (var i = 2; existing.Contains(code); i++) code = $"{baseCode}_{i}";
        return code;
    }
}
