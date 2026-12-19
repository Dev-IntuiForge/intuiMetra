using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace IntuiMetra.Central;

/// <summary>A server page in a Central window: Options (M39) and Automation (M40). The page's
/// Close button closes the window.</summary>
public sealed class PageWindow : Form
{
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill };
    private readonly CentralApi _api;
    private readonly string _path;

    private PageWindow(CentralApi api, string title, string path)
    {
        _api = api;
        _path = path;
        Text = title + " — IntuiMetra Central";
        Width = 1400;
        Height = 860;
        StartPosition = FormStartPosition.CenterParent;
        Icon = AppIcon.Value;
        Controls.Add(_web);
        Shown += async (_, _) => await StartAsync();
    }

    /// <summary>Options: themes, custom CSS and the loading image, previewing the view shown.</summary>
    public static PageWindow Options(CentralApi api, string? previewCode) =>
        new(api, "Options", "options" + (previewCode is null ? "" : "?view=" + Uri.EscapeDataString(previewCode)));

    /// <summary>Automation: jobs on a calendar, runners and runs. New jobs default to this PC.</summary>
    public static PageWindow Automation(CentralApi api) =>
        new(api, "Automation", "automation?pc=" + Uri.EscapeDataString(Environment.MachineName));

    private async Task StartAsync()
    {
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(userDataFolder: Path.Combine(Log.Folder, "WebView2"));
            await _web.EnsureCoreWebView2Async(env);
            _web.CoreWebView2.WebMessageReceived += (_, e) => { if (e.WebMessageAsJson.Contains("\"close\"")) Close(); };
            var url = new Uri(_api.Server, _path);
            Log.Write($"{Text}: opening {url}");
            _web.CoreWebView2.Navigate(url.ToString());
        }
        catch (Exception ex)
        {
            Program.Fail("Could not open " + Text, ex);
        }
    }
}
