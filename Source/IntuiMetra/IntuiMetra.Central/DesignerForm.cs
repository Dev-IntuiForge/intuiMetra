using IntuiMetra.Shared;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace IntuiMetra.Central;

/// <summary>
/// Hosts the server's DevExpress web designer for one Custom View, or a new one when there is no code (M2). WebView2 keeps its
/// data in the user's profile, so it works the same on any Citrix pool server (§8.3).
/// </summary>
public sealed class DesignerForm : Form
{
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill };
    private readonly CentralApi _api;
    private readonly string? _code;

    /// <summary>The view the designer showed last (Save As and Open change it): Central shows it
    /// when the designer closes.</summary>
    public string? LastCode { get; private set; }

    public DesignerForm(CentralApi api, string? code, string name)
    {
        _api = api;
        _code = code;
        Text = $"Design: {name} — IntuiMetra Central";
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
            var dataFolder = Path.Combine(Log.Folder, "WebView2");
            Log.Write($"Designer {_code}: WebView2 runtime {CoreWebView2Environment.GetAvailableBrowserVersionString()}, data {dataFolder}");
            var env = await CoreWebView2Environment.CreateAsync(userDataFolder: dataFolder);
            await _web.EnsureCoreWebView2Async(env);
            await WebViewSetup.ApplyAsync(_web.CoreWebView2, _api.Connection, Log.Write);   // admin port (M41)
            // Close designer (the page's button): back to the viewer on the view last designed.
            _web.CoreWebView2.WebMessageReceived += (_, e) =>
            {
                using var doc = System.Text.Json.JsonDocument.Parse(e.WebMessageAsJson);
                if (doc.RootElement.TryGetProperty("command", out var cmd) && cmd.GetString() == "close")
                {
                    LastCode = doc.RootElement.TryGetProperty("code", out var c) ? c.GetString() : null;
                    Log.Write($"Designer {_code}: closed for the viewer ({LastCode})");
                    // Not inside WebView2's own event: closing disposes the control that raised it.
                    BeginInvoke(Close);
                }
            };
            // The page's title follows renames, Save As and Open.
            _web.CoreWebView2.DocumentTitleChanged += (_, _) => Text = _web.CoreWebView2.DocumentTitle;
            _web.CoreWebView2.NavigationCompleted += (_, e) =>
                Log.Write($"Designer {_code}: navigation {(e.IsSuccess ? "ok" : "failed: " + e.WebErrorStatus)} ({e.HttpStatusCode})");
            var url = _api.DesignerUrl(_code).ToString();
            Log.Write($"Designer {_code}: opening {url}");
            _web.CoreWebView2.Navigate(url);
        }
        catch (Exception ex)
        {
            Program.Fail("Could not open the designer", ex);
        }
    }
}
