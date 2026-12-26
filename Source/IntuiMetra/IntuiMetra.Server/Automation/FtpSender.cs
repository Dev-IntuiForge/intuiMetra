using System.Net.Sockets;
using System.Security.Authentication;
using FluentFTP;
using FluentFTP.Exceptions;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace IntuiMetra.Server.Automation;

/// <summary>An FTP site with its password, for the server's own use.</summary>
public sealed record FtpTarget(string Protocol, string Host, int? Port, string? Folder, string? UserName, string? Password, string? TrustedKey, bool RenameAfter)
{
    public int PortUsed => Port ?? (Protocol == "sftp" ? 22 : 21);
}

/// <summary>
/// Sends files by SFTP, FTPS or FTP (M63). Each goes up under a temporary name and is then renamed, so nothing
/// picks up half a file, unless the site says its server doesn't allow renaming. With no files it only signs in and
/// opens the folder. Nothing, not even the password, goes to an SFTP server whose key hasn't been approved.
/// </summary>
public static class FtpSender
{
    /// <param name="sent">Called as each file arrives, so trying again doesn't send it twice.</param>
    public static async Task Send(FtpTarget to, IReadOnlyList<string> files, Action<string> sent, TimeSpan wait, CancellationToken stop)
    {
        using var quiet = new Quiet(wait, stop);
        try { await (to.Protocol == "sftp" ? Sftp(to, files, sent, quiet) : Ftp(to, files, sent, quiet)); }
        catch (Exception ex) when (ex is SocketException or IOException or TimeoutException or SshConnectionException or SshOperationTimeoutException or FtpMissingSocketException or FtpException { InnerException: IOException or SocketException or TimeoutException }
                                   or OperationCanceledException && !stop.IsCancellationRequested)
        {
            throw new SendProblem(quiet.GaveUp || ex is TimeoutException or SshOperationTimeoutException ? $"{to.Host} didn't answer on port {to.PortUsed}." : $"The connection to {to.Host} on port {to.PortUsed} failed. {ex.Message}", true);
        }
    }

    private static string Temporary(string name) => name + ".im-part";

    private static SendProblem NoRename(string name, string said) =>
        new($"The server took {name} but wouldn't rename it. If it doesn't allow renaming, untick \u201CUpload under a temporary name first\u201D in the FTP site. It said: {said}");

    /// <summary>The old file has been removed and the new one can't take its name: it stays, so the server has one of them.</summary>
    private static SendProblem HalfDone(string from, string to, string said) =>
        new($"The server has the file as {from[(from.LastIndexOf('/') + 1)..]}, but wouldn't rename it to {to[(to.LastIndexOf('/') + 1)..]}. It said: {said}", true);

    // ---- SFTP ----

    private static async Task Sftp(FtpTarget to, IReadOnlyList<string> files, Action<string> sent, Quiet quiet)
    {
        var password = new PasswordAuthenticationMethod(to.UserName ?? "", to.Password ?? "");
        var asked = new KeyboardInteractiveAuthenticationMethod(to.UserName ?? "");   // the same password, for servers that ask for it this way
        asked.AuthenticationPrompt += (_, e) => { foreach (var p in e.Prompts) p.Response = to.Password ?? ""; };
        using (password) using (asked)
        {
            using var client = new SftpClient(new Renci.SshNet.ConnectionInfo(to.Host, to.PortUsed, to.UserName ?? "", password, asked) { Timeout = quiet.Wait }) { OperationTimeout = quiet.Wait };
            IdentityProblem? refused = null;
            client.HostKeyReceived += (_, e) =>
            {
                var print = "SHA256:" + e.FingerPrintSHA256.TrimEnd('=');
                e.CanTrust = print == to.TrustedKey;
                if (!e.CanTrust) refused = new IdentityProblem(new ServerIdentity("key", print, $"its {e.HostKeyName} key is {print}.", to.TrustedKey is not null), to.Host);
            };
            try
            {
                await client.ConnectAsync(quiet.Token);
                quiet.Alive();
                // Looked at, not opened: a folder that only takes files may not allow being listed.
                if (to.Folder is { } folder)
                    try { if (!(await client.GetAttributesAsync(folder, quiet.Token)).IsDirectory) throw new SendProblem($"{folder} on {to.Host} isn't a folder."); }
                    catch (SftpPathNotFoundException) { throw new SendProblem($"There is no folder {folder} on {to.Host}."); }
                    catch (SftpPermissionDeniedException) { }
                string At(string name) => to.Folder is { } f ? $"{f.TrimEnd('/')}/{name}" : name;
                foreach (var file in files)
                {
                    quiet.Alive();
                    var name = Path.GetFileName(file);
                    var up = to.RenameAfter ? Temporary(name) : name;
                    await using (var data = File.OpenRead(file)) await client.UploadFileAsync(data, At(up), true, new Tick<UploadFileProgressReport>(quiet), quiet.Token);
                    quiet.Alive();
                    if (to.RenameAfter) await Task.Run(() => Rename(client, At(up), At(name)), quiet.Token);
                    sent(name);
                }
            }
            catch (Exception) when (refused is not null) { throw refused; }
            catch (SshAuthenticationException) { throw new SendProblem($"{to.Host} didn't accept the user name and password."); }
            catch (SftpPermissionDeniedException ex) { throw new SendProblem($"{to.Host} doesn't let {to.UserName} write there. It said: {ex.Message}"); }
            catch (Exception ex) when (ex is SftpPathNotFoundException or SftpException || ex.GetType() == typeof(SshException)) { throw new SendProblem($"{to.Host} refused it. It said: {ex.Message}"); }
        }
    }

