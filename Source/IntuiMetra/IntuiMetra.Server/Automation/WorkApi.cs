using IntuiMetra.Server.Auth;
using IntuiMetra.Server.Licensing;

namespace IntuiMetra.Server.Automation;

/// <summary>
/// The steps the server's service can't do itself, for the tray app (M66): it takes one, fetches its files, does
/// it, and says how it went. No user is signed in to it and the files hold data, so this answers only on the
/// server's own PC, and only the run it was given can be fetched, with the token it was given.
/// </summary>
public static class WorkApi
{
    private const string TokenHeader = "X-Work-Token";
    public sealed record Hello(string? User, PcPrinter[]? Printers);
    /// <summary>File: one that has just been sent to the printer. Failed: why it couldn't be done. Done: all of it was.
    /// None of them: still busy.</summary>
    public sealed record Progress(string? File, string? Printer, string? Failed, bool Done);

    public static void Map(WebApplication app)
    {
        var api = app.MapGroup("/api/automation/work");
        api.AddEndpointFilter(async (ctx, next) => AdminPort.IsLoopback(ctx.HttpContext)
            ? await next(ctx) : Results.Json(new { error = "Printing is done by the automation app on the server's own PC." }, statusCode: 403));

        api.MapPost("/hello", (Hello hello, TrayApp tray, RunStore runs, LicenceService licences) =>
        {
            tray.Heard(hello.User, hello.Printers);
            return new { waiting = licences.Allowed(Product.Central) && runs.AnyParked(), printers = tray.Now.Printers.Length };
        });

        api.MapPost("", (Hello who, TrayApp tray, RunStore runs, PrinterStore printers, LicenceService licences, ILogger<TaskRunner> log) =>
        {
            tray.Heard(who.User, null);
            if (!licences.Allowed(Product.Central) || runs.Claim() is not { } run) return Results.NoContent();
            var step = run.Steps.First(s => s.Status == "parked");
            var number = PrinterStore.Number(step.To);
            var mine = run.RunAsUserId is { } id ? printers.Of(id).FirstOrDefault(p => p.Number == number) : null;
            log.LogInformation("Automation: {User}'s automation app has taken {Step} of run {Run}", who.User, step.To, run.Id);
            return Results.Json(new
            {
                run = run.Id, token = run.ClaimToken, step.Kind, what = $"{run.ViewName}, {run.TaskName}", runsAs = run.UserName,
                printer = new { number, name = mine?.Printer, mine?.Tray, mine?.Paper },
                files = Files(run, step).Select(f => f.Name),
            });
        });

        // The next file: one that has been printed is no longer in the list.
        api.MapGet("/{run:long}/file", (long run, HttpContext http, RunStore runs) =>
        {
            if (runs.Get(run) is not { Status: "parked" } r || !Holds(r, http) || Files(r, r.Steps.First(s => s.Status == "parked")).FirstOrDefault() is not { } next) return Gone();
            var path = Path.Combine(r.KeptIn!, next.Name);
            return File.Exists(path) ? Results.File(path, "application/pdf") : Results.Json(new { error = $"{next.Name} is no longer on the server." }, statusCode: 404);
        });

        api.MapPost("/{run:long}", (long run, Progress p, HttpContext http, TaskRunner runner) =>
            runner.Report(run, http.Request.Headers[TokenHeader].ToString(), p) ? Results.NoContent() : Gone());
    }

    /// <summary>The PDFs still to print, in order.</summary>
    private static List<RunFile> Files(TaskRun run, StepState step) =>
        run.Files.Where(f => TaskList.Takes(step.Kind, f.Format) && step.Sent?.Contains(f.Name) != true).ToList();

    private static bool Holds(TaskRun run, HttpContext http) => run.ClaimToken is { Length: > 0 } t && t == http.Request.Headers[TokenHeader].ToString();
    private static IResult Gone() => Results.Json(new { error = "That step is no longer waiting for this." }, statusCode: 409);
}
