// Explore (M48, §4.9): SQL in an Ace editor, run read-only on the server, rows in a DevExtreme
// grid or pivot (explore-grid.js). Saves Explore Custom Views (SQL + layout) and the site's own
// views, report.ud_* ("My views", shown without the prefix).
(function () {
    'use strict';
    const $ = id => document.getElementById(id);
    const central = !!(window.chrome && window.chrome.webview);
    const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);

    let session = null;
    let current = null;          // the open Explore Custom View: { code, name, folder, owners }
    let currentView = null;      // the ud_ view chosen in My views: { name, description, sql }
    // The view chosen in My views; a read-only one (M49) can be run and saved under a new name only.
    const setView = v => {
        currentView = v;
        const ro = !!v?.readOnly, b = id => document.getElementById(id);
        b('cmdUpdateView').disabled = !v || ro;
        b('cmdDeleteView').disabled = !v || ro;
        b('cmdViewReadOnly').disabled = !v;
        b('cmdViewReadOnly').setAttribute('aria-pressed', ro ? 'true' : 'false');
    };
    let lastRun = null;          // { sql, result }
    let dirty = false;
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
    editor.session.on('change', () => { markDirty(); clearError(); showDates(); });
    editor.commands.addCommand({ name: 'run', bindKey: { win: 'Ctrl-Enter|F5', mac: 'Command-Enter' }, exec: run });
    editor.commands.addCommand({ name: 'save', bindKey: { win: 'Ctrl-S', mac: 'Command-S' }, exec: () => save() });

    let completions = [];
    ace.require('ace/ext/language_tools').addCompleter({
        getCompletions: (ed, sess, pos, prefix, cb) => cb(null, completions),
    });

    function markDirty() { dirty = true; $('dirty').hidden = false; }
    function markClean() { dirty = false; $('dirty').hidden = true; }

    // ---- dates (M59): @DateRange and the rest in the SQL take their values from the Dates window ----
    const dates = window.intuiMetraDates, btnDates = $('cmdDates');
    const DATE_ARGS = '@DateRange, @X, @Y, @CustomStartDate, @CustomEndDate';
    const DATE_CONDITION = `business_date BETWEEN report.period_start(${DATE_ARGS})\n                      AND report.period_end(${DATE_ARGS})`;
    const FIRST_DATES = { range: 'This Month To Date', x: 1, y: 1, start: null, end: null };
    let period = { ...FIRST_DATES };   // saved with the view: the dates it opens with
    const usesDates = () => /@(DateRange|X|Y|CustomStartDate|CustomEndDate)\b/i.test(editor.getValue());
    function showDates() {
        if (!btnDates || !dates) return;
        btnDates.textContent = usesDates() ? 'Dates: ' + dates.label(period) : 'Dates…';
    }
    btnDates?.addEventListener('click', async () => {
        const uses = usesDates();
        const p = await dates.choose({
            period, apply: uses ? 'Run' : 'OK', extra: uses ? null : 'Add to the SQL',
            note: uses ? 'Save keeps these dates with the Explore view, and it opens with them.'
                : 'The SQL doesn’t use the dates yet. Add to the SQL puts a condition on business_date where the cursor is; change the column to the one you need.'
        });
        if (!p) return;
        const { extra, ...chosen } = p;
        const changed = JSON.stringify(chosen) !== JSON.stringify(period);
        period = chosen;
        if (extra) { editor.insert(DATE_CONDITION); editor.focus(); }
        showDates();
        if (changed) markDirty();
        if (uses) run();
    });

    // ---- results ----
    const results = IntuiMetraExploreGrid.create($('results'), {
        onChange: () => { if (lastRun) markDirty(); },
        name: () => current?.name || 'IntuiMetra Explore',
    });

    function showMode(m) {
        results.setMode(m);
        $('modeGrid').setAttribute('aria-pressed', String(m === 'grid'));
        $('modePivot').setAttribute('aria-pressed', String(m === 'pivot'));
    }
    $('modeGrid').addEventListener('click', () => showMode('grid'));
    $('modePivot').addEventListener('click', () => showMode('pivot'));
    $('cmdExport').addEventListener('click', () => { if (lastRun) results.exportExcel(current?.name || 'IntuiMetra Explore'); });
    $('cmdResetLayout').addEventListener('click', () => { if (lastRun) { results.show(lastRun.result); showMode('grid'); markDirty(); } });

    // ---- running ----
    function clearError() {
        $('error').hidden = true;
        if (errorMarker !== null) { editor.session.removeMarker(errorMarker); errorMarker = null; }
        editor.session.clearAnnotations();
    }

    function showError(e, offset) {
        const d = e.data || {};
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
        const offset = selected.trim() ? editor.session.doc.positionToIndex(range.start, 0) : 0;
        clearError();
        $('status').textContent = 'Running…';
        $('cmdRun').disabled = true;
        try {
            const result = await call('POST', '/api/explore/run', { sql, maxRows: Number($('maxRows').value), period: dates ? period : undefined });
            const keepLayout = lastRun && sameColumns(lastRun.result, result) ? results.layout() : pendingLayout;
            pendingLayout = null;
            lastRun = { sql, result };
            $('empty').hidden = true;
            results.show(result, keepLayout || undefined);
            showMode(results.mode);
            $('status').textContent = `${result.rows.length.toLocaleString()} row${result.rows.length === 1 ? '' : 's'}`
                + (result.truncated ? ` (stopped at ${result.rows.length.toLocaleString()}: raise the limit or narrow the query)` : '')
                + ` in ${(result.milliseconds / 1000).toFixed(2)} s`;
        } catch (e) {
            $('status').textContent = 'The query failed.';
            showError(e, offset);
        } finally {
            $('cmdRun').disabled = false;
        }
    }
    $('cmdRun').addEventListener('click', run);
    let pendingLayout = null;   // a saved layout waiting for its first run

    const sameColumns = (a, b) => a.columns.length === b.columns.length && a.columns.every((c, i) => c.name === b.columns[i].name);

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
        if (catalog) { catalog.option('items', items); return; }
        catalog = new DevExpress.ui.dxTreeView($('catalog'), {
            items, searchEnabled: true, searchEditorOptions: { placeholder: 'Find a view, table or column' },
            height: '100%',
            itemTemplate: (item, _, el) => {
                const span = document.createElement('span');
                span.className = 'ex-node' + (item.column ? ' col' : item.schema ? ' obj' : ' root') + (item.own ? ' own' : '');
                span.textContent = item.text;
                if (item.type) { const t = document.createElement('small'); t.textContent = ' ' + item.type; span.append(t); }
                if (item.own) { const t = document.createElement('small'); t.className = 'ex-own'; t.textContent = ' my view'; span.append(t); }
                span.title = [item.insert, item.type, item.comment].filter(Boolean).join('\n');
                el.append(span);
            },
        });
        // Right-click a report view: the site's own opens in My views; any other (IntuiMetra's own,
        // M49) can only be copied with Save as my view…, whose SQL then opens for work.
        const menuEl = document.createElement('div');
        document.body.append(menuEl);
        const menu = new DevExpress.ui.dxContextMenu(menuEl, {
            items: [], onItemClick: e => e.itemData.action(),
        });
        catalog.option('onItemContextMenu', e => {
            const it = e.itemData;
            if (it.schema !== 'report' || it.column) return;
            e.event.preventDefault();
            const ud = it.own && it.text.startsWith('ud_') ? it.text.slice(3) : null;
            menu.option('items', ud
                ? [{ text: 'Open in My views', action: () => udBox.option('value', ud) }]
                : [{ text: 'Save as my view…', action: () => copyView(it) }]);
            menu.option('target', e.itemElement);
            menu.option('position', { of: e.event });
            menu.show();
        });
        $('catalog').addEventListener('dblclick', e => {
            const li = e.target.closest('.dx-treeview-node');
            const key = li?.dataset.itemId;
            const item = key && find(catalog.option('items'), key);
            if (item?.insert) { editor.insert(item.insert); editor.focus(); }
        });
    }
    const find = (items, id) => { for (const i of items || []) { if (i.id === id) return i; const f = find(i.items, id); if (f) return f; } return null; };

    // ---- My views: the site's own report.ud_* ----
    let udViews = [];
    let quietBox = false;   // set while the box is redrawn, so the editor isn't reloaded
    const udBox = new DevExpress.ui.dxSelectBox($('udViews'), {
        items: [], displayExpr: v => v ? v.name + (v.readOnly ? ' (read-only)' : '') : '', valueExpr: 'name', placeholder: 'Choose a view…', searchEnabled: true, width: 170,
        showClearButton: true,
        onValueChanged: async e => {
            if (quietBox) return;
            if (e.value === (currentView?.name ?? null)) return;
            const v = udViews.find(x => x.name === e.value) || null;
            if (v && dirty && !(await confirmDiscard())) { udBox.option('value', currentView?.name ?? null); return; }
            setView(v);
            if (v) {
                editor.setValue(v.sql + '\n', -1);
                markClean();
                $('status').textContent = `My view ${v.name}` + (v.description ? `: ${v.description}` : '') + '. Run it, change it, then Save as view to update it.';
            }
        },
    });
    async function loadViews() {
        udViews = await call('GET', '/api/explore/views');
        udBox.option('items', udViews);
    }

    $('cmdSaveView').addEventListener('click', async () => {
        const selected = editor.getSelectedText();
        const sql = (selected.trim() ? selected : editor.getValue()).trim();
        const body = document.createElement('div');
        body.className = 'im-form';
        body.innerHTML = `<p class="im-form-note">Saves ${selected.trim() ? 'the selected SQL' : 'the SQL'} as a view in <code>report</code>, named with this site's prefix <code>ud_</code>. Dashboards can then use it as a data source, and AI agents find it by its description.</p>
            <label>Name<span class="ex-prefixed"><span>ud_</span><input id="vName" autocomplete="off" spellcheck="false" autofocus></span></label>
            <label>Description<textarea id="vDesc" rows="3" placeholder="What it answers, its grain and units"></textarea></label>`;
        body.querySelector('#vName').value = currentView?.name ?? '';
        body.querySelector('#vDesc').value = currentView?.description ?? '';
        let replace = false;
        const ok = await imDialog({
            title: 'Save as view', body, wide: true,
            buttons: [{ text: 'Cancel', value: null }, { text: 'Save view', value: true, primary: true }],
            validate: async () => {
                const name = body.querySelector('#vName').value.trim();
                if (!name) return 'Give the view a name.';
                const taken = udViews.some(v => v.name === name.toLowerCase().replace(/[\s-]+/g, '_').replace(/^ud_/, ''));
                if (taken && !replace) { replace = true; return `There's already a view called ${name}. Press Save view again to replace it, or change the name.`; }
                try {
                    const v = await call('PUT', '/api/explore/views', { name, sql, description: body.querySelector('#vDesc').value, replace });
                    setView(v);
                    return null;
                } catch (e) { replace = false; return e.message + (e.data?.hint ? ' ' + e.data.hint : ''); }
            },
        });
        if (!ok) return;
        await loadViews();
        udBox.option('value', currentView.name);
        $('status').textContent = `Saved as report.${currentView.viewName}.`;
        loadCatalog();
    });

    // Save as for a view IntuiMetra ships: it's copied to a ud_ view first, then its SQL opens here.
    async function copyView(item) {
        const body = document.createElement('div');
        body.className = 'im-form';
        body.innerHTML = `<p class="im-form-note"><strong>${esc(item.text)}</strong> comes with IntuiMetra, so it can't be changed. Save a copy as one of this site's own views; its SQL then opens here to work on.</p>
            <label>Name<span class="ex-prefixed"><span>ud_</span><input id="vName" autocomplete="off" spellcheck="false" autofocus></span></label>
            <label>Description<textarea id="vDesc" rows="3"></textarea></label>`;
        body.querySelector('#vName').value = item.text;
        body.querySelector('#vDesc').value = item.comment ?? '';
        let saved = null;
        const ok = await imDialog({
            title: 'Save as my view', body, wide: true,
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
        await loadViews();
        loadCatalog();
        udBox.option('value', saved.name);   // opens its SQL (asks first if the editor has changes)
        $('status').textContent = `Copied ${item.text} to report.${saved.viewName}.` + (currentView?.name === saved.name ? ' Run it, change it, then Save view.' : '');
    }

    // Save view: replaces the view chosen in My views, after asking. Save as view is for a new name.
    $('cmdUpdateView').addEventListener('click', async () => {
        if (!currentView) { $('status').textContent = 'Choose a view in My views first.'; return; }
        const v = currentView;
        const selected = editor.getSelectedText();
        const sql = (selected.trim() ? selected : editor.getValue()).trim();
        if (!sql) { $('status').textContent = 'There\'s no SQL to save.'; return; }
        const ok = await imDialog({
            title: 'Save view',
            body: `<p>Replace the view <strong>${esc(v.name)}</strong> (report.${esc(v.viewName)}) with ${selected.trim() ? 'the selected SQL' : 'the SQL in the editor'}?</p>
                <p class="im-form-note">Dashboards and other views that use it see the change straight away. IntuiMetra refuses if its columns change while a Custom View or another view uses it. To keep the old one, use Save as view… with a new name.</p>`,
            buttons: [{ text: 'Cancel', value: null }, { text: 'Replace', value: true, primary: true }],
            validate: async () => {
                try {
                    setView(await call('PUT', '/api/explore/views', { name: v.name, sql, description: v.description, replace: true }));
                    return null;
                } catch (e) { return e.message + (e.data?.hint ? ' ' + e.data.hint : ''); }
            },
        });
        if (!ok) return;
        await loadViews();
        udBox.option('value', currentView.name);
        $('status').textContent = `Saved report.${currentView.viewName}.`;
        loadCatalog();
    });

    // A designer's Read-only setting on the chosen view (M49). The database keeps it as it is too.
    $('cmdViewReadOnly').addEventListener('click', async () => {
        if (!currentView) return;
        const to = !currentView.readOnly;
        try {
            const v = await call('PUT', '/api/explore/views/' + encodeURIComponent(currentView.name) + '/readonly', { readOnly: to });
            await loadViews();
            setView(udViews.find(x => x.name === v.name) || v);
            quietBox = true; udBox.option('value', null); udBox.option('value', v.name); quietBox = false;   // redraws "(read-only)"
            $('status').textContent = to ? `${v.name} is read-only: it can be run and saved under a new name, not changed or deleted.` : `${v.name} can be changed again.`;
        } catch (e) { $('status').textContent = e.message; }
    });

    $('cmdDeleteView').addEventListener('click', async () => {
        if (!currentView) { $('status').textContent = 'Choose a view in My views first.'; return; }
        const v = currentView;
        const ok = await imDialog({
            title: 'Delete view', body: `<p>Delete the view <strong>${esc(v.name)}</strong> (report.${esc(v.viewName)})?</p><p class="im-form-note">It can't be undone. IntuiMetra refuses if a Custom View or another view uses it.</p>`,
            buttons: [{ text: 'Cancel', value: null }, { text: 'Delete', value: true, danger: true }],
            validate: async () => { try { await call('DELETE', '/api/explore/views/' + encodeURIComponent(v.name)); return null; } catch (e) { return e.message; } },
        });
        if (!ok) return;
        setView(null);
        await loadViews();
        udBox.option('value', null);
        $('status').textContent = `Deleted ${v.name}.`;
        loadCatalog();
    });

    // ---- Explore Custom Views ----
    function showCurrent() {
        $('cvName').textContent = current ? current.name : 'New exploration';
        $('cvName').title = current ? `${current.name} (${current.code})` + (current.folder ? ` in ${current.folder}` : '') : 'Not saved yet';
        // IntuiMetra's own Explore views (M49): Save as only.
        // IntuiMetra's own and read-only Explore views (M49): Save as only.
        const locked = !!current && current.isEditable === false;
        $('cmdDelete').disabled = !current || locked;
        $('cmdSave').disabled = locked;
        $('cmdSave').title = !locked ? 'Save the SQL and the grid layout (Ctrl+S)'
            : current.isUserDefined ? 'This Explore view is set read-only: use Save as… to keep your changes, or set it back with Read-only'
            : 'This Explore view comes with IntuiMetra: use Save as… to keep your changes';
        $('cmdCvReadOnly').disabled = !current || !current.isUserDefined;
        $('cmdCvReadOnly').setAttribute('aria-pressed', current?.readOnly ? 'true' : 'false');
        if ($('cmdTasks')) $('cmdTasks').disabled = !current;   // a new exploration has nowhere to keep them yet
        document.title = (current ? current.name + ' — ' : '') + 'Explore — IntuiMetra Central';
        if (current) history.replaceState(null, '', '/explore?code=' + encodeURIComponent(current.code));
    }

    async function open(code) {
        const r = await call('GET', '/api/explore/cv/' + encodeURIComponent(code));
        current = r.view;
        setView(null);
        udBox.option('value', null);
        // The layout and the dates it opens with are saved together.
        const { period: saved, ...layout } = r.layout ? JSON.parse(r.layout) : {};
        period = saved || { ...FIRST_DATES };
        editor.setValue((r.sql || '') + '\n', -1);
        showDates();
        lastRun = null;
        results.clear();
        $('empty').hidden = false;
        pendingLayout = Object.keys(layout).length ? layout : null;
        showCurrent();
        markClean();
        await run();
        markClean();
    }

    async function confirmDiscard() {
        return !!(await imDialog({
            title: 'Not saved', body: '<p>The SQL or layout has changed since it was saved. Discard the changes?</p>',
            buttons: [{ text: 'Keep editing', value: null }, { text: 'Discard', value: true, danger: true }],
        }));
    }

    const content = () => {
        const layout = { ...(lastRun ? results.layout() : pendingLayout), ...(dates && usesDates() ? { period } : {}) };
        return { sql: editor.getValue().trim(), layout: Object.keys(layout).length ? JSON.stringify(layout) : null };
    };

    async function save() {
        if (!current) return saveAs();
        if (current.isEditable === false) {
            $('status').textContent = current.isUserDefined ? `${current.name} is set read-only. Use Save as… to keep your changes, or set it back with Read-only.`
                : `${current.name} comes with IntuiMetra, so it can't be saved over. Use Save as… to keep your changes.`;
            return;
        }
        try {
            await call('PUT', '/api/explore/cv/' + encodeURIComponent(current.code), Object.assign({ name: current.name, folder: current.folder }, content()));
            markClean();
            $('status').textContent = `Saved ${current.name}.`;
        } catch (e) { showError(e, 0); }
    }

    async function saveAs() {
        const owners = await call('GET', '/api/manage/owners').catch(() => []);
        const body = document.createElement('div');
        body.className = 'im-form';
        const mine = session?.login ?? '';
        body.innerHTML = `<label>Name<input id="cvN" autocomplete="off" autofocus></label>
            <div class="im-form-row"><label>Category<input id="cvC" autocomplete="off" placeholder="General"></label>
            <label>Subcategory<input id="cvS" autocomplete="off"></label></div>
            <label>Who sees it<select id="cvO" class="ex-select"></select></label>
            <p class="im-form-note">Explore views are opened in Explore, in IntuiMetra Central; the viewer shows dashboards only. One can read any core table, so it starts as yours only.</p>`;
        const sel = body.querySelector('#cvO');
        sel.append(new Option('Only me (' + mine + ')', mine), new Option('Everyone (published)', ''));
        for (const o of owners.filter(o => o.key.toLowerCase() !== mine.toLowerCase()))
            sel.append(new Option(`${o.name} (${o.kind})`, o.key));
        const [cat, sub] = (current?.folder || '').split('/');
        body.querySelector('#cvN').value = current ? current.name + ' copy' : '';
        body.querySelector('#cvC').value = cat || '';
        body.querySelector('#cvS').value = sub || '';
        let code = null;
        const ok = await imDialog({
            title: current ? 'Save as a new Explore view' : 'Save Explore view', body, wide: true,
            buttons: [{ text: 'Cancel', value: null }, { text: 'Save', value: true, primary: true }],
            validate: async () => {
                const name = body.querySelector('#cvN').value.trim();
                if (!name) return 'Give it a name.';
                const folder = [body.querySelector('#cvC').value.trim(), body.querySelector('#cvS').value.trim()].filter(Boolean).join('/');
                try {
                    code = (await call('POST', '/api/explore/cv', Object.assign({ name, folder, owners: sel.value ? [sel.value] : [], tasksFrom: current?.code ?? null }, content()))).code;
                    return null;
                } catch (e) { return e.message; }
            },
        });
        if (!ok) return;
        current = (await call('GET', '/api/explore/cv/' + encodeURIComponent(code))).view;
        showCurrent();
        markClean();
        $('status').textContent = `Saved ${current.name}.`;
    }

    $('cmdSave').addEventListener('click', () => save());
    $('cmdSaveAs').addEventListener('click', () => saveAs());
    $('cmdTasks')?.addEventListener('click', () => { if (current) window.intuiMetraTasks.open(current.code); });

    $('cmdNew').addEventListener('click', async () => {
        if (dirty && !(await confirmDiscard())) return;
        current = null; setView(null); lastRun = null; pendingLayout = null; period = { ...FIRST_DATES };
        udBox.option('value', null);
        editor.setValue('', -1);
        results.clear();
        $('empty').hidden = false;
        history.replaceState(null, '', '/explore');
        showCurrent();
        markClean();
        editor.focus();
    });

    $('cmdOpen').addEventListener('click', async () => {
        if (dirty && !(await confirmDiscard())) return;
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
            if (!shown.length) { box.innerHTML = '<div class="im-open-group">No Explore views</div>'; return; }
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
        const ok = await imDialog({ title: 'Open Explore view', body, wide: true,
            buttons: [{ text: 'Cancel', value: null }, { text: 'Open', value: true, primary: true }],
            validate: async () => chosen ? null : 'Choose a view.' });
        if (ok && chosen) await open(chosen).catch(e => showError(e, 0));
    });

    // A designer's Read-only setting on the open Explore view (M49), through its Custom View settings.
    $('cmdCvReadOnly').addEventListener('click', async () => {
        if (!current?.isUserDefined) return;
        const to = !current.readOnly;
        if (dirty) { $('status').textContent = 'Save or discard the changes before changing Read-only.'; return; }
        try {
            await call('PUT', '/api/manage/views/' + encodeURIComponent(current.code) + '/settings', {
                name: current.name, folder: current.folder, owners: current.owners,
                refreshMode: current.refreshMode, refreshMinutes: current.refreshMinutes, readOnly: to });
            current = (await call('GET', '/api/explore/cv/' + encodeURIComponent(current.code))).view;
            showCurrent();
            $('status').textContent = to ? `${current.name} is read-only: it can be run and copied with Save as…, not saved over or deleted.` : `${current.name} can be changed again.`;
        } catch (e) { $('status').textContent = e.message; }
    });

    $('cmdDelete').addEventListener('click', async () => {
        if (!current) return;
        const ok = await imDialog({
            title: 'Delete Explore view', body: `<p>Delete <strong>${esc(current.name)}</strong> for everyone? Its link stops working. This can't be undone.</p>`,
            buttons: [{ text: 'Cancel', value: null }, { text: 'Delete', value: true, danger: true }],
        });
        if (!ok) return;
        await call('DELETE', '/api/explore/cv/' + encodeURIComponent(current.code));
        $('status').textContent = `Deleted ${current.name}.`;
        current = null;
        showCurrent();
        history.replaceState(null, '', '/explore');
        markDirty();
    });

    $('cmdClose').addEventListener('click', async () => {
        if (dirty && !(await confirmDiscard())) return;
        dirty = false;
        if (central) window.chrome.webview.postMessage({ command: 'close', code: current?.code ?? null });
        else location.href = current ? '/view/' + encodeURIComponent(current.code) : '/';
    });
    window.addEventListener('beforeunload', e => { if (dirty && !central) { e.preventDefault(); e.returnValue = ''; } });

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
            b.innerHTML = '<div><img src="/img/intuimetra-logo.png" alt="" width="150" height="100"><p>Explore needs a designer or administrator signed in to IntuiMetra Central.</p></div>';
            b.hidden = false;
            return;
        }
        showCurrent();
        await Promise.all([loadCatalog(), loadViews()]).catch(e => { $('status').textContent = e.message; });
        if (window.intuiMetraExploreCode) await open(window.intuiMetraExploreCode).catch(e => showError(e, 0));
        else { editor.focus(); editor.navigateFileEnd(); }
        markClean();
    })();
})();
