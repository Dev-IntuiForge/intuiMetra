using System.Diagnostics;

namespace IntuiMetra.Central;

/// <summary>Custom View list: New, Design, Publish, Open in browser. Double-click or Enter
/// opens the designer; right-click gives the same actions.</summary>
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

        _list.Columns.Add("Name", 280);
        _list.Columns.Add("Code", 200);
        _list.Columns.Add("Folder", 140);
        _list.Columns.Add("Published", 80);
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
        tools.Items.Add(new ToolStripButton("Publish", null, async (_, _) => await PublishSelected()));
        tools.Items.Add(new ToolStripButton("Open in browser", null, (_, _) => OpenInBrowser()));
        tools.Items.Add(new ToolStripSeparator());
        tools.Items.Add(new ToolStripButton("Refresh", null, async (_, _) => await LoadViews()));

        var statusStrip = new StatusStrip();
        statusStrip.Items.Add(_status);

        Controls.Add(_list);
        Controls.Add(tools);
        Controls.Add(statusStrip);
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
        var publish = new ToolStripMenuItem("Publish", null, async (_, _) => await PublishSelected());
        var open = new ToolStripMenuItem("Open in browser", null, (_, _) => OpenInBrowser());
        menu.Items.AddRange([design, publish, open, new ToolStripSeparator(),
            new ToolStripMenuItem("New…", null, async (_, _) => await NewView()),
            new ToolStripMenuItem("Refresh", null, async (_, _) => await LoadViews(Selected?.Code))]);
        // Item actions only when the right-click landed on a Custom View.
        menu.Opening += (_, _) =>
        {
            var hasView = Selected is not null;
            design.Enabled = publish.Enabled = hasView;
            open.Enabled = hasView && Selected!.IsPublished;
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
                var item = new ListViewItem([v.Name, v.Code, v.Folder ?? "", v.IsPublished ? "Yes" : "No", v.ModifiedLocal.ToString("yyyy-MM-dd HH:mm")]) { Tag = v };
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
        new DesignerForm(_api, code, name).Show(this);
    }

    private Task DesignSelected()
    {
        if (Selected is { } v)
        {
            Log.Write($"Design {v.Code}");
            new DesignerForm(_api, v.Code, v.Name).Show(this);
        }
        else
        {
            MessageBox.Show(this, "Select a Custom View first.", "Design", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        return Task.CompletedTask;
    }

    private async Task PublishSelected()
    {
        if (Selected is not { } v) return;
        await Run($"Publishing {v.Name}", () => _api.PublishAsync(v.Code));
        await LoadViews(v.Code);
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
