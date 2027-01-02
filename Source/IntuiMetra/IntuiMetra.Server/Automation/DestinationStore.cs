using System.Net.Mail;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using IntuiMetra.Server.Storage;
using Microsoft.AspNetCore.DataProtection;
using Npgsql;

namespace IntuiMetra.Server.Automation;

public sealed record EmailList(string Name, string[] To, string[] Cc, string[] Bcc);
/// <summary>PasswordLost: saved, but this server can't read it (another PC's or account's keys), so it must be entered again.</summary>
public sealed record FtpSite(string Name, string Protocol, string Host, int? Port, string? Folder, string? UserName, bool HasPassword, bool PasswordLost,
    string? TrustedKey, bool RenameAfter);
public sealed record OutputFolder(string Name, string Path);

/// <summary>A list, site or folder to save. Was: its name before, or null for a new one. Password: null
/// keeps the saved one, empty removes it. TrustedKey: the server's key or certificate as just approved; null keeps
/// what was approved while the server is the same (M63).</summary>
public sealed record DestinationRequest(string? Was, string? Name, string? To, string? Cc, string? Bcc,
    string? Protocol, string? Host, int? Port, string? Folder, string? UserName, string? Password, string? Path, string? TrustedKey = null, bool? RenameAfter = null);

/// <summary>
/// The site's named email lists, FTP sites and folders (M60). A Custom View's tasks hold only the name, so a
/// definition can go to another site and no password is ever in one.
/// </summary>
public sealed class DestinationStore(ServerSettings settings, CustomViewStore views, IDataProtectionProvider protection)
{
    private readonly IDataProtector _protector = protection.CreateProtector("IntuiMetra.FtpSite.v1");

    private NpgsqlConnection Open()
    {
        var c = new NpgsqlConnection(settings.MetadataConnection);
        c.Open();
        return c;
    }

    private static string Table(string kind) => kind switch
    {
        "email" => "metra.email_list", "ftp" => "metra.ftp_site", "folder" => "metra.output_folder",
        _ => throw new KeyNotFoundException("There are email lists, FTP sites and folders."),
    };

    /// <summary>The whole sentence for each kind: other languages change more than its name.</summary>
    private static string For(string kind, string email, string ftp, string folder) => kind switch { "email" => email, "ftp" => ftp, _ => folder };

    private static List<T> Read<T>(NpgsqlConnection c, string sql, Func<NpgsqlDataReader, T> row)
    {
        using var cmd = new NpgsqlCommand(sql, c);
        using var r = cmd.ExecuteReader();
        var list = new List<T>();
        while (r.Read()) list.Add(row(r));
        return list;
    }

    public List<EmailList> EmailLists()
    {
        using var c = Open();
        return Read(c, "SELECT name, to_addresses, cc_addresses, bcc_addresses FROM metra.email_list ORDER BY lower(name)",
            r => new EmailList(r.GetString(0), r.GetFieldValue<string[]>(1), r.GetFieldValue<string[]>(2), r.GetFieldValue<string[]>(3)));
    }

    public List<FtpSite> FtpSites()
    {
        using var c = Open();
        return Read(c, "SELECT name, protocol, host, port, folder, user_name, password_enc, trusted_key, rename_after FROM metra.ftp_site ORDER BY lower(name)", r =>
        {
            var password = r.IsDBNull(6) ? null : r.GetString(6);
            return new FtpSite(r.GetString(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetInt32(3), r.IsDBNull(4) ? null : r.GetString(4),
                r.IsDBNull(5) ? null : r.GetString(5), password is not null, password is not null && !Readable(password), r.IsDBNull(7) ? null : r.GetString(7), r.GetBoolean(8));
        });
    }

    /// <summary>An FTP site with its password, for the server to use (M63). Lost: the password can't be read here.</summary>
    public (FtpTarget Site, bool Lost)? Target(string name)
    {
        if (FtpSites().Find(f => Same(f.Name, name)) is not { } f) return null;
        return (new FtpTarget(f.Protocol, f.Host, f.Port, f.Folder, f.UserName, f.HasPassword && !f.PasswordLost ? Password(f.Name) : null, f.TrustedKey, f.RenameAfter), f.PasswordLost);
    }

    /// <summary>The site a form describes, to check it before it's saved. The saved password goes only to the
    /// server it was saved for.</summary>
    public FtpTarget Target(DestinationRequest r)
    {
        var old = r.Was is null ? null : FtpSites().Find(f => Same(f.Name, r.Was));
        var (host, user) = Server(r, old);
        var password = r.Password ?? (old is { HasPassword: true, PasswordLost: false } ? Password(old.Name) : null);
        return new FtpTarget(r.Protocol!, host, r.Port, Tidy(r.Folder), user, string.IsNullOrEmpty(password) ? null : password, Trusted(r, old, host), r.RenameAfter ?? true);
    }

    private string? Password(string name)
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand("SELECT password_enc FROM metra.ftp_site WHERE lower(name) = lower(@n)", c);
        cmd.Parameters.AddWithValue("n", name);
        return cmd.ExecuteScalar() is string s ? _protector.Unprotect(s) : null;
    }

