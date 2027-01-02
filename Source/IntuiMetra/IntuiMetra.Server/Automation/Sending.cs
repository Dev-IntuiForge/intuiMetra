using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace IntuiMetra.Server.Automation;

/// <summary>The email and FTP steps of a task (M63), and the checks Options offers for them.</summary>
public sealed class Sending(DestinationStore places, MailServerStore mail, ServerSettings settings, IConfiguration config)
{
    private TimeSpan Wait => TimeSpan.FromSeconds(Math.Clamp(config.GetValue("IntuiMetra:SendTimeoutSeconds", 60), 1, 3600));
    private string SignInUrl => config["IntuiMetra:MicrosoftSignIn"] ?? "https://login.microsoftonline.com";
    private const string Where = "Options, Where to send";

    /// <summary>Why a task's steps can't be done with this site's settings, or null: said before any file is made.</summary>
    public string? NotReady(TaskItem t)
    {
        foreach (var s in t.Steps!)
            if (s.Kind == "email")
            {
                if (mail.Get() is not { } server) return $"This site has no mail server yet: an administrator adds it in {Where}.";
                if (server.SecretLost) return $"The mail server's password can't be read on this server: an administrator enters it again in {Where}.";
            }
            else if (s.Kind == "ftp" && places.Target(s.To!) is { } f)
            {
                if (f.Lost) return $"The password of the FTP site \u201C{s.To}\u201D can't be read on this server: enter it again in {Where}.";
                if (f.Site is { Protocol: "sftp", TrustedKey: null }) return $"The FTP site \u201C{s.To}\u201D hasn't been approved yet: edit it in {Where} and press Check connection.";
            }
        return null;
    }

    /// <summary>Where a step's files go now, to tell when that has changed.</summary>
    public string? Place(TaskStep step) => step.Kind switch
    {
        "ftp" => places.Target(step.To!) is { Site: var s } ? $"{s.Protocol}://{s.UserName}@{s.Host}:{s.PortUsed}/{s.Folder}" : null,
        "folder" => places.Folders().FirstOrDefault(f => string.Equals(f.Name, step.To, StringComparison.OrdinalIgnoreCase))?.Path,
        _ => null,
    };

    public async Task<string> Email(TaskRun run, TaskStep step, CancellationToken stop)
    {
        var server = mail.Get() ?? throw new SendProblem("This site has no mail server.");
        if (server.SecretLost) throw new SendProblem("The mail server's password can't be read on this server.");
        var list = places.EmailLists().FirstOrDefault(l => string.Equals(l.Name, step.To, StringComparison.OrdinalIgnoreCase)) ?? throw new SendProblem("This site has no email list of that name.");
        var files = Files(run, "email");
        var made = File.GetLastWriteTime(files[0]);   // the day the files are for, however late the email goes
        string Fill(string? s) => (s ?? "").Replace("{date}", made.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Replace("{time}", made.ToString("HHmm", CultureInfo.InvariantCulture)).Replace("{view}", run.ViewName)
            .Replace("{new}", run.NewRows?.ToString("N0", CultureInfo.InvariantCulture) ?? "").Replace("{before}", (run.SeenRows - run.NewRows)?.ToString("N0", CultureInfo.InvariantCulture) ?? "");
        // The same for every try, so a mail system that has it already can tell it's the same email.
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{Environment.MachineName}|{new Npgsql.NpgsqlConnectionStringBuilder(settings.MetadataConnection).Database}|{run.Id}|{step.Id}")))[..32];
        await MailSender.Send(server, list, Fill(step.Subject).ReplaceLineEndings(" "), Fill(step.Body), files, $"intuimetra.{id}", SignInUrl, Wait, stop);
        var people = list.To.Length + list.Cc.Length + list.Bcc.Length;
        return (files.Count, people) switch
        {
            (1, 1) => "1 file emailed to 1 address",
            (1, _) => $"1 file emailed to {people} addresses",
            (_, 1) => $"{files.Count} files emailed to 1 address",
            _ => $"{files.Count} files emailed to {people} addresses",
        };
    }

    public async Task<string> Ftp(TaskRun run, TaskStep step, IReadOnlyCollection<string> had, Action<string> sent, CancellationToken stop)
    {
        var (site, lost) = places.Target(step.To!) ?? throw new SendProblem("This site has no FTP site of that name.");
        if (lost) throw new SendProblem("The FTP site's password can't be read on this server.");
        var files = Files(run, "ftp");
        await FtpSender.Send(site, files.Where(f => !had.Contains(Path.GetFileName(f))).ToList(), sent, Wait, stop);
        var where = site.Folder is { } f ? $"{site.Host}, {f}" : site.Host;
        return files.Count == 1 ? $"1 file sent to {where}" : $"{files.Count} files sent to {where}";
    }

    private static List<string> Files(TaskRun run, string kind) => run.Files.Where(f => TaskList.Takes(kind, f.Format)).Select(f => Path.Combine(run.KeptIn!, f.Name)).ToList();

    // ---- Options' own checks ----

    /// <summary>Signs in and opens the folder; writes nothing, as something may be watching it.</summary>
    public async Task CheckFtp(DestinationRequest r, CancellationToken stop) => await FtpSender.Send(places.Target(r), [], _ => { }, Wait, stop);

    public async Task TestMail(MailServerRequest r, CancellationToken stop)
    {
        var server = mail.Read(r);
        var to = DestinationStore.Addresses(r.TestTo);
        if (to.Length != 1) throw new InvalidOperationException("Give one address to send the test to.");
        await MailSender.Send(server, new EmailList("", to, [], []), "IntuiMetra test email", $"This is a test from IntuiMetra on {Environment.MachineName}. If you can read it, the mail server is set up.", [],
            $"intuimetra.test.{Guid.NewGuid():N}", SignInUrl, Wait, stop);
    }
}
