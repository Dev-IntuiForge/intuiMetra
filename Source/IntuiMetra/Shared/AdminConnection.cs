using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography.X509Certificates;

namespace IntuiMetra.Shared;

/// <summary>
/// How IntuiMetra Central and the automation tray app reach IntuiMetra Server's admin port (M41, §7.2):
/// with the client certificate issued for IntuiMetra Central and the admin key. Shared by both apps
/// (linked into each project).
/// <list type="bullet">
/// <item><b>Certificate:</b> from the Windows user's personal store (then the PC's), named
/// <c>IntuiMetra Central</c>, for client authentication, with its private key. The installer
/// issues it; WebView2 can only use one from the Windows store.</item>
/// <item><b>Admin key:</b> from <c>%ProgramData%\IF\IntuiMetra\admin.key</c> where the installer put
/// it (PCs other than the server), otherwise from the server itself (<c>/api/admin/localkey</c>,
/// which answers only on the server's own PC).</item>
/// </list>
/// </summary>
public sealed class AdminConnection
{
    public const string KeyHeader = "X-Admin-Key";
    public const string CertificateName = "IntuiMetra Central";
    public const int DefaultAdminPort = 7056;
    private const string ClientAuthOid = "1.3.6.1.5.5.7.3.2";
    public static readonly string KeyFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "IF", "IntuiMetra", "admin.key");

    public Uri Server { get; }
    public X509Certificate2? Certificate { get; }
    private readonly SemaphoreSlim _keyLock = new(1, 1);
    private string? _key;
    private bool _keyFromServer;

    public AdminConnection(Uri server)
    {
        Server = server;
        Certificate = FindCertificate();
    }

    /// <summary>Why the admin port can't be reached from here, or null.</summary>
    public string? Problem => Certificate is null
        ? $"No IntuiMetra Central client certificate is installed for this Windows user (issued to \"{CertificateName}\", for client authentication). The IntuiMetra installer issues it."
        : null;

    /// <summary>The newest valid IntuiMetra Central certificate with its private key.</summary>
    public static X509Certificate2? FindCertificate()
    {
        foreach (var location in new[] { StoreLocation.CurrentUser, StoreLocation.LocalMachine })
        {
            using var store = new X509Store(StoreName.My, location);
            try { store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly); } catch { continue; }
            var now = DateTime.Now;
            var found = store.Certificates
                .Where(c => c.HasPrivateKey && c.NotBefore <= now && c.NotAfter > now
                    && string.Equals(c.GetNameInfo(X509NameType.SimpleName, false), CertificateName, StringComparison.OrdinalIgnoreCase)
                    && c.Extensions.OfType<X509EnhancedKeyUsageExtension>().Any(e => e.EnhancedKeyUsages.Cast<System.Security.Cryptography.Oid>().Any(o => o.Value == ClientAuthOid)))
                .OrderByDescending(c => c.NotAfter)
                .FirstOrDefault();
            if (found is not null) return found;
        }
        return null;
    }

    /// <summary>An HttpClient for the admin port: the certificate on every connection, the key on every request.</summary>
    public HttpClient CreateClient(TimeSpan? timeout = null) =>
        new(new KeyHandler(this) { InnerHandler = CreateHandler() }) { BaseAddress = Server, Timeout = timeout ?? TimeSpan.FromSeconds(100) };

    private HttpClientHandler CreateHandler()
    {
        var h = new HttpClientHandler { ClientCertificateOptions = ClientCertificateOption.Manual };
        if (Certificate is not null) h.ClientCertificates.Add(Certificate);
        return h;
    }

    /// <summary>The admin key: the installer's file, otherwise asked of the server on this PC.</summary>
    public async Task<string> GetKeyAsync(CancellationToken ct = default)
    {
        if (_key is not null) return _key;
        await _keyLock.WaitAsync(ct);
        try
        {
            if (_key is not null) return _key;
            if (File.Exists(KeyFile) && (await File.ReadAllTextAsync(KeyFile, ct)).Trim() is { Length: > 0 } fromFile)
                return _key = fromFile;
            if (Problem is { } problem) throw new InvalidOperationException(problem);
            using var http = new HttpClient(CreateHandler()) { BaseAddress = Server, Timeout = TimeSpan.FromSeconds(30) };
            var r = await http.GetAsync("api/admin/localkey", ct);
            if (r.StatusCode == HttpStatusCode.Forbidden)
                throw new InvalidOperationException($"IntuiMetra Server is on another PC: the admin key must be installed here ({KeyFile}).");
            if (r.StatusCode == HttpStatusCode.NotFound)
                throw new InvalidOperationException($"{Server} is IntuiMetra Server's browser port. IntuiMetra Central and the automation tray app use its admin port (normally {DefaultAdminPort}).");
            r.EnsureSuccessStatusCode();
            _keyFromServer = true;
            return _key = (await r.Content.ReadFromJsonAsync<LocalKey>(ct))?.AdminKey ?? throw new InvalidOperationException("The server gave no admin key.");
        }
        finally { _keyLock.Release(); }
    }

    /// <summary>A key fetched from the server may have changed (the server makes a new one if its
    /// copy is lost): forget it and fetch again once.</summary>
    private bool ForgetKey()
    {
        if (!_keyFromServer) return false;
        _key = null;
        _keyFromServer = false;
        return true;
    }

    private sealed record LocalKey(string AdminKey);

    private sealed class KeyHandler(AdminConnection conn) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (conn.Problem is { } problem) throw new InvalidOperationException(problem);
            request.Headers.Remove(KeyHeader);
            request.Headers.Add(KeyHeader, await conn.GetKeyAsync(ct));
            var r = await base.SendAsync(request, ct);
            if (r.StatusCode != HttpStatusCode.Unauthorized || !conn.ForgetKey()) return r;
            // Once more with a fresh key (the bodies sent here are JSON or bytes, which can be sent again).
            r.Dispose();
            var again = new HttpRequestMessage(request.Method, request.RequestUri) { Content = request.Content, Version = request.Version };
            foreach (var h in request.Headers.Where(h => h.Key != KeyHeader)) again.Headers.TryAddWithoutValidation(h.Key, h.Value);
            again.Headers.Add(KeyHeader, await conn.GetKeyAsync(ct));
            return await base.SendAsync(again, ct);
        }
    }
}
