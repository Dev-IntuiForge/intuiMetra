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
    public static PageWindow Options(CentralApi api, string? previewCode, string? section = null)
    {
        var q = new List<string>();
        if (previewCode is not null) q.Add("view=" + Uri.EscapeDataString(previewCode));
        if (section is not null) q.Add("section=" + Uri.EscapeDataString(section));
        return new(api, "Options", "options" + (q.Count == 0 ? "" : "?" + string.Join("&", q)));
    }

    /// <summary>Explore (M48): SQL in a grid or pivot; opens an Explore view when given its code.</summary>
    public static PageWindow Explore(CentralApi api, string? code) =>
        new(api, "Explore", "explore" + (code is null ? "" : "?code=" + Uri.EscapeDataString(code)));

    /// <summary>Automation: jobs on a calendar, runners and runs. New jobs default to this PC.</summary>
    public static PageWindow Automation(CentralApi api) =>
        new(api, "Automation", "automation?pc=" + Uri.EscapeDataString(Environment.MachineName));

    /// <summary>Packages (M34): install, export and the installed list.</summary>
    public static PageWindow Packages(CentralApi api) => new(api, "Packages", "packages");

    private async Task StartAsync()
    {
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(userDataFolder: Path.Combine(Log.Folder, "WebView2"));
            await _web.EnsureCoreWebView2Async(env);
            await WebViewSetup.ApplyAsync(_web.CoreWebView2, _api);   // admin port (M41)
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
