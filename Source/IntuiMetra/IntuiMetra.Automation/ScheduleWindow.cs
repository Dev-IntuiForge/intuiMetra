using IntuiMetra.Shared;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace IntuiMetra.Automation;

/// <summary>The schedule: the server's /automation page, which has its own sign-in. Its cookies are apart from
/// Central's, so signing out of one doesn't sign out of the other.</summary>
public sealed class ScheduleWindow : Form
{
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill };
    private readonly Label _problem = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Visible = false, Padding = new Padding(40) };
    private readonly AdminConnection _connection;

    public ScheduleWindow(AdminConnection connection)
    {
        _connection = connection;
        Text = "IntuiMetra schedule";
        ClientSize = new Size(1360, 820);
        StartPosition = FormStartPosition.CenterScreen;
        Icon = TrayContext.AppIcon(new Size(32, 32));
        Controls.Add(_web);
        Controls.Add(_problem);
        Shown += async (_, _) => await StartAsync();
    }

    private async Task StartAsync()
    {
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(userDataFolder: Path.Combine(Log.Folder, "WebView2"));
            await _web.EnsureCoreWebView2Async(env);
            await WebViewSetup.ApplyAsync(_web.CoreWebView2, _connection, Log.Write);
            _web.CoreWebView2.WebMessageReceived += (_, e) => { if (e.WebMessageAsJson.Contains("\"close\"")) BeginInvoke(Close); };
            _web.CoreWebView2.NavigationCompleted += (_, e) =>
            {
                if (e.IsSuccess || e.HttpStatusCode != 0) return;   // a page that says why is shown as it is
                Problem("IntuiMetra’s server isn’t answering. Close this window and open it again once the server is running.", e.WebErrorStatus.ToString());
            };
            _web.CoreWebView2.Navigate(new Uri(_connection.Server, "automation").ToString());
        }
        catch (Exception ex) when (IsDisposed) { Log.Write($"The schedule was closed while opening: {ex.Message}"); }
        catch (Exception ex) { Problem(ex.Message, ex.GetType().Name); }
    }

    private void Problem(string text, string detail)
    {
        Log.Write($"The schedule couldn't be opened: {text} ({detail})");
        _web.Visible = false;
        _problem.Text = text;
        _problem.Visible = true;
    }
}
