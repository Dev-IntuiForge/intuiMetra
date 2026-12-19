using System.Xml.Linq;
using Npgsql;

namespace IntuiMetra.Server.Storage;

/// <summary>A Custom View. Owners limit who sees it (M11); no owners means published, visible
/// to all users. An owner key is a user's login name, UG_ + a user group code, or LOC_ + a
/// site code.</summary>
public sealed record CustomViewInfo(string Code, string Name, string? Folder, IReadOnlyList<string> Owners, DateTime ModifiedLocal)
{
    public bool IsPublished => Owners.Count == 0;
}

/// <summary>Someone or somewhere that can own a Custom View. Kind is user, group or location.</summary>
public sealed record OwnerChoice(string Key, string Name, string Kind);

public sealed class CustomViewStore(ServerSettings settings)
{
    public const string GroupPrefix = "UG_";
    public const string LocationPrefix = "LOC_";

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
            "SELECT v.code, v.name, v.folder, " +
            "       COALESCE((SELECT array_agg(o.owner ORDER BY o.owner) FROM metra.custom_view_owner o WHERE o.custom_view_code = v.code), '{}'), " +
            "       v.modified_local " +
            "FROM metra.custom_view v " +
            "WHERE (@p = false OR NOT EXISTS (SELECT 1 FROM metra.custom_view_owner o WHERE o.custom_view_code = v.code)) " +
            "ORDER BY v.folder NULLS FIRST, v.name", c);
        cmd.Parameters.AddWithValue("p", publishedOnly);
        using var r = cmd.ExecuteReader();
        var list = new List<CustomViewInfo>();
        while (r.Read())
            list.Add(new CustomViewInfo(r.GetString(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2),
                r.GetFieldValue<string[]>(3), r.GetDateTime(4)));
        return list;
    }

    public CustomViewInfo? Get(string code) =>
        List(false).FirstOrDefault(v => string.Equals(v.Code, code, StringComparison.OrdinalIgnoreCase));

    /// <summary>The saved dashboard, or null if none has been saved yet.</summary>
    public XDocument? Load(string code)
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand("SELECT dashboard_xml FROM metra.custom_view WHERE code = @c", c);
        cmd.Parameters.AddWithValue("c", code);
        var xml = cmd.ExecuteScalar() as string;
        return string.IsNullOrEmpty(xml) ? null : XDocument.Parse(xml);
    }

    public void Save(string code, XDocument dashboard)
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand(
            "UPDATE metra.custom_view SET dashboard_xml = @x, modified_local = localtimestamp(0) WHERE code = @c", c);
        cmd.Parameters.AddWithValue("c", code);
        cmd.Parameters.AddWithValue("x", dashboard.ToString());
        if (cmd.ExecuteNonQuery() == 0)
            throw new KeyNotFoundException($"Custom View '{code}' does not exist");
    }

    /// <summary>Creates a Custom View. The code is the stable identifier used in URLs (§5.5).</summary>
    public string Create(string name, string? folder, XDocument? dashboard, IReadOnlyList<string>? owners = null)
    {
        var code = MakeCode(name);
        using var c = Open();
        using var tx = c.BeginTransaction();
        using (var cmd = new NpgsqlCommand(
            "INSERT INTO metra.custom_view (code, name, folder, dashboard_xml) VALUES (@c, @n, @f, @x)", c, tx))
        {
            cmd.Parameters.AddWithValue("c", code);
            cmd.Parameters.AddWithValue("n", name);
            cmd.Parameters.AddWithValue("f", (object?)folder ?? DBNull.Value);
            cmd.Parameters.AddWithValue("x", (object?)dashboard?.ToString() ?? DBNull.Value);
            cmd.ExecuteNonQuery();
        }
        WriteOwners(c, tx, code, owners ?? []);
        tx.Commit();
        return code;
    }

    /// <summary>Name, folder and owners. The code never changes, so links keep working.</summary>
    public bool UpdateSettings(string code, string name, string? folder, IReadOnlyList<string> owners)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        using (var cmd = new NpgsqlCommand(
            "UPDATE metra.custom_view SET name = @n, folder = @f, modified_local = localtimestamp(0) WHERE code = @c", c, tx))
        {
            cmd.Parameters.AddWithValue("c", code);
            cmd.Parameters.AddWithValue("n", name);
            cmd.Parameters.AddWithValue("f", (object?)folder ?? DBNull.Value);
            if (cmd.ExecuteNonQuery() == 0) return false;
        }
        WriteOwners(c, tx, code, owners);
        tx.Commit();
        return true;
    }

    private static void WriteOwners(NpgsqlConnection c, NpgsqlTransaction tx, string code, IReadOnlyList<string> owners)
    {
        using (var del = new NpgsqlCommand("DELETE FROM metra.custom_view_owner WHERE custom_view_code = @c", c, tx))
        {
            del.Parameters.AddWithValue("c", code);
            del.ExecuteNonQuery();
        }
        foreach (var owner in owners.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            using var ins = new NpgsqlCommand("INSERT INTO metra.custom_view_owner (custom_view_code, owner) VALUES (@c, @o)", c, tx);
            ins.Parameters.AddWithValue("c", code);
            ins.Parameters.AddWithValue("o", owner);
            ins.ExecuteNonQuery();
        }
    }

    public bool Delete(string code)
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand("DELETE FROM metra.custom_view WHERE code = @c", c);
        cmd.Parameters.AddWithValue("c", code);
        return cmd.ExecuteNonQuery() == 1;
    }

    /// <summary>Active users, groups (UG_) and open locations (LOC_), for the owner list.</summary>
    public IReadOnlyList<OwnerChoice> Owners()
    {
        using var c = Open();
        var list = new List<OwnerChoice>();
        void Read(string sql, string kind, string prefix)
        {
            using var cmd = new NpgsqlCommand(sql, c);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var key = r.GetString(0);
                if (!key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) key = prefix + key;
                list.Add(new OwnerChoice(key, r.IsDBNull(1) ? r.GetString(0) : r.GetString(1), kind));
            }
        }
        Read("SELECT code, name FROM metra.user_group WHERE is_active ORDER BY code", "group", GroupPrefix);
        Read("SELECT site_code, name FROM core.site WHERE close_date IS NULL OR close_date > current_date ORDER BY site_code", "location", LocationPrefix);
        Read("SELECT login_name, display_name FROM metra.app_user WHERE is_active ORDER BY login_name", "user", "");
        return list;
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
