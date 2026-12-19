using System.Diagnostics;

namespace IntuiMetra.Central;

/// <summary>Custom View list: New, Design, Open in browser, Delete. Double-click or Enter
/// opens the designer; right-click gives the same actions. There is no publish step: a view
/// with no owners is published (M11); owners are set in the designer's Settings.</summary>
public sealed class MainForm : Form
{
    private readonly CentralApi _api;
    private readonly ListView _list = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false };
    private readonly ToolStripStatusLabel _status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };

    public MainForm(CentralApi api)
    {
        _api = api;
        Text = "IntuiMetra Central (spike)";
        Width = 900;
        Height = 560;
        StartPosition = FormStartPosition.CenterScreen;
        Icon = AppIcon.Value;

        _list.Columns.Add("Name", 280);
        _list.Columns.Add("Code", 200);
        _list.Columns.Add("Folder", 140);
        _list.Columns.Add("Owners", 180);
        _list.Columns.Add("Modified", 150);
        _list.DoubleClick += async (_, _) => await DesignSelected();
        _list.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.Handled = true; await DesignSelected(); }
        };
        _list.ContextMenuStrip = BuildContextMenu();

        var tools = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden };
        tools.Items.Add(new ToolStripButton("New…", null, async (_, _) => await NewView()));
        tools.Items.Add(new ToolStripButton("Design", null, async (_, _) => await DesignSelected()));
        tools.Items.Add(new ToolStripButton("View", null, (_, _) => ViewSelected()));
        tools.Items.Add(new ToolStripButton("Open in browser", null, (_, _) => OpenInBrowser()));
        tools.Items.Add(new ToolStripSeparator());
        tools.Items.Add(new ToolStripButton("Refresh", null, async (_, _) => await LoadViews()));
        tools.Items.Add(new ToolStripButton("Options…", null, (_, _) => ShowOptions()) { Alignment = ToolStripItemAlignment.Right });

        var statusStrip = new StatusStrip();
        statusStrip.Items.Add(_status);

        Controls.Add(_list);
        Controls.Add(tools);
        Controls.Add(statusStrip);
        Controls.Add(new BrandHeader(_api.Server.ToString().TrimEnd('/')));   // added last: docks above the toolbar
        Shown += async (_, _) => await LoadViews();
    }

    private ContextMenuStrip BuildContextMenu()
    {
        var menu = new ContextMenuStrip();
        var design = new ToolStripMenuItem("Design", null, async (_, _) => await DesignSelected())
        {
            Font = new Font(menu.Font, FontStyle.Bold),   // the double-click action
            ShortcutKeyDisplayString = "Enter",
        };
        var view = new ToolStripMenuItem("View (refreshes automatically)", null, (_, _) => ViewSelected());
        var open = new ToolStripMenuItem("Open in browser", null, (_, _) => OpenInBrowser());
        var delete = new ToolStripMenuItem("Delete…", null, async (_, _) => await DeleteSelected());
        menu.Items.AddRange([design, view, open, delete, new ToolStripSeparator(),
            new ToolStripMenuItem("New…", null, async (_, _) => await NewView()),
            new ToolStripMenuItem("Refresh", null, async (_, _) => await LoadViews(Selected?.Code))]);
        // Item actions only when the right-click landed on a Custom View.
        menu.Opening += (_, _) =>
        {
            var hasView = Selected is not null;
            design.Enabled = delete.Enabled = hasView;
            view.Enabled = open.Enabled = hasView && Selected!.IsPublished;
        };
        return menu;
    }

    private CustomViewInfo? Selected => _list.SelectedItems.Count == 1 ? (CustomViewInfo)_list.SelectedItems[0].Tag! : null;

    private async Task LoadViews(string? select = null)
    {
        await Run($"Loading Custom Views from {_api.Server}", async () =>
        {
            var views = await _api.ListAsync();
            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (var v in views)
            {
                var item = new ListViewItem([v.Name, v.Code, v.Folder ?? "", v.Owners.Length == 0 ? "Everyone (published)" : string.Join(", ", v.Owners), v.ModifiedLocal.ToString("yyyy-MM-dd HH:mm")]) { Tag = v };
                _list.Items.Add(item);
                if (v.Code == select) item.Selected = true;
            }
            _list.EndUpdate();
            _status.Text = $"{views.Count} Custom View(s) on {_api.Server}";
            Log.Write($"Loaded {views.Count} Custom View(s)");
        });
    }

    private async Task NewView()
    {
        var name = Prompt("New Custom View", "Name:");
        if (string.IsNullOrWhiteSpace(name)) return;
        string? code = null;
        await Run("Creating", async () => code = await _api.CreateAsync(name, null));
        if (code is null) return;
        await LoadViews(code);
        OpenDesigner(code, name);
    }

    private Task DesignSelected()
    {
        if (Selected is { } v)
        {
            Log.Write($"Design {v.Code}");
            OpenDesigner(v.Code, v.Name);
        }
        else
        {
            MessageBox.Show(this, "Select a Custom View first.", "Design", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        return Task.CompletedTask;
    }

    private async Task DeleteSelected()
    {
        if (Selected is not { } v) return;
        var answer = MessageBox.Show(this,
            $"Delete \"{v.Name}\"?\n\nIts dashboard and settings are removed for everyone, and its link stops working. This can't be undone.",
            "Delete Custom View", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes) return;
        await Run($"Deleting {v.Name}", () => _api.DeleteAsync(v.Code));
        await LoadViews();
    }

    private void OpenDesigner(string code, string name)
    {
        var form = new DesignerForm(_api, code, name);
        // Settings, Save As, Open and Delete in the designer change the list.
        form.FormClosed += async (_, _) => await LoadViews(code);
        form.Show(this);
    }

    /// <summary>Central's own viewer: like the browser, plus automatic refresh (M36).</summary>
    private void ViewSelected()
    {
        if (Selected is not { } v) return;
        if (!v.IsPublished)
        {
            MessageBox.Show(this, "The viewer shows published views only (no owners) in this spike.", "View",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        new ViewerForm(_api, v.Code, v.Name).Show(this);
    }

    /// <summary>Themes, custom CSS and the loading image (M38). The preview shows the selected
    /// view, or the first published one.</summary>
    private void ShowOptions()
    {
        var preview = Selected?.Code ?? _list.Items.Cast<ListViewItem>().Select(i => (CustomViewInfo)i.Tag!).FirstOrDefault(v => v.IsPublished)?.Code;
        using var options = new OptionsForm(_api, preview);
        if (options.ShowDialog(this) == DialogResult.OK) _status.Text = "Options saved: pages opened from now on use them.";
    }

    private void OpenInBrowser()
    {
        if (Selected is { } v)
            Process.Start(new ProcessStartInfo(_api.ViewerUrl(v.Code).ToString()) { UseShellExecute = true });
    }

    private async Task Run(string what, Func<Task> action)
    {
        _status.Text = what + "…";
        UseWaitCursor = true;
        try { await action(); }
        catch (Exception ex) { _status.Text = "Failed"; Log.Error(what, ex); MessageBox.Show(this, ex.Message, what, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        finally { UseWaitCursor = false; }
    }

    private string? Prompt(string title, string label)
    {
        using var f = new Form { Text = title, Width = 380, Height = 150, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false };
        var lbl = new Label { Text = label, Left = 12, Top = 16, AutoSize = true };
        var box = new TextBox { Left = 12, Top = 38, Width = 340 };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Left = 196, Top = 72, Width = 75 };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Left = 277, Top = 72, Width = 75 };
        f.Controls.AddRange([lbl, box, ok, cancel]);
        f.AcceptButton = ok;
        f.CancelButton = cancel;
        return f.ShowDialog(this) == DialogResult.OK ? box.Text.Trim() : null;
    }
}
