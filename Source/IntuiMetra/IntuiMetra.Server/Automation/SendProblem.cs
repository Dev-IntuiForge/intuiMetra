using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace IntuiMetra.Server.Automation;

/// <summary>Why something couldn't be sent. Retry: waiting a little may be enough (no connection, a server that's
/// busy); not a wrong password, nor an email that may already have gone.</summary>
public class SendProblem(string message, bool retry = false) : Exception(message)
{
    public bool Retry { get; } = retry;
}

/// <summary>What a server showed to prove which one it is. Changed: another was approved before.</summary>
public sealed record ServerIdentity(string Kind, string Fingerprint, string Detail, bool Changed);

/// <summary>The server isn't known to be the right one, so nothing was sent to it, not even a password.</summary>
public sealed class IdentityProblem(ServerIdentity identity, string host) : SendProblem(identity.Changed
    ? identity.Kind == "key" ? $"{host} no longer shows the key that was approved, so nothing was sent. If its owner has changed it, press Check connection in Options, Where to send, and approve the new one."
        : $"{host} no longer shows the certificate that was approved, so nothing was sent. If its owner has changed it, press Check connection in Options, Where to send, and approve the new one."
    : $"{host} hasn't been approved, so nothing was sent: {identity.Detail} Press Check connection in Options, Where to send.")
{
    public ServerIdentity Identity { get; } = identity;
}

/// <summary>Checks a TLS certificate: one Windows trusts, or exactly the one someone approved.</summary>
public sealed class CertificateCheck(string host, string? approved)
{
    public IdentityProblem? Refused { get; private set; }

    public bool Accept(X509Certificate? certificate, SslPolicyErrors errors)
    {
        if (errors == SslPolicyErrors.None) return true;
        if (certificate is null) return false;
        var print = "SHA256:" + Convert.ToHexString(SHA256.HashData(certificate.GetRawCertData()));
        if (print == approved) return true;
        var why = errors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch) ? "it is for another name"
            : DateTime.TryParse(certificate.GetExpirationDateString(), out var ends) && ends < DateTime.Now ? "it has expired" : "Windows doesn't know who issued it";
        Refused = new IdentityProblem(new ServerIdentity("certificate", print, $"its certificate ({certificate.Subject}, until {certificate.GetExpirationDateString()}) isn't trusted, because {why}.", approved is not null), host);
        return false;
    }
}

/// <summary>Gives up on a server that goes quiet, however long the whole job takes: every sign of life starts
/// the wait again. There is one worker, so a server that never answers would hold up every task.</summary>
public sealed class Quiet : IDisposable
{
    private readonly CancellationTokenSource _source;
    private readonly CancellationToken _stop;
    public TimeSpan Wait { get; }
    public CancellationToken Token => _source.Token;

    public Quiet(TimeSpan wait, CancellationToken stop)
    {
        (Wait, _stop) = (wait, stop);
        _source = CancellationTokenSource.CreateLinkedTokenSource(stop);
        Alive();
    }

    public void Alive(int times = 1) { try { _source.CancelAfter(Wait * times); } catch (ObjectDisposedException) { } }
    /// <summary>It gave up by itself, rather than the server being stopped.</summary>
    public bool GaveUp => _source.IsCancellationRequested && !_stop.IsCancellationRequested;
    public void Dispose() => _source.Dispose();
}
