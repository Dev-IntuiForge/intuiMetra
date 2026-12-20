// Explore's results (M48): a DevExtreme grid or pivot over the rows a query returned. Explore
// and the viewer both use it. The layout (columns, grouping, filters, sorting, pivot fields) is
// DevExtreme's own state, saved with an Explore Custom View as JSON.
//   const g = IntuiMetraExploreGrid.create(host, { onChange });
//   g.show(result, layout?)   result = { columns: [{ name, dataType }], rows: [[...]] }
//   g.layout()                -> { mode, grid, pivot }
//   g.setMode('grid' | 'pivot'); g.exportExcel(name)
window.IntuiMetraExploreGrid = (function () {
    'use strict';

    // Column names become field names; a repeated name gets a suffix so every column shows.
    function fieldsOf(columns) {
        const seen = new Map();
        return columns.map(c => {
            const n = (seen.get(c.name) || 0) + 1;
            seen.set(c.name, n);
            return { field: n === 1 ? c.name : `${c.name}_${n}`, caption: c.name, dataType: c.dataType };
        });
    }

    function rowsOf(fields, rows) {
        return rows.map(r => {
            const o = {};
            fields.forEach((f, i) => {
                const v = r[i];
                o[f.field] = v != null && (f.dataType === 'date' || f.dataType === 'datetime') ? new Date(f.dataType === 'date' ? v + 'T00:00:00' : v) : v;
            });
            return o;
        });
    }

    // Dates and numbers in the user's own format (e.g. 20/12/2026 in New Zealand).
    try { DevExpress.localization.locale(navigator.language); } catch { }

    function create(host, opts) {
        opts = opts || {};
        host.classList.add('xg');
        host.innerHTML = '<div class="xg-grid"></div><div class="xg-pivot" hidden><div class="xg-chooser"></div><div class="xg-pivot-grid"></div></div>';
        if (opts.noChooser) host.classList.add('xg-no-chooser');
        const gridEl = host.querySelector('.xg-grid'), pivotEl = host.querySelector('.xg-pivot');
        let mode = 'grid', fields = [], data = [], grid = null, pivot = null, pivotSource = null;
        let restoring = false;
        const changed = () => { if (!restoring) opts.onChange?.(); };

        function makeGrid() {
            grid = new DevExpress.ui.dxDataGrid(gridEl, {
                dataSource: data,
                columns: fields.map(f => ({ dataField: f.field, caption: f.caption, dataType: f.dataType,
                    format: f.dataType === 'date' ? 'shortDate' : f.dataType === 'datetime' ? 'shortDateShortTime' : undefined })),
                height: '100%',
                showBorders: true,
                showRowLines: false,
                rowAlternationEnabled: true,
                columnAutoWidth: true,
                allowColumnReordering: true,
                allowColumnResizing: true,
                columnResizingMode: 'widget',
                columnChooser: { enabled: true, mode: 'select' },
                groupPanel: { visible: true },
                grouping: { contextMenuEnabled: true, autoExpandAll: false },
                filterRow: { visible: true },
                headerFilter: { visible: true },
                filterPanel: { visible: true },
                searchPanel: { visible: true, width: 200 },
                sorting: { mode: 'multiple' },
                scrolling: { mode: 'virtual' },
                paging: { enabled: false },
                summary: {
                    totalItems: [{ column: fields[0]?.field, summaryType: 'count', displayFormat: '{0} rows' }]
                        .concat(fields.filter(f => f.dataType === 'number').map(f => ({ column: f.field, summaryType: 'sum', displayFormat: '{0}', valueFormat: '#,##0.##' }))),
                    groupItems: [{ summaryType: 'count', displayFormat: '{0} rows' }]
                        .concat(fields.filter(f => f.dataType === 'number').map(f => ({ column: f.field, summaryType: 'sum', displayFormat: '{0}', valueFormat: '#,##0.##', alignByColumn: true, showInGroupFooter: false }))),
                },
                export: { enabled: true, formats: ['xlsx'] },
                onOptionChanged: e => { if (/^(columns|filterValue|searchPanel|grouping|sorting)/.test(e.fullName)) changed(); },
                onExporting: e => {
                    e.cancel = true;
                    exportExcel(opts.name?.() || 'IntuiMetra Explore');
                },
            });
        }

        function makePivot() {
            // A plain start: the first text column as rows, the numbers as values. Users rearrange it.
            const firstText = fields.find(f => f.dataType === 'string');
            pivotSource = new DevExpress.data.PivotGridDataSource({
                fields: fields.map(f => f.dataType === 'number'
                    ? { dataField: f.field, caption: f.caption, dataType: 'number', summaryType: 'sum', format: '#,##0.##', area: 'data' }
                    : { dataField: f.field, caption: f.caption, dataType: f.dataType === 'datetime' ? 'date' : f.dataType,
                        area: f === firstText ? 'row' : undefined }),
                store: data,
                onChanged: changed,
            });
            pivot = new DevExpress.ui.dxPivotGrid(pivotEl.querySelector('.xg-pivot-grid'), {
                dataSource: pivotSource,
                height: '100%',
                showBorders: true,
                allowSorting: true,
                allowFiltering: true,
                allowSortingBySummary: true,
                allowExpandAll: true,
                fieldPanel: { visible: true, showDataFields: true, showRowFields: true, showColumnFields: true, showFilterFields: true },
                fieldChooser: { enabled: true, applyChangesMode: 'instantly' },
                export: { enabled: true },
                onExporting: e => { e.cancel = true; exportExcel(opts.name?.() || 'IntuiMetra Explore'); },
            });
            new DevExpress.ui.dxPivotGridFieldChooser(pivotEl.querySelector('.xg-chooser'), {
                dataSource: pivotSource, height: '100%', layout: 2, applyChangesMode: 'instantly',
                texts: { allFields: 'Fields', columnFields: 'Columns', rowFields: 'Rows', dataFields: 'Values', filterFields: 'Filters' },
            });
        }

        function dispose() {
            for (const el of [gridEl, pivotEl.querySelector('.xg-pivot-grid'), pivotEl.querySelector('.xg-chooser')]) {
                const inst = DevExpress.ui.dxDataGrid.getInstance(el) || DevExpress.ui.dxPivotGrid.getInstance(el) || DevExpress.ui.dxPivotGridFieldChooser.getInstance(el);
                inst?.dispose();
                el.replaceChildren();
            }
            grid = pivot = pivotSource = null;
        }

        function show(result, layout) {
            restoring = true;
            dispose();
            fields = fieldsOf(result.columns);
            data = rowsOf(fields, result.rows);
            makeGrid();
            makePivot();
            if (layout) apply(layout); else setMode(mode, true);
            setTimeout(() => { restoring = false; }, 0);
        }

        function apply(layout) {
            restoring = true;
            try {
                if (layout.grid) grid?.state(layout.grid);
                if (layout.pivot) pivotSource?.state(layout.pivot);
            } catch (e) { console.warn('Explore: the saved layout did not fit these columns', e); }
            setMode(layout.mode || 'grid', true);
            setTimeout(() => { restoring = false; }, 0);
        }

        function setMode(m, quiet) {
            mode = m === 'pivot' ? 'pivot' : 'grid';
            gridEl.hidden = mode !== 'grid';
            pivotEl.hidden = mode !== 'pivot';
            (mode === 'grid' ? grid : pivot)?.repaint?.();
            if (!quiet) changed();
        }

        function layout() {
            return { mode, grid: grid?.state() ?? null, pivot: pivotSource?.state() ?? null };
        }

        async function exportExcel(name) {
            if (!window.ExcelJS || !window.saveAs) { alert('Excel export is not available (ExcelJS missing).'); return; }
            const workbook = new ExcelJS.Workbook();
            const sheet = workbook.addWorksheet((name || 'Explore').replace(/[\\/?*[\]:]/g, ' ').slice(0, 31));
            if (mode === 'pivot') await DevExpress.excelExporter.exportPivotGrid({ component: pivot, worksheet: sheet });
            else await DevExpress.excelExporter.exportDataGrid({ component: grid, worksheet: sheet, autoFilterEnabled: true });
            const buffer = await workbook.xlsx.writeBuffer();
            saveAs(new Blob([buffer], { type: 'application/octet-stream' }), (name || 'Explore') + '.xlsx');
        }

        return {
            show, apply, layout, setMode, exportExcel,
            get mode() { return mode; },
            get rowCount() { return data.length; },
            clear() { dispose(); fields = []; data = []; },
            refresh() { (mode === 'grid' ? grid : pivot)?.updateDimensions?.(); },
        };
    }

    return { create };
})();
