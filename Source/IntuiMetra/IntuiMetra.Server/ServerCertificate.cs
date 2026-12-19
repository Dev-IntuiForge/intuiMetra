using System.Security.Cryptography.X509Certificates;

namespace IntuiMetra.Server;

/// <summary>
/// The IntuiForge server certificate (§7.1): the same server.crt / server.key that
/// IFSSLCertificate.exe writes for HermesServer, signed by the IntuiForge Internal Root CA.
/// </summary>
public static class ServerCertificate
{
    public const string DefaultCertPath = @"C:\ProgramData\IF\SSL\server.crt";
    public const string DefaultKeyPath  = @"C:\ProgramData\IF\SSL\server.key";

    public static X509Certificate2 Load(string certPath, string keyPath)
    {
        if (!File.Exists(certPath)) throw new FileNotFoundException("IntuiForge certificate not found", certPath);
        if (!File.Exists(keyPath))  throw new FileNotFoundException("IntuiForge certificate key not found", keyPath);

        using var pem = X509Certificate2.CreateFromPemFile(certPath, keyPath);
        // Schannel needs the key bound through the Windows crypto provider: round-trip via
        // PKCS12. MachineKeySet so it also works under a service account with no profile.
        return OperatingSystem.IsWindows()
            ? new X509Certificate2(pem.Export(X509ContentType.Pkcs12), (string?)null,
                X509KeyStorageFlags.MachineKeySet | X509KeyStorageFlags.Exportable)
            : new X509Certificate2(pem);
    }
}
