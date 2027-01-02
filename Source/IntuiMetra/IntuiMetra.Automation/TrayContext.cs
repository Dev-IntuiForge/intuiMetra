using System.Diagnostics;
using System.Net.Http.Json;
using IntuiMetra.Shared;

namespace IntuiMetra.Automation;

public sealed record NextRun(DateTime At, string What);
public sealed record RecentRun(long Id, DateTime At, string What, string Status, string? Message);
public sealed record OpenAlert(long Id, DateTime At, string Message);
public sealed record LicenceState(bool Allowed, bool Unknown, string Message);
public sealed record Status(LicenceState Licence, NextRun[] Next, RecentRun[] Recent, OpenAlert[] Alerts);

/// <summary>
/// The icon beside the clock (M65): what runs next, what ran, and a message when something needs attention. It asks
/// the server every 30 seconds, with Central's certificate and key and no user, so it can't change anything. Changing the
/// schedule needs someone signed in, in the schedule window. It also prints what the server's tasks print (M66):
/// closed, print steps wait for it, and everything else goes on.
/// </summary>
public sealed class TrayContext : ApplicationContext
{
    private readonly AdminConnection _connection;
    private readonly HttpClient _http;
    private readonly NotifyIcon _tray;
    private readonly ToolStripMenuItem _status = new("Starting…") { Enabled = false };
    private readonly ToolStripMenuItem _alerts = new("Needs attention") { Visible = false };
    private readonly ToolStripMenuItem _next = new("Next runs");
    private readonly ToolStripMenuItem _recent = new("Last results");
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 30_000 };
    private readonly RegisteredWaitHandle _again;
    private readonly PrintWork _work;
    private ScheduleWindow? _window;
    private long? _seen;          // the newest alert already shown, or there when it started
    private bool _asking;
    private string? _said;

    public TrayContext(AdminConnection connection, WaitHandle again, bool openSchedule, string? printTo)
    {
        _connection = connection;
        _http = connection.CreateClient(TimeSpan.FromSeconds(20));
        _work = new PrintWork(connection, printTo);
        if (printTo is not null) Log.Write($"Testing: printing to files in {printTo}");
        var open = new ToolStripMenuItem("Open the schedule…", null, (_, _) => OpenSchedule()) { Font = new Font(SystemFonts.MenuFont!, FontStyle.Bold) };
        var menu = new ContextMenuStrip();
        menu.Items.AddRange([
            open, _status, new ToolStripSeparator(), _alerts, _next, _recent, new ToolStripSeparator(),
            new ToolStripMenuItem("Open this app’s log", null, (_, _) => OpenLog()),
            new ToolStripMenuItem("Exit", null, (_, _) => ExitThread()) { ToolTipText = "The server carries on running the schedule, but nothing is printed until this is started again" },
        ]);
        foreach (var m in new[] { _next, _recent }) Fill(m, []);
        _tray = new NotifyIcon { Icon = AppIcon(SystemInformation.SmallIconSize), Text = "IntuiMetra automation", ContextMenuStrip = menu, Visible = true };
        _tray.DoubleClick += (_, _) => OpenSchedule();
        _tray.BalloonTipClicked += (_, _) => OpenSchedule();
        var ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _again = ThreadPool.RegisterWaitForSingleObject(again, (_, _) => ui.Post(_ => OpenSchedule(), null), null, Timeout.Infinite, false);
        _timer.Tick += async (_, _) => await AskAsync();
        _timer.Start();
        ui.Post(async _ => { if (openSchedule) OpenSchedule(); await AskAsync(); }, null);
    }

    public static Icon AppIcon(Size size)
    {
        using var s = typeof(TrayContext).Assembly.GetManifestResourceStream("IntuiMetra.Automation.intuimetra.ico");
        return s is null ? SystemIcons.Application : new Icon(s, size);
    }

    private void OpenSchedule()
    {
        if (_window is { IsDisposed: false })
        {
            if (_window.WindowState == FormWindowState.Minimized) _window.WindowState = FormWindowState.Normal;
            _window.Activate();
            return;
        }
        _window = new ScheduleWindow(_connection);
        _window.Show();
        _window.Activate();
    }

    private async Task AskAsync()
    {
        if (_asking) return;
        _asking = true;
        try
        {
            var s = (await _http.GetFromJsonAsync<Status>("api/automation/status"))!;
            Say("The server is answering");
            Show(s);
            await _work.LookAsync();
        }
        catch (Exception ex)
        {
            Say("No answer from the server: " + ex.Message);
            State("Can’t reach IntuiMetra’s server");
            _status.ToolTipText = ex.Message;
        }
        finally { _asking = false; }
    }

    private void Show(Status s)
    {
        State(!s.Licence.Allowed && !s.Licence.Unknown ? "Nothing runs: " + s.Licence.Message
            : _work.Now is { } printing ? "Printing " + printing
            : s.Recent.FirstOrDefault(r => r.Status == "running") is { } now ? "Running " + now.What
            : s.Alerts.Length > 0 ? s.Alerts.Length == 1 ? "1 needs attention" : $"{s.Alerts.Length} need attention"
            : s.Next.Length > 0 ? $"Next: {When(s.Next[0].At)}, {s.Next[0].What}" : "Nothing is scheduled");
        _status.ToolTipText = null;
        Fill(_next, s.Next.Select(n => Line($"{When(n.At)}   {n.What}", null)));
        Fill(_recent, s.Recent.Select(r => Line($"{When(r.At)}   {r.What}: {Word(r.Status)}", r.Message)));
        Fill(_alerts, s.Alerts.Select(a => Line($"{When(a.At)}   {a.Message}", a.Message)));
        _alerts.Visible = s.Alerts.Length > 0;

        var newest = s.Alerts.Length == 0 ? 0 : s.Alerts.Max(a => a.Id);
        // Those already there when it starts are in the menu; only what happens from now on is announced.
        var fresh = _seen is { } seen ? s.Alerts.Where(a => a.Id > seen).OrderBy(a => a.Id).ToArray() : [];
        _seen = Math.Max(_seen ?? 0, newest);
        if (fresh.Length == 0) return;
        Log.Write("Alert: " + string.Join(" | ", fresh.Select(a => a.Message)));
        var text = fresh.Length == 1 ? fresh[0].Message : $"{fresh.Length} tasks need attention. The latest: {fresh[^1].Message}";
        _tray.ShowBalloonTip(10_000, "IntuiMetra automation", Cut(text, 250), ToolTipIcon.Warning);
    }

    private ToolStripMenuItem Line(string text, string? tip) => new(Cut(text, 110).Replace("&", "&&"), null, (_, _) => OpenSchedule()) { ToolTipText = tip };

    private void State(string text)
    {
        _status.Text = Cut(text, 110).Replace("&", "&&");
        _tray.Text = Cut("IntuiMetra automation: " + text, 127);
    }

    private static string Cut(string s, int most) => s.Length <= most ? s : s[..(most - 1)] + "…";

    private static string When(DateTime t) => t.Date == DateTime.Today ? t.ToString("HH:mm") : t.Date == DateTime.Today.AddDays(1) ? $"Tomorrow {t:HH:mm}" : t.ToString("ddd d MMM HH:mm");

    private static string Word(string status) => status switch { "success" => "done", "nothing" => "nothing to send", "queued" => "waiting", "parked" => "waiting to print", _ => status };

    private static void Fill(ToolStripMenuItem menu, IEnumerable<ToolStripItem> items)
    {
        var old = menu.DropDownItems.Cast<ToolStripItem>().ToArray();
        menu.DropDownItems.Clear();
        foreach (var o in old) o.Dispose();
        menu.DropDownItems.AddRange(items.ToArray());
        if (menu.DropDownItems.Count == 0) menu.DropDownItems.Add(new ToolStripMenuItem("(none)") { Enabled = false });
    }

    /// <summary>Once for each change, not every 30 seconds.</summary>
    private void Say(string what)
    {
        if (what == _said) return;
        _said = what;
        Log.Write(what);
    }

    private static void OpenLog()
    {
        try { Process.Start(new ProcessStartInfo(Log.File_) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Write($"Couldn't open the log: {ex.Message}"); }
    }

    protected override void ExitThreadCore()
    {
        Log.Write("Exit");
        _timer.Dispose();
        _again.Unregister(null);
        _window?.Close();
        _tray.Visible = false;
        _tray.Dispose();
        _http.Dispose();
        _work.Dispose();
        base.ExitThreadCore();
    }
}
