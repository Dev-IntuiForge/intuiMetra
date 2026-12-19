using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace IntuiMetra.Central;

/// <summary>
/// Hosts the server's DevExpress web designer for one Custom View (M2). WebView2 keeps its
/// cache in the user's profile, so it works the same on any Citrix pool server (§8.3).
/// </summary>
public sealed class DesignerForm : Form
{
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill };

    public DesignerForm(CentralApi api, string code, string name)
    {
        Text = $"Design: {name} — IntuiMetra Central";
        Width = 1400;
        Height = 900;
        StartPosition = FormStartPosition.CenterScreen;
        Controls.Add(_web);
        Load += async (_, _) =>
        {
            var dataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IntuiForge", "IntuiMetra Central", "WebView2");
            var env = await CoreWebView2Environment.CreateAsync(userDataFolder: dataFolder);
            await _web.EnsureCoreWebView2Async(env);
            _web.CoreWebView2.Navigate(api.DesignerUrl(code).ToString());
        };
    }
}
