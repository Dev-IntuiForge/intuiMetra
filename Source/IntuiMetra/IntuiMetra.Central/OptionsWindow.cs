using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace IntuiMetra.Central;

/// <summary>Options (M39): the server's Options page, with sections and a live preview, in a
/// Central window. The page's Close closes the window.</summary>
public sealed class OptionsWindow : Form
{
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill };
    private readonly CentralApi _api;
    private readonly string? _previewCode;

    public OptionsWindow(CentralApi api, string? previewCode)
    {
        _api = api;
        _previewCode = previewCode;
        Text = "Options — IntuiMetra Central";
        Width = 1400;
        Height = 860;
        StartPosition = FormStartPosition.CenterParent;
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
            _web.CoreWebView2.WebMessageReceived += (_, e) => { if (e.WebMessageAsJson.Contains("\"close\"")) Close(); };
            var url = new Uri(_api.Server, "options" + (_previewCode is null ? "" : "?view=" + Uri.EscapeDataString(_previewCode)));
            Log.Write($"Options: opening {url}");
            _web.CoreWebView2.Navigate(url.ToString());
        }
        catch (Exception ex)
        {
            Program.Fail("Could not open Options", ex);
        }
    }
}
