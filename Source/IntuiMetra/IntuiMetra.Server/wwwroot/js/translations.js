// Translations (M73, design note §4.8): one type at a time. A column's captions: as many as wanted for a field,
// one of them the default.
(function () {
    const $ = id => document.getElementById(id);
    const HINTS = {
        column: 'A field without a default caption shows its field name. Ticking Default takes it off the field’s other caption.',
        '': 'IntuiMetra’s own wording in other languages, and the site’s words for anything that isn’t a field. Nothing in IntuiMetra uses these yet. Keep {0}, <strong> and the like as they are.'
    };
    const LANGUAGES = [{ code: 'es', name: 'Spanish' }, { code: 'de', name: 'German' }, { code: 'ja', name: 'Japanese' }];
    const KEPT = 'intuimetra-translations-type';

    async function call(method, url, body) {
        const r = await fetch(url, { method, headers: body ? { 'Content-Type': 'application/json' } : {}, body: body ? JSON.stringify(body) : undefined });
        const data = r.status === 204 ? null : await r.json().catch(() => null);
        if (!r.ok) throw data?.error || r.statusText;
        return data;
    }

    let columns = [], views = [];   // offered as they're typed
    const reading = call('GET', '/api/explore/catalog').then(c => {
        const list = (Array.isArray(c) ? c : Object.values(c).flat()).filter(x => x.schema === 'report');
        views = list.map(x => x.name).sort();
        columns = [...new Set(list.flatMap(x => x.columns.map(y => y.name)))].sort();
    }).catch(() => { });

    let grid = null;
    function show() {
        const type = $('type').value, column = type === 'column';
        $('hint').textContent = HINTS[type];
        const offer = list => ({ editorOptions: { dataSource: list(), minSearchLength: 0, maxItemCount: 50, openOnFieldClick: true, maxLength: 63, searchMode: 'contains' } });
        const entry = (old, x) => ({ type, source: x.source ?? old.source, view: 'view' in x ? x.view : old.view, text: x.text ?? old.text, isDefault: x.isDefault ?? old.isDefault ?? false, language: 'language' in x ? x.language : old.language });
        let rows = [];
        grid?.dispose();
        grid = new DevExpress.ui.dxDataGrid($('grid'), {
            dataSource: new DevExpress.data.CustomStore({
                key: 'id', loadMode: 'raw', cacheRawData: false,
                load: async () => rows = await call('GET', '/api/translations?type=' + encodeURIComponent(type)),
                insert: x => call('POST', '/api/translations', entry({}, x)),
                update: (id, x) => call('PUT', '/api/translations/' + id, entry(rows.find(r => r.id === id), x)),
                remove: id => call('DELETE', '/api/translations/' + id)
            }),
            height: '100%', showBorders: true, columnAutoWidth: false, rowAlternationEnabled: false, hoverStateEnabled: true, wordWrapEnabled: !column,
            searchPanel: { visible: true, width: 260 }, filterRow: { visible: true }, sorting: { mode: 'multiple' },
            scrolling: { mode: 'virtual' }, paging: { pageSize: 100 },
            editing: { mode: 'row', allowAdding: true, allowUpdating: true, allowDeleting: true, useIcons: true, newRowPosition: 'viewportTop',
                texts: { confirmDeleteMessage: column ? 'Delete this caption? Layouts and dashboards that chose it keep it.' : 'Delete this translation?', confirmDeleteTitle: 'Delete' } },
            columns: [
                { dataField: 'source', caption: column ? 'Field' : 'Original', sortOrder: 'asc', sortIndex: 0, validationRules: [{ type: 'required', message: column ? 'Enter the field’s name' : 'Enter the original words' }] },
                { dataField: 'view', caption: 'Only in the view', visible: column, width: 190, sortOrder: 'asc', sortIndex: 1 },
                { dataField: 'language', caption: 'Language', visible: !column, width: 130, sortOrder: 'asc', sortIndex: 2,
                    lookup: { dataSource: LANGUAGES, valueExpr: 'code', displayExpr: 'name', allowClearing: true } },
                { dataField: 'text', caption: column ? 'Caption' : 'Translation', editorOptions: { maxLength: column ? 100 : 500 }, validationRules: [{ type: 'required', message: column ? 'Enter a caption' : 'Enter the translation' }] },
                { dataField: 'isDefault', caption: 'Default', dataType: 'boolean', width: 90 },
                { dataField: 'modifiedLocal', caption: 'Changed', dataType: 'datetime', width: 160, allowEditing: false },
                { dataField: 'modifiedBy', caption: 'By', width: 130, allowEditing: false },
                { type: 'buttons', width: 90 }
            ],
            // The field's names are offered, but any can be typed: a Data Set's own SQL can name a column anything.
            onEditorPreparing: e => {
                if (!column || e.parentType !== 'dataRow' || !['source', 'view'].includes(e.dataField)) return;
                e.editorName = 'dxAutocomplete';
                Object.assign(e.editorOptions, offer(e.dataField === 'source' ? () => columns : () => views).editorOptions);
            },
            onInitNewRow: e => { e.data.isDefault = false; },
            // Another caption may just have lost its tick.
            onSaved: () => grid.refresh(),
            toolbar: { items: [{ name: 'addRowButton', showText: 'always', options: { text: column ? 'Add caption' : 'Add translation' } }, 'searchPanel'] }
        });
    }

    $('type').value = localStorage.getItem(KEPT) ?? 'column';
    if ($('type').selectedIndex < 0) $('type').value = 'column';
    $('type').addEventListener('change', () => { localStorage.setItem(KEPT, $('type').value); show(); });
    $('close').addEventListener('click', () => window.chrome?.webview ? window.chrome.webview.postMessage({ command: 'close' }) : history.back());
    reading.then(show);
})();
