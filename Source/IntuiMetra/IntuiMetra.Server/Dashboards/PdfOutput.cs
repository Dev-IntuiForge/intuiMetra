using System.Drawing;
using System.Globalization;
using DevExpress.DashboardCommon;
using DevExpress.DashboardWeb;
using DevExpress.Drawing;
using DevExpress.Drawing.Printing;
using DevExpress.XtraPrinting;
using DevExpress.XtraReports.UI;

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
    public static void Apply(DashboardConfigurator configurator, Func<string, string?> viewName) =>
        configurator.CustomExport += (_, e) =>
        {
            // The same event serves image exports, which have no pages.
            if (e.ExportAction != DashboardExportAction.ExportToPdf) return;
            var name = viewName(e.DashboardId) ?? e.DashboardId ?? "";
            if (e.PdfOptions is { } pdf) pdf.DocumentOptions.Title = name;   // what a browser calls the PDF's tab
            AddFooter(e.Report, name, DateTime.Now);
        };

    /// <summary>A whole dashboard with nobody there to choose: DevExpress picks the orientation and fits it to the page.</summary>
    public static DashboardPdfExportOptions WholeDashboard() => new()
    {
        PaperKind = DXPaperKind.A4,
        DashboardAutomaticPageLayout = true,
        ShowTitle = DevExpress.Utils.DefaultBoolean.True,
    };

    /// <summary>View name left, date and time printed centre, page n of m right.</summary>
    private static void AddFooter(XtraReport report, string name, DateTime printed)
    {
        if (report.Bands[BandKind.BottomMargin] is not BottomMarginBand band)
            report.Bands.Add(band = new BottomMarginBand { HeightF = report.Margins.Bottom });

        var width = report.PageWidth - report.Margins.Left - report.Margins.Right;
        var top = Math.Min(20f, band.HeightF / 4);
        float side = width * 0.36f, middle = width - 2 * side;

        void Place(XRControl control, float left, float w, TextAlignment align)
        {
            band.Controls.Add(control);   // first: it takes the report's units from here
            control.BoundsF = new RectangleF(left, top, w, 18);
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
        Place(new XRLabel { Text = printed.ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture) }, side, middle, TextAlignment.TopCenter);
        Place(new XRPageInfo { PageInfo = PageInfo.NumberOfTotal, TextFormatString = "Page {0} of {1}" }, side + middle, side, TextAlignment.TopRight);
    }
}
