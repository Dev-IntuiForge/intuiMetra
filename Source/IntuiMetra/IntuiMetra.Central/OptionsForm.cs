using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace IntuiMetra.Central;

/// <summary>
/// Central's Options (M38): the site's look, stored on the server so every browser and Central
/// PC gets it. A theme and custom CSS each for the viewer and the designer, and the loading
/// image: the site's own (e.g. its logo turning) or, when blank, the IntuiMetra spinner.
/// The preview on the right shows the draft before it's saved.
/// </summary>
public sealed class OptionsForm : Form
{
    private readonly CentralApi _api;
    private readonly string? _previewCode;
    private readonly WebView2 _preview = new() { Dock = DockStyle.Fill };
    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill };
    private readonly ComboBox _viewerTheme = ThemeBox(), _designerTheme = ThemeBox();
    private readonly TextBox _viewerCss = CssBox(), _designerCss = CssBox();
    private readonly PictureBox _spinnerPicture = new() { Size = new Size(96, 96), SizeMode = PictureBoxSizeMode.Zoom, BorderStyle = BorderStyle.FixedSingle };
    private readonly Label _spinnerText = new() { AutoSize = true, MaximumSize = new Size(300, 0) };
    private readonly Label _status = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private AppearanceInfo? _loaded;
    private byte[]? _newSpinner;          // chosen, not yet saved
    private bool _resetSpinner;           // "Use the IntuiMetra spinner" pressed, not yet saved
    private bool _previewReady;

    public OptionsForm(CentralApi api, string? previewCode)
    {
        _api = api;
        _previewCode = previewCode;
        Text = "Options — IntuiMetra Central";
        Width = 1300;
        Height = 820;
        StartPosition = FormStartPosition.CenterParent;
        Icon = AppIcon.Value;

        _tabs.TabPages.Add(SurfacePage("Viewer", _viewerTheme, _viewerCss,
            "How the web viewer and Central's View windows look. Custom CSS loads last, so it can restyle anything: fonts, the top bar, item captions, the site's colours."));
        _tabs.TabPages.Add(SurfacePage("Designer", _designerTheme, _designerCss,
            "How the designer looks, including its ribbon, Settings and XML dialogs."));
        _tabs.TabPages.Add(SpinnerPage());
        _tabs.SelectedIndexChanged += async (_, _) => await ShowPreview();

        var save = new Button { Text = "Save", Width = 90, Height = 30 };
        var cancel = new Button { Text = "Cancel", Width = 90, Height = 30, DialogResult = DialogResult.Cancel };
        var preview = new Button { Text = "Preview", Width = 90, Height = 30 };
        save.Click += async (_, _) => await SaveAsync();
        preview.Click += async (_, _) => await ShowPreview();
        AcceptButton = save;
        CancelButton = cancel;
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Right, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(0, 6, 6, 0) };
        buttons.Controls.AddRange([cancel, save, preview]);
        var foot = new Panel { Dock = DockStyle.Bottom, Height = 44 };
        foot.Controls.Add(_status);
        foot.Controls.Add(buttons);
        _status.Padding = new Padding(10, 0, 0, 0);

        var split = new SplitContainer { Dock = DockStyle.Fill, SplitterDistance = 420, FixedPanel = FixedPanel.Panel1 };
        split.Panel1.Controls.Add(_tabs);
        split.Panel2.Controls.Add(_preview);
        Controls.Add(split);
        Controls.Add(foot);
        Shown += async (_, _) => { split.SplitterDistance = 440; await LoadAsync(); };
    }

    private static ComboBox ThemeBox() => new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 240 };
    private static TextBox CssBox() => new()
    {
        Multiline = true, ScrollBars = ScrollBars.Both, WordWrap = false, AcceptsTab = true, AcceptsReturn = true,
        Font = new Font("Consolas", 10f), Dock = DockStyle.Fill, MaxLength = 64 * 1024,
        PlaceholderText = "/* No custom CSS: the standard look. */",
    };

    private TabPage SurfacePage(string title, ComboBox theme, TextBox css, string note)
    {
        var reset = new Button { Text = "Reset to standard", AutoSize = true };
        reset.Click += async (_, _) =>
        {
            if (_loaded is null) return;
            theme.SelectedItem = _loaded.Themes.FirstOrDefault(t => t.Id == _loaded.StandardTheme);
            css.Text = "";
            await ShowPreview();
        };
        theme.SelectionChangeCommitted += async (_, _) => await ShowPreview();
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Padding = new Padding(8) };
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.Controls.Add(new Label { Text = note, AutoSize = true, MaximumSize = new Size(400, 0), Margin = new Padding(0, 0, 0, 10) });
        grid.Controls.Add(new Label { Text = "Theme", AutoSize = true });
        grid.Controls.Add(theme);
        grid.Controls.Add(new Label { Text = "Custom CSS (administrators only; it can restyle or hide things, not run code)", AutoSize = true, MaximumSize = new Size(400, 0), Margin = new Padding(0, 12, 0, 3) });
        grid.Controls.Add(css);
        grid.Controls.Add(reset);
        return new TabPage(title) { Controls = { grid } };
    }

    private TabPage SpinnerPage()
    {
        var choose = new Button { Text = "Choose image…", AutoSize = true };
        var standard = new Button { Text = "Use the IntuiMetra spinner", AutoSize = true };
        choose.Click += (_, _) => ChooseSpinner();
        standard.Click += (_, _) =>
        {
            _newSpinner = null;
            _resetSpinner = true;
            ShowSpinner(null, "Blank: the spinning IntuiMetra mark is used. Saved when you press Save.");
        };
        var buttons = new FlowLayoutPanel { AutoSize = true, Controls = { choose, standard } };
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(8) };
        grid.Controls.Add(new Label
        {
            Text = "The image shown while a dashboard loads or refreshes, in the viewer and the designer. A company's own logo turning makes IntuiMetra theirs. Leave it blank for the spinning IntuiMetra mark.\n\nA GIF, PNG or WebP of up to 1 MB; an animated GIF turns. It's shown at 56 × 56 pixels, so a square image works best.",
            AutoSize = true, MaximumSize = new Size(400, 0), Margin = new Padding(0, 0, 0, 12),
        });
        grid.Controls.Add(_spinnerPicture);
        grid.Controls.Add(_spinnerText);
        grid.Controls.Add(buttons);
        return new TabPage("Loading image") { Controls = { grid } };
    }

    private async Task LoadAsync()
    {
        try
        {
            _status.Text = $"Loading options from {_api.Server}";
            _loaded = await _api.GetAppearanceAsync();
            foreach (var box in new[] { _viewerTheme, _designerTheme })
            {
                box.Items.Clear();
                box.Items.AddRange(_loaded.Themes);
            }
            _viewerTheme.SelectedItem = _loaded.Themes.FirstOrDefault(t => t.Id == _loaded.ViewerTheme);
            _designerTheme.SelectedItem = _loaded.Themes.FirstOrDefault(t => t.Id == _loaded.DesignerTheme);
            _viewerCss.Text = _loaded.ViewerCss.Replace("\r\n", "\n").Replace("\n", "\r\n");
            _designerCss.Text = _loaded.DesignerCss.Replace("\r\n", "\n").Replace("\n", "\r\n");

            var spinner = await _api.GetSpinnerAsync();
            var image = await _api.GetBytesAsync(spinner.Url);
            ShowSpinner(image, spinner.Custom ? "The site's own loading image." : "Blank: the spinning IntuiMetra mark is used.");

            var env = await CoreWebView2Environment.CreateAsync(userDataFolder: Path.Combine(Log.Folder, "WebView2"));
            await _preview.EnsureCoreWebView2Async(env);
            _preview.CoreWebView2.NavigationCompleted += async (_, _) => await InjectDraftCss();
            _previewReady = true;
            _status.Text = "Changes show in the preview; Save applies them for everyone.";
            await ShowPreview();
        }
        catch (Exception ex)
        {
            Log.Write($"Options: {ex}");
            _status.Text = "Could not load the options: " + ex.Message;
        }
    }

    private void ChooseSpinner()
    {
        using var dlg = new OpenFileDialog { Title = "Loading image", Filter = "Images (*.gif;*.png;*.webp)|*.gif;*.png;*.webp" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        var bytes = File.ReadAllBytes(dlg.FileName);
        if (bytes.Length > 1024 * 1024)
        {
            MessageBox.Show(this, "The image is limited to 1 MB.", "Loading image", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        _newSpinner = bytes;
        _resetSpinner = false;
        ShowSpinner(bytes, $"{Path.GetFileName(dlg.FileName)}: saved when you press Save.");
    }

    private void ShowSpinner(byte[]? image, string text)
    {
        _spinnerPicture.Image?.Dispose();
        _spinnerPicture.Image = null;
        if (image is not null)
            try { _spinnerPicture.Image = Image.FromStream(new MemoryStream(image)); }   // GIFs animate; WebP may not show here
            catch (ArgumentException) { text += " (no preview here)"; }
        _spinnerText.Text = text;
    }

    private bool DesignerTab => _tabs.SelectedIndex == 1;
    private string SelectedTheme(ComboBox box) => (box.SelectedItem as ThemeInfo)?.Id ?? _loaded?.StandardTheme ?? "light";

    /// <summary>The viewer (or, on the Designer tab, the designer) in the draft theme; the draft
    /// CSS is put in after the page loads, in place of the saved one.</summary>
    private Task ShowPreview()
    {
        if (!_previewReady || _tabs.SelectedIndex == 2) return Task.CompletedTask;
        var theme = Uri.EscapeDataString(SelectedTheme(DesignerTab ? _designerTheme : _viewerTheme));
        Uri url;
        if (DesignerTab && _previewCode is not null)
            url = new Uri(_api.DesignerUrl(_previewCode) + $"?theme={theme}");
        else
            url = new Uri(_api.Server, (_previewCode is null ? "" : $"view/{Uri.EscapeDataString(_previewCode)}") + $"?theme={theme}");
        _preview.CoreWebView2.Navigate(url.ToString());
        return Task.CompletedTask;
    }

    private async Task InjectDraftCss()
    {
        var css = DesignerTab ? _designerCss.Text : _viewerCss.Text;
        var script = $$"""
            (function (css) {
                document.getElementById('im-site-css')?.remove();
                let s = document.getElementById('im-draft-css');
                if (!s) { s = document.createElement('style'); s.id = 'im-draft-css'; document.head.appendChild(s); }
                s.textContent = css;
            })({{System.Text.Json.JsonSerializer.Serialize(css)}});
            """;
        await _preview.CoreWebView2.ExecuteScriptAsync(script);
    }

    private async Task SaveAsync()
    {
        try
        {
            _status.Text = "Saving";
            await _api.SaveAppearanceAsync(SelectedTheme(_viewerTheme), SelectedTheme(_designerTheme), _viewerCss.Text, _designerCss.Text);
            if (_newSpinner is not null) await _api.UploadSpinnerAsync(_newSpinner);
            else if (_resetSpinner) await _api.ResetSpinnerAsync();
            Log.Write($"Options saved: viewer {SelectedTheme(_viewerTheme)}, designer {SelectedTheme(_designerTheme)}, spinner {(_newSpinner is not null ? "replaced" : _resetSpinner ? "standard" : "unchanged")}");
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            Log.Write($"Options save failed: {ex}");
            _status.Text = "Not saved: " + ex.Message;
        }
    }
}
