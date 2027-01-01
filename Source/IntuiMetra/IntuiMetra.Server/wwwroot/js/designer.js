// IntuiMetra designer: our ribbon (M57, design note §5.1b) in place of DevExpress's toolbar and
// toolbox. The toolbox stays in the page, hidden: an Insert button clicks the original item, so
// DevExpress adds it exactly as before, and the Dashboard and Advanced buttons open the original
// side panels.
window.intuiMetraDesigner = (function () {
    const readable = name => name.replace(/([a-z])([A-Z])/g, '$1 $2');
    const toolboxItem = type => document.querySelector(`.dx-dashboard-toolbox-item[data-item-type="${type}"]`);
    const line = d => `<path d="${d}" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round"/>`;
    const icons = {
        back: line('M15 5l-7 7 7 7'),
        add: line('M4 5h16v14H4z M4 9.5h16') + '<path d="M12 11.5v6M9 14.5h6" stroke="var(--im-ribbon-accent)" stroke-width="2" stroke-linecap="round"/>',
        edit: line('M20 10V5H4v14h7 M4 9.5h16') + '<path d="M13.5 19.5l.6-2.8 5.4-5.4 2.2 2.2-5.4 5.4z" fill="none" stroke="var(--im-ribbon-accent)" stroke-width="1.6" stroke-linejoin="round"/>',
        save: line('M5 4h11l3 3v13H5z M8 4v5h7V4 M8 20v-6h8v6'),
        saveAs: line('M4 4h10l3 3v5 M4 4v15h8 M7 4v4h6V4') + '<path d="M18 14v7M14.5 17.5h7" stroke="currentColor" stroke-width="1.8" stroke-linecap="round"/>',
        fresh: line('M6 3h8l4 4v14H6z M14 3v4h4 M12 11v6 M9 14h6'),
        open: line('M3 7V5h6l2 2h9v3 M3 7v12h15l3-9H6z'),
        remove: line('M5 7h14M10 4h4M7 7l1 13h8l1-13M10.5 10.5v6M13.5 10.5v6'),
        tasks: line('M4 6h9 M4 12h9 M4 18h6') + '<path d="M15 16l2.5 2.5L22 13" fill="none" stroke="var(--im-ribbon-accent)" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"/>',
        settings: line('M4 7h9M17 7h3M4 17h3M11 17h9') + '<circle cx="15" cy="7" r="2" fill="none" stroke="currentColor" stroke-width="1.6"/><circle cx="9" cy="17" r="2" fill="none" stroke="currentColor" stroke-width="1.6"/>',
        undo: line('M8 5L4 9l4 4 M4 9h10a5 5 0 0 1 0 10h-3'),
        redo: line('M16 5l4 4-4 4 M20 9H10a5 5 0 0 0 0 10h3'),
        title: line('M5 7V5h14v2 M12 5v14 M9 19h6'),
        currency: line('M12 4v16 M16 7.5C15 6.4 13.7 6 12 6c-2.300 0-4 1.100-4 3s1.700 2.600 4 3 4 1.200 4 3-1.700 3-4 3c-1.800 0-3.200-.500-4.200-1.700'),
        colours: line('M4 4h7v7H4z M13 4h7v7h-7z M4 13h7v7H4z M13 13h7v7h-7z'),
        size: line('M4 5h16v14H4z M8 12h8 M10 10l-2 2 2 2 M14 10l2 2-2 2'),
        xml: line('M8 7l-5 5 5 5 M16 7l5 5-5 5 M13.500 5l-3 14'),
        data: '<ellipse cx="12" cy="6" rx="7" ry="2.500" fill="none" stroke="currentColor" stroke-width="1.6"/>' + line('M5 6v12c0 1.400 3.100 2.500 7 2.500s7-1.100 7-2.500V6 M5 12c0 1.400 3.100 2.500 7 2.500s7-1.100 7-2.500'),
        parameters: line('M5 5h14v5H5z M5 14h14v5H5z M8 7.500h3 M8 16.500h6'),
        dates: line('M4 6h16v14H4z M4 10h16 M8 3v5 M16 3v5'),
        chevron: line('M7 14l5-5 5 5')
    };
    const svg = icon => `<svg viewBox="0 0 24 24" aria-hidden="true">${icons[icon]}</svg>`;

    // { name, label, tip, icon | item (a toolbox item's own icon), click, enabled() }
    function button(b, small) {
        const el = document.createElement('button');
        el.type = 'button';
        el.className = small ? 'im-qb' : 'im-rb';
        el.dataset.name = b.name;
        el.title = b.tip || b.label;
        el.setAttribute('aria-label', b.label);
        el.innerHTML = `<i>${b.icon ? svg(b.icon) : ''}</i>${small && !b.text ? '' : `<span>${b.label}</span>`}`;
        el.addEventListener('click', b.click);
        if (b.item) copyIcon(el, b.item);
        return el;
    }
    // The hidden toolbox may not be drawn yet: copy its icon in when it is.
    function copyIcon(el, type, tries = 0) {
        const from = toolboxItem(type)?.querySelector('svg');
        if (from) el.querySelector('i').appendChild(from.cloneNode(true));
        else if (tries < 50) setTimeout(() => copyIcon(el, type, tries + 1), 100);
    }

    function fileButtons() {
        const f = window.intuiMetraFile, mine = window.intuiMetraView?.isUserDefined;
        const open = { name: 'open', label: 'Open', tip: 'Open another Custom View', icon: 'open', click: f.open };
        const fresh = { name: 'new', label: 'New', tip: 'Start a new Custom View', icon: 'fresh', click: f.create };
        // Not saved yet: nothing to copy, set or delete.
        if (!window.intuiMetraView?.code) return [{ name: 'save', label: 'Save', icon: 'save', click: f.save, tip: 'Save (Ctrl+S): asks for its name, category and owners' }, fresh, open];
        // IntuiMetra's own and read-only views (M49): Save as only; no Save or Delete.
        if (!f.editable()) return [
            { name: 'saveas', label: 'Save as', icon: 'saveAs', click: f.saveAs, tip: mine ? 'This view is set read-only, so save a copy to change it' : 'This view comes with IntuiMetra, so save your own copy to change it' },
            fresh,
            open,
            { name: 'settings', label: mine ? 'Read-only' : 'Settings', icon: 'settings', click: f.settings, tip: mine ? 'Settings: Read-only, owners and refresh' : 'Settings: owners and refresh (the name and category come with IntuiMetra)' }
        ];
        return [
            { name: 'save', label: 'Save', icon: 'save', click: f.save, tip: 'Save (Ctrl+S): users of this view see the change' },
            { name: 'saveas', label: 'Save as', icon: 'saveAs', click: f.saveAs, tip: 'A new Custom View from this design' },
            fresh,
            open,
            { name: 'settings', label: 'Settings', icon: 'settings', click: f.settings, tip: 'Name, category and owners' },
            { name: 'delete', label: 'Delete', icon: 'remove', click: f.remove, tip: 'Delete this Custom View' }
        ];
    }

    async function pageSize(control) {
        const o = control.dashboard().layoutOptions;
        const body = document.createElement('div');
        body.className = 'im-form';
        const part = (key, label, fit) => `<div class="im-form-row"><label>${label}<select name="${key}"><option value="Auto">${fit}</option><option value="Fixed">Fixed size, with a scroll bar if it doesn't fit</option></select></label>
            <label class="im-minutes">Pixels<input name="${key}Px" type="number" min="100" max="10000" step="10"></label></div>`;
        body.innerHTML = part('width', 'Width', 'Fit the window') + part('height', 'Height', 'Fit the window');
        const get = n => body.querySelector(`[name=${n}]`);
        ['width', 'height'].forEach(k => {
            get(k).value = o[k].mode() === 'Fixed' ? 'Fixed' : 'Auto';
            get(k + 'Px').value = o[k].value() || (k === 'width' ? 1200 : 800);
            const sync = () => { get(k + 'Px').closest('label').hidden = get(k).value !== 'Fixed'; };
            get(k).addEventListener('change', sync);
            sync();
        });
        const ok = await imDialog({
            title: 'Page size', body, wide: true,
            buttons: [{ text: 'Cancel', value: null }, { text: 'Apply', value: true, primary: true }],
            validate: () => ['width', 'height'].some(k => get(k).value === 'Fixed' && !(+get(k + 'Px').value >= 100 && +get(k + 'Px').value <= 10000)) ? 'A fixed size is 100 to 10000 pixels.' : null
        });
        if (!ok) return;
        const undo = control.findExtension('undoRedo')?._undoEngine?.();
        undo?.start();
        try {
            ['width', 'height'].forEach(k => {
                if (o[k].mode() !== get(k).value) o[k].mode(get(k).value);
                if (get(k).value === 'Fixed') o[k].value(+get(k + 'Px').value);
            });
        }
        finally { undo?.end(); }
    }

    const usesDates = dashboard => /[@?]DateRange\b/i.test(JSON.stringify(dashboard.getJSON().DataSources || {}));

    // The dates in use: usually what the dashboard starts with, but DevExpress's own parameter window
    // (when the parameters are visible) shows others without changing the design.
    function datesNow(control) {
        const dates = window.intuiMetraDates, p = JSON.parse(control.getDashboardState() || '{}').Parameters;
        return p && dates.NAMES.range in p ? dates.read(n => p[n]) : dates.starts(control.dashboard());
    }

    // The five date parameters can't be deleted, renamed or given another type: the queries that follow
    // the dates, and the Dates window, need them. The server puts them right on saving too.
    function keepDateParameters(control) {
        const names = Object.values(window.intuiMetraDates?.NAMES || {}), panel = control.findExtension('dashboardParameterEditor')?._viewModel;
        if (!panel) return;
        const kept = () => names.includes(panel.selectedParameter()?.name());
        const remove = panel.removeParameter;
        panel.removeParameter = () => kept()
            ? DevExpress.ui.notify('The dates need this parameter, so it can’t be deleted. Untick Visible to hide it.', 'info', 4000)
            : remove();
        const yes = () => true;
        const lock = editor => {
            document.documentElement.classList.toggle('im-kept-parameter', kept());   // hides its bin
            if (!editor || !kept()) return;
            Object.assign(editor.commonParameterSettings.disabledFilterRules, { name: yes, type: yes, allowNull: yes, allowMultiselect: yes });
            Object.assign(editor.lookUpParameterType.disabledFilterRules, { lookUpSourceType: yes });
        };
        panel.parameterEditorViewModel.subscribe(lock);
        lock(panel.parameterEditorViewModel());
        // Cleared, a range, X or Y goes back to its default: every query that follows the dates needs one.
        const { range, x, y } = window.intuiMetraDates.NAMES, usual = { [range]: 'This Month To Date', [x]: 1, [y]: 1 };
        control.dashboard().parameters().filter(p => p.name() in usual).forEach(p => p.defaultValue.subscribe(v => {
            if (v == null || v === '') p.defaultValue(usual[p.name()]);
        }));
    }

    // The dates in the dashboard's title bar, beside Export, as the viewer has them beside ▶.
    function datesInTitle(control) {
        const dates = window.intuiMetraDates, api = control.findExtension('viewerApi');
        if (!dates || !api) return;
        const range = d => d && usesDates(d) && dates.complete(d) ? datesNow(control) : null;
        api.on('dashboardTitleToolbarUpdated', e => {
            const p = range(control.dashboard());
            if (p) e.options.actionItems.unshift({ name: 'im-dates', type: 'button', text: dates.label(p), hint: 'Change the dates', click: () => startDates(control) });
        });
        const watch = ko.computed(() => JSON.stringify(range(control.dashboard()))).extend({ rateLimit: { timeout: 100, method: 'notifyWhenChangesStop' } });
        watch.subscribe(() => api.updateDashboardTitleToolbar());
        control.on('dashboardStateChanged', () => api.updateDashboardTitleToolbar());
        api.updateDashboardTitleToolbar();
        window.addEventListener('pagehide', () => watch.dispose());
    }

    // The range the dashboard starts with (M59), wherever it's opened, printed or sent by automation.
    async function startDates(control) {
        const dashboard = control.dashboard(), dates = window.intuiMetraDates;
        if (!dates.starts(dashboard)) { imDialog({ title: 'Dates', body: '<p>This dashboard doesn’t have the date parameters. Close it and open it again to add them.</p>' }); return; }
        const p = await dates.choose({
            title: 'Dates', period: datesNow(control),
            note: 'The date range this dashboard starts with. People can choose another in the viewer; scheduled reports use this one.'
        });
        if (!p) return;
        const undo = control.findExtension('undoRedo')?._undoEngine?.();
        undo?.start();
        try { dates.setStart(dashboard, p); }
        finally { undo?.end(); }
        // Choosing the range it already starts with changes nothing in the design, but may differ from what's showing.
        if (JSON.stringify(datesNow(control)) !== JSON.stringify(p)) control.setDashboardState({ Parameters: dates.state(p) });
    }

    function build(control, toolbox) {
        const f = window.intuiMetraFile, undo = control.findExtension('undoRedo');
        // Right-click an element: its fields' captions (M73).
        control.findExtension('viewerApi')?.on('itemWidgetCreated', e => {
            const el = e.getWidget?.()?.element?.(), node = el?.get ? el.get(0) : el;
            node?.addEventListener('contextmenu', x => { if (window.intuiMetraElement.captionMenu(control, e.itemName, x)) { x.preventDefault(); x.stopPropagation(); } }, true);   // before the grid's own menu
        });
        const selected = () => control._actualLayoutController()?.selectedDashboardItem() || null;
        const panel = id => () => {
            const item = toolbox.menuItems().find(m => m.id === id);
            if (item?.selected?.() && toolbox.menuVisible()) toolbox.closeMenu();
            else toolbox.selectMenuItem(item);
        };
        const closePanel = () => { if (toolbox.menuVisible()) toolbox.closeMenu(); };   // a side panel covers the dashboard
        const insert = (label, group) => ({
            label, buttons: toolbox.toolboxGroups().find(g => g.name === group)?.items().map(i => {
                const type = i.type || i.name;
                return { name: 'item-' + type, label: names[type] || readable(type), tip: 'Add: ' + readable(type), item: type, click: () => toolboxItem(type)?.click() };
            }) || []
        });
        const names = { TextBox: 'Text', ScatterChart: 'Scatter', BoundImage: 'Data image', GeoPointMap: 'Points', ChoroplethMap: 'Regions', BubbleMap: 'Bubbles', PieMap: 'Pies', RangeFilter: 'Range', ComboBox: 'Drop-down', ListBox: 'List', TreeView: 'Tree', DateFilter: 'Date', TabContainer: 'Tabs' };

        const tabs = [
            { name: 'Home', groups: [
                { label: 'Element', buttons: [
                    { name: 'add-element', label: 'Add element', tip: 'Add an element: choose a query and the fields to show', icon: 'add', click: () => { closePanel(); window.intuiMetraElement.add(control); } },
                    { name: 'edit-element', label: 'Edit element', icon: 'edit', click: () => window.intuiMetraElement.edit(control, selected()) }] },
                { label: 'Custom View', buttons: fileButtons() },
                { label: 'Automation', buttons: window.intuiMetraTasks && window.intuiMetraView?.code ? [{ name: 'tasks', label: 'Tasks', tip: 'What IntuiMetra sends from this view by itself, and where to', icon: 'tasks', click: () => { closePanel(); f.tasks(); } }] : [] }] },
            { name: 'Insert', groups: [insert('Elements', 'common'), insert('Maps', 'maps'), insert('Filters', 'filter'), insert('Layout', 'layout')] },
            { name: 'Dashboard', groups: [{ label: 'Dashboard', buttons: [
                ...(window.intuiMetraDates ? [{ name: 'dates', label: 'Dates', tip: 'The date range this dashboard starts with', icon: 'dates', click: () => { closePanel(); startDates(control); } }] : []),
                { name: 'title', label: 'Title', icon: 'title', click: panel('dashboard-title-editor') },
                { name: 'currency', label: 'Currency', icon: 'currency', click: panel('dashboard-currency-editor') },
                { name: 'colours', label: 'Colours', icon: 'colours', click: panel('dashboard-color-scheme-editor') },
                { name: 'size', label: 'Page size', icon: 'size', tip: 'Fit the window, or a fixed width or height', click: () => pageSize(control) }] }] },
            { name: 'Advanced', groups: [{ label: 'Data', buttons: [
                { name: 'data-sources', label: 'Data sources', tip: 'Data sources, their queries and custom SQL', icon: 'data', click: panel('data-source-browser') },
                { name: 'parameters', label: 'Parameters', icon: 'parameters', click: panel('dashboard-parameter-editor') }] },
                ...(f.editable() && window.intuiMetraView?.code ? [{ label: 'Definition', buttons: [{ name: 'xml', label: 'Edit XML', tip: 'Edit XML (specialist): the saved dashboard definition as text', icon: 'xml', click: () => window.intuiMetraXml.open(control) }] }] : [])] }
        ];

        const bar = document.getElementById('im-ribbon');
        bar.innerHTML = '<div class="im-rib-top"><div class="im-quick"></div><div class="im-tabs" role="tablist" aria-label="Designer"></div><div class="im-rib-name"></div></div><div class="im-panels"></div>';
        const quick = bar.querySelector('.im-quick'), tabRow = bar.querySelector('.im-tabs'), panels = bar.querySelector('.im-panels');
        bar.querySelector('.im-rib-name').textContent = window.intuiMetraView?.name || '';

        // Back to the viewer is outside the tabs, so it's always there. In Central it closes the
        // designer window and shows the view in the main window.
        quick.appendChild(button({ name: 'close', label: 'Viewer', text: true, tip: 'Close the designer and go back to the viewer (offers to save changes first)', icon: 'back', click: () => f.close() }, true));
        if (f.editable()) quick.appendChild(button({ name: 'quick-save', label: 'Save', tip: 'Save (Ctrl+S)', icon: 'save', click: f.save }, true));
        const back = quick.appendChild(button({ name: 'undo', label: 'Undo', tip: 'Undo (Ctrl+Z)', icon: 'undo', click: () => undo.undo() }, true));
        const again = quick.appendChild(button({ name: 'redo', label: 'Redo', tip: 'Redo (Ctrl+Y)', icon: 'redo', click: () => undo.redo() }, true));

        const remember = (k, v) => { try { localStorage.setItem(k, v); } catch { /* private window */ } };
        const recall = k => { try { return localStorage.getItem(k); } catch { return null; } };
        const collapse = on => {
            bar.classList.toggle('im-collapsed', on);
            fold.title = on ? 'Keep the ribbon open' : 'Show the tabs only';
            fold.setAttribute('aria-label', fold.title);
            fold.setAttribute('aria-expanded', String(!on));
            remember('im-ribbon-collapsed', on ? '1' : '');
        };
        function show(name) {
            tabRow.querySelectorAll('[role=tab]').forEach(t => { const on = t.dataset.tab === name; t.setAttribute('aria-selected', String(on)); t.tabIndex = on ? 0 : -1; });
            panels.querySelectorAll('.im-panel').forEach(p => { p.hidden = p.dataset.tab !== name; });
        }
        tabs.forEach(t => {
            const tab = document.createElement('button');
            tab.type = 'button';
            tab.setAttribute('role', 'tab');
            tab.dataset.tab = t.name;
            tab.textContent = t.name;
            tab.addEventListener('click', () => { closePanel(); if (bar.classList.contains('im-collapsed')) collapse(false); show(t.name); });
            tab.addEventListener('dblclick', () => collapse(true));
            tabRow.appendChild(tab);
            const p = document.createElement('div');
            p.className = 'im-panel';
            p.dataset.tab = t.name;
            p.setAttribute('role', 'tabpanel');
            p.setAttribute('aria-label', t.name);
            t.groups.filter(g => g.buttons.length).forEach(g => {
                const group = document.createElement('div');
                group.className = 'im-group';
                group.innerHTML = `<div class="im-group-buttons"></div><small>${g.label}</small>`;
                g.buttons.forEach(b => group.firstChild.appendChild(button(b)));
                p.appendChild(group);
            });
            panels.appendChild(p);
        });
        tabRow.addEventListener('keydown', e => {
            if (e.key !== 'ArrowRight' && e.key !== 'ArrowLeft') return;
            const all = [...tabRow.querySelectorAll('[role=tab]')];
            const next = all[(all.indexOf(e.target) + (e.key === 'ArrowRight' ? 1 : -1) + all.length) % all.length];
            show(next.dataset.tab);
            next.focus();
        });
        const fold = document.createElement('button');
        fold.type = 'button';
        fold.className = 'im-qb im-fold';
        fold.innerHTML = `<i>${svg('chevron')}</i>`;
        fold.addEventListener('click', () => collapse(!bar.classList.contains('im-collapsed')));
        bar.querySelector('.im-rib-top').appendChild(fold);
        collapse(recall('im-ribbon-collapsed') === '1');
        show('Home');

        // Edit element follows the focused element; Undo and Redo follow the history.
        const editButton = bar.querySelector('[data-name=edit-element]'), datesButton = bar.querySelector('[data-name=dates]');
        const refresh = () => {
            const item = selected();
            editButton.disabled = !item;
            editButton.title = item ? `Edit “${item.name()}”` : 'Click an element in the dashboard first, then edit it here';
            if (datesButton) {
                const d = control.dashboard();
                datesButton.disabled = !d || !usesDates(d) || !window.intuiMetraDates.complete(d);
                datesButton.title = datesButton.disabled ? 'None of the queries follow the dates yet. Choose the date field in Add element, or use @DateRange in custom SQL' : 'The date range this dashboard starts with';
            }
            const engine = undo?._undoEngine?.();
            back.disabled = !engine?.undoEnabled?.();
            again.disabled = !engine?.redoEnabled?.();
        };
        const watch = ko.computed(refresh);
        window.addEventListener('pagehide', () => watch.dispose());
        // Pressing a ribbon button mustn't take the focus off the element in the dashboard.
        bar.addEventListener('mousedown', e => e.preventDefault());
        // DevExpress drops it on any click that reaches the page outside the dashboard.
        bar.addEventListener('pointerdown', e => e.stopPropagation());
    }

    return {
        onBeforeRender: function (control) {
            const toolbox = control.findExtension('toolbox');
            if (!toolbox) return;
            // Our Open and Save as keep the page on the view being designed; DevExpress's own
            // New and Open would load another dashboard without changing the page.
            control.unregisterExtension('createDashboard', 'openDashboard', 'designerToolbar');
            window.intuiMetraFile.attach(control);
            window.intuiMetraPdf.attach(control);   // exports from here look as they will in the viewer
            document.documentElement.classList.add('im-ribbon');
            // After every extension has started: the side panels are registered then.
            let built = false;
            control.on('dashboardInitialized', () => { if (!built) { built = true; build(control, toolbox); datesInTitle(control); keepDateParameters(control); } });
        }
    };
})();
