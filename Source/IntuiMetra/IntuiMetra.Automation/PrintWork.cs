using System.Drawing.Printing;
using System.Net;
using System.Net.Http.Json;
using DevExpress.Pdf;
using IntuiMetra.Shared;

namespace IntuiMetra.Automation;

/// <summary>
/// The print steps of the server's tasks (M66). The server is a Windows service and can't print, so it leaves the
/// step for this app, which prints the finished PDFs (page size, orientation and footer are the server's) on this PC's
/// printers as this Windows user. Files go from the server to the printer and are never kept on this disk.
/// Folder: for testing, PDFs are written there instead of printed.
/// </summary>
internal sealed class PrintWork(AdminConnection connection, string? folder) : IDisposable
{
    private static readonly TimeSpan Longest = TimeSpan.FromMinutes(10), Keep = TimeSpan.FromMinutes(10);
    private readonly HttpClient _http = connection.CreateClient(TimeSpan.FromMinutes(5));
    private readonly CancellationTokenSource _stop = new();
    private int _busy, _looking;
    private DateTime _looked = DateTime.MinValue;
    private PcPrinter[]? _printers;

    private sealed record Answer(bool Waiting, int Printers);
    private sealed record Chosen(int Number, string? Name, string? Tray, string? Paper);
    private sealed record Job(long Run, string Token, string Kind, string What, string? RunsAs, Chosen Printer, string[] Files);

    public string? Now { get; private set; }

    /// <summary>Every 30 seconds: says it is here, and which printers there are, and does what is waiting.</summary>
    public async Task LookAsync()
    {
        if (DateTime.Now - _looked > TimeSpan.FromMinutes(5) && Interlocked.Exchange(ref _looking, 1) == 0)
            // Apart from the rest: a network printer that doesn't answer can take a minute.
            _ = Task.Run(() =>
            {
                try { _printers = [.. Printers.All(true)]; _looked = DateTime.Now; }
                catch (Exception ex) { Log.Write($"This PC's printers couldn't be listed: {ex.Message}"); }
                finally { Interlocked.Exchange(ref _looking, 0); }
            });
        var r = await _http.PostAsJsonAsync("api/automation/work/hello", new { user = Environment.UserName, printers = _printers }, _stop.Token);
        // Another PC's server, or an older one: this app only shows the schedule.
        if (r.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound) return;
        r.EnsureSuccessStatusCode();
        if ((await r.Content.ReadFromJsonAsync<Answer>(_stop.Token))!.Waiting && Interlocked.Exchange(ref _busy, 1) == 0)
            _ = Task.Run(async () =>
            {
                try { while (await OneAsync()) { } }
                catch (Exception ex) when (_stop.IsCancellationRequested) { Log.Write($"Closing: {ex.Message}"); }
                catch (Exception ex) { Log.Write($"ERROR printing: {ex}"); }
                finally { Now = null; Interlocked.Exchange(ref _busy, 0); }
            });
    }

    private async Task<bool> OneAsync()
    {
        using var r = await _http.PostAsJsonAsync("api/automation/work", new { user = Environment.UserName }, _stop.Token);
        if (r.StatusCode == HttpStatusCode.NoContent) return false;
        r.EnsureSuccessStatusCode();
        var job = (await r.Content.ReadFromJsonAsync<Job>(_stop.Token))!;
        Now = job.What;
        Log.Write($"Run {job.Run}, {job.What}: {job.Files.Length} to print on Printer {job.Printer.Number} ({job.Printer.Name ?? "the default printer"}), for {job.RunsAs}");
        using var still = new System.Threading.Timer(async _ => { try { await SendAsync(job, new { done = false }); } catch { /* the next one may get through */ } }, null, TimeSpan.Zero, TimeSpan.FromSeconds(30));
        string? on = null;
        try
        {
            if (job.Kind != "printer") throw new PrintProblem($"This version of the automation app can't do the step \u201C{job.Kind}\u201D: update it.");
            foreach (var name in job.Files)
            {
                var pdf = await FetchAsync(job);
                on = await PrintAsync(job, name, pdf);
                Log.Write($"Run {job.Run}: {name} sent to {on}");
                if (!await TellAsync(job, new { file = name, printer = on })) return true;
            }
            still.Change(Timeout.Infinite, Timeout.Infinite);
            await TellAsync(job, new { done = true, printer = on });
        }
        catch (Exception ex) when (!_stop.IsCancellationRequested)
        {
            still.Change(Timeout.Infinite, Timeout.Infinite);
            Log.Write($"Run {job.Run} couldn't be printed: {(ex is PrintProblem ? ex.Message : ex)}");
            await TellAsync(job, new { failed = ex.Message, printer = on });
        }
        return true;
    }

