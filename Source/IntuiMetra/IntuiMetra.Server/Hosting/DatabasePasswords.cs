using System.Security.Cryptography;
using System.Text.Json;
using Npgsql;

namespace IntuiMetra.Server.Hosting;

/// <summary>
/// The passwords of the server's database logins, for running as a Windows service: a service has no
/// pgpass.conf, which is in a user's profile. Kept in their own file, encrypted for this PC and closed to
/// other users. Until M47's fixed passwords are built, <c>IntuiMetra.Server.exe --save-database-passwords</c>
/// copies them there from the pgpass.conf of whoever runs it (after any other settings: .NET would take
/// the one after it as its value). Without the file, or in a connection that
/// has its own password, nothing changes.
/// </summary>
public static class DatabasePasswords
{
    public const string SaveCommand = "--save-database-passwords";
    public const string DefaultPath = LocalFiles.Folder + @"\database.dat";

    private static string FileFor(IConfiguration config) => Environment.ExpandEnvironmentVariables(config["IntuiMetra:DatabasePasswords"] ?? DefaultPath);
    private static string Key(NpgsqlConnectionStringBuilder c) => $"{c.Host}:{c.Port}:{c.Username}".ToLowerInvariant();

    public static ServerSettings Apply(ServerSettings settings, IConfiguration config, ILogger log)
    {
        var path = FileFor(config);
        if (!File.Exists(path)) return settings;
        Dictionary<string, string> saved;
        try { saved = JsonSerializer.Deserialize<Dictionary<string, string>>(ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.LocalMachine))!; }
        catch (UnauthorizedAccessException) { return settings; }   // someone else's run on a PC that has the service: their pgpass.conf
        catch (Exception ex) when (ex is CryptographicException or JsonException or IOException)
        {
            log.LogError("The saved database passwords can't be read ({Reason}). Save them again: IntuiMetra.Server.exe {Command}", ex.Message, SaveCommand);
            return settings;
        }
        string With(string connection)
        {
            var c = new NpgsqlConnectionStringBuilder(connection);
            if (string.IsNullOrEmpty(c.Password) && saved.TryGetValue(Key(c), out var password)) c.Password = password;
            return c.ConnectionString;
        }
        return new(With(settings.MetadataConnection), With(settings.ReportingConnection), With(settings.AuthoringConnection));
    }

    /// <summary>Checks each login with its password, then saves them. Returns the exit code; never shows a password.</summary>
    public static int Save(ServerSettings settings, IConfiguration config)
    {
        var pgpass = Environment.GetEnvironmentVariable("PGPASSFILE") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "postgresql", "pgpass.conf");
        var found = new Dictionary<string, string>();
        foreach (var connection in new[] { settings.MetadataConnection, settings.ReportingConnection, settings.AuthoringConnection })
        {
            var c = new NpgsqlConnectionStringBuilder(connection);
            if (string.IsNullOrEmpty(c.Password)) c.Password = File.Exists(pgpass) ? Find(File.ReadLines(pgpass), c) : null;
            if (string.IsNullOrEmpty(c.Password)) { Console.Error.WriteLine($"{c.Username}: no password for it in {pgpass}. Nothing saved."); return 1; }
            try { using var db = new NpgsqlConnection(c.ConnectionString); db.Open(); }
            catch (Exception ex) { Console.Error.WriteLine($"{c.Username}: can't sign in to {c.Host}:{c.Port} ({ex.Message}). Nothing saved."); return 1; }
            found[Key(c)] = c.Password;
        }
        var path = FileFor(config);
        LocalFiles.WritePrivate(path, ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(found), null, DataProtectionScope.LocalMachine));
        Console.WriteLine($"Saved the passwords of {found.Count} database logins in {path}, encrypted for this PC.");
        return 0;
    }

    // host:port:database:user:password, where * is anything and \ escapes : and \.
    private static string? Find(IEnumerable<string> lines, NpgsqlConnectionStringBuilder c)
    {
        foreach (var line in lines)
        {
            if (line.StartsWith('#')) continue;
            List<string> parts = [""];
            for (var i = 0; i < line.Length; i++)
                if (line[i] == '\\' && i + 1 < line.Length) parts[^1] += line[++i];
                else if (line[i] == ':' && parts.Count < 5) parts.Add("");
                else parts[^1] += line[i];
            string[] wanted = [c.Host!, c.Port.ToString(), c.Database!, c.Username!];
            if (parts.Count == 5 && wanted.Select((w, i) => parts[i] == "*" || string.Equals(parts[i], w, StringComparison.OrdinalIgnoreCase)).All(ok => ok)) return parts[4];
        }
        return null;
    }
}
