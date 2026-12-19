using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace IntuiMetra.Central;

/// <summary>
/// Shows a Custom View in the server's web viewer, inside Central. Unlike a browser, Central's
/// viewer refreshes automatically when the view is set to (M36): it tells the page it is
/// Central before the page loads.
/// </summary>
public sealed class ViewerForm : Form
{
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill };
    private readonly CentralApi _api;
    private readonly string _code;

    public ViewerForm(CentralApi api, string code, string name)
    {
        _api = api;
        _code = code;
        Text = $"{name} — IntuiMetra Central";
        Width = 1400;
        Height = 900;
        StartPosition = FormStartPosition.CenterScreen;
        Icon = AppIcon.Value;
        Controls.Add(_web);
        Shown += async (_, _) => await StartAsync();
    }

    private async Task StartAsync()
    {
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(userDataFolder: Path.Combine(Log.Folder, "WebView2"));
            await _web.EnsureCoreWebView2Async(env);
            await _web.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync("window.intuiMetraCentral = true;");
            _web.CoreWebView2.DocumentTitleChanged += (_, _) => Text = _web.CoreWebView2.DocumentTitle.Replace("— IntuiMetra", "— IntuiMetra Central");
            var url = _api.ViewerUrl(_code).ToString();
            Log.Write($"Viewer {_code}: opening {url}");
            _web.CoreWebView2.Navigate(url);
        }
        catch (Exception ex)
        {
            Program.Fail("Could not open the viewer", ex);
        }
    }
}