    private static string? Tidy(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static bool SameServer(FtpSite old, DestinationRequest r, string host) => Same(old.Host, host) && old.Protocol == r.Protocol && old.Port == r.Port;
    private static string? Trusted(DestinationRequest r, FtpSite? old, string host) => Tidy(r.TrustedKey) ?? (old is not null && SameServer(old, r, host) ? old.TrustedKey : null);

    /// <summary>Checks the server part of a form.</summary>
    private static (string Host, string? User) Server(DestinationRequest r, FtpSite? old)
    {
        var host = r.Host?.Trim();
        if (r.Protocol is not ("sftp" or "ftps" or "ftp")) throw new InvalidOperationException("Choose SFTP, FTPS or FTP.");
        if (string.IsNullOrEmpty(host) || Uri.CheckHostName(host) == UriHostNameType.Unknown)
            throw new InvalidOperationException("Give the server's name or address only, such as ftp.example.com: the folder and port have their own boxes.");
        if (r.Port is < 1 or > 65535) throw new InvalidOperationException("A port is 1 to 65535. Leave it blank for the usual one.");
        var user = Tidy(r.UserName);
        if (r.Protocol == "sftp" && user is null) throw new InvalidOperationException("SFTP needs a user name.");
        // A saved password only ever goes to the server it was saved for.
        if (r.Password is null && old is { HasPassword: true } && (!SameServer(old, r, host) || old.UserName != user))
            throw new InvalidOperationException("Enter the password again: the server or user name has changed.");
        return (host, user);
    }

    public List<OutputFolder> Folders()
    {
        using var c = Open();
        return Read(c, "SELECT name, path FROM metra.output_folder ORDER BY lower(name)", r => new OutputFolder(r.GetString(0), r.GetString(1)));
    }

    /// <summary>Whether the site has a list, FTP site or folder of that name (case ignored).</summary>
    public Func<string, string, bool> Known()
    {
        using var c = Open();
        var all = Read(c, "SELECT 'email', lower(name) FROM metra.email_list UNION ALL SELECT 'ftp', lower(name) FROM metra.ftp_site UNION ALL SELECT 'folder', lower(name) FROM metra.output_folder",
            r => (r.GetString(0), r.GetString(1))).ToHashSet();
        return (kind, name) => all.Contains((kind, name.Trim().ToLowerInvariant()));
    }

    private bool Readable(string text)
    {
        try { _protector.Unprotect(text); return true; }
        catch (CryptographicException) { return false; }
    }

    // ---- where they're used ----

    /// <summary>Every view with tasks, and its tasks.</summary>
    public List<(CustomViewInfo View, List<TaskItem> Tasks)> InUse() =>
        views.WithSettings().Select(v => (v.View, TaskList.Read(v.Settings))).Where(v => v.Item2.Count > 0).ToList();

    public static List<string> UsedBy(IEnumerable<(CustomViewInfo View, List<TaskItem> Tasks)> use, string kind, string name) =>
        use.Where(v => v.Tasks.SelectMany(t => t.Steps ?? []).Any(s => s.Kind == kind && string.Equals(s.To, name, StringComparison.OrdinalIgnoreCase))).Select(v => v.View.Name).ToList();

    // ---- saving ----

    public void Save(string kind, DestinationRequest r, string? user)
    {
        var table = Table(kind);
        var name = r.Name?.Trim();
        if (string.IsNullOrEmpty(name)) throw new InvalidOperationException(For(kind, "Give the email list a name.", "Give the FTP site a name.", "Give the folder a name."));
        if (name.Length > 60) throw new InvalidOperationException("A name can be up to 60 characters.");
        if (r.Was is { } was && !string.Equals(was, name, StringComparison.OrdinalIgnoreCase)) Unused(kind, was, (n, by) => $"\u201C{n}\u201D can't be renamed: it's used by the tasks of {by}.");

        // Null values here mean the database's NULL.
        var values = new Dictionary<string, object?> { ["name"] = name, ["modified_by"] = user };
        switch (kind)
        {
            case "email":
                var to = Addresses(r.To); var cc = Addresses(r.Cc); var bcc = Addresses(r.Bcc);
                if (to.Length + cc.Length + bcc.Length == 0) throw new InvalidOperationException("Add at least one email address.");
                values["to_addresses"] = to; values["cc_addresses"] = cc; values["bcc_addresses"] = bcc;
                break;
            case "folder":
                values["path"] = FullPath(r.Path);
                break;
            default:
                var old = r.Was is null ? null : FtpSites().Find(f => Same(f.Name, r.Was));
                var (host, userName) = Server(r, old);
                values["protocol"] = r.Protocol; values["host"] = host; values["port"] = r.Port; values["folder"] = Tidy(r.Folder); values["user_name"] = userName;
                values["trusted_key"] = Trusted(r, old, host); values["rename_after"] = r.RenameAfter ?? old?.RenameAfter ?? true;
                if (r.Password is { } p) values["password_enc"] = p.Length == 0 ? null : _protector.Protect(p);
                break;
        }

        using var c = Open();
        var set = values.Keys.ToList();
        using var cmd = new NpgsqlCommand(r.Was is null
            ? $"INSERT INTO {table} ({string.Join(", ", set)}) VALUES ({string.Join(", ", set.Select(k => "@" + k))})"
            : $"UPDATE {table} SET {string.Join(", ", set.Select(k => $"{k} = @{k}"))}, modified_local = localtimestamp(0) WHERE lower(name) = lower(@was)", c);
        foreach (var (k, v) in values) cmd.Parameters.AddWithValue(k, v ?? DBNull.Value);
        if (r.Was is not null) cmd.Parameters.AddWithValue("was", r.Was);
        try { if (cmd.ExecuteNonQuery() == 0) throw new KeyNotFoundException(For(kind, "That email list has been deleted.", "That FTP site has been deleted.", "That folder has been deleted.")); }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        { throw new InvalidOperationException(For(kind, $"There's already an email list called \u201C{name}\u201D.", $"There's already an FTP site called \u201C{name}\u201D.", $"There's already a folder called \u201C{name}\u201D.")); }
    }

    public void Delete(string kind, string name)
    {
        var table = Table(kind);
        Unused(kind, name, (n, by) => $"\u201C{n}\u201D can't be deleted: it's used by the tasks of {by}.");
        using var c = Open();
        using var cmd = new NpgsqlCommand($"DELETE FROM {table} WHERE lower(name) = lower(@n)", c);
        cmd.Parameters.AddWithValue("n", name);
        if (cmd.ExecuteNonQuery() == 0) throw new KeyNotFoundException(For(kind, "That email list has already been deleted.", "That FTP site has already been deleted.", "That folder has already been deleted."));
    }

    /// <summary>Tasks refer to it by name, so while any does it keeps its name.</summary>
    private void Unused(string kind, string name, Func<string, string, string> why)
    {
        var by = UsedBy(InUse(), kind, name);
        if (by.Count > 0) throw new InvalidOperationException(why(name, string.Join(", ", by)));
    }

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    internal static string[] Addresses(string? text) =>
        Regex.Split(text ?? "", @"[;,\r\n]+").Select(a => a.Trim()).Where(a => a.Length > 0).Select(a =>
            MailAddress.TryCreate(a, out var m) && m.Address == a && m.Host.Contains('.') ? a
                : throw new InvalidOperationException($"\u201C{a}\u201D isn't an email address. Separate addresses with a semicolon or a new line."))
        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    private static string FullPath(string? path)
    {
        var p = path?.Trim().TrimEnd('\\');
        var share = p is not null && Regex.IsMatch(p, @"^\\\\[^\\/:*?""<>|]+\\[^\\/:*?""<>|]+(\\[^\\/:*?""<>|]+)*$");
        var local = p is not null && Regex.IsMatch(p, @"^[A-Za-z]:\\[^\\/:*?""<>|]+(\\[^\\/:*?""<>|]+)*$");
        if (!share && !local || p!.Split('\\').Any(x => x is ".." or "."))
            throw new InvalidOperationException(@"Give the full path: \\server\share\folder, or a folder on the server PC's own disk such as D:\Reports.");
        return p;
    }
}
