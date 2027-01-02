// PDF from the browser (§5.1a). DevExpress's own export does the work: it sends what is on screen
// (filters, selections, drill-down and each grid's column filters and sorting) and the server adds
// the footer. This sets the defaults it starts from, and prints the dashboard.
window.intuiMetraPdf = (function () {
    // A4 at 96 dpi less DevExpress's one-inch margins.
    const portraitWidth = 794 - 2 * 96;
    // Its export text is Tahoma 8.25pt (11px); the gap is the cell's padding.
    const cellFont = '11px Tahoma', cellGap = 12;
    // DevExpress 25.2.12's browser code sends the paper size by name, but its server reads PaperKindId,
    // so its own Size setting did nothing and every page came out as Letter. Sent as well until it's fixed.
    const paperIds = { Letter: 1, Legal: 5, Executive: 7, A3: 8, A4: 9, A5: 11 };
    let ruler = null, showing = null;

    function textWidth(text) {
        ruler ??= document.createElement('canvas').getContext('2d');
        ruler.font = cellFont;
        return ruler.measureText(text).width;
    }

    // The width the columns need to be read without squeezing, from the headings and rows drawn now.
    function neededWidth(...roots) {
        const widest = [];
        for (const row of roots.flatMap(r => r ? [...r.querySelectorAll('tr')] : [])) {
            // Not a row of plain cells: a spanning heading, or a pivot's outer table.
            if (row.querySelector('table, [colspan]:not([colspan="1"])')) continue;
            [...row.children].forEach((cell, i) => {
                const text = cell.innerText.trim();
                if (text) widest[i] = Math.max(widest[i] || 0, textWidth(text) + cellGap);
            });
        }
        return widest.reduce((sum, w) => sum + (w || 0), 0);
    }

    // Grids and pivots: portrait when the columns fit it. DevExpress turns the page for charts, maps
    // and whole dashboards itself. Cards print as arranged on screen, so by their width there; pies and
    // gauges fill the page's width, and portrait leaves room for the filters under them.
    const elementOf = itemName => document.querySelector('[data-layout-item-name="' + CSS.escape(itemName) + '"]');
    function layoutFor(control, itemName) {
        const element = elementOf(itemName);
        if (!element) return 'Portrait';
        const part = css => element.querySelector(css);
        const isCard = control.dashboard().findItem(itemName)?.itemType() === 'Card';
        const width = part('.dx-pivotgrid') ? neededWidth(part('.dx-area-row-cell')) + neededWidth(part('.dx-area-column-cell'), part('.dx-area-data-cell'))
            : part('.dx-datagrid') ? neededWidth(part('.dx-datagrid'))
            : isCard ? element.offsetWidth : 0;
        return width > portraitWidth ? 'Landscape' : 'Portrait';
    }

    // Whether a whole dashboard's filters need listing. Filter elements print with their value, so
    // only a selection made elsewhere (a grid row, a chart bar) does: the list takes a page of its own.
    const showTheirValue = ['ComboBox', 'ListBox', 'TreeView', 'RangeFilter', 'DateFilter'];
    function hiddenFilter(control) {
        const chosen = JSON.parse(control.getDashboardState() || '{}').Items || {};
        return control.dashboard().items().some(i =>
            (chosen[i.componentName()]?.MasterFilterValues || []).length > 0 && !showTheirValue.includes(i.itemType()));
    }

    // A whole dashboard prints as it is on screen, so a grid only prints the rows showing in it.
    const isTable = item => ['Grid', 'Pivot'].includes(item.itemType());

    // A view that is one grid or pivot (filter elements aside) is printed as that element: every row,
    // over as many pages as it takes. Returns its name.
    function onlyTable(control) {
        const shown = control.dashboard().items().filter(i => !showTheirValue.includes(i.itemType()));
        return shown.length === 1 && isTable(shown[0]) ? shown[0].componentName() : null;
    }

    // Whether a grid or pivot has rows that won't print. Printed rows are shorter than those on screen,
    // so more fit; but scrolled down, it prints from the first row showing.
    const printedRow = 18;
    function rowsLeftOut(control) {
        return control.dashboard().items().filter(isTable).some(i => {
            const element = elementOf(i.componentName());
            const row = element?.querySelector('.dx-data-row, .dx-area-data-cell tr');
            if (!row?.offsetHeight) return false;
            const headings = element.querySelector('.dx-datagrid-headers, .dx-area-column-cell')?.offsetHeight || 0;
            const printed = height => height * printedRow / row.offsetHeight;
            return [...element.querySelectorAll('.dx-scrollable-container')].some(c => c.scrollHeight > c.clientHeight + 2 &&
                (c.scrollTop > 2 || printed(c.scrollHeight + headings) > c.clientHeight + headings + 4));
        });
    }

    function attach(control) {
        const pdf = control.findExtension('dashboardExport'), service = control.remoteService;
        if (!pdf) return;
        pdf.setPdfExportOptions({
            PaperKind: 'A4', ExportParameters: true, DashboardAutomaticPageLayout: true, CardAutoArrangeContent: false,
            ChartAutomaticPageLayout: true, MapAutomaticPageLayout: true, RangeFilterAutomaticPageLayout: true, TreemapAutomaticPageLayout: true,
        });
        // Every export is sent by performPostback, which downloads the file.
        const send = service.performPostback;
        service.performPostback = function (url, args, ...rest) {
            const options = args?.DocumentOptions?.pdfExportOptions;
            if (options && !options.PaperKindId) options.PaperKindId = paperIds[options.PaperKind];
            // The server adds a note under the footer.
            if (args?.Mode === 'EntireDashboard' && !args.GroupName && rowsLeftOut(control))
                url += (url.includes('?') ? '&' : '?') + 'rowsLeftOut=true';
            if (!showing) return send.call(this, url, args, ...rest);
            showing(url, args);
            return { fail() { return this; } };
        };
        // The dialog opens with what suits the element (or the dashboard); the user can change it there.
        const startWith = (method, options) => {
            const show = pdf[method];
            if (show) pdf[method] = function (...args) {
                try { if (args.includes('PDF')) pdf.setPdfExportOptions(options(args[0])); }
                catch (e) { console.warn('IntuiMetra: PDF defaults not worked out', e); }
                return show.apply(this, args);
            };
        };
        startWith('_showExportDashboardItemDialog', name => ({ PageLayout: layoutFor(control, name), ExportFilters: true }));
        startWith('showExportDashboardDialog', () => ({ ExportFilters: hiddenFilter(control) }));
    }

    function save(url, name) {
        const link = document.createElement('a');
        link.href = url;
        link.download = name.replace(/[\\/:*?"<>|]/g, '_') + '.pdf';
        link.click();
    }

    // The dashboard as a PDF in its own tab, to look at and print. The tab opens on the click
    // itself (later, the browser would block it as a pop-up); where tabs are blocked it's downloaded.
    // IntuiMetra Central opens its window once the PDF is ready: WebView2 leaves Central's admin key
    // off a request sent just after a window opens, and the server refuses it.
    function print(control, name, done) {
        const pdf = control.findExtension('dashboardExport');
        const inCentral = window.intuiMetraCentral === true;
        const tab = inCentral ? null : window.open('', '_blank');
        if (tab) {
            tab.document.title = name;
            tab.document.body.textContent = imT`Preparing ${name}…`;
            tab.document.body.style.font = '14px "Segoe UI", sans-serif';
        }
        const fail = message => {
            if (tab && !tab.closed) tab.document.body.textContent = imT`The PDF could not be made: ${message}`;
            else alert(imT`The PDF could not be made: ${message}`);
        };
        showing = async (url, args) => {
            try {
                const r = await fetch(url, { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify(args) });
                if (!r.ok) {
                    const problem = await r.json().catch(() => ({}));
                    throw new Error(problem.error || problem.Message || imT`the server answered ${r.status}`);
                }
                const file = URL.createObjectURL(await r.blob());
                if (tab && !tab.closed) tab.location.replace(file);
                else if (!tab && !(inCentral && window.open(file, '_blank'))) save(file, name);
            } catch (e) { fail(e.message); }
            finally { done(); }
        };
        // exportToPdf sends before it returns, so only this one request is shown rather than downloaded.
        try {
            const table = onlyTable(control);
            if (table) pdf.exportDashboardItemToPdf(table, { PageLayout: layoutFor(control, table), ExportFilters: true }, name);
            else pdf.exportToPdf({ DashboardAutomaticPageLayout: true, ExportFilters: hiddenFilter(control) }, name);
        }
        catch (e) { fail(e.message); done(); }
        finally { showing = null; }
    }

    return { attach, print };
})();