    private async Task<byte[]> FetchAsync(Job job)
    {
        for (var attempt = 1; ; attempt++)
            try
            {
                using var ask = new HttpRequestMessage(HttpMethod.Get, $"api/automation/work/{job.Run}/file") { Headers = { { "X-Work-Token", job.Token } } };
                using var r = await _http.SendAsync(ask, _stop.Token);
                if (r.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Conflict) throw new PrintProblem((await r.Content.ReadFromJsonAsync<Error>(_stop.Token))?.Text ?? "Its files are no longer on the server.");
                r.EnsureSuccessStatusCode();
                return await r.Content.ReadAsByteArrayAsync(_stop.Token);
            }
            catch (HttpRequestException) when (attempt < 3) { await Task.Delay(TimeSpan.FromSeconds(3 * attempt), _stop.Token); }
    }

    private sealed record Error([property: System.Text.Json.Serialization.JsonPropertyName("error")] string Text);

    /// <summary>Returns once Windows has the whole file, which is as far as any program can see. A driver that never
    /// comes back is given up on: its thread can't be stopped, so the message says it may have printed.</summary>
    private async Task<string> PrintAsync(Job job, string file, byte[] pdf)
    {
        var done = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() => { try { done.SetResult(Print(job, file, pdf)); } catch (Exception ex) { done.SetException(ex); } }) { IsBackground = true, Name = "Print" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (await Task.WhenAny(done.Task, Task.Delay(Longest, _stop.Token)) != done.Task)
        {
            _stop.Token.ThrowIfCancellationRequested();
            throw new PrintProblem($"The printer didn't take {file} within {Longest.TotalMinutes:0} minutes. It may have been printed.");
        }
        return await done.Task;
    }

    private string Print(Job job, string file, byte[] pdf)
    {
        var p = Printers.Find(job.Printer.Number, job.Printer.Name, folder is not null);
        var settings = new PrinterSettings { PrinterName = p.Name };
        if (!settings.IsValid) throw new PrintProblem($"Windows can't use {p.Name} now.");
        if (job.Printer.Tray is { } tray)
            settings.DefaultPageSettings.PaperSource = settings.PaperSources.Cast<PaperSource>().FirstOrDefault(s => Same(s.SourceName, tray)) ?? throw new PrintProblem($"{p.Name} has no tray called {tray}. Choose it again in Options, Printers.");
        if (job.Printer.Paper is { } paper)
            settings.DefaultPageSettings.PaperSize = settings.PaperSizes.Cast<PaperSize>().FirstOrDefault(s => Same(s.PaperName, paper)) ?? throw new PrintProblem($"{p.Name} has no paper called {paper}. Choose it again in Options, Printers.");
        if (folder is not null)
        {
            settings.PrintToFile = true;
            settings.PrintFileName = Path.Combine(folder, $"{job.Run} {file}");
        }
        using var source = new MemoryStream(pdf);
        using var document = new PdfDocumentProcessor();
        document.LoadDocument(source);
        // Fit: a page made for A4 on a printer with Letter is made a little smaller, not cut off.
        document.Print(new PdfPrinterSettings(settings) { ScaleMode = PdfPrintScaleMode.Fit, PageOrientation = PdfPrintPageOrientation.Auto });
        return p.Name;
    }

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    private async Task<HttpStatusCode> SendAsync(Job job, object what)
    {
        using var m = new HttpRequestMessage(HttpMethod.Post, $"api/automation/work/{job.Run}") { Content = JsonContent.Create(what), Headers = { { "X-Work-Token", job.Token } } };
        using var r = await _http.SendAsync(m, _stop.Token);
        return r.StatusCode;
    }

    /// <summary>What has been printed must reach the server, or it would say it may have been. Tried until the
    /// server has given up on it anyway. False when the step is no longer this app's.</summary>
    private async Task<bool> TellAsync(Job job, object what)
    {
        for (var until = DateTime.Now + Keep; ;)
        {
            try
            {
                var s = await SendAsync(job, what);
                if (s == HttpStatusCode.Conflict) { Log.Write($"Run {job.Run}: the server is no longer waiting for it"); return false; }
                if ((int)s < 300) return true;
                Log.Write($"Run {job.Run}: the server answered {(int)s}");
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !_stop.IsCancellationRequested) { Log.Write($"Run {job.Run}: the server couldn't be told: {ex.Message}"); }
            if (DateTime.Now > until) return false;
            await Task.Delay(TimeSpan.FromSeconds(5), _stop.Token);
        }
    }

    public void Dispose() { _stop.Cancel(); _http.Dispose(); }
}
