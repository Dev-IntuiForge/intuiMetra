// IntuiMetra designer: file commands on the top bar (Save, Save As, Open, Delete, Settings).
// There is no separate publish: saving updates what the view's users see. Who those users
// are is set by the view's owners in Settings (M11): none = published to all users;
// otherwise users, user groups and locations, each known by a unique owner name.
window.intuiMetraFile = (function () {
    const api = '/api/manage';
    const view = () => window.intuiMetraView;
    let control = null;

    const esc = s => String(s ?? '').replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[c]);
    const splitFolder = f => { const p = (f || '').split('/'); return { cat: p[0] || '', sub: p.slice(1).join('/') }; };
    const joinFolder = (cat, sub) => [cat.trim(), sub.trim()].filter(Boolean).join('/');
    const notify = (text, type) => window.DevExpress?.ui?.notify ? DevExpress.ui.notify(text, type || 'success', 2000) : null;

    async function send(method, url, body) {
        const r = await fetch(url, {
            method,
            headers: body ? { 'Content-Type': 'application/json' } : {},
            body: body ? JSON.stringify(body) : undefined
        });
        const text = await r.text();
        if (!r.ok) throw new Error(text.replace(/^"|"$/g, '') || `The server answered ${r.status}.`);
        return text ? JSON.parse(text) : null;
    }

    const saver = () => control.findExtension('saveDashboard');
    const undo = () => control.findExtension('undoRedo');
    const isDirty = () => { const u = undo(); return !!(u && u.isChanged && u.isChanged()); };
    const markClean = () => { const u = undo(); if (u && u.isChanged) u.isChanged(false); };
    // Editable (M49): user defined (code UD_…) and not set read-only. IntuiMetra's own and read-only
    // views can be changed here, but only kept by Save as.
    const editable = () => { const v = view(); return !v?.code || v.isEditable !== false; };
    const lockedNote = () => view().isUserDefined
        ? 'is set read-only, so it can\'t be saved over. A designer can set it back in Settings, or use Save as… to keep your changes as a copy.'
        : 'comes with IntuiMetra, so it can\'t be saved over. Use Save as… to keep your changes as your own copy.';

    // Leaving IntuiMetra's own view with changes: they can't be saved there, so ask to discard them.
    async function ensureLeave(go) {
        if (!view().code) {   // a new view, never saved
            if (!isDirty()) { go(); return; }
            const choice = await imDialog({
                title: 'Unsaved changes', body: '<p>This new Custom View hasn\'t been saved.</p>',
                buttons: [{ text: 'Cancel', value: null }, { text: 'Discard', value: 'discard', danger: true }, { text: 'Save…', value: 'save', primary: true }]
            });
            if (choice === 'discard') go();
            else if (choice === 'save') saveNew();
            return;
        }
        if (editable()) { const s = saver(); if (s && s.ensureDashboardSaved) s.ensureDashboardSaved(go); else go(); return; }
        if (!isDirty()) { go(); return; }
        const choice = await imDialog({
            title: 'Unsaved changes',
            body: `<p><strong>${esc(view().name)}</strong> ${lockedNote()}</p>`,
            buttons: [{ text: 'Cancel', value: null }, { text: 'Save as…', value: 'saveas', primary: true }, { text: 'Discard changes', value: 'discard', danger: true }]
        });
        if (choice === 'discard') go();
        else if (choice === 'saveas') saveAs();
    }

    // Leave this view for another page, offering to save design changes first.
    function leaveTo(url) {
        const go = () => { markClean(); location.href = url; };
        ensureLeave(go);
    }

    // Close the designer and go back to the viewer, on the view last designed (after Save As,
    // the new one), offering to save changes first. In IntuiMetra Central the designer is its
    // own window: closing it shows the view in Central's main window.
    function close() {
        const code = view().code;
        const go = () => {
            markClean();
            if (window.chrome?.webview) window.chrome.webview.postMessage({ command: 'close', code: code || null });
            else location.href = code ? `/view/${encodeURIComponent(code)}` : '/';
        };
        ensureLeave(go);
    }

    // ---- Owners editor (Settings and Save As) ----

    let ownerChoices = null;
    async function owners() {
        if (!ownerChoices) ownerChoices = await send('GET', `${api}/owners`);
        return ownerChoices;
    }

    function ownerLabel(key) {
        const o = (ownerChoices || []).find(x => x.key.toLowerCase() === key.toLowerCase());
        const kinds = { group: 'group', location: 'location', user: 'user' };
        if (!o) return `${key} (no longer active)`;
        return o.name && o.name !== o.key ? `${o.key} · ${o.name}` : `${o.key} · ${kinds[o.kind]}`;
    }

    function ownersEditor(initial) {
        const el = document.createElement('div');
        el.className = 'im-owners';
        el.innerHTML = `<div class="im-owner-chips" aria-live="polite"></div>
            <div class="im-owner-add"><select aria-label="Add an owner"></select></div>
            <div class="im-owner-note"></div>`;
        const chips = el.querySelector('.im-owner-chips');
        const select = el.querySelector('select');
        const note = el.querySelector('.im-owner-note');
        let selected = [...initial];

        function draw() {
            chips.innerHTML = selected.length
                ? selected.map(k => `<span class="im-chip">${esc(ownerLabel(k))}<button type="button" data-key="${esc(k)}" aria-label="Remove ${esc(k)}">×</button></span>`).join('')
                : '<span class="im-chip im-chip-all">Everyone</span>';
            note.textContent = selected.length
                ? 'Only these users, the members of these groups and the users at these locations see this view.'
                : 'No owners: the view is published and every user sees it.';
            const groups = { group: 'User groups', location: 'Locations', user: 'Users' };
            select.innerHTML = '<option value="">Add an owner…</option>' + Object.entries(groups).map(([kind, label]) => {
                const opts = (ownerChoices || []).filter(o => o.kind === kind && !selected.some(s => s.toLowerCase() === o.key.toLowerCase()));
                return opts.length ? `<optgroup label="${label}">${opts.map(o => `<option value="${esc(o.key)}">${esc(o.key)} — ${esc(o.name)}</option>`).join('')}</optgroup>` : '';
            }).join('');
        }
        chips.addEventListener('click', e => {
            const k = e.target.closest('button')?.dataset.key;
            if (k) { selected = selected.filter(s => s !== k); draw(); select.focus(); }
        });
        select.addEventListener('change', () => {
            if (select.value) { selected.push(select.value); draw(); select.focus(); }
        });
        owners().then(draw, e => { note.textContent = 'Could not load owners: ' + e.message; });
        draw();
        el.value = () => [...selected];
        return el;
    }

    // ---- The view form (name, category, subcategory, owners) ----

    async function viewForm(title, initial, okText, extraNote) {
        const all = await send('GET', `${api}/views`).catch(() => []);
        const cats = [...new Set(all.map(v => splitFolder(v.folder).cat).filter(Boolean))].sort();
        const subs = [...new Set(all.map(v => splitFolder(v.folder).sub).filter(Boolean))].sort();
        const f = splitFolder(initial.folder);
        const body = document.createElement('div');
        body.className = 'im-form';
        body.innerHTML = `
            ${extraNote ? `<p class="im-form-note">${extraNote}</p>` : ''}
            <label>Name<input name="name" maxlength="100" autofocus value="${esc(initial.name)}"></label>
            <div class="im-form-row">
                <label>Category<input name="cat" list="im-cats" value="${esc(f.cat)}" placeholder="General"></label>
                <label>Subcategory<input name="sub" list="im-subs" value="${esc(f.sub)}"></label>
            </div>
            <datalist id="im-cats">${cats.map(c => `<option value="${esc(c)}">`).join('')}</datalist>
            <datalist id="im-subs">${subs.map(c => `<option value="${esc(c)}">`).join('')}</datalist>
            <div class="im-form-label">Owners</div>`;
        // IntuiMetra's own (M49): its name and category stay; owners and refresh are the site's choice.
        if (initial.code && initial.isUserDefined === false) {
            body.querySelectorAll('[name=name], [name=cat], [name=sub]').forEach(i => { i.disabled = true; });
            const n = document.createElement('p');
            n.className = 'im-form-note';
            n.textContent = 'This view comes with IntuiMetra: its name and category stay as they are. Who sees it, and its refresh, are yours to set.';
            body.insertBefore(n, body.firstChild);
        }
        // Read-only (M49): a designer's setting on a user defined view; while set, the name and category stay.
        let readOnlyBox = null;
        if (initial.code && initial.isUserDefined) {
            const ro = document.createElement('label');
            ro.className = 'im-check';
            ro.innerHTML = `<input type="checkbox" name="readOnly"> <span>Read-only <span class="im-form-note">open, run and copy only, so nobody changes it by accident; untick to change it again</span></span>`;
            body.insertBefore(ro, body.querySelector('.im-form-label'));
            readOnlyBox = ro.querySelector('input');
            readOnlyBox.checked = !!initial.readOnly;
            const lockNames = () => body.querySelectorAll('[name=name], [name=cat], [name=sub]').forEach(i => { i.disabled = readOnlyBox.checked && !!initial.readOnly; });
            readOnlyBox.addEventListener('change', lockNames);
            lockNames();
        }
        const ownersEl = ownersEditor(initial.owners || []);
        body.appendChild(ownersEl);
        // Automatic refresh (M36).
        const refresh = document.createElement('div');
        refresh.innerHTML = `
            <div class="im-form-row">
                <label>Refresh automatically in IntuiMetra Central<select name="refresh">
                    <option value="off">Off: press ▶ to refresh</option>
                    <option value="changes">When its data changes (data agents)</option>
                    <option value="interval">Every few minutes</option>
                </select></label>
                <label class="im-minutes">Minutes<input name="minutes" type="number" min="1" max="1440" step="1"></label>
            </div>`;
        const refreshNote = document.createElement('p');
        refreshNote.className = 'im-form-note';
        refreshNote.textContent = 'In the web viewer, people always refresh with ▶.';
        refresh.appendChild(refreshNote);
        body.appendChild(refresh);
        const mode = refresh.querySelector('[name=refresh]'), minutes = refresh.querySelector('[name=minutes]');
        mode.value = initial.refreshMode || 'off';
        minutes.value = initial.refreshMinutes || 15;
        const syncMinutes = () => { minutes.closest('label').hidden = mode.value !== 'interval'; };
        mode.addEventListener('change', syncMinutes);
        syncMinutes();
        if (initial.code) {
            const link = document.createElement('p');
            link.className = 'im-form-note';
            link.innerHTML = `Code <code>${esc(initial.code)}</code> · link <code>/view/${esc(initial.code)}</code> (never changes)`;
            body.appendChild(link);
        }
        const read = () => ({
            name: body.querySelector('[name=name]').value.trim(),
            folder: joinFolder(body.querySelector('[name=cat]').value, body.querySelector('[name=sub]').value) || null,
            owners: ownersEl.value(),
            refreshMode: body.querySelector('[name=refresh]').value,
            refreshMinutes: body.querySelector('[name=refresh]').value === 'interval' ? Number(body.querySelector('[name=minutes]').value) : null,
            ...(readOnlyBox ? { readOnly: readOnlyBox.checked } : {})
        });
        const ok = await imDialog({
            title, body, wide: true,
            buttons: [{ text: 'Cancel', value: null }, { text: okText, value: true, primary: true }],
            validate: () => {
                const r = read();
                if (!r.name) return 'A name is required.';
                if (r.refreshMode === 'interval' && !(r.refreshMinutes >= 1 && r.refreshMinutes <= 1440)) return 'Refresh every 1 to 1440 minutes.';
                if (readOnlyBox && r.readOnly !== !!initial.readOnly && initial.code === view()?.code && isDirty())
                    return 'The design has unsaved changes: save them or undo them before changing Read-only.';
                return null;
            }
        });
        body.read = read;
        return ok ? read() : null;
    }

    // ---- Commands ----

    function save() {
        if (!view().code) { saveNew(); return; }
        if (!editable()) { imDialog({ title: 'Save', body: `<p><strong>${esc(view().name)}</strong> ${lockedNote()}</p>` }); return; }
        const s = saver();
        if (!isDirty()) { notify('No changes to save.', 'info'); return; }
        s.saveDashboard();
    }

    async function saveAs() {
        const v = view();
        const form = await viewForm('Save As', { name: `Copy of ${v.name}`, folder: v.folder, owners: v.owners },
            'Save', 'Saves the current design, including unsaved changes, as a new Custom View.');
        if (form) await keepAs(form, 'Save As');
    }

    // A new view's first save: it gets its name, category and owners, and then a code.
    async function saveNew() {
        const form = await viewForm('Save new Custom View', { name: '', owners: [] }, 'Save');
        if (!form) return;
        const title = control.dashboard().title?.text;   // the stand-in title takes the name
        if (title && title() === view().name) title(form.name);
        await keepAs(form, 'Save');
    }

    async function keepAs(form, title) {
        let created;
        // Save as takes the view's automation tasks with it (M60).
        try { created = await send('POST', `${api}/views`, { ...form, tasksFrom: view().code || null }); }
        catch (e) { await imDialog({ title, body: esc(e.message) }); return; }
        const container = control.dashboardContainer();
        saver().performSaveDashboard(created.code, container.dashboard.getJSON())
            .done(() => { markClean(); location.href = `/design/${encodeURIComponent(created.code)}`; })
            .fail(async () => {
                await send('DELETE', `${api}/views/${encodeURIComponent(created.code)}`).catch(() => { });
            });
    }

    async function open() {
        const all = await send('GET', `${api}/views`);
        const body = document.createElement('div');
        body.className = 'im-open';
        body.innerHTML = `<input type="search" placeholder="Search" aria-label="Search Custom Views" autofocus>
            <div class="im-dlg-list" role="listbox" tabindex="0" aria-label="Custom Views"></div>`;
        const search = body.querySelector('input');
        const list = body.querySelector('.im-dlg-list');
        let chosen = null;
        function draw() {
            const q = search.value.trim().toLowerCase();
            const rows = all.filter(v => !q || `${v.name} ${v.folder || ''} ${v.code}`.toLowerCase().includes(q));
            let last = null;
            list.innerHTML = rows.map(v => {
                const folder = (v.folder || 'General').replace('/', ' › ');
                const head = folder !== last ? `<div class="im-open-group">${esc(folder)}</div>` : '';
                last = folder;
                const who = v.owners.length ? v.owners.join(', ') : 'Everyone';
                return `${head}<div class="im-open-row${v.code === view().code ? ' im-current' : ''}" role="option" data-code="${esc(v.code)}" aria-selected="false">
                    <span>${esc(v.name)}</span><small>${esc(who)}</small></div>`;
            }).join('') || '<div class="im-open-empty">No Custom Views match.</div>';
        }
        function pick(row) {
            list.querySelectorAll('.im-open-row').forEach(r => r.setAttribute('aria-selected', r === row ? 'true' : 'false'));
            chosen = row?.dataset.code || null;
            row?.scrollIntoView({ block: 'nearest' });
        }
        search.addEventListener('input', () => { draw(); pick(list.querySelector('.im-open-row')); });
        list.addEventListener('click', e => pick(e.target.closest('.im-open-row')));
        let box;
        list.addEventListener('dblclick', e => { pick(e.target.closest('.im-open-row')); if (chosen) box.close(true); });
        body.addEventListener('keydown', e => {
            if (e.key !== 'ArrowDown' && e.key !== 'ArrowUp') return;
            e.preventDefault();
            const rows = [...list.querySelectorAll('.im-open-row')];
            const i = rows.findIndex(r => r.dataset.code === chosen);
            pick(rows[Math.max(0, Math.min(rows.length - 1, i + (e.key === 'ArrowDown' ? 1 : -1)))]);
        });
        draw();
        const ok = await imDialog({
            title: 'Open Custom View', body, wide: true,
            buttons: [{ text: 'Cancel', value: null }, { text: 'Open', value: true, primary: true }],
            onOpen: (_, b) => { box = b; },
            validate: () => chosen ? null : 'Choose a Custom View.'
        });
        if (ok && chosen && chosen !== view().code) leaveTo(`/design/${encodeURIComponent(chosen)}`);
    }

    async function remove() {
        const v = view();
        const ok = await imDialog({
            title: 'Delete Custom View',
            body: `<p>Delete <strong>${esc(v.name)}</strong>?</p>
                   <p>Its dashboard and settings are removed for everyone, and its link stops working. This can't be undone.</p>`,
            buttons: [{ text: 'Cancel', value: null, primary: true }, { text: 'Delete', value: true, danger: true }]
        });
        if (!ok) return;
        try { await send('DELETE', `${api}/views/${encodeURIComponent(v.code)}`); }
        catch (e) { await imDialog({ title: 'Delete', body: esc(e.message) }); return; }
        markClean();
        document.body.innerHTML = `<div class="im-deleted"><p><strong>${esc(v.name)}</strong> was deleted.</p>
            <button type="button" class="im-primary">Open another Custom View</button></div>`;
        document.querySelector('.im-deleted button').addEventListener('click', async () => {
            const all = await send('GET', `${api}/views`);
            if (!all.length) return;
            window.intuiMetraView = { code: '', name: '', owners: [] };
            open();
        });
        document.title = 'Deleted — IntuiMetra Central';
    }

    // The view's automation tasks (M60) can name any element in the saved design, so unsaved changes are saved first.
    function tasks() {
        const open = () => window.intuiMetraTasks.open(view().code);
        const s = saver();
        if (editable() && isDirty() && s?.ensureDashboardSaved) s.ensureDashboardSaved(open);
        else open();
    }

    async function settings() {
        const v = view();
        const form = await viewForm('Custom View settings', v, 'Save settings');
        if (!form) return;
        try { await send('PUT', `${api}/views/${encodeURIComponent(v.code)}/settings`, form); }
        catch (e) { await imDialog({ title: 'Settings', body: esc(e.message) }); return; }
        const changedReadOnly = 'readOnly' in form && form.readOnly !== !!v.readOnly;
        Object.assign(v, form);
        document.title = `Design: ${v.name} — IntuiMetra Central`;
        if (changedReadOnly) { markClean(); location.reload(); return; }   // the bar changes with it
        notify(form.owners.length ? 'Settings saved.' : 'Settings saved. The view is published to everyone.');
    }

    return {
        attach: c => {
            control = c;
            document.addEventListener('keydown', e => {
                const busy = document.querySelector('.im-dlg-back') || document.querySelector('.im-xml:not([hidden])');
                if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 's' && !busy) { e.preventDefault(); save(); }
            });
        },
        save, saveAs, create: () => leaveTo('/design'), open, remove, settings, tasks, close, editable
    };
})();