    private static void Rename(SftpClient client, string from, string to)
    {
        // The POSIX rename replaces a file in one go; a server without it has to have the old one taken away first.
        try { client.RenameFile(from, to, true); return; }
        catch (Exception ex) when (ex is NotSupportedException or SshException and not (SshConnectionException or SshOperationTimeoutException)) { }
        var gone = false;
        try
        {
            // Another name first: if the server won't rename at all, the old file is still there.
            if (client.Exists(from + "2")) client.DeleteFile(from + "2");   // left by a lost connection
            client.RenameFile(from, from + "2");
            from += "2";
            if (client.Exists(to)) client.DeleteFile(to);
            gone = true;
            client.RenameFile(from, to);
        }
        catch (SshException ex) when (ex is not (SshConnectionException or SshOperationTimeoutException))
        {
            if (gone) throw HalfDone(from, to, ex.Message);
            try { client.DeleteFile(from); } catch (SshException) { }
            throw NoRename(to[(to.LastIndexOf('/') + 1)..], ex.Message);
        }
    }

    // ---- FTPS and FTP ----

    private static async Task Ftp(FtpTarget to, IReadOnlyList<string> files, Action<string> sent, Quiet quiet)
    {
        var secure = to.Protocol == "ftps";
        var ms = (int)quiet.Wait.TotalMilliseconds;
        await using var client = new AsyncFtpClient(to.Host, to.UserName ?? "anonymous", to.Password ?? (to.UserName is null ? "anonymous@" : ""), to.PortUsed, new FtpConfig
        {
            // Never "if available": FTPS either is encrypted, files included, or fails.
            EncryptionMode = !secure ? FtpEncryptionMode.None : to.PortUsed == 990 ? FtpEncryptionMode.Implicit : FtpEncryptionMode.Explicit,
            DataConnectionEncryption = secure, ValidateAnyCertificate = false, RetryAttempts = 1,
            ConnectTimeout = ms, ReadTimeout = ms, WriteTimeout = ms, DataConnectionConnectTimeout = ms, DataConnectionReadTimeout = ms, DataConnectionWriteTimeout = ms,
        });
        client.Encoding = System.Text.Encoding.UTF8;   // else a server that doesn't mention Unicode gets ? for every accented letter
        var certificate = new CertificateCheck(to.Host, to.TrustedKey);
        client.ValidateCertificate += (_, e) => e.Accept = certificate.Accept(e.Certificate, e.PolicyErrors);
        try
        {
            await client.Connect(quiet.Token);
            quiet.Alive();
            if (to.Folder is { } folder)
                try { await client.SetWorkingDirectory(folder, quiet.Token); }
                catch (FtpCommandException ex) when (!Busy(ex)) { throw new SendProblem($"{to.Host} can't open the folder {folder}. It said: {ex.Message}"); }
            foreach (var file in files)
            {
                quiet.Alive();
                var name = Path.GetFileName(file);
                var up = to.RenameAfter ? Temporary(name) : name;
                FtpStatus status;
                await using (var data = File.OpenRead(file)) status = await client.UploadStream(data, up, FtpRemoteExists.OverwriteInPlace, false, new Tick<FtpProgress>(quiet), quiet.Token);
                if (status != FtpStatus.Success) throw new SendProblem($"{to.Host} didn't take {name}.", true);
                quiet.Alive();
                if (to.RenameAfter) await Rename(client, up, name, quiet);
                sent(name);
            }
        }
        catch (Exception) when (certificate.Refused is not null) { throw certificate.Refused; }
        catch (FtpAuthenticationException ex) { throw new SendProblem($"{to.Host} didn't accept the user name and password. It said: {ex.Message}"); }
        catch (Exception ex) when (ex is FtpSecurityNotAvailableException or AuthenticationException or FtpInvalidCertificateException) { throw new SendProblem($"{to.Host} can't make a secure (FTPS) connection. {ex.Message}"); }
        catch (Exception ex) when (Command(ex) is { } said) { throw new SendProblem($"{to.Host} refused it. It said: {said.Message}", Busy(said)); }
        // Every file has arrived: nothing that goes wrong now is a failure.
        try { await client.Disconnect(quiet.Token); } catch (Exception ex) when (ex is FtpException or IOException or SocketException or TimeoutException) { }
    }

    private static FtpCommandException? Command(Exception? ex) => ex as FtpCommandException ?? (ex is FtpException ? Command(ex.InnerException) : null);
    private static bool Busy(FtpCommandException ex) => ex.CompletionCode?.StartsWith('4') == true;

    private static async Task Rename(AsyncFtpClient client, string from, string to, Quiet quiet)
    {
        var renamed = false;
        try
        {
            await client.Rename(from, to, quiet.Token);   // most servers replace a file of that name
            renamed = true;
            if (await client.FileExists(from + "2", quiet.Token)) await client.DeleteFile(from + "2", quiet.Token);   // left by an earlier try
        }
        catch (FtpCommandException) { }
        if (renamed) return;
        var gone = false;
        try
        {
            quiet.Alive();
            if (await client.FileExists(from + "2", quiet.Token)) await client.DeleteFile(from + "2", quiet.Token);
            await client.Rename(from, from + "2", quiet.Token);   // as for SFTP
            from += "2";
            if (await client.FileExists(to, quiet.Token)) await client.DeleteFile(to, quiet.Token);
            gone = true;
            await client.Rename(from, to, quiet.Token);
        }
        catch (FtpCommandException ex)
        {
            if (gone) throw HalfDone(from, to, ex.Message);
            try { await client.DeleteFile(from, quiet.Token); } catch (FtpCommandException) { }
            throw NoRename(to, ex.Message);
        }
    }

    private sealed class Tick<T>(Quiet quiet) : IProgress<T> { public void Report(T value) => quiet.Alive(); }
}
