using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

namespace IntuiMetra.Server.Auth;

/// <summary>
/// The admin port (M41, §7.2, §8.2a), as HermesServer has: IntuiMetra Central and the automation tray app
/// use it, browsers use the main port. It needs a client certificate issued for IntuiMetra
/// Central (checked by Kestrel against the configured CA, not the Windows trust store) and the
/// admin key (<c>X-Admin-Key</c>). The port a request arrives on then decides the licence (Central
/// seats) and the users offered at sign-in (Central users only).
/// </summary>
public sealed class AdminPort
{
    public const string KeyHeader = "X-Admin-Key";
    /// <summary>Client certificates must be issued to this name (CN), so an IntuiForge client
    /// certificate made for something else (a PostgreSQL client, M42) doesn't open the admin port.</summary>
    public const string CertificateName = "IntuiMetra Central";
    private const string ClientAuthOid = "1.3.6.1.5.5.7.3.2";
    public const string DefaultClientCaPath = @"C:\ProgramData\IF\SSL\rootCaIFcrt.pem";
    public const string DefaultSecretsPath = @"C:\ProgramData\IF\IntuiMetra\secrets.dat";

    public int Port { get; }
    /// <summary>The main port, for browsers (Central opens a view in the browser there).</summary>
    public int MainPort { get; }
    public string ClientCaPath { get; }
    private readonly X509Certificate2Collection _cas;
    private readonly byte[] _key;
    private readonly ILogger _log;

    public AdminPort(IConfiguration config, ILogger log)
    {
        _log = log;
        Port = config.GetValue("IntuiMetra:AdminPort", 7056);
        MainPort = config.GetValue("IntuiMetra:Port", 7055);
        ClientCaPath = Environment.ExpandEnvironmentVariables(config["IntuiMetra:ClientCa"] ?? DefaultClientCaPath);
        if (!File.Exists(ClientCaPath)) throw new FileNotFoundException("The CA for IntuiMetra Central's client certificates was not found (IntuiMetra:ClientCa)", ClientCaPath);
        _cas = [];
        _cas.ImportFromPemFile(ClientCaPath);
        var secrets = Environment.ExpandEnvironmentVariables(config["IntuiMetra:SecretsPath"] ?? DefaultSecretsPath);
        _key = Encoding.UTF8.GetBytes(LoadOrCreateKey(secrets));
    }

    /// <summary>Kestrel's check of a client certificate on the admin port: issued (directly or
    /// through an intermediate) by the configured CA, for client authentication, to IntuiMetra Central.</summary>
    public bool Validate(X509Certificate2 cert)
    {
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.AddRange(_cas);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.ApplicationPolicy.Add(new Oid(ClientAuthOid));
        var ok = chain.Build(cert);
        var named = string.Equals(cert.GetNameInfo(X509NameType.SimpleName, false), CertificateName, StringComparison.OrdinalIgnoreCase);
        if (!ok || !named)
            _log.LogWarning("Admin port: client certificate refused ({Subject}, issuer {Issuer}): {Why}", cert.Subject, cert.Issuer,
                !ok ? string.Join("; ", chain.ChainStatus.Select(s => s.StatusInformation.Trim())) : $"not issued to {CertificateName}");
        return ok && named;
    }

    /// <summary>The request came in on the admin port (Kestrel has already required and checked
    /// the certificate there; checked again in case a listener is ever misconfigured).</summary>
    public bool Is(HttpContext http) => http.Connection.LocalPort == Port && http.Connection.ClientCertificate is not null;

    public bool KeyMatches(HttpContext http)
    {
        var given = Encoding.UTF8.GetBytes(http.Request.Headers[KeyHeader].ToString());
        return given.Length > 0 && CryptographicOperations.FixedTimeEquals(given, _key);
    }

    /// <summary>The key for Central and the runner on this PC (<c>/api/admin/localkey</c>, loopback only).</summary>
    public string Key => Encoding.UTF8.GetString(_key);

    public static bool IsLoopback(HttpContext http)
    {
        var ip = http.Connection.RemoteIpAddress;
        if (ip is null) return false;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        var local = http.Connection.LocalIpAddress;
        if (local is { IsIPv4MappedToIPv6: true }) local = local.MapToIPv4();
        return IPAddress.IsLoopback(ip) || ip.Equals(local);
    }

    /// <summary>
    /// The admin key, kept as HermesServer keeps its own: DPAPI for the machine, made when missing
    /// (Central and the runner then fetch it again; nothing else depends on it).
    /// </summary>
    private string LoadOrCreateKey(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var plain = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.LocalMachine);
                var key = JsonDocument.Parse(plain).RootElement.GetProperty("adminKey").GetString();
                if (!string.IsNullOrWhiteSpace(key)) return key;
            }
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or KeyNotFoundException or IOException)
        {
            _log.LogWarning("Admin key unreadable ({Error}); making a new one", ex.Message);
        }
        var made = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(new { adminKey = made }), null, DataProtectionScope.LocalMachine));
        _log.LogInformation("Admin key made: {Path}", path);
        return made;
    }
}
