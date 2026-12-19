namespace IntuiMetra.Central;

/// <summary>
/// The IntuiMetra logo across the top of Central's main window, with "Central" and the
/// server it talks to. The logo comes from the server's own image folder (one copy).
/// </summary>
internal sealed class BrandHeader : Control
{
    private static Image? _logo;
    private readonly string _server;

    public BrandHeader(string server)
    {
        _server = server;
        Dock = DockStyle.Top;
        BackColor = Color.White;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        Height = Scale(76);
        AccessibleRole = AccessibleRole.Graphic;
        AccessibleName = "IntuiMetra Central";
    }

    private int Scale(int px) => (int)Math.Round(px * DeviceDpi / 96.0);

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        Height = Scale(76);
    }

    private static Image? Logo
    {
        get
        {
            if (_logo is not null) return _logo;
            using var s = typeof(BrandHeader).Assembly.GetManifestResourceStream("IntuiMetra.Central.intuimetra-logo.png");
            return _logo = s is null ? null : Image.FromStream(s);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;
        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;

        var pad = Scale(8);
        var x = Scale(12);
        if (Logo is { } logo)
        {
            var h = Height - 2 * pad;
            var w = (int)Math.Round(h * (double)logo.Width / logo.Height);
            g.DrawImage(logo, new Rectangle(x, pad, w, h));
            x += w + Scale(14);
        }

        // "Central" in the logo's slate, then the server underneath in grey.
        using var titleFont = new Font("Segoe UI Semibold", 20f, FontStyle.Regular, GraphicsUnit.Point);
        using var subFont = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
        var titleSize = TextRenderer.MeasureText(g, "Central", titleFont);
        var subSize = TextRenderer.MeasureText(g, _server, subFont);
        var top = (Height - titleSize.Height - subSize.Height + Scale(4)) / 2;
        TextRenderer.DrawText(g, "Central", titleFont, new Point(x, top), Color.FromArgb(0x3C, 0x4B, 0x5E));
        TextRenderer.DrawText(g, _server, subFont, new Point(x + Scale(2), top + titleSize.Height - Scale(4)), Color.FromArgb(0x6B, 0x78, 0x86));

        using var line = new Pen(Color.FromArgb(0xE1, 0xE6, 0xEC));
        g.DrawLine(line, 0, Height - 1, Width, Height - 1);
    }
}
