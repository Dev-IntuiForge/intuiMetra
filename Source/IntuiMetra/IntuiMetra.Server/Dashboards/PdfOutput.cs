using System.Drawing;
using System.Globalization;
using System.Xml.Linq;
using DevExpress.DashboardCommon;
using DevExpress.DashboardWeb;
using DevExpress.Drawing;
using DevExpress.Drawing.Printing;
using DevExpress.XtraPrinting;
using DevExpress.XtraReports.UI;
using static IntuiMetra.Server.Translations.Words;

namespace IntuiMetra.Server.Dashboards;

/// <summary>
/// IntuiMetra's PDF output (§5.1a): one footer and one set of defaults for every PDF, whether from an
/// element's own Export To menu, the viewer's print button or a scheduled job. They all go through a
/// configurator, so its export event is the one place the footer is added. DevExpress's own content is
/// untouched: the footer sits in the page's bottom margin. Until views have their own output settings
/// (M56), the paper is A4 and the footer is the same for all.
/// </summary>
internal static class PdfOutput
{
    public static void Apply(DashboardConfigurator configurator, Func<string, string?> viewName, Func<string, Period, string?> dates)
    {
        // The dates in use, as each request brings them: a configurator serves one request.
        Period? period = null;
        configurator.CustomParameters += (_, e) => period = DateRanges.From(e.Parameters);
        configurator.CustomExport += (_, e) =>
        {
            // The same event serves image exports, which have no pages.
            if (e.ExportAction != DashboardExportAction.ExportToPdf) return;
            var name = viewName(e.DashboardId) ?? e.DashboardId ?? "";
            if (e.PdfOptions is { } pdf) pdf.DocumentOptions.Title = name;   // what a browser calls the PDF's tab
            // Set by pdf-output.js: only the browser knows which rows were showing.
            var rowsLeftOut = new HttpContextAccessor().HttpContext?.Request.Query["rowsLeftOut"].ToString() == "true";
            Finish(e.Report, name, period is { } p && e.DashboardId is { } code ? dates(code, p) : null, rowsLeftOut);
        };
    }

    /// <summary>The footer, and the dates it covers.</summary>
    public static void Finish(XtraReport report, string name, string? dates, bool rowsLeftOut = false)
    {
        AddFooter(report, name, DateTime.Now, rowsLeftOut);
        if (dates is not null) AddDates(report, dates);
    }

    /// <summary>A whole dashboard with nobody there to choose: DevExpress picks the orientation and fits it to the page.</summary>
    public static DashboardPdfExportOptions WholeDashboard() => new()
    {
        PaperKind = DXPaperKind.A4,
        DashboardAutomaticPageLayout = true,
        ShowTitle = DevExpress.Utils.DefaultBoolean.True,
    };

    /// <summary>A view that is one grid or pivot (filter elements aside, as in pdf-output.js) is exported as
    /// that element, so every row prints. With no screen to measure, the orientation goes by the number of
    /// columns. Null: the whole dashboard, laid out as on screen.</summary>
    public static (string Item, DashboardPdfExportOptions Options)? OnlyTable(XDocument dashboard)
    {
        var shown = dashboard.Root?.Element("Items")?.Elements().Where(i => !FilterElements.Contains(i.Name.LocalName)).ToList();
        if (shown is not [var table] || table.Name.LocalName is not ("Grid" or "Pivot") || table.Attribute("ComponentName")?.Value is not { } item) return null;
        return (item, Element(table));
    }

    /// <summary>One element with nobody there to choose.</summary>
    public static DashboardPdfExportOptions Element(XElement item) => new()
    {
        PaperKind = DXPaperKind.A4,
        PageLayout = item.Name.LocalName == "Grid" && item.Element("GridColumns")?.Elements().Count() <= 5 ? DashboardExportPageLayout.Portrait : DashboardExportPageLayout.Landscape,
        ShowTitle = DevExpress.Utils.DefaultBoolean.True,
    };

    /// <summary>The dates it covers (M59), above the title: on paper nothing else says so.</summary>
    private static void AddDates(XtraReport report, string text)
    {
        if (report.Bands[BandKind.TopMargin] is not TopMarginBand band)
            report.Bands.Add(band = new TopMarginBand { HeightF = report.Margins.Top });
        var label = new XRLabel { Text = text };
        band.Controls.Add(label);   // first: it takes the report's units from here
        label.BoundsF = new RectangleF(0, Math.Max(0, band.HeightF - 24), report.PageWidth - report.Margins.Left - report.Margins.Right, 20);
        label.TextAlignment = TextAlignment.TopLeft;
        label.Font = new DXFont("Tahoma", 9);
        label.ForeColor = Color.DimGray;
        label.Borders = BorderSide.None;
        label.Padding = new PaddingInfo(0, 0, 0, 0);
        label.CanGrow = false;
        label.WordWrap = false;
    }

    private static readonly string[] FilterElements = ["ComboBox", "ListBox", "TreeView", "RangeFilter", "DateFilter"];

    /// <summary>View name left, date and time printed centre, page n of m right; under them, a note when
    /// a grid has more rows than the page shows.</summary>
    private static void AddFooter(XtraReport report, string name, DateTime printed, bool rowsLeftOut)
    {
        if (report.Bands[BandKind.BottomMargin] is not BottomMarginBand band)
            report.Bands.Add(band = new BottomMarginBand { HeightF = report.Margins.Bottom });

        var width = report.PageWidth - report.Margins.Left - report.Margins.Right;
        var top = Math.Min(20f, band.HeightF / 4);
        float side = width * 0.36f, middle = width - 2 * side;

        void Place(XRControl control, float left, float w, TextAlignment align, float down = 0)
        {
            band.Controls.Add(control);   // first: it takes the report's units from here
            control.BoundsF = new RectangleF(left, top + down, w, 18);
            control.TextAlignment = align;
            control.Font = new DXFont("Tahoma", 8);
            control.ForeColor = Color.DimGray;
            control.Borders = BorderSide.None;
            control.Padding = new PaddingInfo(0, 0, 0, 0);
            control.CanGrow = false;
            control.WordWrap = false;
        }

        Place(new XRLabel { Text = name, TextTrimming = DXStringTrimming.EllipsisCharacter }, 0, side, TextAlignment.TopLeft);
        // The month as a word: the same date to a reader in any country.
        Place(new XRLabel { Text = $"{Day(DateOnly.FromDateTime(printed))} {printed.ToString("HH:mm", CultureInfo.InvariantCulture)}" }, side, middle, TextAlignment.TopCenter);
        Place(new XRPageInfo { PageInfo = PageInfo.NumberOfTotal, TextFormatString = T("Page {0} of {1}") }, side + middle, side, TextAlignment.TopRight);
        if (rowsLeftOut)
            Place(new XRLabel { Text = T("Not all rows are shown. To print them all, use the grid's own Export To menu.") }, 0, width, TextAlignment.TopLeft, 18);
    }
}
