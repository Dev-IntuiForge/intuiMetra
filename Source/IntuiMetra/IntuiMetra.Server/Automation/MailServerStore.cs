using System.Net.Mail;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using IntuiMetra.Server.Storage;
using Microsoft.AspNetCore.DataProtection;
using Npgsql;

namespace IntuiMetra.Server.Automation;

/// <summary>The site's mail server. Security: tls, starttls or none. SignIn: none, password or microsoft (an app
/// registered in the client's Microsoft 365, whose secret is Secret). Never sent to a page as it is.</summary>
public sealed record MailServer(string Host, int? Port, string Security, string SignIn, string? UserName, string? Tenant, string? ClientId, string? Secret,
    string FromAddress, string? FromName, string? TrustedKey, bool SecretLost = false)
{
    public int PortUsed => Port ?? Security switch { "tls" => 465, "starttls" => 587, _ => 25 };
}

/// <summary>Secret: null keeps the saved one. TrustedKey: null keeps the saved one while the server is the same.</summary>
public sealed record MailServerRequest(string? Host, int? Port, string? Security, string? SignIn, string? UserName, string? Tenant, string? ClientId, string? Secret,
    string? FromAddress, string? FromName, string? TrustedKey, string? TestTo);

/// <summary>The one mail server a site sends through (M63), in metra.mail_server.</summary>
public sealed class MailServerStore(ServerSettings settings, IDataProtectionProvider protection)
{
    private readonly IDataProtector _protector = protection.CreateProtector("IntuiMetra.MailServer.v1");

    private NpgsqlConnection Open()
    {
        var c = new NpgsqlConnection(settings.MetadataConnection);
        c.Open();
        return c;
    }

    public MailServer? Get()
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand("SELECT host, port, security, sign_in, user_name, tenant, client_id, secret_enc, from_address, from_name, trusted_key FROM metra.mail_server", c);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        string? Text(int i) => r.IsDBNull(i) ? null : r.GetString(i);
        string? secret = null;
        var lost = false;
        if (Text(7) is { } saved)
            try { secret = _protector.Unprotect(saved); }
            catch (CryptographicException) { lost = true; }
        return new MailServer(r.GetString(0), r.IsDBNull(1) ? null : r.GetInt32(1), r.GetString(2), r.GetString(3), Text(4), Text(5), Text(6), secret, r.GetString(8), Text(9), Text(10), lost);
    }

    /// <summary>The server a request describes, with what it leaves to the saved one. The saved secret and
    /// approval only ever go with the server they were given for.</summary>
    public MailServer Read(MailServerRequest r)
    {
        static string? Tidy(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        var host = Tidy(r.Host);
        if (host is null || Uri.CheckHostName(host) == UriHostNameType.Unknown) throw new InvalidOperationException("Give the mail server's name or address only, such as smtp.example.com.");
        if (r.Port is < 1 or > 65535) throw new InvalidOperationException("A port is 1 to 65535. Leave it blank for the usual one.");
        if (r.Security is not ("tls" or "starttls" or "none")) throw new InvalidOperationException("Choose how the connection is protected.");
        if (r.SignIn is not ("none" or "password" or "microsoft")) throw new InvalidOperationException("Choose how to sign in.");
        if (r.Security == "none" && r.SignIn != "none") throw new InvalidOperationException("Signing in needs a protected connection, or the password could be read on the way.");
        var from = Tidy(r.FromAddress);
        if (from is null || !MailAddress.TryCreate(from, out var m) || m.Address != from) throw new InvalidOperationException("Give the address emails come from.");
        var name = Tidy(r.FromName);
        if (name is { Length: > 100 } || name?.IndexOfAny(['\r', '\n']) >= 0) throw new InvalidOperationException("The sender's name can be up to 100 characters.");
        var user = r.SignIn == "none" ? null : Tidy(r.UserName);
        var (tenant, client) = r.SignIn == "microsoft" ? (Tidy(r.Tenant), Tidy(r.ClientId)) : (null, null);
        if (r.SignIn != "none" && user is null) throw new InvalidOperationException(r.SignIn == "microsoft" ? "Give the mailbox it sends as." : "Give the user name.");
        if (r.SignIn == "microsoft" && (tenant is null || !Regex.IsMatch(tenant, @"^[A-Za-z0-9][A-Za-z0-9.-]*$") || !Guid.TryParse(client, out _)))
            throw new InvalidOperationException("Give the directory (tenant) ID and the application (client) ID, as the app's page in Microsoft Entra shows them.");

        var old = Get();
        var sameServer = old is not null && string.Equals(old.Host, host, StringComparison.OrdinalIgnoreCase) && old.Port == r.Port && old.Security == r.Security;
        var sameUser = sameServer && old!.SignIn == r.SignIn && old.UserName == user && old.Tenant == tenant && old.ClientId == client;
        var secret = r.SignIn == "none" ? null : string.IsNullOrEmpty(r.Secret) ? sameUser ? old!.Secret : null : r.Secret;
        if (r.SignIn != "none" && secret is null) throw new InvalidOperationException(r.SignIn == "microsoft" ? "Enter the app's client secret." : "Enter the password.");
        return new MailServer(host, r.Port, r.Security, r.SignIn, user, tenant, client, secret, from, name, r.TrustedKey is { Length: > 0 } key ? key : sameServer ? old!.TrustedKey : null);
    }

    public void Save(MailServer s, string? user)
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand("""
            INSERT INTO metra.mail_server (id, host, port, security, sign_in, user_name, tenant, client_id, secret_enc, from_address, from_name, trusted_key, modified_by)
            VALUES (1, @h, @p, @s, @i, @u, @t, @c, @x, @f, @n, @k, @by)
            ON CONFLICT (id) DO UPDATE SET host = excluded.host, port = excluded.port, security = excluded.security, sign_in = excluded.sign_in, user_name = excluded.user_name,
                tenant = excluded.tenant, client_id = excluded.client_id, secret_enc = excluded.secret_enc, from_address = excluded.from_address, from_name = excluded.from_name,
                trusted_key = excluded.trusted_key, modified_by = excluded.modified_by, modified_local = localtimestamp(0)
            """, c);
        foreach (var (k, v) in new (string, object?)[] { ("h", s.Host), ("p", s.Port), ("s", s.Security), ("i", s.SignIn), ("u", s.UserName), ("t", s.Tenant), ("c", s.ClientId),
                     ("x", s.Secret is null ? null : _protector.Protect(s.Secret)), ("f", s.FromAddress), ("n", s.FromName), ("k", s.TrustedKey), ("by", user) })
            cmd.Parameters.Add(new NpgsqlParameter(k, k == "p" ? NpgsqlTypes.NpgsqlDbType.Integer : NpgsqlTypes.NpgsqlDbType.Text) { Value = v ?? DBNull.Value });
        cmd.ExecuteNonQuery();
    }

    public void Delete()
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand("DELETE FROM metra.mail_server", c);
        cmd.ExecuteNonQuery();
    }
}
