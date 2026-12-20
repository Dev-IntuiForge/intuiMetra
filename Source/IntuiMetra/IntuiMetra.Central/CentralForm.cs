using System.Diagnostics;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace IntuiMetra.Central;

/// <summary>
/// Central's main window (M39): it opens on the web viewer, the same page a browser shows, so
/// Central and the browser work the same way. Central adds its own options to the page's status
/// bar from outside the page (Shell\central-shell.js, injected): Design, Manage views, Automation and Options,
/// and Apply licence in About. The viewer page itself has none of them. Automatic refresh (M36)
/// runs here because the injected script tells the page it's in Central.
/// </summary>
public sealed class CentralForm : Form
{
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill };
    private readonly CentralApi _api;
    private readonly string? _startCode;
    private ManageViewsForm? _manage;
    private PageWindow? _automation;
    private PageWindow? _packages;
    private PageWindow? _explore;
    private string? _exploreCode;

    public CentralForm(CentralApi api, string? code)
    {
        _api = api;
        _startCode = code;
        Text = "IntuiMetra Central";
        Width = 1400;
        Height = 900;
        StartPosition = FormStartPosition.CenterScreen;
        Icon = AppIcon.Value;
        Controls.Add(_web);
        Shown += async (_, _) => await StartAsync();
    }

    private static string ShellScript()
    {
        using var s = typeof(CentralForm).Assembly.GetManifestResourceStream("IntuiMetra.Central.central-shell.js")!;
        return new StreamReader(s).ReadToEnd();
    }

    private async Task StartAsync()
    {
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(userDataFolder: Path.Combine(Log.Folder, "WebView2"));
            await _web.EnsureCoreWebView2Async(env);
            // The admin port (M41): client certificate and admin key.
            await WebViewSetup.ApplyAsync(_web.CoreWebView2, _api);
            // The Windows user holds Central's seat only before any user has a password (M44, M45).
            await _web.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(
                $"window.intuiMetraCentralUser = {System.Text.Json.JsonSerializer.Serialize(Environment.UserDomainName + "\\" + Environment.UserName)};");
            await _web.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(ShellScript());
            _web.CoreWebView2.DocumentTitleChanged += (_, _) =>
                Text = _web.CoreWebView2.DocumentTitle.Replace("— IntuiMetra", "— IntuiMetra Central") is var t && t == "IntuiMetra" ? "IntuiMetra Central" : t;
            _web.CoreWebView2.WebMessageReceived += (_, e) => OnMessage(e.WebMessageAsJson);
            ShowView(_startCode);
        }
        catch (Exception ex)
        {
            Program.Fail("Could not open IntuiMetra Central", ex);
        }
    }

    /// <summary>Shows a Custom View, or the selector when there is none.</summary>
    public void ShowView(string? code)
    {
        var url = code is null ? _api.Server : _api.ViewerUrl(code);
        Log.Write($"Viewer: opening {url}");
        _web.CoreWebView2.Navigate(url.ToString());
        Activate();
    }

    private void OnMessage(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var command = doc.RootElement.GetProperty("command").GetString();
        var code = doc.RootElement.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
        Log.Write($"Central option: {command}{(code is null ? "" : " " + code)}");
        switch (command)
        {
            case "signedout":
                // The server ended the session and its connections (M50); the windows opened in it go too.
                // Not inside WebView2's own event: closing disposes controls.
                BeginInvoke(() => { foreach (var f in OwnedForms) f.Close(); });
                break;
            case "design":
                if (code is null)
                {
                    MessageBox.Show(this, "Choose a Custom View and run it with ▶ first, or use Manage views.", "Design",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                var designer = new DesignerForm(_api, code, code);
                // Saving, Save As, Settings and Delete can change the views. Close designer shows the
                // view last designed; closing the window another way reloads the viewer.
                designer.FormClosed += (_, _) => { if (designer.LastCode is { } last) ShowView(last); else _web.CoreWebView2.Reload(); };
                designer.Show(this);
                break;
            case "manage":
                if (_manage is { IsDisposed: false }) { _manage.Activate(); return; }
                _manage = new ManageViewsForm(_api, ShowView);
                _manage.FormClosed += (_, _) => _web.CoreWebView2.Reload();
                _manage.Show(this);
                break;
            case "users":
            case "options":
                // Users… on the sign-in screen opens Options at its Sign-in section (M45).
                var options = PageWindow.Options(_api, code, command == "users" ? "users" : null);
                options.FormClosed += (_, _) => _web.CoreWebView2.Reload();   // the new theme, CSS and image
                options.Show(this);
                break;
            case "explore":
                // One Explore window, unless an Explore view is opened while another is open: then a second
                // window, so the first one's unsaved changes are never lost.
                if (_explore is { IsDisposed: false } && (code is null || code == _exploreCode)) { _explore.Activate(); return; }
                _explore = PageWindow.Explore(_api, code);
                _exploreCode = code;
                _explore.FormClosed += (_, _) => _web.CoreWebView2.Reload();   // Explore views may have changed
                _explore.Show(this);
                break;
            case "packages":
                if (_packages is { IsDisposed: false }) { _packages.Activate(); return; }
                _packages = PageWindow.Packages(_api);
                _packages.FormClosed += (_, _) => _web.CoreWebView2.Reload();   // installed Custom Views
                _packages.Show(this);
                break;
            case "automation":
                if (_automation is { IsDisposed: false }) { _automation.Activate(); return; }
                _automation = PageWindow.Automation(_api);
                _automation.Show(this);
                break;
        }
    }
}
