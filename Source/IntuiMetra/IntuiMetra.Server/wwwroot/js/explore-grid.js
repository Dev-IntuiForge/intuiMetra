// A Data Set's results (M48, M68): a DevExtreme grid or pivot over the rows a query returned. Explore
// and the viewer both use it. The layout (columns, grouping, filters, sorting, pivot fields) is
// DevExtreme's own state, saved as one of a Data Set's layouts.
//   const g = IntuiMetraExploreGrid.create(host, { onChange, onExported, view, readDetails, mainOnly });
//       view(): the main rows' database view, for the captions it has of its own (captions.js)
//       readDetails({ columns, rows, parts, layout }) -> [{ id, columns: [{ name }], rows }]: every detail of these main
//           rows, for Excel; mainOnly(): whether to leave them out
//       onExported({ name, rows, details, error }): what an Excel file holds, or why there isn't one
//   g.show(result, layout?, showNew?, parts?)   result = { columns: [{ name, dataType }], rows: [[...]] }
//       parts: the details each row opens to, [{ id, name, view, links: [{ from, to }], columns, load(values), parts }]
//       -> { missing, added, lostTotals }: columns the layout uses that aren't there, those it doesn't know, and
//          the columns whose calculated total no longer works
//   g.layout()                -> { mode, grid, pivot, totals, captions, details: { id: state } }
//   g.setMode('grid' | 'pivot'); g.exportExcel(name)
window.IntuiMetraExploreGrid = (function () {
    'use strict';

    // Column names become field names; a repeated name gets a suffix so every column shows. The caption is the
    // layout's own, or the default one for the column (usual), or its name.
    function fieldsOf(columns, usual, own) {
        const seen = new Map();
        return columns.map(c => {
            const n = (seen.get(c.name) || 0) + 1;
            seen.set(c.name, n);
            const field = n === 1 ? c.name : `${c.name}_${n}`, plain = usual?.(c.name) || c.name;
            return { field, name: c.name, usual: plain, caption: own && Object.hasOwn(own, field) ? own[field] : plain, own: own && Object.hasOwn(own, field) ? own[field] : '', dataType: c.dataType };
        });
    }

    const columnsOf = fields => fields.map(f => ({ dataField: f.field, caption: f.caption, dataType: f.dataType,
        format: f.dataType === 'date' ? 'shortDate' : f.dataType === 'datetime' ? 'shortDateShortTime' : undefined }));

    function rowsOf(fields, rows, raw) {
        return rows.map(r => {
            const o = {};
            raw?.set(o, Object.fromEntries(fields.map((f, i) => [f.field, r[i]])));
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
        const gridEl = host.querySelector('.xg-grid'), pivotEl = host.querySelector('.xg-pivot');
        let mode = 'grid', fields = [], data = [], grid = null, pivot = null, pivotSource = null;
        let restoring = false;
        let parts = [], states = {};            // the details, and how each one's columns are set, by its id
        let raw = new WeakMap();                // a row as it came: its links are looked up with that, not with dates made of it
        let read = new WeakMap();               // a row's details once read, as scrolling away and back builds them again
        const live = new Set();                 // the detail grids open now
        let captions = {};                      // the captions this layout gives the main columns
        let totals = {};                        // the totals someone has changed, by column (totals.js)
        const changed = () => { if (!restoring) opts.onChange?.(); };

        function makeGrid() {
            grid = new DevExpress.ui.dxDataGrid(gridEl, {
                dataSource: data,
                columns: columnsOf(fields),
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
                masterDetail: detailsOf(parts),
                summary: IntuiMetraTotals.summary(fields, totals),
                onContextMenuPreparing: e => {
                    // A total's own menu, the same from the bottom row or a group's: one choice for both.
                    if (e.target === 'header') return captionItem(e, e.column?.dataField, fields, opts.view?.(), recaption);
                    const el = e.targetElement?.get ? e.targetElement.get(0) : e.targetElement;
                    const group = e.row?.rowType === 'group' || !!el?.closest?.('.dx-group-row');   // the grid doesn't always say
                    if (e.target !== 'footer' && !group || !e.column?.dataField || group && e.column.groupIndex >= 0) return;
                    const items = IntuiMetraTotals.menu(fields, totals, e.column.dataField, all => {
                        totals = all;
                        grid.option('summary', IntuiMetraTotals.summary(fields, totals));
                        changed();
                    });
                    if (group && e.items?.length) items[0].beginGroup = true;
                    e.items = [...(group && e.items || []), ...items];
                },
                export: { enabled: true, formats: ['xlsx'] },
                onOptionChanged: e => { if (/^(columns|filterValue|searchPanel|grouping|sorting)/.test(e.fullName)) changed(); },
                onExporting: e => {
                    e.cancel = true;
                    exportExcel(opts.name?.() || 'Data Set');
                },
            });
        }

        // ---- captions: in the layout, over the default ----
        const usualIn = view => name => intuiMetraCaptions.usual(name, view);

        // Every caption the field has, or a new one. A file needs to tell its columns apart, by what each is
        // called here or by its own name.
        function captionItem(e, field, own, view, change) {
            const f = own.find(x => x.field === field);
            if (!f) return;
            const check = text => {
                const same = text && own.find(x => x !== f && [x.caption, x.own || x.field].some(n => n.toLowerCase() === text.toLowerCase()));
                return same ? `${same.field} is already called that. Choose another caption.` : null;
            };
            (e.items ||= []).push({ text: 'Caption…', beginGroup: e.items.length > 0, onItemClick: () => setTimeout(() => intuiMetraCaptions.pick({
                column: f.name, view, own: f.own, check, note: 'Files that automation tasks send use a caption chosen here, once the layout is saved. Otherwise they use the field name.',
                choose: text => check(text) || (change(f, text), null)
            })) });
        }

        // '': back to the default, which may just have been changed.
        function recaption(f, text) {
            if (text) captions[f.field] = text; else delete captions[f.field];
            let again = false;
            for (const x of fields) {
                x.usual = usualIn(opts.view?.())(x.name) || x.name;
                x.own = captions[x.field] || '';
                const now = Object.hasOwn(captions, x.field) ? captions[x.field] : x.usual;
                if (now === x.caption) continue;
                x.caption = now;
                grid.columnOption(x.field, 'caption', now);
                pivotSource.fields().forEach((p, i) => { if (p.dataField === x.field) pivotSource.field(i, { caption: pivotName(p) }); });
                again = true;
            }
            if (again) pivotSource.load();
            changed();
        }

        // ---- details: each row opens to its own, and theirs in turn ----
        const detailsOf = list => list.length ? { enabled: true, template: (el, info) => showDetails(el.get ? el.get(0) : el, info.data, list) } : { enabled: false };

        function showDetails(el, row, list) {
            el.classList.add('xg-details');
            for (const part of list) {
                const box = document.createElement('div');
                box.className = 'xg-detail';
                box.innerHTML = '<div class="xg-detail-wait"></div><div class="xg-detail-grid"></div>';
                el.append(box);
                const wait = box.firstChild, say = text => { wait.textContent = `${part.name}: ${text}`; };
                say('reading…');
                let known = read.get(row);
                if (!known) read.set(row, known = {});
                const values = part.links.map(l => raw.get(row)?.[l.from]);
                (known[part.id] ||= values.some(v => v == null) ? Promise.resolve({ columns: part.columns, rows: [] }) : part.load(values)).then(async result => {
                    // A row scrolled back to is built before it's on the page, and its rows are here already.
                    for (let i = 0; i < 40 && !box.isConnected; i++) await new Promise(r => setTimeout(r, 25));
                    if (!box.isConnected) return;
                    if (!result.rows.length) return say('none');
                    wait.remove();
                    makeDetail(box.lastChild, part, result);
                }).catch(e => { delete known[part.id]; say(e.message); });
            }
        }

        function makeDetail(el, part, result) {
            const own = fieldsOf(result.columns, usualIn(part.view), states[part.id]?.captions), links = new Set(part.links.map(l => l.to));
            const mine = { id: part.id, quiet: true, grid: null, own, usual: usualIn(part.view) };
            const count = result.rows.length.toLocaleString();
            mine.grid = new DevExpress.ui.dxDataGrid(el, {
                dataSource: rowsOf(own, result.rows, raw),
                columns: columnsOf(own).map(c => ({ ...c, visible: !links.has(c.dataField) })),
                showBorders: true, showRowLines: false, columnAutoWidth: true,
                allowColumnReordering: true, allowColumnResizing: true, columnResizingMode: 'widget',
                columnChooser: { enabled: true, mode: 'select' },
                headerFilter: { visible: true }, filterSyncEnabled: true,
                sorting: { mode: 'multiple' },
                scrolling: { mode: 'standard' }, paging: { enabled: false },
                toolbar: { items: [{ location: 'before', text: `${part.name} (${result.truncated ? 'first ' : ''}${count})` }, 'columnChooserButton'] },
                masterDetail: detailsOf(part.parts || []),
                onContextMenuPreparing: e => { if (e.target === 'header') captionItem(e, e.column?.dataField, own, part.view, (f, text) => recaptionDetail(mine, f, text)); },
                onOptionChanged: e => { if (!mine.quiet && /^(columns|filterValue|sorting)/.test(e.fullName)) { clearTimeout(mine.timer); mine.timer = setTimeout(() => keep(mine), 0); } },
                onDisposing: () => { clearTimeout(mine.timer); live.delete(mine); },
            });
            if (states[part.id]) mine.grid.state(structuredClone(states[part.id]));
            live.add(mine);
            settle(mine);
        }
        const settle = mine => { mine.quiet = true; clearTimeout(mine.settling); mine.settling = setTimeout(() => { mine.quiet = false; }, 100); };

        // One detail's columns are the same in every row: a change in one goes to the others that are open.
        function keep(mine) {
            const { columns, filterValue } = mine.grid.state();
            const named = states[mine.id]?.captions;
            states[mine.id] = { columns, filterValue: filterValue ?? null, ...(named && Object.keys(named).length ? { captions: named } : {}) };
            for (const other of live) if (other !== mine && other.id === mine.id) { settle(other); other.grid.state(structuredClone(states[mine.id])); }
            changed();
        }

        function recaptionDetail(mine, f, text) {
            const named = { ...states[mine.id]?.captions };
            if (text) named[f.field] = text; else delete named[f.field];
            (states[mine.id] ||= {}).captions = named;
            for (const other of live) if (other.id === mine.id) {
                settle(other);
                for (const x of other.own) {
                    x.usual = other.usual(x.name) || x.name;
                    x.own = named[x.field] || '';
                    const now = Object.hasOwn(named, x.field) ? named[x.field] : x.usual;
                    if (now !== x.caption) { x.caption = now; other.grid.columnOption(x.field, 'caption', now); }
                }
            }
            keep(mine);
        }

        // A field's own menu, on the pivot or in its list; a date's year and month go by the date.
        const pivotCaption = e => { if (e.field?.dataField) captionItem(e, e.field.dataField, fields, opts.view?.(), recaption); };

        // A date has more fields under it, its year and month, named after it.
        const pivotName = p => {
            const f = fields.find(x => x.field === p.dataField), part = p.groupIndex !== undefined && p.groupInterval;
            return f && part ? `${f.caption} ${String(part)[0].toUpperCase()}${String(part).slice(1)}` : f?.caption ?? p.caption;
        };

        function makePivot() {
            // A plain start: the first text column as rows, the numbers as values. Users rearrange it.
            const firstText = fields.find(f => f.dataType === 'string');
            pivotSource = new DevExpress.data.PivotGridDataSource({
                fields: fields.map(f => f.dataType === 'number'
                    ? { dataField: f.field, caption: f.caption, dataType: 'number', summaryType: 'sum', format: '#,##0.##', area: 'data' }
                    : { dataField: f.field, caption: f.caption, dataType: f.dataType === 'datetime' ? 'date' : f.dataType,
                        area: f === firstText ? 'row' : undefined }),
                store: data,
                onFieldsPrepared: all => all.forEach(p => { if (p.groupIndex !== undefined && p.groupInterval) p.caption = pivotName(p); }),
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
                onContextMenuPreparing: pivotCaption,
                fieldPanel: { visible: true, showDataFields: true, showRowFields: true, showColumnFields: true, showFilterFields: true },
                fieldChooser: { enabled: true, applyChangesMode: 'instantly' },
                export: { enabled: true },
                onExporting: e => { e.cancel = true; exportExcel(opts.name?.() || 'Data Set'); },
            });
            new DevExpress.ui.dxPivotGridFieldChooser(pivotEl.querySelector('.xg-chooser'), {
                dataSource: pivotSource, height: '100%', layout: 2, applyChangesMode: 'instantly', onContextMenuPreparing: pivotCaption,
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
            live.clear();
        }

        const names = f => !Array.isArray(f) ? [] : typeof f[0] === 'string' && f[0] !== '!' ? [f[0]] : f.flatMap(names);
        // One grid's saved state, for the columns there are now. A detail's name goes with its columns' names.
        function fitGrid(g, own, showNew, missing, added, name) {
            const have = new Set(own.map(f => f.field)), tell = n => name ? `${n} in ${name}` : n;
            if (Array.isArray(g?.columns)) {
                for (const c of g.columns) if (c.dataField && !have.has(c.dataField) && (c.visible !== false || c.groupIndex >= 0 || c.sortOrder)) missing.add(tell(c.dataField));
                g.columns = g.columns.filter(c => !c.dataField || have.has(c.dataField));
                const known = new Set(g.columns.map(c => c.dataField));
                let next = Math.max(-1, ...g.columns.map(c => c.visibleIndex ?? -1)) + 1;
                for (const f of own) if (!known.has(f.field)) { added.add(tell(f.field)); g.columns.push({ dataField: f.field, name: f.field, dataType: f.dataType, visible: !!showNew, visibleIndex: next++ }); }
            }
            const lost = names(g?.filterValue).filter(n => !have.has(n));
            if (lost.length) { lost.forEach(n => missing.add(tell(n))); g.filterValue = null; }
            return have;
        }

        // The view and its layouts change apart from each other (M68): a layout loses what's no longer there, and
        // a column it doesn't know is added to it, hidden unless showNew.
        function fit(layout, showNew) {
            const out = structuredClone(layout), missing = new Set(), added = new Set(), p = out.pivot;
            const have = fitGrid(out.grid, fields, showNew, missing, added);
            if (Array.isArray(p?.fields)) {
                for (const f of p.fields) if (f.dataField && !have.has(f.dataField) && f.area) missing.add(f.dataField);
                p.fields = p.fields.filter(f => !f.dataField || have.has(f.dataField));
                const known = new Set(p.fields.map(f => f.dataField));
                for (const f of fields) if (!known.has(f.field)) p.fields.push({ dataField: f.field, area: null });
            }
            const here = (named, have) => Object.fromEntries(Object.entries(named || {}).filter(([n]) => have.has(n)));
            out.captions = here(out.captions, have);
            const each = list => { for (const x of list) { if (out.details?.[x.id]?.captions) out.details[x.id].captions = here(out.details[x.id].captions, new Set(fieldsOf(x.columns).map(f => f.field))); if (out.details?.[x.id]) fitGrid(out.details[x.id], fieldsOf(x.columns), showNew, missing, added, x.name); each(x.parts || []); } };
            let stops = missing.size ? ', or its automation tasks won’t run' : '';
            each(parts);
            if (!stops && missing.size) stops = ', or automation tasks that send those details won’t run';
            return { stops, layout: out, missing: [...missing], added: [...added] };
        }

        function show(result, layout, showNew, details) {
            restoring = true;
            dispose();
            parts = details || []; raw = new WeakMap(); read = new WeakMap();
            fields = fieldsOf(result.columns, usualIn(opts.view?.()), layout?.captions);
            data = rowsOf(fields, result.rows, raw);
            const fitted = layout ? fit(layout, showNew) : { missing: [], added: [] };
            ({ totals, lost: fitted.lostTotals } = IntuiMetraTotals.fit(fitted.layout?.totals, fields));
            captions = fitted.layout?.captions || {};
            makeGrid();
            makePivot();
            states = fitted.layout?.details || {};
            if (layout) apply(fitted.layout); else setMode(mode, true);
            setTimeout(() => { restoring = false; }, 0);
            return fitted;
        }

        function apply(layout) {
            restoring = true;
            try {
                if (layout.grid) grid?.state(layout.grid);
                if (layout.pivot) pivotSource?.state(layout.pivot);
            } catch (e) { console.warn('Data Sets: the saved layout did not fit these columns', e); }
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
            return { mode, grid: grid?.state() ?? null, pivot: pivotSource?.state() ?? null, ...(Object.keys(totals).length ? { totals: structuredClone(totals) } : {}), ...(Object.keys(captions).length ? { captions: { ...captions } } : {}), ...(Object.keys(states).length ? { details: structuredClone(states) } : {}) };
        }

        // The pivot, or the rows on the grid with a sheet for each detail (M75): of these rows, as they are filtered and searched.
        let exporting = false;
        async function exportExcel(name) {
            if (!window.ExcelJS || !window.saveAs) { alert('Excel export is not available (ExcelJS missing).'); return; }
            if (exporting) return;
            exporting = true;
            const file = (name || 'Data Set') + '.xlsx', list = mode === 'pivot' || !opts.readDetails || opts.mainOnly?.() ? [] : flat(parts);
            try {
                const workbook = new ExcelJS.Workbook(), taken = new Set();
                const sheetName = text => {
                    const clean = String(text).replace(/[\\/?*[\]:]/g, ' ').replace(/^'+|'+$/g, '').trim() || 'Data';
                    let n = clean.slice(0, 31).trim();
                    for (let i = 2; taken.has(n.toLowerCase()); i++) n = clean.slice(0, 31 - ` (${i})`.length).trim() + ` (${i})`;
                    taken.add(n.toLowerCase());
                    return n;
                };
                const sheets = list.map(p => sheetName(p.name));   // the details keep their names, as in a task's file
                const sheet = workbook.addWorksheet(sheetName(name || 'Data Set'));
                let rows = null;
                if (mode === 'pivot') await DevExpress.excelExporter.exportPivotGrid({ component: pivot, worksheet: sheet });
                else {
                    const at = new Map();   // the sheet's row, and the grid's row that is in it
                    let head = 0;
                    await DevExpress.excelExporter.exportDataGrid({ component: grid, worksheet: sheet, autoFilterEnabled: true, customizeCell: ({ gridCell, excelCell }) => {
                        if (gridCell.rowType === 'data') at.set(Number(excelCell.row), gridCell.data);
                        else if (gridCell.rowType === 'header') head = Number(excelCell.row);
                    } });
                    rows = at.size;
                    if (list.length) await addDetails(workbook, sheet, sheets, list, at, head);
                }
                const buffer = await workbook.xlsx.writeBuffer();
                saveAs(new Blob([buffer], { type: 'application/octet-stream' }), file);
                opts.onExported?.({ name: file, rows, details: list.map(p => p.name) });
            } catch (e) { opts.onExported?.({ name: file, error: e }); }
            finally { exporting = false; }
        }

        const flat = list => list.flatMap(p => [p, ...flat(p.parts || [])]);

        // A sheet for each detail, under the captions on screen. The columns that link them are on both sheets, though hidden here.
        async function addDetails(workbook, sheet, sheets, list, at, head) {
            const from = [...new Set(parts.flatMap(p => p.links.map(l => l.from)))].map(n => fields.find(f => f.field === n)).filter(Boolean);
            const main = [...at.values()].map(r => from.map(f => raw.get(r)?.[f.field] ?? null));
            // A browser can't hold a whole number this long exactly, so it would find no details and say nothing.
            const long = from.find((f, i) => main.some(r => typeof r[i] === 'number' && Math.abs(r[i]) > Number.MAX_SAFE_INTEGER));
            if (long) throw new Error(`${long.field} links the details and holds numbers too long for this page. Make it text in the SQL of both, with ::text.`);
            const read = await opts.readDetails({ columns: from.map(f => ({ name: f.field, type: f.dataType, dataType: f.dataType })), rows: main, parts, layout: layout() });
            const hidden = from.filter(f => !grid.columnOption(f.field, 'visible') || grid.columnOption(f.field, 'groupIndex') >= 0);
            let next = sheet.columnCount;
            for (const f of hidden) {
                const title = sheet.getCell(head, ++next), like = sheet.getCell(head, 1);
                title.value = f.caption;
                title.style = like.style;
                sheet.getColumn(next).width = 18;
                for (const [n, r] of at) sheet.getCell(n, next).value = linkValue(raw.get(r)?.[f.field]);
            }
            for (const [i, part] of list.entries()) {
                const got = read.find(x => x.id === part.id), own = fieldsOf(part.columns, usualIn(part.view), states[part.id]?.captions);
                const shown = got.columns.map(c => own.find(f => f.field === c.name)), links = new Set(part.links.map(l => l.to));
                for (const inner of part.parts || []) inner.links.forEach(l => links.add(l.from));
                const host = document.createElement('div');
                let made;
                try {
                    await new Promise((ready, failed) => {
                        made = new DevExpress.ui.dxDataGrid(host, {
                            dataSource: rowsOf(shown, got.rows), columns: columnsOf(shown), height: 100, scrolling: { mode: 'virtual' }, paging: { enabled: false },
                            sorting: { mode: 'none' }, onContentReady: () => ready(), onDataErrorOccurred: e => failed(e.error),
                        });
                    });
                    await DevExpress.excelExporter.exportDataGrid({ component: made, worksheet: workbook.addWorksheet(sheets[i]), autoFilterEnabled: true, customizeCell: ({ gridCell, excelCell }) => {
                        if (gridCell.rowType === 'data' && links.has(gridCell.column.dataField)) excelCell.value = linkValue(gridCell.value, excelCell.value);
                    } });
                } finally { made?.dispose(); }
            }
        }
        // Excel keeps 15 digits of a number: a longer one is text on both sheets, so it still finds its rows.
        const linkValue = (v, usual = v) => typeof v === 'number' && String(v).replace(/\D/g, '').length > 15 ? String(v) : usual ?? null;

        return {
            show, apply, layout, setMode, exportExcel,
            get mode() { return mode; },
            get rowCount() { return data.length; },
            clear() { dispose(); fields = []; data = []; parts = []; states = {}; totals = {}; captions = {}; },
            refresh() { (mode === 'grid' ? grid : pivot)?.updateDimensions?.(); },
        };
    }

    return { create };
})();
