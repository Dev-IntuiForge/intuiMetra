// The field picker (M54, design note §4.10): an unskilled user picks a canned query, picks fields
// and gets a result. Deliberately not a query builder: no tables, joins or SQL.
// open() resolves with what was picked, or null:
//   { query, fields: [{ field, visible, caption, summary }], drillDown }
// summary is '' for a dimension shown as it is; otherwise a DevExpress summary type. What the pick
// becomes (a dashboard grid, or SQL in Explore) is the caller's business.
window.intuiMetraPicker = (function () {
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

    async function open({ title, action }) {
        let queries;
        try { queries = await call('GET', '/queries'); }
        catch (e) { await imDialog({ title, body: `<p>${esc(e.message)}</p>` }); return null; }
        if (!queries.length) { await imDialog({ title, body: '<p>There are no ready-made queries to choose from yet.</p>' }); return null; }

        let query = queries[0];
        let chosen = [];        // { field, visible, caption, typed, summary, asDefault }
        let left = null, right = null;   // the selected rows
        let nameMatch = true;
        const closed = new Set();

        const body = document.createElement('div');
        body.className = 'im-pick';
        const folders = [...new Set(queries.map(q => q.folder || 'General'))];
        body.innerHTML = `
            <label class="im-pick-query">What do you want to see?
                <select aria-label="Ready-made query">${folders.map(f => `<optgroup label="${esc(f.replace('/', ' › '))}">${queries.map((q, i) => (q.folder || 'General') === f ? `<option value="${i}">${esc(q.name)}</option>` : '').join('')}</optgroup>`).join('')}</select></label>
            <p class="im-pick-about"></p>
            <div class="im-pick-lists">
                <section><h3>Available</h3>
                    <input type="search" placeholder="Search" aria-label="Search the available fields">
                    <div class="im-pick-list im-dlg-list" data-side="left" role="listbox" tabindex="0" aria-label="Available fields"></div></section>
                <div class="im-pick-move">
                    <button type="button" data-move="add" title="Add the selected field" aria-label="Add the selected field">›</button>
                    <button type="button" data-move="remove" title="Take the selected field off" aria-label="Take the selected field off">‹</button>
                    <button type="button" data-move="clear" title="Take all fields off" aria-label="Take all fields off">«</button>
                    <button type="button" data-move="up" title="Move the selected field up" aria-label="Move the selected field up">↑</button>
                    <button type="button" data-move="down" title="Move the selected field down" aria-label="Move the selected field down">↓</button></div>
                <section><h3>Chosen <small>shown from top to bottom as columns</small></h3>
                    <div class="im-pick-list im-dlg-list" data-side="right" aria-label="Chosen fields"></div>
                    <label class="im-pick-drill"><input type="checkbox"> <span>Drill down: show one level at a time, and open a row to see the next</span></label></section>
            </div>`;
        const about = body.querySelector('.im-pick-about');
        const search = body.querySelector('input[type=search]');
        const from = body.querySelector('[data-side=left]');
        const to = body.querySelector('[data-side=right]');
        const drill = body.querySelector('.im-pick-drill');
        const drillBox = drill.querySelector('input');

        function drawLeft() {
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
            }).join('') || `<p class="im-pick-none">${words.length ? 'No other fields match.' : 'All fields are chosen.'}</p>`;
        }

        function drawRight() {
            to.innerHTML = chosen.map((c, i) => {
                // Only a caption for the field itself can be its default, not one for its average.
                const offer = c.summary === usual(c.field) && c.caption.trim() && c.caption.trim() !== named(c.field);
                return `<div class="im-pick-row${c === right ? ' im-on' : ''}" data-i="${i}">
                    <span class="im-pick-grip" title="Drag to reorder" aria-hidden="true">⠿</span>
                    <input type="checkbox" data-set="visible" title="Visible: show it as a column. Hidden fields stay available to other widgets and filters." aria-label="${esc(named(c.field))} visible"${c.visible ? ' checked' : ''}>
                    <input type="text" data-set="caption" maxlength="100" value="${esc(c.caption)}" title="${esc('Caption. Field: ' + c.field.name)}" aria-label="Caption for ${esc(named(c.field))}">
                    <select data-set="summary" title="How it is summarised" aria-label="Summary for ${esc(named(c.field))}">${summaries(c.field).map(([v, t]) => `<option value="${v}"${v === c.summary ? ' selected' : ''}>${t}</option>`).join('')}</select>
                    <label class="im-pick-default"${offer ? '' : ' hidden'}><input type="checkbox" data-set="asDefault"${c.asDefault ? ' checked' : ''}> Set as default caption</label></div>`;
            }).join('') || '<p class="im-pick-none">Double-click a field to add it here.</p>';
            const levels = chosen.filter(c => c.visible && !c.summary).length > 1;
            drill.classList.toggle('im-off', !levels);
        }
        const draw = () => { drawLeft(); drawRight(); };

        function add(f) {
            if (!f) return;
            const free = [...from.querySelectorAll('.im-pick-field')].map(e => e.dataset.field);
            const next = free[free.indexOf(f.name) + 1] || free[free.indexOf(f.name) - 1];
            right = { field: f, visible: true, caption: named(f), typed: false, summary: usual(f), asDefault: false };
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
        function shift(c, to) {
            const i = chosen.indexOf(c);
            if (i < 0 || to < 0 || to >= chosen.length) return;
            chosen.splice(to, 0, ...chosen.splice(i, 1));
            drawRight();
        }
        function choose(q) {
            query = q; chosen = []; left = right = null; search.value = ''; drillBox.checked = false; closed.clear();
            about.textContent = q.description || '';
            draw();
        }

        body.querySelector('.im-pick-query select').addEventListener('change', e => choose(queries[+e.target.value]));
        search.addEventListener('input', drawLeft);
        const fieldOf = e => query.fields.find(f => f.name === e.target.closest('.im-pick-field')?.dataset.field);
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
            if (e.key !== 'Enter' || !body.contains(e.target) || e.target.tagName === 'BUTTON') return;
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
        const offerDefault = (c, row) => { row.querySelector('.im-pick-default').hidden = !(c.summary === usual(c.field) && c.caption.trim() && c.caption.trim() !== named(c.field)); };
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
            if (what !== 'asDefault') setTimeout(drawRight);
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

        choose(query);
        try {
            const ok = await imDialog({
                title, body, picker: true,
                buttons: [{ text: 'Cancel', value: null }, { text: action, value: true, primary: true }],
                validate: async () => {
                    if (!chosen.length) return 'Choose at least one field.';
                    if (!chosen.some(c => c.visible)) return 'Tick at least one field to show.';
                    const defaults = chosen.filter(c => c.asDefault && c.summary === usual(c.field) && c.caption.trim() !== named(c.field));
                    if (!defaults.length) return null;
                    try { await call('PUT', '/captions', defaults.map(c => ({ column: c.field.name, caption: c.caption }))); }
                    catch (e) { return e.message; }
                    return null;
                }
            });
            if (!ok) return null;
        }
        finally { document.removeEventListener('keydown', onEnter, true); }
        return {
            query,
            fields: chosen.map(c => ({ field: c.field, visible: c.visible, caption: c.caption.trim(), summary: c.summary })),
            drillDown: drillBox.checked && !drill.classList.contains('im-off')
        };
    }

    return { open };
})();
