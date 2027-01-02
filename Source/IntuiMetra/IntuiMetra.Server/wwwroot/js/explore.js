// Data Sets (M48, M68, §4.9a): a view or SQL in an Ace editor, run read-only on the server, its rows in a
// DevExtreme grid or pivot (explore-grid.js) with named layouts. Saving keeps the SQL as one of the site's own
// views, report.ud_*. SQL that uses the date parameters itself stays in the Data Set. Details, such as an invoice's
// items, each have a tab with their own SQL, saved as report.det_*; a row of the grid opens to them.
(function () {
    'use strict';
    const $ = id => document.getElementById(id);
    const central = !!(window.chrome && window.chrome.webview);
    const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);

    let session = null;
    let current = null;          // the open Data Set, as a Custom View: { code, name, folder, owners }
    let main = null;             // its view: { name, own, readOnly, description, usedBy }; null when the SQL stays in the Data Set
    let layouts = [], layoutId = null, defaultLayout = null;
    let exportType = 'xlsx';     // what Export makes, and a new task's file starts as (M75)
    let dateColumn = '';         // what the dates apply to
    let lastRun = null;          // { result, partial }: partial when only the selected SQL was run
    let details = [];            // { id, name, parent ('' = the main rows), links: [{ from, to }], view, session, columns, sql }
    let level = '';              // the tab open now: a detail's id, or '' for the main rows
    let dirtySql = false, dirtyLayout = false;
    let errorMarker = null;

    async function call(method, url, body) {
        const r = await fetch(url, { method, headers: body ? { 'Content-Type': 'application/json' } : {}, body: body ? JSON.stringify(body) : undefined });
        if (r.status === 204) return null;
        const text = await r.text();
        let data = null;
        try { data = text ? JSON.parse(text) : null; } catch { data = text; }   // /api/manage answers refusals as text
        if (!r.ok) { const e = new Error(data?.error || (typeof data === 'string' && data) || r.statusText); e.data = data; e.status = r.status; throw e; }
        return data;
    }

    // ---- editor ----
    ace.config.set('basePath', '/lib/ace');
    const editor = ace.edit('editor', {
        mode: 'ace/mode/pgsql', fontSize: 13, showPrintMargin: false, wrap: false, tabSize: 4, useSoftTabs: true,
        enableBasicAutocompletion: true, enableLiveAutocompletion: true,
        theme: document.documentElement.dataset.imTone === 'dark' ? 'ace/theme/tomorrow_night' : 'ace/theme/sqlserver',
    });
    editor.setValue('-- Write a query over the report views and core tables, then press Ctrl+Enter.\n-- Select part of the text to run just that.\n', 1);
    // Each tab has a session of its own, with its own undo. The Data Set's own SQL is always the main one's, whichever is open.
    const mainLevel = { id: '', name: 'Main', session: editor.session };
    const mainSql = () => mainLevel.session.getValue();
    const setMainSql = text => mainLevel.session.setValue(text);
    const onEdit = () => { markDirty(); clearError(); showDates(); };
    editor.session.on('change', onEdit);
    editor.commands.addCommand({ name: 'run', bindKey: { win: 'Ctrl-Enter|F5', mac: 'Command-Enter' }, exec: run });
    editor.commands.addCommand({ name: 'save', bindKey: { win: 'Ctrl-S', mac: 'Command-S' }, exec: () => save() });

    let completions = [];
    ace.require('ace/ext/language_tools').addCompleter({
        getCompletions: (ed, sess, pos, prefix, cb) => cb(null, completions),
    });

    const showDirty = () => { $('dirty').hidden = !(dirtySql || dirtyLayout); };
    function markDirty() { dirtySql = true; showDirty(); }
    function markLayout() { dirtyLayout = true; showDirty(); }
    function markClean() { dirtySql = dirtyLayout = false; showDirty(); }
    const isDirty = () => dirtySql || dirtyLayout;

    // ---- dates (M59, M68): for the date column, or for @DateRange and the rest in the SQL ----
    const dates = window.intuiMetraDates, btnDates = $('cmdDates');
    const DATE_ARGS = '@DateRange, @X, @Y, @CustomStartDate, @CustomEndDate';
    const DATE_CONDITION = `business_date BETWEEN report.period_start(${DATE_ARGS})\n                      AND report.period_end(${DATE_ARGS})`;
    const FIRST_DATES = { range: 'This Month To Date', x: 1, y: 1, start: null, end: null };
    let period = { ...FIRST_DATES };   // saved with each layout: the dates it opens with
    const usesDates = () => /@(DateRange|X|Y|CustomStartDate|CustomEndDate)\b/i.test(mainSql());
    const dated = () => usesDates() || !!dateColumn;
    function showDates() {
        btnDates.textContent = dated() ? 'Dates: ' + dates.label(period) : 'Dates…';
        const pick = $('dateColumn'), uses = usesDates();
        const found = (lastRun && !lastRun.partial ? lastRun.result.columns : []).filter(c => c.dataType === 'date' || c.dataType === 'datetime').map(c => c.name);
        const names = [...new Set([...(dateColumn ? [dateColumn] : []), ...found])];
        pick.replaceChildren(new Option(uses ? 'Dates are in the SQL' : names.length ? 'No date column' : 'No date column found', ''), ...(uses ? [] : names.map(n => new Option('By ' + n, n))));
        pick.value = uses ? '' : dateColumn;
        pick.disabled = uses || !names.length;
    }
    $('dateColumn').addEventListener('change', e => { dateColumn = e.target.value; markDirty(); showDates(); runMain(); });
    btnDates.addEventListener('click', async () => {
        const on = dated();
        const p = await dates.choose({
            period, apply: on ? 'Run' : 'OK', extra: on ? null : 'Add to the SQL',
            note: on ? 'Saved with the layout, which opens with these dates.'
                : 'Nothing says what the dates apply to yet. Run the SQL and choose its date column, beside Dates. If its rows have no date, as with totals, Add to the SQL puts a condition on business_date where the cursor is; such SQL can’t be used in dashboards.'
        });
        if (!p) return;
        const { extra, ...chosen } = p;
        const changed = JSON.stringify(chosen) !== JSON.stringify(period);
        period = chosen;
        if (extra) { showSql(true); openLevel(''); editor.insert(DATE_CONDITION); editor.focus(); }
        showDates();
        if (changed) markLayout();
        if (on) runMain();
    });

    // ---- results ----
    const results = IntuiMetraExploreGrid.create($('results'), {
        onChange: () => { if (lastRun && !lastRun.partial) markLayout(); },
        name: () => current?.name || 'Data Set',
        view: () => main?.name,
        mainOnly: () => mainOnly,
        readDetails: async ({ columns, rows, parts, layout }) => {
            $('status').textContent = 'Making the Excel file…';
            return call('POST', '/api/explore/export/details', { columns, rows, details: detailsOf(parts), layout: JSON.stringify(layout) });
        },
        onExported: ({ name, rows, details: held, error }) => {
            const all = lastRun?.parts?.length;
            $('status').textContent = error ? `It couldn’t be exported to Excel. ${error.message}`
                : rows == null ? all ? `Exported ${name}: the pivot, which uses the main rows only.` : `Exported ${name}: the pivot.`
                : `${exported(name, rows)}${held.length ? ` Details on sheets of their own: ${held.join(', ')}.` : all ? ' Without their details.' : ''}${lastRun?.result?.truncated ? ' These are only the rows on the grid, which stopped at the limit: raise it to export more.' : ''}`;
        },
    });

    function showMode(m) {
        results.setMode(m);
        $('modeGrid').setAttribute('aria-pressed', String(m === 'grid'));
        $('modePivot').setAttribute('aria-pressed', String(m === 'pivot'));
    }
    $('modeGrid').addEventListener('click', () => showMode('grid'));
    $('modePivot').addEventListener('click', () => { showMode('pivot'); if (lastRun?.parts?.length) $('status').textContent = 'The pivot uses the main rows only, without their details.'; });
    // Excel is the grid or pivot as shown. The others are made on the server, as an automation task makes them (M75):
    // every row, without totals, and headed by the field names unless the layout has captions of its own.
    const exported = (name, n) => n === 1 ? `Exported ${name}: 1 row.` : `Exported ${name}: ${n.toLocaleString()} rows.`;
    const detailsOf = (parts, type) => {
        const run = (list, parent = null) => list.flatMap(p => { const { list: name, row } = intuiMetraTasks.level(p, type); return [{ id: p.id, name: p.name, parent, links: p.links, sql: p.sql, list: name, row }, ...run(p.parts, p.id)]; });
        return run(parts);
    };
    let mainOnly = false;        // leave the details out of what's exported, until another Data Set is opened
    const exportTypes = { xlsx: 'Excel', csv: 'CSV', xml: 'XML', json: 'JSON' };
    const exportLabel = t => t === 'xlsx' ? 'Export to Excel' : `Export as ${exportTypes[t]}`;
    const exportTip = t => {
        const held = !mainOnly && lastRun?.parts?.length;
        return t === 'xlsx' ? `Export the rows, or the pivot, as shown to Excel${held ? ', with a sheet for each detail' : ''}`
            : `Export every row as ${exportTypes[t]}, as an automation task would${!held ? '' : t === 'csv' ? ': a zip with a file for each detail' : ', with its details inside it'}`;
    };
    $('status').addEventListener('mouseenter', e => { e.target.title = e.target.textContent; });   // often cut short
    let exporting = false;
    async function exportAs(type) {
        const say = text => { $('status').textContent = text; };
        if (!lastRun) { say('Run it first, then export its rows.'); return; }
        if (type === 'xlsx') { results.exportExcel(current?.name || 'Data Set'); return; }
        if (lastRun.partial) { say(`Only part of the SQL was run. Run all of it, then export as ${exportTypes[type]}.`); return; }
        if (exporting) return;
        exporting = true;
        say(`Making the ${exportTypes[type]} file…`);
        try {
            const sql = mainLevel.sql, own = /@(DateRange|X|Y|CustomStartDate|CustomEndDate)\b/i.test(sql);
            const all = lastRun.parts, held = mainOnly ? [] : detailsOf(all, type), title = (current?.name || 'Data Set').replace(/[\\/:*?"<>|]+/g, ' ').trim();
            const r = await fetch('/api/explore/export', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ format: type, sql, dateColumn: own ? null : dateColumn || null, layout: layoutText(), details: held, name: title }) });
            if (!r.ok) throw new Error((await r.json().catch(() => null))?.error || `The server answered ${r.status}.`);
            const n = Number(r.headers.get('X-Rows')), name = `${title}.${type === 'csv' && held.length ? 'zip' : type}`;
            window.saveAs(await r.blob(), name);
            say(exported(name, n) + (results.mode === 'pivot' ? ' These are the rows of the grid, not the pivot.' : '')
                + (held.length ? type === 'csv' ? ` Details in files of their own: ${held.map(d => d.name).join(', ')}.` : ` With the details: ${held.map(d => d.name).join(', ')}.` : all.length ? ' Without their details.' : ''));
        } catch (e) { say(`It couldn’t be exported as ${exportTypes[type]}. ${e.message}`); }
        exporting = false;
    }
    $('cmdExport').addEventListener('click', () => exportAs(exportType));
    const exportMenuEl = document.createElement('div');
    document.body.append(exportMenuEl);
    const exportMenu = new DevExpress.ui.dxContextMenu(exportMenuEl, { items: [], onItemClick: e => e.itemData.action?.() });
    $('cmdExportAs').addEventListener('click', () => {
        const locked = !current || current.isEditable === false;
        exportMenu.option('items', [
            ...Object.keys(exportTypes).map(t => ({ text: exportLabel(t), disabled: !lastRun, action: () => exportAs(t) })),
            ...(lastRun?.parts?.length ? [{ text: 'Main rows only, without details', icon: mainOnly ? 'check' : 'blank', beginGroup: true, action: () => { mainOnly = !mainOnly; showExport(); } }] : []),
            { text: !current ? 'Default type (save the Data Set first)' : locked ? 'Default type (this Data Set is read-only)' : 'Default type', beginGroup: true, disabled: locked,
                items: Object.keys(exportTypes).map(t => ({ text: exportTypes[t], icon: t === exportType ? 'check' : 'blank', action: async () => {
                    try {
                        await call('PUT', `/api/explore/cv/${encodeURIComponent(current.code)}/export-type`, { type: t });
                        exportType = t;
                        showExport();
                        $('status').textContent = `${current.name}: ${exportTypes[t]} is now its default export type, and what a new automation task starts with.`;
                    } catch (e) { $('status').textContent = e.message; }
                } })) },
        ]);
        exportMenu.option('target', $('cmdExportAs'));
        exportMenu.option('position', { my: 'left top', at: 'left bottom', of: $('cmdExport') });
        exportMenu.show();
    });
    const showExport = () => { $('cmdExport').textContent = exportLabel(exportType); $('cmdExport').title = exportTip(exportType); };
    showExport();
    $('cmdResetLayout').addEventListener('click', () => { if (lastRun) { results.show(lastRun.result, null, false, lastRun.parts); showMode('grid'); note(''); markLayout(); } });

    // ---- the SQL, hidden until it's wanted ----
    const sqlHidden = () => $('main').classList.contains('ex-sql-hidden');
    function showSql(on) {
        // Run takes the selected SQL, so none is left selected where it can't be seen.
        if (!on) editor.clearSelection();
        $('main').classList.toggle('ex-sql-hidden', !on);
        $('cmdSql').textContent = on ? 'Hide SQL' : 'Show SQL';
        $('cmdSql').title = on ? 'Hide the SQL, for more room for the rows' : 'Show the SQL, to see or change it';
        $('cmdSql').setAttribute('aria-expanded', String(on));
        if (on) editor.resize(true);
        results.refresh();
    }
    $('cmdSql').addEventListener('click', () => { const on = sqlHidden(); showSql(on); if (on) editor.focus(); });
    // The editor has these keys itself; this is for when it's hidden or the focus is elsewhere.
    document.addEventListener('keydown', e => {
        if (e.defaultPrevented || e.altKey || e.shiftKey || document.querySelector('.im-dlg-back, dialog[open], .qb-host')) return;
        const ctrl = e.ctrlKey || e.metaKey;
        if (e.key === 'F5' && !ctrl || e.key === 'Enter' && ctrl) { e.preventDefault(); if (!$('cmdRun').disabled) run(); }
        else if (e.key.toLowerCase() === 's' && ctrl) { e.preventDefault(); save(); }
    });

    // ---- the query builder: it writes the SQL of the open tab ----
    const built = new Map();   // SQL it wrote here, and the query it was made from: the builder can't read SQL
    const plainSql = text => text.replace(/\r\n/g, '\n').trim().replace(/;$/, '').trim();
    $('cmdBuilder').addEventListener('click', async () => {
        const at = levelOf(level), now = plainSql(at.session.getValue()), all = now.match(/^select\s+\*\s+from\s+((?:report|core)\.[a-z_][a-z0-9_]*)$/i);
        // A name that isn't listed can't be opened in it, so that starts empty too, with the warning.
        const known = new Set(catalog.option('items').flatMap(s => s.items.map(o => o.id)));
        const from = built.has(now) ? { model: built.get(now) } : all && known.has(all[1].toLowerCase()) ? { name: all[1].toLowerCase() } : null;
        const empty = !now.replace(/--.*$/gm, '').trim();
        $('cmdBuilder').disabled = true;
        try {
            const made = await intuiMetraQueryBuilder.open({ from, known, call, title: 'Query builder',
                warn: from || empty ? '' : `it can’t read the SQL in ${at.name}, so it starts empty, and OK replaces that SQL` });
            editor.focus();
            if (!made) return;
            built.set(made.sql, made.model);
            if (made.sql === now) return;
            if (!level && dateColumn && !made.columns.includes(dateColumn)) dateColumn = '';
            showSql(true);
            editor.setValue(made.sql + '\n', -1);   // undone with Ctrl+Z, as any change
            await run();
        } catch (e) { $('status').textContent = e.message; }
        finally { $('cmdBuilder').disabled = false; }
    });

    // ---- running ----
    const note = text => { $('note').textContent = text; $('note').hidden = !text; };
    const noLonger = ({ missing, stops }) => (missing.length === 1 ? `This layout uses ${missing[0]}, which is no longer in the rows.` : `This layout uses ${missing.join(', ')}, which are no longer in the rows.`)
        + (stops === 'tasks' ? ' Put the layout right and save it, or its automation tasks won’t run.' : stops === 'details' ? ' Put the layout right and save it, or automation tasks that send those details won’t run.' : ' Put the layout right and save it.');
    const notYet = ({ added }) => added.length === 1 ? `Not in this layout yet: ${added[0]}. Tick it in the column chooser to show it.` : `Not in this layout yet: ${added.join(', ')}. Tick them in the column chooser to show them.`;
    const lostTotals = list => list.length ? `The calculated total of ${list.join(', ')} uses a column that is no longer in the rows, so it’s blank.` : '';

    function clearError() {
        $('error').hidden = true;
        if (errorMarker !== null) { editor.session.removeMarker(errorMarker); errorMarker = null; }
        editor.session.clearAnnotations();
    }

    function showError(e, offset) {
        const d = e.data || {};
        if (d.level && details.some(x => x.id === d.level)) { openLevel(d.level); offset = 0; }
        if (d.position || d.level) showSql(true);
        const box = $('error');
        box.innerHTML = `<strong>${esc(e.message)}</strong>` + (d.detail ? `<div>${esc(d.detail)}</div>` : '') + (d.hint ? `<div class="ex-hint">${esc(d.hint)}</div>` : '');
        box.hidden = false;
        if (d.position) {
            const doc = editor.session.doc;
            const at = doc.indexToPosition(offset + d.position - 1, 0);
            const Range = ace.require('ace/range').Range;
            errorMarker = editor.session.addMarker(new Range(at.row, at.column, at.row, at.column + 1), 'ex-err-mark', 'text');
            editor.session.setAnnotations([{ row: at.row, column: at.column, text: e.message, type: 'error' }]);
            editor.gotoLine(at.row + 1, at.column, true);
        }
    }

    async function run() {
        const range = editor.getSelectionRange();
        const selected = editor.getSelectedText();
        const sql = selected.trim() ? selected : editor.getValue();
        const own = details.find(d => d.id === level);   // a detail's tab shows all its rows, by themselves
        const partial = !!own || !!selected.trim() && selected.trim() !== editor.getValue().trim();
        const offset = selected.trim() ? editor.session.doc.positionToIndex(range.start, 0) : 0;
        clearError();
        $('status').textContent = 'Running…';
        $('cmdRun').disabled = true;
        try {
            await intuiMetraCaptions.ready;
            const [result] = await Promise.all([call('POST', '/api/explore/run', { sql, maxRows: Number($('maxRows').value), period, dateColumn: partial || usesDates() ? null : dateColumn || null }),
                ...(partial ? [] : details.map(describe))]);
            const refused = partial ? [] : details.filter(d => d.error || !linked(d));
            // The layout stays as it is while the SQL changes; one just opened is shown as it was saved. Part of the
            // SQL is shown plain, and leaves the layout alone.
            if (lastRun && !lastRun.partial) pendingLayout = results.layout();
            const saved = pendingSaved;
            const parts = partial ? [] : partsOf('');
            if (!partial) { mainLevel.columns = result.columns; mainLevel.sql = sql.trim(); }
            lastRun = { result, partial, parts };
            showExport();
            $('empty').hidden = true;
            const fitted = results.show(result, partial ? null : pendingLayout, !saved, parts);
            if (!partial) {
                pendingLayout = null; pendingSaved = false;
                if (fitted.missing.length || fitted.lostTotals.length) markLayout();
                note([fitted.missing.length ? noLonger(fitted) : '',
                    lostTotals(fitted.lostTotals),
                    ...refused.map(d => `${d.name} isn’t shown: ${d.error ? d.error.message : 'choose the columns that link it'}.`.replace(/\.\.$/, '.')),
                    saved && fitted.added.length ? notYet(fitted) : ''].filter(Boolean).join(' '));
            } else note(own ? `These are the rows of ${own.name} by themselves. Choose Main to see them inside the rows they belong to.` : 'These are the rows of the selected SQL only. Run it all to get back to the layout.');
            if (own && !selected.trim()) { own.columns = result.columns; own.sql = sql.trim(); own.error = null; await describe(levelOf(own.parent)); suggestLinks(own); }
            showLevels();
            showDates();
            showMode(results.mode);
            const got = result.rows.length.toLocaleString(), took = (result.milliseconds / 1000).toFixed(2);
            $('status').textContent = result.truncated ? `${got} rows in ${took} s (stopped there: raise the limit or narrow the query)` : result.rows.length === 1 ? `1 row in ${took} s` : `${got} rows in ${took} s`;
        } catch (e) {
            $('status').textContent = 'The query failed.';
            showError(e, offset);
        } finally {
            $('cmdRun').disabled = false;
        }
    }
    $('cmdRun').addEventListener('click', run);
    const runMain = () => { openLevel(''); return run(); };

    // ---- details (M68): a tab each, and what links them ----
    const linked = d => d.links.length > 0 && d.links.every(l => l.from && l.to);
    const levelOf = id => details.find(d => d.id === id) || mainLevel;
    const children = id => details.filter(d => d.parent === id);

    // The columns its SQL returns now, or what's wrong with it.
    async function describe(d) {
        const sql = d.session.getValue().trim();
        if (d.columns && d.sql === sql) return;
        try { d.columns = (await call('POST', '/api/explore/run', { sql, maxRows: 0 })).columns; d.error = null; }
        catch (e) { d.columns = null; d.error = e; }
        d.sql = sql;
    }

    // What the grid opens each row to, with the SQL as it was run. One that isn't ready is left out, and those inside it.
    const partsOf = parent => children(parent).filter(d => d.columns && linked(d)).map(d => {
        const sql = d.sql, links = structuredClone(d.links);
        return { id: d.id, name: d.name, view: d.view?.name, links, sql, columns: d.columns, parts: partsOf(d.id),
            load: values => call('POST', '/api/explore/run', { sql, maxRows: 1000, matches: links.map((l, i) => ({ column: l.to, value: String(values[i]) })) }) };
    });

    // The document and the line are what our tables link by, so they're offered when both sides have them.
    function suggestLinks(d) {
        const above = levelOf(d.parent).columns;
        if (d.links.length || !above || !d.columns) return;
        const both = (d.parent ? ['document_id', 'line_no'] : ['document_id']).filter(n => above.some(c => c.name === n) && d.columns.some(c => c.name === n));
        d.links = both.map(n => ({ from: n, to: n }));
    }

    function newDetail(x) {
        const d = { parent: '', links: [], view: null, columns: null, sql: null, error: null, ...x, session: ace.createEditSession(x.sql || '', 'ace/mode/pgsql') };
        d.sql = null;
        d.session.setOptions({ tabSize: 4, useSoftTabs: true });
        d.session.on('change', onEdit);
        return d;
    }

    function openLevel(id) {
        if (level === id) return;
        level = id;
        clearError();
        editor.setSession(levelOf(id).session);
        showLevels();
    }

    // Choosing a tab shows its rows: Main with everything in it, or a detail by itself once it has SQL.
    async function chooseLevel(id) {
        if (level === id) return;
        openLevel(id);
        editor.focus();
        if (!id) { if (lastRun && (lastRun.partial || lastRun.stale || details.some(d => d.session.getValue().trim() !== d.sql))) await run(); return; }
        const d = levelOf(id);
        if (!d.session.getValue().trim()) return;
        await Promise.all([describe(d), describe(levelOf(d.parent))]);
        suggestLinks(d);
        showLevels();
    }

    function detailsChanged() { markDirty(); if (lastRun) lastRun.stale = true; showLevels(); }

    function showLevels() {
        const bar = $('levels'), d = details.find(x => x.id === level), locked = !!current && current.isEditable === false;
        const tab = x => { const b = document.createElement('button'); b.type = 'button'; b.setAttribute('role', 'tab'); b.setAttribute('aria-selected', String(x.id === level)); b.dataset.level = x.id;
            b.textContent = x.name; b.title = x.id ? `${x.name}, inside ${levelOf(x.parent).name}` + (x.view ? `\nReads report.${x.view.name}` : '') : 'The main rows'; b.addEventListener('click', () => { showSql(true); chooseLevel(x.id); }); return b; };
        const inOrder = parent => children(parent).flatMap(x => [x, ...inOrder(x.id)]);
        const add = document.createElement('button');
        add.type = 'button'; add.className = 'ex-add-level'; add.textContent = '+ Add detail'; add.title = 'Rows each main row opens to, such as an invoice’s items'; add.disabled = locked;
        add.addEventListener('click', () => addDetail());
        bar.replaceChildren(tab(mainLevel), ...inOrder('').map(tab), add);
        const strip = $('detailBar');
        strip.hidden = !d;
        if (!d) return;
        const above = levelOf(d.parent), inside = new Set([d.id]);
        for (const x of inOrder(d.id)) inside.add(x.id);
        const pick = (columns, value, set, label) => { const s = document.createElement('select'); s.className = 'ex-pick'; s.setAttribute('aria-label', label);
            const names = [...new Set([...(value ? [value] : []), ...(columns || []).map(c => c.name)])];
            s.append(new Option(names.length ? 'Choose…' : 'Run the SQL first', ''), ...names.map(n => new Option(n, n))); s.value = value || ''; s.addEventListener('change', () => { set(s.value); detailsChanged(); }); return s; };
        const say = text => { const t = document.createElement('span'); t.className = 'ex-rows'; t.textContent = text; return t; };
        const button = (text, title, act) => { const b = document.createElement('button'); b.type = 'button'; b.className = 'ex-btn'; b.textContent = text; b.title = title; b.addEventListener('click', act); return b; };
        const parent = document.createElement('select');
        parent.className = 'ex-pick'; parent.setAttribute('aria-label', 'Inside');
        parent.append(new Option('Main', ''), ...details.filter(x => !inside.has(x.id)).map(x => new Option(x.name, x.id)));
        parent.value = d.parent;
        parent.addEventListener('change', async () => { d.parent = parent.value; d.links = []; detailsChanged(); await Promise.all([describe(levelOf(d.parent)), describe(d)]); suggestLinks(d); showLevels(); });
        const links = d.links.length ? d.links : [{ from: '', to: '' }];
        strip.replaceChildren(say('Inside'), parent, say('linked where'),
            ...links.flatMap((l, i) => {
                const set = (k, v) => { if (!d.links.length) d.links = [l]; l[k] = v; };
                return [...(i ? [say('and')] : []), pick(above.columns, l.from, v => set('from', v), `Column in ${above.name}`), say('='), pick(d.columns, l.to, v => set('to', v), `Column in ${d.name}`),
                    ...(links.length > 1 ? [button('×', 'Leave out this pair', () => { d.links.splice(i, 1); detailsChanged(); })] : [])];
            }),
            button('+', 'Link by another column as well', () => { d.links = [...links, { from: '', to: '' }]; showLevels(); }),
            Object.assign(document.createElement('span'), { className: 'ex-spacer' }),
            button('Rename…', 'Rename this detail', () => ask('Rename detail', 'Name', d.name, 'Rename', name => { nameProblem(name, d); d.name = name; detailsChanged(); })),
            button('Remove…', 'Take this detail out of the Data Set', () => removeDetail(d)));
        for (const e of strip.querySelectorAll('select, button')) if (locked) e.disabled = true;
    }

    function nameProblem(name, but) {
        if (!name) throw new Error('Give it a name, such as Items.');
        if (details.some(x => x !== but && x.name.toLowerCase() === name.toLowerCase())) throw new Error(`There’s already a detail called ${name}.`);
    }

    async function addDetail(view) {
        const usual = view ? view.replace(/^(det|ud)_/, '').split('_').pop().replace(/^./, c => c.toUpperCase()) : '';
        const parent = level;
        let made = null;
        if (!await ask('Add detail', parent ? `Name, for the rows inside ${levelOf(parent).name}` : 'Name, such as Items or Tenders', details.some(x => x.name === usual) ? '' : usual, 'Add', name => {
            nameProblem(name);
            made = newDetail({ id: 'd' + Math.random().toString(36).slice(2, 10), name, parent, sql: view ? `SELECT * FROM report.${view}\n` : '' });
        })) return;
        details.push(made);
        showSql(true);
        detailsChanged();
        await chooseLevel(made.id);
        $('status').textContent = view ? `Added ${made.name}. Choose Main to see it inside each row.` : 'Write its SQL: what links it, such as document_id, its line number and its own columns.';
    }

    async function removeDetail(d) {
        const gone = [d], more = id => { for (const x of children(id)) { gone.push(x); more(x.id); } };
        more(d.id);
        const stays = gone.filter(x => x.view?.own).length;
        if (!await imDialog({ title: 'Remove detail', body: (gone.length > 1 ? `<p>Take <strong>${esc(d.name)}</strong>, and ${esc(gone.slice(1).map(x => x.name).join(', '))} inside it, out of this Data Set?</p>` : `<p>Take <strong>${esc(d.name)}</strong> out of this Data Set?</p>`)
                + (!stays ? '' : stays === 1 ? '<p class="im-form-note">Its view stays in the list on the left until you delete it there.</p>' : '<p class="im-form-note">Their views stay in the list on the left until you delete them there.</p>'),
            buttons: [{ text: 'Cancel', value: null, primary: true }, { text: 'Remove', value: true, danger: true }] })) return;
        details = details.filter(x => !gone.includes(x));
        detailsChanged();
        await chooseLevel('');
    }

    // A detail needn't repeat what the rows above it have.
    const repeated = () => details.map(d => {
        const above = levelOf(d.parent).columns, twice = above && d.columns ? d.columns.map(c => c.name).filter(n => above.some(c => c.name === n) && !d.links.some(l => l.to === n)) : [];
        return !twice.length ? '' : twice.length === 1 ? `${d.name} also has ${twice[0]}, which is in ${levelOf(d.parent).name} too. Leave it out of its SQL unless it’s a value of its own.`
            : `${d.name} also has ${twice.join(', ')}, which are in ${levelOf(d.parent).name} too. Leave them out of its SQL unless they’re values of their own.`;
    }).filter(Boolean).join(' ');
    let pendingLayout = null;   // a layout waiting for the next run of all the SQL
    let pendingSaved = false;   // it's as it was saved

    // ---- the catalog: report views and core tables, double-click to insert ----
    let catalog = null;
    async function loadCatalog() {
        const list = await call('GET', '/api/explore/catalog');
        const node = o => ({
            id: o.schema + '.' + o.name, text: o.name, schema: o.schema, comment: o.comment, own: o.own, kind: o.kind,
            insert: o.schema + '.' + o.name,
            items: o.columns.map(c => ({ id: o.schema + '.' + o.name + '.' + c.name, text: c.name, type: c.type, comment: c.comment, insert: c.name, column: true })),
        });
        const items = [
            { id: 'report', text: 'Reporting views', expanded: true, items: list.filter(o => o.schema === 'report').map(node) },
            { id: 'core', text: 'Tables (core)', items: list.filter(o => o.schema === 'core').map(node) },
        ];
        completions = list.flatMap(o => [{ caption: o.schema + '.' + o.name, value: o.schema + '.' + o.name, meta: o.schema === 'report' ? 'view' : 'table', score: 1000 }]
            .concat(o.columns.map(c => ({ caption: c.name, value: c.name, meta: o.name, score: 500 }))));
        // A column name in several tables is offered once.
        const seen = new Set();
        if (dates) completions.push({ caption: 'dates condition', value: DATE_CONDITION, meta: 'date range', score: 900 },
            ...DATE_ARGS.split(', ').map(n => ({ caption: n, value: n, meta: 'date range', score: 400 })));
        completions = completions.filter(c => { const k = c.value + '|' + c.meta; if (seen.has(k)) return false; seen.add(k); return true; });
        $('cmdBuilder').disabled = false;
        if (catalog) { catalog.option('items', items); return; }
        catalog = new DevExpress.ui.dxTreeView($('catalog'), {
            items, searchEnabled: true, searchEditorOptions: { placeholder: 'Find a view, table or column' },
            height: '100%',
            itemTemplate: (item, _, el) => {
                const span = document.createElement('span');
                span.className = 'ex-node' + (item.column ? ' col' : item.schema ? ' obj' : ' root') + (item.own ? ' own' : '');
                span.textContent = item.text;
                if (item.type) { const t = document.createElement('small'); t.textContent = ' ' + item.type; span.append(t); }
                if (item.own) { const t = document.createElement('small'); t.className = 'ex-own'; const v = udViews.find(x => x.viewName === item.text); t.textContent = ' my view' + (v?.readOnly ? ', read-only' : '') + (v?.viewName.startsWith('det_') ? ', detail' : v && !v.showInDashboards ? ', not in dashboards' : ''); span.append(t); }
                span.title = [item.insert, item.type, item.comment].filter(Boolean).join('\n');
                el.append(span);
            },
        });
        // Right-click a report view: use it in a new Data Set. The site's own can be set read-only, kept out of the
        // dashboards' lists or deleted; one that comes with IntuiMetra (M49) can only be copied.
        const menuEl = document.createElement('div');
        document.body.append(menuEl);
        const menu = new DevExpress.ui.dxContextMenu(menuEl, {
            items: [], onItemClick: e => e.itemData.action(),
        });
        catalog.option('onItemContextMenu', e => {
            const it = e.itemData;
            if (it.schema !== 'report' || it.column) return;
            e.event.preventDefault();
            const own = it.own && udViews.find(v => v.viewName === it.text);
            menu.option('items', [{ text: 'Use in a new Data Set', action: () => useView(it.text) },
                ...(current && current.isEditable === false ? [] : [{ text: 'Add as a detail…', action: () => addDetail(it.text) }]),
                ...(own ? [
                    { text: own.readOnly ? 'Allow changes' : 'Make read-only', beginGroup: true, action: () => changeView(own, '/readonly', { readOnly: !own.readOnly }, own.readOnly ? `${own.viewName} can be changed again.` : `${own.viewName} is read-only: it can be used, not changed or deleted.`) },
                    ...(own.viewName.startsWith('det_') ? [] : [{ text: own.showInDashboards ? 'Hide from dashboards' : 'Show in dashboards', action: () => changeView(own, '/show', { show: !own.showInDashboards }, own.showInDashboards ? `${own.viewName} is no longer offered when an element is added. Elements that use it already aren’t affected.` : `${own.viewName} is offered when an element is added to a dashboard.`) }]),
                    { text: 'Delete view…', disabled: own.readOnly, action: () => deleteView(own) },
                ] : [{ text: 'Copy as my view…', action: () => copyView(it) }])]);
            menu.option('target', e.itemElement);
            menu.option('position', { of: e.event });
            menu.show();
        });
        $('catalog').addEventListener('dblclick', e => {
            const li = e.target.closest('.dx-treeview-node');
            const key = li?.dataset.itemId;
            const item = key && find(catalog.option('items'), key);
            if (item?.insert) { showSql(true); editor.insert(item.insert); editor.focus(); }
        });
    }
    const find = (items, id) => { for (const i of items || []) { if (i.id === id) return i; const f = find(i.items, id); if (f) return f; } return null; };

    // ---- the site's own views: report.ud_* ----
    let udViews = [];
    // The views first: the list below shows how each is set.
    const refresh = async () => { udViews = await call('GET', '/api/explore/views'); await loadCatalog(); };

    async function useView(name) {
        if (isDirty() && !(await confirmDiscard())) return;
        startNew(`SELECT * FROM report.${name}`);
        await run();
    }

    async function changeView(v, what, body, done) {
        try {
            await call('PUT', '/api/explore/views/' + encodeURIComponent(v.viewName) + what, body);
            await refresh();
            if (current && [main?.name, ...details.map(d => d.view?.name)].includes(v.viewName)) await reload();
            $('status').textContent = done;
        } catch (e) { $('status').textContent = e.message; }
    }

    async function deleteView(v) {
        const ok = await imDialog({
            title: 'Delete view', body: `<p>Delete the view <strong>${esc(v.viewName)}</strong>?</p><p class="im-form-note">It can't be undone. IntuiMetra refuses if a dashboard, a Data Set or another view uses it.</p>`,
            buttons: [{ text: 'Cancel', value: null }, { text: 'Delete', value: true, danger: true }],
            validate: async () => { try { await call('DELETE', '/api/explore/views/' + encodeURIComponent(v.viewName)); return null; } catch (e) { return e.message; } },
        });
        if (!ok) return;
        await refresh();
        $('status').textContent = `Deleted ${v.viewName}.`;
    }

    // Copy for a view IntuiMetra ships: as a ud_ view, in a new Data Set to work on.
    async function copyView(item) {
        const body = document.createElement('div');
        body.className = 'im-form';
        body.innerHTML = `<p class="im-form-note"><strong>${esc(item.text)}</strong> comes with IntuiMetra, so it can't be changed. Save a copy as one of this site's own views; it then opens here in a new Data Set.</p>
            <label>Name<span class="ex-prefixed"><span>ud_</span><input id="vName" autocomplete="off" spellcheck="false" autofocus></span></label>
            <label>Description<textarea id="vDesc" rows="3"></textarea></label>`;
        body.querySelector('#vName').value = item.text;
        body.querySelector('#vDesc').value = item.comment ?? '';
        let saved = null;
        const ok = await imDialog({
            title: 'Copy as my view', body, wide: true,
            buttons: [{ text: 'Cancel', value: null }, { text: 'Save copy', value: true, primary: true }],
            validate: async () => {
                const name = body.querySelector('#vName').value.trim();
                if (!name) return 'Give the view a name.';
                try {
                    saved = await call('POST', '/api/explore/views/copy', { source: item.text, name, description: body.querySelector('#vDesc').value });
                    return null;
                } catch (e) { return e.message + (e.data?.hint ? ' ' + e.data.hint : ''); }
            },
        });
        if (!ok || !saved) return;
        await refresh();
        await useView(saved.viewName);
        showSql(true);   // copied to be changed
        $('status').textContent = `Copied ${item.text} to report.${saved.viewName}.`;
    }

    // ---- the Data Set ----
    function showCurrent() {
        $('cvName').textContent = current ? current.name : 'New Data Set';
        $('cvName').title = current ? `${current.name} (${current.code})` + (current.folder ? ` in ${current.folder}` : '') + (main ? `\nReads report.${main.name}` : '\nIts SQL uses the date parameters, so dashboards can’t use it') : 'Not saved yet';
        // IntuiMetra's own Data Sets (M49): Save as only.
        // IntuiMetra's own and read-only Data Sets (M49): Save as only.
        const locked = !!current && current.isEditable === false;
        $('cmdDelete').disabled = !current || locked;
        $('cmdSave').disabled = locked;
        $('cmdSave').title = !locked ? 'Save the SQL and the layout (Ctrl+S)'
            : current.isUserDefined ? 'This Data Set is set read-only: use Save as… to keep your changes, or set it back with Read-only'
            : 'This Data Set comes with IntuiMetra: use Save as… to keep your changes';
        $('cmdCvReadOnly').disabled = !current || !current.isUserDefined;
        $('cmdCvReadOnly').setAttribute('aria-pressed', current?.readOnly ? 'true' : 'false');
        if ($('cmdTasks')) $('cmdTasks').disabled = !current;   // a new one has nowhere to keep them yet
        $('cmdFlat').disabled = !current || !main;
        $('cmdFlat').title = current && !main ? 'The SQL uses the date parameters, so no view can be made from it' : 'Make a view with one row for each of a detail’s rows, for dashboards, pivots and Excel';
        document.title = (current ? current.name + ' — ' : '') + 'Data Sets — IntuiMetra Central';
        if (current) history.replaceState(null, '', '/explore?code=' + encodeURIComponent(current.code));
        const pick = $('layoutPick');
        pick.replaceChildren(...(layouts.length ? layouts.map(l => new Option(l.name + (l.id === defaultLayout && layouts.length > 1 ? ' (opens first)' : ''), l.id)) : [new Option('Not saved yet', '')]));
        pick.value = layoutId ?? '';
        pick.disabled = layouts.length < 2;
        $('cmdLayouts').disabled = !current || locked;
        showExport();
        showDates();
        showLevels();
    }

    // What was saved, without touching the editor or the results.
    function take(r) {
        current = r.view; main = r.main; layouts = r.layouts; defaultLayout = r.defaultLayout; exportType = r.exportType || 'xlsx';
        if (!layouts.some(l => l.id === layoutId)) layoutId = defaultLayout;
        for (const x of r.details || []) { const d = details.find(y => y.id === x.id); if (d) d.view = x.view; }
        showCurrent();
    }
    // After a save, the SQL as it is kept: a view of our own shows what it's made from, to be changed here.
    function takeSaved(r) {
        take(r);
        const plain = session => session.getValue().trim().replace(/;$/, '');
        if (r.sql && r.sql.trim() !== plain(mainLevel.session)) setMainSql(r.sql + '\n');
        for (const x of r.details || []) { const d = details.find(y => y.id === x.id); if (d && x.sql.trim() !== plain(d.session)) d.session.setValue(x.sql + '\n'); }
        markClean();
    }
    const read = code => call('GET', '/api/explore/cv/' + encodeURIComponent(code));
    const reload = async () => take(await read(current.code));

    // A layout and the dates it opens with are saved together.
    function takeLayout(text) {
        const { period: saved, ...layout } = text ? JSON.parse(text) : {};
        // Saved before there was a date column, it keeps every row, as its automation tasks do.
        period = saved || { ...FIRST_DATES, ...(dateColumn ? { range: 'Undefined Date Range' } : {}) };
        pendingLayout = Object.keys(layout).length ? layout : null;
        pendingSaved = !!pendingLayout;
    }

    async function open(code) {
        const r = await read(code);
        layoutId = r.defaultLayout;
        dateColumn = r.dateColumn || '';
        lastRun = null; mainOnly = false;
        takeLayout(r.layouts.find(l => l.id === layoutId)?.layout);
        level = ''; editor.setSession(mainLevel.session);
        showSql(false);
        details = (r.details || []).map(d => newDetail({ ...d, parent: d.parent || '' }));
        mainLevel.columns = null;
        setMainSql((r.sql || '') + '\n');
        results.clear();
        note('');
        $('empty').hidden = false;
        take(r);
        markClean();
        await run();
        // Restoring a layout isn't a change; one that had to lose a column is.
        dirtySql = false; dirtyLayout = !$('note').hidden && /^(This layout uses|The calculated total of)/.test($('note').textContent); showDirty();
    }

    function startNew(sql) {
        current = main = lastRun = null; mainOnly = false; layouts = []; layoutId = defaultLayout = null; dateColumn = ''; exportType = 'xlsx';
        pendingLayout = null; pendingSaved = false; period = { ...FIRST_DATES };
        level = ''; editor.setSession(mainLevel.session);
        showSql(!sql);   // nothing to run yet: it has to be written
        details = []; mainLevel.columns = null;
        setMainSql(sql ? sql + '\n' : '');
        results.clear();
        note('');
        $('empty').hidden = false;
        history.replaceState(null, '', '/explore');
        showCurrent();
        markClean();
    }

    async function confirmDiscard(text = 'The SQL or layout has changed since it was saved. Discard the changes?') {
        return !!(await imDialog({
            title: 'Not saved', body: `<p>${esc(text)}</p>`,
            buttons: [{ text: 'Keep editing', value: null }, { text: 'Discard', value: true, danger: true }],
        }));
    }

    const layoutText = () => {
        const layout = { ...(lastRun && !lastRun.partial ? results.layout() : pendingLayout), ...(dated() ? { period } : {}) };
        // Details that have been taken out go from the layout too.
        if (layout.details) { layout.details = Object.fromEntries(Object.entries(layout.details).filter(([id]) => details.some(d => d.id === id))); if (!Object.keys(layout.details).length) delete layout.details; }
        return Object.keys(layout).length ? JSON.stringify(layout) : null;
    };
    const content = () => ({ sql: mainSql().trim(), dateColumn: usesDates() ? null : dateColumn || null, layoutId, layout: layoutText(),
        details: details.map(d => ({ id: d.id, name: d.name, sql: d.session.getValue().trim(), parent: d.parent || null, links: d.links })) });

    // Asks for one line of text; the action's own refusal keeps the window open.
    async function ask(title, label, value, button, action) {
        const body = document.createElement('div');
        body.className = 'im-form';
        body.innerHTML = `<label>${esc(label)}<input maxlength="60" autocomplete="off" autofocus></label>`;
        const input = body.querySelector('input');
        input.value = value;
        return imDialog({ title, body, buttons: [{ text: 'Cancel', value: null }, { text: button, value: true, primary: true }],
            validate: async () => { try { await action(input.value.trim()); return null; } catch (e) { return e.message; } } });
    }

    async function save() {
        if (!current) return saveAs();
        if (current.isEditable === false) {
            $('status').textContent = current.isUserDefined ? `${current.name} is set read-only. Use Save as… to keep your changes, or set it back with Read-only.`
                : `${current.name} comes with IntuiMetra, so it can't be saved over. Use Save as… to keep your changes.`;
            return;
        }
        const put = confirmed => call('PUT', '/api/explore/cv/' + encodeURIComponent(current.code), { ...content(), confirmed });
        try {
            let r;
            try { r = await put(false); }
            catch (e) {
                if (!e.data?.confirm) throw e;
                if (!await imDialog({ title: 'Used elsewhere', body: `<p>${esc(e.message)}</p>`, buttons: [{ text: 'Cancel', value: null, primary: true }, { text: 'Save anyway', value: true, danger: true }] })) return;
                r = await put(true);
            }
            const sqlChanged = dirtySql;
            takeSaved(r);
            if (/^(This layout uses|The calculated total of)/.test($('note').textContent)) note('');
            $('status').textContent = `Saved ${current.name}.`;
            const twice = sqlChanged && repeated();
            if (twice) note(twice);
            if (sqlChanged) await refresh();
        } catch (e) { if (e.data?.position && !e.data.level) openLevel(''); showError(e, 0); }
    }

    async function saveAs() {
        const owners = await call('GET', '/api/manage/owners').catch(() => []);
        const body = document.createElement('div');
        body.className = 'im-form';
        const mine = session?.login ?? '';
        // The view itself is used when that's all the SQL reads.
        const makesView = !usesDates() && !/^\s*select\s+\*\s+from\s+report\s*\.\s*[a-z_][a-z0-9_]*\s*;?\s*$/i.test(mainSql());
        body.innerHTML = `<label>Name<input id="cvN" autocomplete="off" autofocus></label>
            <div class="im-form-row"><label>Category<input id="cvC" autocomplete="off" placeholder="General"></label>
            <label>Subcategory<input id="cvS" autocomplete="off"></label></div>
            <label>Who sees it<select id="cvO" class="ex-select"></select></label>
            <div class="ex-new-view"><label>Its view<span class="ex-prefixed"><span>ud_</span><input id="cvV" autocomplete="off" spellcheck="false"></span></label>
            <label>What the view holds<textarea id="cvD" rows="2" placeholder="What each row is, for whoever uses it in a dashboard, and for AI agents"></textarea></label>
            <label class="im-check"><input type="checkbox" id="cvW" checked> <span>Show in dashboards: offer the view when an element is added</span></label></div>
            <p class="im-form-note">Data Sets are opened in IntuiMetra Central; the viewer shows dashboards only. ${makesView ? 'The SQL is saved as a view, which every designer can use, whoever sees the Data Set.' : usesDates() ? 'The SQL uses the date parameters, so it stays in the Data Set and dashboards can’t use it.' : ''}${details.length ? ' Each detail is saved as a view too, its name starting det_, and dashboards aren’t offered those.' : ''}</p>`;
        body.querySelector('.ex-new-view').hidden = !makesView;
        const sel = body.querySelector('#cvO');
        sel.append(new Option('Only me (' + mine + ')', mine), new Option('Everyone (published)', ''));
        for (const o of owners.filter(o => o.key.toLowerCase() !== mine.toLowerCase()))
            sel.append(new Option(`${o.name} (${o.kind})`, o.key));
        const [cat, sub] = (current?.folder || '').split('/');
        body.querySelector('#cvN').value = current ? current.name + ' copy' : '';
        body.querySelector('#cvC').value = cat || '';
        body.querySelector('#cvS').value = sub || '';
        // The view is called after the Data Set until someone types a name for it.
        const viewName = body.querySelector('#cvV'), follow = () => { viewName.placeholder = body.querySelector('#cvN').value.trim().toLowerCase().replace(/[^a-z0-9]+/g, '_').replace(/^_+|_+$/g, '').replace(/^ud_/, '') || 'its_name'; };
        body.querySelector('#cvN').addEventListener('input', follow);
        body.querySelector('#cvD').value = current && main?.own ? main.description || '' : '';
        follow();
        let code = null;
        const ok = await imDialog({
            title: current ? 'Save as a new Data Set' : 'Save Data Set', body, wide: true,
            buttons: [{ text: 'Cancel', value: null }, { text: 'Save', value: true, primary: true }],
            validate: async () => {
                const name = body.querySelector('#cvN').value.trim();
                if (!name) return 'Give it a name.';
                const folder = [body.querySelector('#cvC').value.trim(), body.querySelector('#cvS').value.trim()].filter(Boolean).join('/');
                try {
                    code = (await call('POST', '/api/explore/cv', { ...content(), name, folder, owners: sel.value ? [sel.value] : [], from: current?.code ?? null,
                        viewName: viewName.value.trim() || null, description: body.querySelector('#cvD').value, showInDashboards: body.querySelector('#cvW').checked })).code;
                    return null;
                } catch (e) { const of = details.find(d => d.id === e.data?.level); return (of ? `${of.name}: ` : '') + e.message + (e.data?.hint ? ' ' + e.data.hint : ''); }
            },
        });
        if (!ok) return;
        takeSaved(await read(code));
        $('status').textContent = `Saved ${current.name}` + (main ? `, which reads report.${main.name}.` : '.');
        await refresh();
    }

    $('cmdSave').addEventListener('click', () => save());
    $('cmdSaveAs').addEventListener('click', () => saveAs());
    $('cmdTasks')?.addEventListener('click', () => { if (current) window.intuiMetraTasks.open(current.code); });

    // It's made from the saved views, so what's on screen has to be them.
    $('cmdFlat').addEventListener('click', async () => {
        if (!current || !main) return;
        if (dirtySql) { $('status').textContent = 'Save the Data Set first: a flat view is made from its saved views.'; return; }
        try {
            const name = await intuiMetraFlatView.open({ code: current.code, name: current.name, call });
            if (!name) return;
            await reload();
            await refresh();
            $('status').textContent = `Saved report.${name}. It’s in the list on the left, to use in a new Data Set.`;
        } catch (e) { $('status').textContent = e.message; }
    });
    $('cmdNew').addEventListener('click', async () => {
        if (isDirty() && !(await confirmDiscard())) return;
        startNew('');
        editor.focus();
    });

    // ---- layouts ----
    $('layoutPick').addEventListener('change', async e => {
        const id = Number(e.target.value);
        if (dirtyLayout && !(await confirmDiscard('This layout has changed since it was saved. Discard its changes?'))) { e.target.value = layoutId; return; }
        layoutId = id;
        const before = JSON.stringify(period);
        takeLayout(layouts.find(l => l.id === id)?.layout);
        dirtyLayout = false;
        showDirty();
        showDates();
        const plain = !pendingLayout, sql = dirtySql;
        if (lastRun && !lastRun.partial && !(dated() && JSON.stringify(period) !== before)) {
            const last = lastRun;
            const fitted = results.show(last.result, pendingLayout, false, last.parts);
            pendingLayout = null; pendingSaved = false;
            showMode(plain ? 'grid' : results.mode);
            note([lostTotals(fitted.lostTotals), fitted.missing.length ? noLonger(fitted)
                : fitted.added.length ? notYet(fitted) : ''].filter(Boolean).join(' '));
            if (fitted.missing.length || fitted.lostTotals.length) markLayout();
        } else { lastRun = null; await run(); dirtySql = sql; }
        showDirty();
    });
    const layoutUrl = () => '/api/explore/cv/' + encodeURIComponent(current.code) + '/layouts';
    const layoutMenuEl = document.createElement('div');
    document.body.append(layoutMenuEl);
    const layoutMenu = new DevExpress.ui.dxContextMenu(layoutMenuEl, { items: [], onItemClick: e => e.itemData.action() });
    $('cmdLayouts').addEventListener('click', () => {
        const l = layouts.find(x => x.id === layoutId);
        layoutMenu.option('items', [
            { text: 'Save as a new layout…', action: async () => {
                // A layout belongs to the saved rows: with other SQL its columns might not be there.
                if (dirtySql) { $('status').textContent = 'The SQL or the date column has changed too: save the Data Set first, then its new layout.'; return; }
                let id = null;
                if (!await ask('New layout', 'Layout name', '', 'Save', async name => { id = (await call('POST', layoutUrl(), { name, layout: layoutText() })).id; })) return;
                layoutId = id;
                await reload();
                dirtyLayout = false; showDirty();
                $('status').textContent = `Saved the layout ${layouts.find(x => x.id === id)?.name}.`;
            } },
            { text: 'Rename…', action: async () => { if (await ask('Rename layout', 'Layout name', l.name, 'Rename', name => call('PUT', `${layoutUrl()}/${l.id}`, { name }))) await reload(); } },
            { text: 'Open with this layout', disabled: l.id === defaultLayout, action: async () => {
                try { await call('PUT', `${layoutUrl()}/${l.id}`, { makeDefault: true }); await reload(); $('status').textContent = `${current.name} opens with ${l.name}.`; } catch (e) { $('status').textContent = e.message; }
            } },
            { text: 'Delete layout…', beginGroup: true, disabled: layouts.length < 2, action: async () => {
                const buttons = [{ text: 'Cancel', value: null, primary: true }, { text: 'Delete', value: true, danger: true }];
                if (!await imDialog({ title: 'Delete layout', body: `<p>Delete the layout <strong>${esc(l.name)}</strong>? This can't be undone.</p>`, buttons })) return;
                const remove = confirmed => call('DELETE', `${layoutUrl()}/${l.id}?confirmed=${confirmed}`);
                try {
                    try { await remove(false); }
                    catch (e) {
                        if (!e.data?.confirm) throw e;
                        if (!await imDialog({ title: 'Used by tasks', body: `<p>${esc(e.message)}</p>`, buttons })) return;
                        await remove(true);
                    }
                    await reload();
                    dirtyLayout = false;
                    $('layoutPick').dispatchEvent(new Event('change'));
                    $('status').textContent = `Deleted the layout ${l.name}.`;
                } catch (e) { $('status').textContent = e.message; }
            } },
        ]);
        layoutMenu.option('target', $('cmdLayouts'));
        layoutMenu.option('position', { my: 'left top', at: 'left bottom', of: $('cmdLayouts') });
        layoutMenu.show();
    });

    $('cmdOpen').addEventListener('click', async () => {
        if (isDirty() && !(await confirmDiscard())) return;
        const list = await call('GET', '/api/explore/cv');
        const body = document.createElement('div');
        body.className = 'im-open';
        body.innerHTML = '<input type="search" placeholder="Find" autofocus><div class="im-dlg-list" tabindex="0"></div>';
        const box = body.querySelector('.im-dlg-list'), filter = body.querySelector('input');
        let chosen = null;
        const draw = () => {
            const q = filter.value.trim().toLowerCase();
            box.replaceChildren();
            const shown = list.filter(v => !q || (v.name + ' ' + (v.folder || '')).toLowerCase().includes(q));
            if (!shown.length) { box.innerHTML = '<div class="im-open-group">No Data Sets</div>'; return; }
            let group = null;
            for (const v of shown.sort((a, b) => (a.folder || '').localeCompare(b.folder || '') || a.name.localeCompare(b.name))) {
                if ((v.folder || 'General') !== group) {
                    group = v.folder || 'General';
                    const g = document.createElement('div'); g.className = 'im-open-group'; g.textContent = group; box.append(g);
                }
                const row = document.createElement('div');
                row.className = 'im-open-row';
                row.innerHTML = `<span>${esc(v.name)}</span><small>${v.isPublished ? 'everyone' : esc(v.owners.join(', '))}</small>`;
                row.addEventListener('click', () => { box.querySelectorAll('.im-open-row').forEach(r => r.classList.remove('sel')); row.classList.add('sel'); chosen = v.code; });
                row.addEventListener('dblclick', () => { chosen = v.code; body.closest('.im-dlg').close(true); });
                box.append(row);
            }
        };
        filter.addEventListener('input', draw);
        draw();
        const ok = await imDialog({ title: 'Open Data Set', body, wide: true,
            buttons: [{ text: 'Cancel', value: null }, { text: 'Open', value: true, primary: true }],
            validate: async () => chosen ? null : 'Choose a Data Set.' });
        if (ok && chosen) await open(chosen).catch(e => showError(e, 0));
    });

    // A designer's Read-only setting on the open Data Set (M49), through its Custom View settings.
    $('cmdCvReadOnly').addEventListener('click', async () => {
        if (!current?.isUserDefined) return;
        const to = !current.readOnly;
        if (isDirty()) { $('status').textContent = 'Save or discard the changes before changing Read-only.'; return; }
        try {
            await call('PUT', '/api/manage/views/' + encodeURIComponent(current.code) + '/settings', {
                name: current.name, folder: current.folder, owners: current.owners,
                refreshMode: current.refreshMode, refreshMinutes: current.refreshMinutes, readOnly: to });
            await reload();
            $('status').textContent = to ? `${current.name} is read-only: it can be run and copied with Save as…, not saved over or deleted.` : `${current.name} can be changed again.`;
        } catch (e) { $('status').textContent = e.message; }
    });

    $('cmdDelete').addEventListener('click', async () => {
        if (!current) return;
        const views = [main, ...details.map(d => d.view)].filter((v, i, all) => v?.own && all.findIndex(x => x?.name === v.name) === i);
        const free = views.filter(v => !v.readOnly && !v.usedBy.length), stay = views.filter(v => !free.includes(v)), names = list => esc(list.map(v => v.name).join(', '));
        const body = document.createElement('div');
        body.innerHTML = `<p>Delete <strong>${esc(current.name)}</strong> for everyone, with its layouts and automation tasks? This can't be undone.</p>
${free.length ? `<label class="im-check"><input type="checkbox" checked> <span>${free.length === 1 ? `Delete its view ${names(free)} too: nothing else uses it` : `Delete its views ${names(free)} too: nothing else uses them`}</span></label>` : ''}
            ${stay.map(v => `<p class="im-form-note">${esc(!v.usedBy.length ? `Its view ${v.name} is kept, because it’s read-only.` : v.usedBy.length === 1 ? `Its view ${v.name} is kept: ${v.usedBy[0]} uses it.` : `Its view ${v.name} is kept: ${v.usedBy.join(', ')} use it.`)}</p>`).join('')}`;
        const ok = await imDialog({
            title: 'Delete Data Set', body,
            buttons: [{ text: 'Cancel', value: null }, { text: 'Delete', value: true, danger: true }],
        });
        if (!ok) return;
        try {
            const r = await call('DELETE', '/api/explore/cv/' + encodeURIComponent(current.code) + '?withView=' + !!body.querySelector('input')?.checked);
            const name = current.name;
            startNew('');
            await refresh();
            $('status').textContent = `Deleted ${name}. ${r?.view || ''}`;
        } catch (e) { $('status').textContent = e.message; }
    });

    $('cmdClose').addEventListener('click', async () => {
        if (isDirty() && !(await confirmDiscard())) return;
        markClean();
        if (central) window.chrome.webview.postMessage({ command: 'close', code: current?.code ?? null });
        else location.href = current ? '/view/' + encodeURIComponent(current.code) : '/';
    });
    window.addEventListener('beforeunload', e => { if (isDirty() && !central) { e.preventDefault(); e.returnValue = ''; } });

    // ---- the divider between the SQL and the results ----
    (function () {
        const split = $('split'), ed = $('editor');
        split.addEventListener('pointerdown', e => {
            split.setPointerCapture(e.pointerId);
            const startY = e.clientY, startH = ed.offsetHeight;
            const move = m => { ed.style.height = Math.max(80, Math.min(window.innerHeight - 220, startH + m.clientY - startY)) + 'px'; editor.resize(); };
            const up = () => { split.removeEventListener('pointermove', move); split.removeEventListener('pointerup', up); results.refresh(); };
            split.addEventListener('pointermove', move);
            split.addEventListener('pointerup', up);
        });
    })();

    // ---- start ----
    (async function start() {
        try { session = await call('GET', '/api/session'); } catch { session = null; }
        if (!session?.signedIn || !['ADMIN', 'DESIGNER'].includes(session.accessLevel)) {
            const b = $('blocked');
            b.innerHTML = '<div><img src="/img/intuimetra-logo.png" alt="" width="150" height="100"><p>Data Sets need a designer or administrator signed in to IntuiMetra Central.</p></div>';
            b.hidden = false;
            return;
        }
        showCurrent();
        markClean();
        await refresh().catch(e => { $('status').textContent = e.message; });
        if (window.intuiMetraExploreCode) await open(window.intuiMetraExploreCode).catch(e => { showSql(true); showError(e, 0); });
        else { editor.focus(); editor.navigateFileEnd(); }
        markClean();
    })();
})();
