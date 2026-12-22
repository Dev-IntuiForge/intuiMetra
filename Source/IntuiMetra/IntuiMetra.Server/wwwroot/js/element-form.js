// The Add element / Edit element form (M57, design note §5.1b): choose a query by name, what to
// show it as and the fields. Deliberately not a query builder: no tables, joins or SQL.
// open() resolves with the result, or null when cancelled:
//   { rows: [{ id, field, visible, caption, summary }], drillDown, at | saveAs, save }
// Two kinds of change (Jeff, 2026-12-23): the query has changed when its set of fields has; visible,
// caption, summary, order, Show as and drill-down only change the element. element.js does the rest.
window.intuiMetraElementForm = (function () {
    const api = '/api/picker';
    const esc = s => String(s ?? '').replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[c]);

    // Median is missing: DevExpress can't total it in PostgreSQL.
    const COUNTS = [['Count', 'Count'], ['CountDistinct', 'Number of different']];
    const DIMENSION = [['', 'Show each'], ...COUNTS];
    const MEASURE = [['Sum', 'Sum'], ['Average', 'Average'], ['Min', 'Lowest'], ['Max', 'Highest'], ...COUNTS,
        ['Mode', 'Most common'], ['StdDev', 'Standard deviation'], ['StdDevp', 'Standard deviation (all)'], ['Var', 'Variance'], ['Varp', 'Variance (all)']];
    const summaries = f => f.role === 'measure' ? MEASURE : DIMENSION;
    const usual = f => f.role === 'measure' ? f.summary : '';
    const named = f => f.caption || f.name;   // no default set: the field name (Jeff)
    // A summary that isn't the usual one says so, so an average is never headed like a total.
    const captionFor = (f, summary) => summary === usual(f) ? named(f) : `${named(f)} (${summaries(f).find(s => s[0] === summary)[1].toLowerCase()})`;

    async function call(method, url, body) {
        const r = await fetch(api + url, { method, headers: body ? { 'Content-Type': 'application/json' } : {}, body: body ? JSON.stringify(body) : undefined });
        const text = await r.text();
        if (!r.ok) {
            let message = '';
            try { message = JSON.parse(text).error; } catch { /* not JSON */ }
            throw new Error(message || `The server answered ${r.status}.`);
        }
        return text ? JSON.parse(text) : null;
    }

    // Asks for a query's name. Null when cancelled.
    async function askName(suggested, taken, why) {
        const body = document.createElement('div');
        body.className = 'im-form';
        body.innerHTML = `<p>${esc(why)}</p><label>Name<input name="name" maxlength="100" autofocus value="${esc(suggested)}"></label>`;
        const input = body.querySelector('input');
        const ok = await imDialog({
            title: 'Save query', body,
            buttons: [{ text: 'Cancel', value: null }, { text: 'Save', value: true, primary: true }],
            onOpen: () => setTimeout(() => input.select()),
            validate: () => !input.value.trim() ? 'A name is required.'
                : taken.some(t => t.toLowerCase() === input.value.trim().toLowerCase()) ? 'This dashboard already has a query with that name.' : null
        });
        return ok ? input.value.trim() : null;
    }
    const freeName = (name, taken) => {
        const used = n => taken.some(t => t.toLowerCase() === n.toLowerCase());
        const first = name.replace(/ \d+$/, ''), base = used(first) ? first : name;   // "Sales 2" is followed by "Sales 3"
        let n = 2, free = name;
        while (used(free)) free = `${base} ${n++}`;
        return free;
    };

    async function open({ host, element }) {
        const editing = !!element, blank = !element?.rows.length, title = editing ? `Edit “${element.title}”` : 'Add element';
        let ready;
        try { ready = await call('GET', '/queries'); }
        catch (e) { await imDialog({ title, body: `<p>${esc(e.message)}</p>` }); return null; }
        const view = name => ready.find(q => q.view === name);   // its fields, in plain words
        if (editing && element.query && !view(element.query.view)) {
            await imDialog({ title, body: `<p>The view behind “${esc(element.query.query)}” isn’t available, so its fields can’t be listed.</p>` });
            return null;
        }

        // The query in use: { saved, name, fields (all the view's), was: Set of its saved fields, ready | at }
        let query = null;
        let chosen = [];        // the element's rows: { id, field, visible, caption, typed, summary, asDefault, fixed }
        let left = null, right = null;   // the selected rows
        let nameMatch = true, clean = '';
        let advanced = false;
        try { advanced = localStorage.getItem('im-element-advanced') === '1'; } catch { /* private window */ }
        const closed = new Set();

        const body = document.createElement('div');
        body.className = 'im-pick';
        body.innerHTML = `
            <div class="im-pick-top">
                <label for="im-pick-query">Query</label>
                <div class="im-pick-query"><select id="im-pick-query"></select>
                    <button type="button" data-do="save" title="Save the query’s fields under its own name">Save</button>
                    <button type="button" data-do="saveAs" title="Save these fields as another query">Save as…</button></div>
                <label id="im-show-label">Show as</label>
                <div class="im-pick-show"></div>
            </div>
            <p class="im-pick-about"></p>
            <div class="im-pick-lists">
                <section><h3>Available fields</h3>
                    <input type="search" placeholder="Search" aria-label="Search the available fields">
                    <div class="im-pick-list im-dlg-list" data-side="left" role="listbox" tabindex="0" aria-label="Available fields"></div></section>
                <div class="im-pick-move">
                    <button type="button" data-move="add" title="Add the selected field" aria-label="Add the selected field">›</button>
                    <button type="button" data-move="remove" title="Take the selected field off" aria-label="Take the selected field off">‹</button>
                    <button type="button" data-move="clear" title="Take all fields off" aria-label="Take all fields off">«</button>
                    <button type="button" data-move="up" title="Move the selected field up" aria-label="Move the selected field up">↑</button>
                    <button type="button" data-move="down" title="Move the selected field down" aria-label="Move the selected field down">↓</button></div>
                <section><h3>Fields in the query <small>ticked ones are shown, from top to bottom as columns</small></h3>
                    <div class="im-pick-list im-dlg-list" data-side="right" aria-label="Fields in the query"></div></section>
            </div>
            <div class="im-pick-foot"><button type="button" class="im-pick-more" aria-expanded="false"><i></i>Advanced</button>
                <label class="im-pick-drill"><input type="checkbox"> <span>Drill down: show one level at a time, and open a row to see the next</span></label></div>`;
        const pick = body.querySelector('#im-pick-query');
        const saveButton = body.querySelector('[data-do=save]'), saveAsButton = body.querySelector('[data-do=saveAs]');
        const about = body.querySelector('.im-pick-about');
        const lists = body.querySelector('.im-pick-lists');
        const search = body.querySelector('input[type=search]');
        const from = body.querySelector('[data-side=left]');
        const to = body.querySelector('[data-side=right]');
        const more = body.querySelector('.im-pick-more');
        const drill = body.querySelector('.im-pick-drill');
        const drillBox = drill.querySelector('input');
        let box = null;

        // ---- What has changed ----

        // SELECT <unique fields>: the saved ones in their own order, then the new ones.
        const real = () => { const now = new Set(chosen.filter(c => !c.field.calculated).map(c => c.field.name)); return [...new Set([...(query?.was || []), ...now])].filter(f => now.has(f)); };
        const added = () => query ? real().filter(f => !query.was.has(f)) : [];
        const label = name => named(query.fields.find(f => f.name === name) || { name });
        const removed = () => query ? [...query.was].filter(f => !real().includes(f)) : [];
        const queryChanged = () => !!query && (added().length > 0 || removed().length > 0);
        const state = () => JSON.stringify([chosen.filter(c => c.visible).map(c => [c.id, c.field.name, c.caption, c.summary]), drillDown(), query && query.key]);
        const elementChanged = () => state() !== clean;

        // ---- Drawing ----

        function drawQueries() {
            const mine = host.queries().filter(q => view(q.view));
            const folders = [...new Set(ready.map(q => q.folder || 'General'))];
            pick.innerHTML = (query ? '' : '<option value="">Select a query…</option>')
                + (mine.length ? `<optgroup label="In this dashboard">${mine.map(q => `<option value="${esc(keyOf(q))}">${esc(q.query)}</option>`).join('')}</optgroup>` : '')
                + folders.map(f => `<optgroup label="Ready-made: ${esc(f.replace('/', ' › '))}">${ready.map((q, i) => (q.folder || 'General') === f ? `<option value="r${i}">${esc(q.name)}</option>` : '').join('')}</optgroup>`).join('');
            pick.value = query ? query.key : '';
        }
        const keyOf = q => `d${JSON.stringify([q.source, q.query])}`;

        function drawState() {
            const changed = queryChanged();
            lists.toggleAttribute('inert', !query);
            body.classList.toggle('im-none', !query);
            saveButton.disabled = !changed || !query.saved || !real().length;
            saveAsButton.disabled = !query || !real().length;
            const can = levels() > 1;
            drill.hidden = !advanced || !(chosen.filter(c => c.visible && !c.summary).length > 1 || drillBox.checked);
            drillBox.disabled = !can && !drillBox.checked;
            drill.querySelector('span').textContent = can ? 'Drill down: show one level at a time, and open a row to see the next'
                : 'Drill down: put the fields to step through at the top, above the first number';
            more.setAttribute('aria-expanded', String(advanced));
            body.classList.toggle('im-advanced', advanced);
            if (!query) { about.textContent = 'Choose a query to start: it decides which fields there are.'; return; }
            const others = query.saved ? host.others(query.at) : [];
            const rows = query.filter ? ` Only rows where ${query.filter.replace(/\[(?:[^\]]*\.)?([^\]]+)\]/g, (_, n) => named(query.fields.find(f => f.name === n) || { name: n }))}.` : '';
            about.textContent = (query.saved ? (others.length ? `Also used by ${others.map(o => `“${o}”`).join(', ')}.` : 'A query in this dashboard.') : query.description || '') + rows
                + (changed && query.saved ? ' Its fields have changed: not saved yet.' : query.justSaved ? ' Saved: now save the Custom View to keep it.' : '');
        }

        function drawLeft() {
            if (!query) { from.innerHTML = ''; return; }
            const words = search.value.trim().toLowerCase().split(/\s+/).filter(Boolean);
            const has = text => words.every(w => text.toLowerCase().includes(w));
            // Names first: "net" means Net sales, not every description with the word in it.
            const byName = query.fields.filter(f => has(`${named(f)} ${f.name} ${f.group || ''}`));
            nameMatch = byName.length > 0;
            const free = (nameMatch ? byName : query.fields.filter(f => has(f.description || ''))).filter(f => !chosen.some(c => c.field === f));
            if (!free.includes(left)) left = null;
            const groups = [...new Set(free.map(f => f.group || 'Fields'))];
            from.innerHTML = groups.map(g => {
                const fields = free.filter(f => (f.group || 'Fields') === g);
                const shut = closed.has(g) && !words.length;
                return `<button type="button" class="im-pick-group" data-group="${esc(g)}" aria-expanded="${!shut}"><i></i>${esc(g)}<b>${fields.length}</b></button>`
                    + (shut ? '' : fields.map(f => `<div class="im-pick-field" role="option" data-field="${esc(f.name)}" aria-selected="${f === left}" title="${esc([f.description, 'Field: ' + f.name].filter(Boolean).join('\n'))}">
                        <span>${esc(named(f))}</span>${f.description ? `<small>${esc(f.description)}</small>` : ''}</div>`).join(''));
            }).join('') || `<p class="im-pick-none">${words.length ? 'No other fields match.' : 'All fields are in the query.'}</p>`;
        }

        const summaryText = c => (summaries(c.field).find(s => s[0] === c.summary) || ['', c.summary])[1];
        const offered = c => c.summary === usual(c.field) && c.caption.trim() && c.caption.trim() !== named(c.field) && c.caption !== c.had?.shown && !c.field.calculated;
        function drawRight() {
            to.innerHTML = chosen.map((c, i) => {
                const name = esc(named(c.field)), can = summaries(c.field).some(s => s[0] === c.summary);
                return `<div class="im-pick-row${c === right ? ' im-on' : ''}${c.visible ? '' : ' im-hid'}" data-i="${i}">
                    <span class="im-pick-grip" title="Drag to reorder" aria-hidden="true">⠿</span>
                    <input type="checkbox" data-set="visible" title="Visible: this element shows it as a column. Unticked fields stay in the query for other elements." aria-label="${name} visible"${c.visible ? ' checked' : ''}>
                    <input type="text" data-set="caption" maxlength="100" value="${esc(c.caption)}" title="${esc('Caption. Field: ' + c.field.name)}" aria-label="Caption for ${name}">
                    ${advanced && can && !c.fixed ? `<select data-set="summary" title="How it is summarised" aria-label="Summary for ${name}">${summaries(c.field).map(([v, t]) => `<option value="${v}"${v === c.summary ? ' selected' : ''}>${t}</option>`).join('')}</select>`
                        : `<span class="im-pick-sum">${esc(c.fixed ? 'Calculated' : summaryText(c))}</span>`}
                    <button type="button" class="im-pick-dup" data-dup title="Show this field again, e.g. as an average" aria-label="Show ${name} again">⧉</button>
                    <label class="im-pick-default"${advanced && offered(c) ? '' : ' hidden'}><input type="checkbox" data-set="asDefault"${c.asDefault ? ' checked' : ''}> Set as default caption</label></div>`;
            }).join('') || `<p class="im-pick-none">${query ? 'Double-click a field to add it here.' : ''}</p>`;
        }
        const draw = () => { drawLeft(); drawRight(); drawState(); };
        // DevExpress steps through the fields above the first number; any below it are plain columns.
        const levels = () => { const shown = chosen.filter(c => c.visible), n = shown.findIndex(c => c.summary); return n < 0 ? shown.length : n; };
        const drillDown = () => drillBox.checked && (levels() > 1 || !!element?.drillDown);

        // ---- Rows ----

        const fresh = (f, visible = true) => ({ id: null, field: f, visible, caption: named(f), typed: false, summary: usual(f), asDefault: false });
        function add(f) {
            if (!f) return;
            const free = [...from.querySelectorAll('.im-pick-field')].map(e => e.dataset.field);
            const next = free[free.indexOf(f.name) + 1] || free[free.indexOf(f.name) - 1];
            right = fresh(f);
            chosen.push(right);
            left = query.fields.find(x => x.name === next) || null;
            draw();
            to.lastElementChild?.scrollIntoView({ block: 'nearest' });
        }
        function remove(c) {
            const i = chosen.indexOf(c);
            if (i < 0) return;
            chosen.splice(i, 1);
            left = c.field;
            right = chosen[Math.min(i, chosen.length - 1)] || null;
            draw();
        }
        function duplicate(c) {
            const summary = c.field.role === 'measure' ? (c.summary === 'Average' ? 'Sum' : 'Average') : 'CountDistinct';
            right = { ...fresh(c.field), summary, caption: captionFor(c.field, summary) };
            chosen.splice(chosen.indexOf(c) + 1, 0, right);
            draw();
        }
        function shift(c, at) {
            const i = chosen.indexOf(c);
            if (i < 0 || at < 0 || at >= chosen.length) return;
            chosen.splice(at, 0, ...chosen.splice(i, 1));
            drawRight(); drawState();
        }

        // ---- Choosing a query ----

        const same = (name, all) => all.find(f => f.name === name);
        function describe(key) {
            if (key.startsWith('r')) {
                const r = ready[+key.slice(1)];
                return { key, saved: false, name: r.name, view: r.view, description: r.description, filter: host.filterOf(r), fields: r.fields, was: new Set() };
            }
            const q = host.queries().find(x => keyOf(x) === key), fields = view(q.view).fields;
            return { key, saved: true, name: q.query, view: q.view, filter: q.filter, fields, all: q.all, at: q, was: new Set(q.all ? fields.map(f => f.name) : q.fields) };
        }
        // Rows the element already has are kept where the query has their field; a saved query's
        // other fields follow. A new element shows them all, unless the query takes the whole view.
        function use(next, rows) {
            query = next;
            const kept = rows.map(c => ({ ...c, field: same(c.field.name, next.fields) || (c.field.calculated ? c.field : null) })).filter(c => c.field);
            const rest = [...next.was].filter(n => !kept.some(c => c.field.name === n)).map(n => same(n, next.fields) || { name: n, role: 'dimension', type: 'text', summary: '' });
            chosen = [...kept, ...rest.map(f => fresh(f, !rows.length && !next.all))];
            left = right = null; search.value = ''; closed.clear();
            drawQueries(); draw();
        }

        async function switchTo(key) {
            const next = describe(key);
            if (queryChanged() && query.saved) {
                const answer = await imDialog({
                    title: 'Save the query first?', body: `<p>The fields of “${esc(query.name)}” have changed.</p>`,
                    buttons: [{ text: 'Go back', value: null }, { text: 'Don’t save', value: 'no' }, { text: 'Save', value: 'yes', primary: true }]
                });
                if (!answer || (answer === 'yes' && !await save())) { pick.value = query.key; return; }
            }
            // Columns the form filled in itself, for an element with nothing in it yet, aren't worth asking about.
            const touched = !blank || elementChanged();
            const shown = touched ? chosen.filter(c => c.visible) : [];
            // Against the query's own fields, not the view's: choosing a query never changes it.
            const has = c => next.saved ? next.was.has(c.field.name) : !!same(c.field.name, next.fields);
            const lost = shown.filter(c => !has(c));
            if (lost.length && !await imDialog({
                title: 'Change the query?', body: `<p>“${esc(next.name)}” doesn’t have ${lost.map(c => `“${esc(c.caption)}”`).join(', ')}, so ${lost.length > 1 ? 'those columns go' : 'that column goes'}.</p>`,
                buttons: [{ text: 'Go back', value: null }, { text: 'Change', value: true, primary: true }]
            })) { pick.value = query.key; return; }
            use(next, shown.filter(has));
            if (!touched) clean = state();
        }

        // ---- Saving the query ----

        const fail = text => { box.showError(text); return false; };
        // A calculated column can go along to a new query only with the fields it uses.
        const calculatedProblem = () => query.saved && host.calculated(query.at, real(), chosen.filter(c => c.field.calculated).map(c => c.field.name), label);
        async function save() {
            const gone = removed(), problem = host.removable(query.at, gone, label);
            if (problem) return fail(problem);
            host.save(query.at, real(), gone);
            box.showError('');
            const key = query.key, rows = chosen;
            query = { ...describe(key), justSaved: true };
            chosen = rows;
            draw();
            return true;
        }
        async function saveAs() {
            const problem = calculatedProblem();
            if (problem) return fail(problem);
            const name = await askName(freeName(query.name, host.names()), host.names(), 'The query keeps its fields in this dashboard, for other elements to use.');
            if (!name) return false;
            const at = host.saveAs(name, query.view, real(), query.filter, query.saved ? query.at : null);
            const rows = chosen;
            query = { ...describe(keyOf(at)), justSaved: true };
            chosen = rows.map(c => c.field.calculated && at.renamed?.[c.field.name] ? { ...c, field: { ...c.field, name: at.renamed[c.field.name] } } : c);
            drawQueries(); draw();
            box.showError('');
            return true;
        }
        saveButton.addEventListener('click', () => save());
        saveAsButton.addEventListener('click', () => saveAs());
        pick.addEventListener('change', () => switchTo(pick.value));

        // ---- Handling the lists ----

        search.addEventListener('input', drawLeft);
        const fieldOf = e => query?.fields.find(f => f.name === e.target.closest('.im-pick-field')?.dataset.field);
        from.addEventListener('click', e => {
            const g = e.target.closest('.im-pick-group')?.dataset.group;
            if (g) { closed.has(g) ? closed.delete(g) : closed.add(g); drawLeft(); return; }
            left = fieldOf(e) || left;
            // Marked in place: redrawing here would swallow the double-click.
            from.querySelectorAll('.im-pick-field').forEach(x => x.setAttribute('aria-selected', String(x.dataset.field === left?.name)));
        });
        from.addEventListener('dblclick', e => add(fieldOf(e)));
        body.addEventListener('keydown', e => {
            const inLeft = e.target === from || e.target === search;
            if (inLeft && (e.key === 'ArrowDown' || e.key === 'ArrowUp')) {
                e.preventDefault();
                const free = [...from.querySelectorAll('.im-pick-field')];
                const i = free.findIndex(x => x.dataset.field === left?.name);
                const row = free[Math.max(0, Math.min(free.length - 1, i + (e.key === 'ArrowDown' ? 1 : -1)))];
                if (row) { left = query.fields.find(f => f.name === row.dataset.field); drawLeft(); from.querySelector('[aria-selected=true]')?.scrollIntoView({ block: 'nearest' }); }
            }
        });
        // Enter adds the field, or finishes typing a caption; it doesn't press Add grid.
        const onEnter = e => {
            if (e.key !== 'Enter' || !imDialog.isTop(body) || !body.contains(e.target) || ['BUTTON', 'SELECT'].includes(e.target.tagName)) return;
            e.preventDefault(); e.stopImmediatePropagation();
            if (e.target === search && !left && nameMatch) left = query.fields.find(f => f.name === from.querySelector('.im-pick-field')?.dataset.field);
            if (e.target === from || e.target === search) add(left);
            else e.target.blur();
        };
        document.addEventListener('keydown', onEnter, true);

        const rowOf = e => chosen[+(e.target.closest('.im-pick-row')?.dataset.i ?? -1)];
        to.addEventListener('mousedown', e => {
            const c = rowOf(e);
            if (!c) return;
            right = c;
            to.querySelectorAll('.im-pick-row').forEach((r, i) => r.classList.toggle('im-on', chosen[i] === c));
        });
        to.addEventListener('focusin', e => { right = rowOf(e) || right; });
        const offerDefault = (c, row) => { row.querySelector('.im-pick-default').hidden = !(advanced && offered(c)); };
        to.addEventListener('input', e => {
            const c = rowOf(e);
            if (e.target.dataset.set !== 'caption' || !c) return;
            c.caption = e.target.value; c.typed = true;
            offerDefault(c, e.target.closest('.im-pick-row'));
        });
        to.addEventListener('change', e => {
            const c = rowOf(e), what = e.target.dataset.set;
            if (!c) return;
            if (what === 'visible') c.visible = e.target.checked;
            if (what === 'asDefault') c.asDefault = e.target.checked;
            if (what === 'summary') { c.summary = e.target.value; if (!c.typed) c.caption = captionFor(c.field, c.summary); }
            if (what === 'caption' && !c.caption.trim()) { c.typed = false; c.caption = captionFor(c.field, c.summary); }   // emptied: back to the default
            if (what !== 'asDefault') setTimeout(() => { drawRight(); drawState(); });
        });
        body.querySelector('.im-pick-move').addEventListener('click', e => {
            const what = e.target.closest('button')?.dataset.move;
            if (what === 'add') add(left);
            if (what === 'remove') remove(right);
            if (what === 'clear') { chosen = []; right = null; draw(); }
            if (what === 'up') shift(right, chosen.indexOf(right) - 1);
            if (what === 'down') shift(right, chosen.indexOf(right) + 1);
        });
        // Dragging by the grip reorders.
        to.addEventListener('pointerdown', e => {
            if (!e.target.closest('.im-pick-grip')) return;
            const c = rowOf(e);
            e.preventDefault();
            right = c;
            to.classList.add('im-dragging');
            const move = m => {
                const rows = [...to.querySelectorAll('.im-pick-row')];
                const at = rows.findIndex(r => m.clientY < r.getBoundingClientRect().bottom);
                const target = at < 0 ? rows.length - 1 : at;
                if (target !== chosen.indexOf(c)) shift(c, target);
            };
            const up = () => { to.classList.remove('im-dragging'); document.removeEventListener('pointermove', move); document.removeEventListener('pointerup', up); drawRight(); };
            document.addEventListener('pointermove', move);
            document.addEventListener('pointerup', up);
        });

        more.addEventListener('click', () => {
            advanced = !advanced;
            try { localStorage.setItem('im-element-advanced', advanced ? '1' : ''); } catch { /* private window */ }
            draw();
        });
        drillBox.addEventListener('change', drawState);
        to.addEventListener('click', e => { if (e.target.closest('[data-dup]')) duplicate(rowOf(e)); });

        // ---- Opening, applying, cancelling ----

        if (editing) {
            if (element.query) {
                const next = describe(keyOf(element.query));
                use(next, element.rows.map(r => {
                    const field = same(r.name, next.fields) || { name: r.name, role: r.summary ? 'measure' : 'dimension', type: 'text', summary: r.summary, calculated: true };
                    const shown = r.caption || r.heading;   // with no caption, what DevExpress heads the column with
                    return { ...r, field, visible: true, caption: shown, typed: !!r.caption, asDefault: false, had: { shown, caption: r.caption } };
                }));
            }
            drillBox.checked = element.drillDown;
        }
        if (!query) drawQueries();   // Add, or an element with nothing in it yet
        draw();
        clean = state();

        let result = null;
        try {
            const ok = await imDialog({
                title, body, picker: true,
                buttons: [{ text: 'Cancel', value: null }, { text: 'Apply', value: true, primary: true }],
                onOpen: (_, b) => {
                    box = b;
                    // Show as: only grids so far. Its icon is the one on the Insert tab.
                    const icon = type => document.querySelector(`.dx-dashboard-toolbox-item[data-item-type="${type}"] svg`)?.outerHTML || '';
                    const show = DevExpress.ui.dxSelectBox;
                    new show(body.querySelector('.im-pick-show'), {
                        items: [{ type: 'Grid', text: 'Grid' }], value: 'Grid', valueExpr: 'type', displayExpr: 'text', width: 220, height: 30,
                        inputAttr: { 'aria-labelledby': 'im-show-label' }, dropDownOptions: { container: body, wrapperAttr: { class: 'im-pick-types' } },
                        itemTemplate: (d, i, el) => { (el.jquery ? el[0] : el).innerHTML = `<span class="im-pick-type"><i>${icon(d.type)}</i>${d.text}</span>`; },
                        fieldTemplate: (d, el) => {
                            const host = el.jquery ? el[0] : el;
                            host.innerHTML = `<span class="im-pick-type"><i>${icon('Grid')}</i><b></b></span>`;
                            new DevExpress.ui.dxTextBox(host.querySelector('b'), { value: d?.text, readOnly: true });
                        }
                    });
                },
                beforeClose: async () => {
                    const q = queryChanged() && query.saved, e = elementChanged();
                    if (!q && !e) return true;
                    const answer = await imDialog({
                        title: 'Discard the changes?',
                        body: `<p>${q ? `The fields of “${esc(query.name)}” have changed and aren’t saved.${e ? ' The changes to the element are lost either way.' : ''}` : editing ? 'The changes to this element haven’t been applied.' : 'The element hasn’t been added yet.'}</p>`,
                        buttons: [{ text: 'Go back', value: null, primary: !q }, { text: 'Discard', value: 'discard', danger: true }, ...(q ? [{ text: 'Save the query', value: 'save', primary: true }] : [])]
                    });
                    return answer === 'discard' || (answer === 'save' && await save());
                },
                validate: async () => {
                    if (!query) return 'Select a query.';
                    if (!chosen.length) return 'Choose at least one field.';
                    if (!chosen.some(c => c.visible)) return 'Tick at least one field to show.';
                    const r = { rows: chosen.map(c => ({ ...c, caption: c.had && c.caption === c.had.shown ? c.had.caption : c.caption.trim() })), drillDown: drillDown(), at: query.at };
                    if (!blank && !queryChanged() && !elementChanged()) { result = null; return null; }
                    if (queryChanged()) {
                        const as = async () => {
                            const problem = calculatedProblem();
                            if (problem) return problem;
                            const name = await askName(freeName(query.name, host.names()), host.names(), query.saved ? 'This element will use the new query; the old one stays as it was.' : 'Name this query. You can choose it again for other elements in this dashboard.');
                            if (!name) return false;
                            r.saveAs = { name, view: query.view, fields: real(), filter: query.filter, from: query.saved ? query.at : null };
                            return true;
                        };
                        if (!query.saved) { const named = await as(); if (named !== true) return named; }
                        else {
                            const answer = await imDialog({
                                title: 'Save the query?',
                                body: `<p>The fields of “${esc(query.name)}” have changed${added().length ? `: ${added().length} added` : ''}${removed().length ? `${added().length ? ', ' : ': '}${removed().length} removed` : ''}. The element needs them saved.</p>`,
                                buttons: [{ text: 'Go back', value: null }, { text: 'Save as…', value: 'as' }, { text: 'Save', value: 'save', primary: true }]
                            });
                            if (!answer) return false;
                            if (answer === 'as') { const named = await as(); if (named !== true) return named; }
                            else {
                                const problem = host.removable(query.at, removed(), label);
                                if (problem) return problem;
                                r.save = { fields: real() };
                            }
                        }
                    }
                    const defaults = chosen.filter(c => c.asDefault && offered(c));
                    if (defaults.length) {
                        try { await call('PUT', '/captions', defaults.map(c => ({ column: c.field.name, caption: c.caption }))); }
                        catch (e) { return e.message; }
                    }
                    result = r;
                    return null;
                }
            });
            return ok ? result : null;
        }
        finally { document.removeEventListener('keydown', onEnter, true); }
    }

    return { open };
})();
