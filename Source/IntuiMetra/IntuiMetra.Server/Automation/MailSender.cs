using System.Net.Sockets;
using System.Text.Json;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace IntuiMetra.Server.Automation;

/// <summary>Sends one email through the site's mail server (M63). Either every address is accepted or nothing is
/// sent. If the connection is lost once the message is on its way it may have arrived, so it isn't tried again by itself.</summary>
public static class MailSender
{
    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };

    public static async Task Send(MailServer server, EmailList list, string subject, string body, IReadOnlyList<string> files, string messageId, string signInUrl, TimeSpan wait, CancellationToken stop)
    {
        using var message = new MimeMessage();
        message.From.Add(new MailboxAddress(server.FromName ?? "IntuiMetra", server.FromAddress));
        message.To.AddRange(list.To.Select(a => new MailboxAddress(null, a)));
        message.Cc.AddRange(list.Cc.Select(a => new MailboxAddress(null, a)));
        message.Bcc.AddRange(list.Bcc.Select(a => new MailboxAddress(null, a)));   // in the envelope only: never written into the message
        message.Subject = subject;
        message.MessageId = $"{messageId}@{server.FromAddress.Split('@')[1]}";
        var parts = new BodyBuilder { TextBody = body };
        foreach (var file in files)
        {
            var part = (MimePart)await parts.Attachments.AddAsync(file, new ContentType("application", "octet-stream"), stop);
            part.ContentType.MediaType = MimeTypes.GetMimeType(file).Split('/')[0];
            part.ContentType.MediaSubtype = MimeTypes.GetMimeType(file).Split('/')[1];
            part.ContentTransferEncoding = ContentEncoding.Base64;   // a text file sent as text could have its line endings changed
        }
        message.Body = parts.ToMessageBody();

        using var quiet = new Quiet(wait, stop);
        using var client = new SmtpClient { CheckCertificateRevocation = false };
        var certificate = new CertificateCheck(server.Host, server.TrustedKey);
        client.ServerCertificateValidationCallback = (_, cert, _, errors) => certificate.Accept(cert, errors);
        var progress = new Progress(quiet);
        try
        {
            await client.ConnectAsync(server.Host, server.PortUsed, server.Security switch { "tls" => SecureSocketOptions.SslOnConnect, "starttls" => SecureSocketOptions.StartTls, _ => SecureSocketOptions.None }, quiet.Token);
            quiet.Alive();
            if (server.SignIn == "password") await client.AuthenticateAsync(server.UserName!, server.Secret!, quiet.Token);
            else if (server.SignIn == "microsoft") await client.AuthenticateAsync(new SaslMechanismOAuth2(server.UserName!, await Token(server, signInUrl, quiet.Token)), quiet.Token);
            quiet.Alive();
            await client.SendAsync(message, quiet.Token, progress);
        }
        catch (Exception) when (certificate.Refused is not null) { throw certificate.Refused; }
        catch (SmtpCommandException ex)
        {
            var busy = (int)ex.StatusCode is >= 400 and < 500;
            var said = Said(ex.Message);
            // A server that says how big a message may be refuses it before it's sent.
            if ((int)ex.StatusCode == 552) throw new SendProblem($"The mail server refused the message, as too big. {said}");
            throw new SendProblem(ex.ErrorCode switch
            {
                SmtpErrorCode.RecipientNotAccepted => $"The mail server refused {ex.Mailbox?.Address}, so nothing was sent to anyone. {said}",
                SmtpErrorCode.SenderNotAccepted => $"The mail server doesn't allow sending from {server.FromAddress}. {said}",
                SmtpErrorCode.MessageNotAccepted => $"The mail server refused the message. {said}",
                _ => $"The mail server refused it. {said}",
            }, busy);
        }
        catch (AuthenticationException ex) { throw new SendProblem(server.SignIn == "microsoft" ? $"{server.Host} didn't accept the Microsoft 365 sign-in. {Said(ex.Message)}" : $"{server.Host} didn't accept the user name and password. {Said(ex.Message)}"); }
        catch (SslHandshakeException) { throw new SendProblem($"A secure connection to {server.Host} on port {server.PortUsed} couldn't be made: check the port and the kind of security."); }
        catch (NotSupportedException ex) { throw new SendProblem($"{server.Host} can't do what the settings ask. {Said(ex.Message)}"); }
        catch (Exception ex) when (ex is IOException or SocketException or SmtpProtocolException or ServiceNotConnectedException or OperationCanceledException && !stop.IsCancellationRequested)
        {
            if (progress.Started) throw new SendProblem("The connection to the mail server was lost while the email was being sent, so it may have arrived. Check before you try again.");
            throw new SendProblem(quiet.GaveUp ? $"{server.Host} didn't answer on port {server.PortUsed}." : $"{server.Host} couldn't be reached on port {server.PortUsed}. {Said(ex.Message)}", true);
        }
        // It has been accepted: nothing that goes wrong now is a failure.
        try { await client.DisconnectAsync(true, quiet.Token); } catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested) { }
    }

    private static string Said(string text)
    {
        var line = string.Join(' ', text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return line.Length == 0 ? "" : $"It said: {(line.Length > 300 ? line[..300] + "\u2026" : line)}";
    }

    /// <summary>Signs in to Microsoft 365 as the client's own registered app, so no mailbox password is kept.</summary>
    private static async Task<string> Token(MailServer server, string signInUrl, CancellationToken stop)
    {
        try
        {
            using var answer = await Http.PostAsync($"{signInUrl.TrimEnd('/')}/{Uri.EscapeDataString(server.Tenant!)}/oauth2/v2.0/token", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = server.ClientId!, ["client_secret"] = server.Secret!, ["scope"] = "https://outlook.office365.com/.default", ["grant_type"] = "client_credentials",
            }), stop);
            using var json = JsonDocument.Parse(await answer.Content.ReadAsStringAsync(stop));
            if (answer.IsSuccessStatusCode && json.RootElement.TryGetProperty("access_token", out var token) && token.GetString() is { Length: > 0 } t) return t;
            var why = json.RootElement.TryGetProperty("error_description", out var d) ? d.GetString() : null;
            throw new SendProblem($"Microsoft didn't accept the app's sign-in. {Said((why ?? answer.StatusCode.ToString()).Split(" Trace ID", 2)[0])}", (int)answer.StatusCode >= 500);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException) { throw new SendProblem("Microsoft's sign-in service couldn't be reached.", true); }
    }

    /// <summary>Notices when the message itself starts to go: until then nothing can have been sent.</summary>
    private sealed class Progress(Quiet quiet) : ITransferProgress
    {
        public bool Started { get; private set; }
        public void Report(long bytes, long total) => Report(bytes);
        public void Report(long bytes) { Started = true; quiet.Alive(5); }   // a server may take minutes to check a big message
    }
}
