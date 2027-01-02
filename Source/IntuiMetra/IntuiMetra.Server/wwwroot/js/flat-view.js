// Flat view (M68 step 4, §4.9a): choose one detail, or none, and tick the columns; the server writes the join and
// saves it as a view of the site's own. A view made here can be changed here again.
window.intuiMetraFlatView = (function () {
    'use strict';
    const el = (tag, props, ...inside) => { const e = Object.assign(document.createElement(tag), props); e.append(...inside); return e; };
    const plain = s => s.toLowerCase().replace(/[^a-z0-9]+/g, '_').replace(/^_+|_+$/g, '');
    // Amounts and quantities are usually wanted once; a rate or a price isn't added up at all.
    const addsUp = c => /^(numeric|double|real|money)/.test(c.type) && !/(rate|percent|pct|price)/.test(c.name);

    async function open({ code, name: setName, call }) {
        const url = '/api/explore/cv/' + encodeURIComponent(code) + '/flat';
        const from = await call('GET', url);
        const level = id => from.levels.find(l => l.id === id);
        const chain = id => { const list = []; for (let l = level(id); l; l = l.parent === null ? null : level(l.parent)) list.unshift(l); return list; };
        let detail = '', rows = [], editing = null, typed = false;

        const body = el('div', { className: 'im-form fv' });
        body.innerHTML = `<div class="im-form-row"><label data-which>Flat view<select id="fvWhich"></select></label>
            <label>One row for each of<select id="fvDetail"></select></label></div>
            <p class="im-form-note" id="fvRows"></p>
            <div class="fv-list"><table><thead><tr><th></th><th>Column</th><th>Name in the view</th><th id="fvOnceHead">First row only</th></tr></thead></table></div>
            <p class="im-form-note" id="fvOnce"></p>
            <p class="im-form-note fv-warn" id="fvDate" hidden></p>
            <div class="im-form-row"><label id="fvNameRow">Its view<span class="ex-prefixed"><span>ud_</span><input id="fvName" autocomplete="off" spellcheck="false"></span></label>
            <label class="fv-wide">What the view holds<input id="fvNote" autocomplete="off" placeholder="Written for you if left empty"></label></div>
            <label class="im-check"><input type="checkbox" id="fvShow" checked> <span>Show in dashboards: offer the view when an element is added</span></label>
            <div class="fv-preview" id="fvPreview" hidden></div>`;
        const $ = id => body.querySelector('#' + id);
        const which = $('fvWhich'), pick = $('fvDetail'), table = body.querySelector('table');
        which.append(new Option('New', ''), ...from.views.map(v => new Option(v.name + (v.readOnly ? ' (read-only)' : ''), v.name)));
        body.querySelector('[data-which]').hidden = !from.views.length;
        const depth = l => chain(l.id).length - 1;
        pick.append(...from.levels.map(l => new Option('\u00a0'.repeat(Math.max(0, depth(l) - 1) * 4) + (l.id ? l.name : 'Main only, without details'), l.id)));

        // Every column to start with, but not twice: the ones that link a detail are above it already.
        function fresh() {
            const used = new Set();
            return chain(detail).flatMap((l, i, all) => l.columns.map(c => {
                const link = l.links.some(x => x.to === c.name), last = i === all.length - 1;
                let as = plain(c.name) || 'column';
                if (!/^[a-z]/.test(as)) as = 'c_' + as;
                if (!link && used.has(as)) as = `${plain(l.name) || 'detail'}_${as}`;
                for (let n = 2, start = as; !link && used.has(as); n++) as = `${start}_${n}`;
                if (!link) used.add(as);
                return { level: l.id, name: c.name, type: c.type, number: c.dataType === 'number', last, tick: !link, as, once: !last && !link && addsUp(c) };
            }));
        }
        function restore(view) {
            const saved = new Map(view.columns.map(c => [c.level + '|' + c.name, c]));
            return fresh().map(r => { const c = saved.get(r.level + '|' + r.name); return { ...r, tick: !!c, as: c ? c.as : r.as, once: !!c?.once }; });
        }

        const hide = () => { $('fvPreview').hidden = true; };
        function notes() {
            const path = chain(detail), last = path[path.length - 1], up = path[path.length - 2], once = rows.filter(r => r.tick && r.once);
            $('fvRows').textContent = up ? (up.name === 'Main' ? `A main row without any ${last.name} stays, as one row, so totals agree.` : `A row of ${up.name} without any ${last.name} stays, as one row, so totals agree.`) + ' One detail at a time: joining two lists would multiply the rows.' : 'The main rows by themselves, with the columns you tick.';
            $('fvOnceHead').hidden = !up;
            $('fvOnce').hidden = !up;
            $('fvOnce').textContent = !up ? '' : once.length ? `First row only: the number is on the first of its rows and empty on the others, so adding it up counts it once. That’s right for each store, date or customer, but not once rows are filtered or grouped by a column of ${last.name}.`
                : `A number from above ${last.name} repeats on every row. Tick First row only for one that is added up.`;
            const d = from.dateColumn, dated = rows.find(r => r.level === '' && r.name === d);
            $('fvDate').hidden = !dated || dated.tick;
            $('fvDate').textContent = `Without ${d}, dashboards can’t choose dates for this view.`;
        }
        function draw() {
            table.querySelectorAll('tbody').forEach(b => b.remove());
            for (const l of chain(detail)) {
                const mine = rows.filter(r => r.level === l.id), group = document.createElement('tbody');
                const all = el('input', { type: 'checkbox' });
                const state = () => { const n = mine.filter(r => r.tick).length; all.checked = n === mine.length; all.indeterminate = n > 0 && n < mine.length; };
                all.setAttribute('aria-label', `All of ${l.name}`);
                all.addEventListener('change', () => { mine.forEach(r => { r.tick = all.checked; }); hide(); draw(); });
                group.append(el('tr', { className: 'fv-level' }, el('td', {}, all), Object.assign(el('td', { textContent: l.name }), { colSpan: 3 })));
                for (const r of mine) {
                    const tick = el('input', { type: 'checkbox', checked: r.tick }), as = el('input', { value: r.as, maxLength: 63, spellcheck: false, disabled: !r.tick });
                    const once = el('input', { type: 'checkbox', checked: r.once, disabled: !r.tick });
                    tick.setAttribute('aria-label', r.name); as.setAttribute('aria-label', `Name of ${r.name}`); once.setAttribute('aria-label', `${r.name} on the first row only`);
                    tick.addEventListener('change', () => { r.tick = tick.checked; as.disabled = once.disabled = !r.tick; state(); notes(); hide(); });
                    as.addEventListener('input', () => { r.as = as.value.trim(); hide(); });
                    once.addEventListener('change', () => { r.once = once.checked; notes(); hide(); });
                    group.append(el('tr', {}, el('td', {}, tick), el('td', {}, r.name, el('small', { textContent: ' ' + r.type })), el('td', {}, as), el('td', { className: 'fv-once' }, ...(r.number && !r.last ? [once] : []))));
                }
                state();
                table.append(group);
            }
            notes();
        }
        function start(view) {
            editing = view || null;
            detail = view ? view.detail || '' : from.levels.find(l => l.parent === '')?.id ?? '';
            rows = view ? restore(view) : fresh();
            pick.value = detail;
            pick.disabled = !!view;
            $('fvNameRow').hidden = !!view;
            $('fvNote').value = view?.description || '';
            $('fvShow').checked = view ? view.showInDashboards : true;
            hide(); suggest(); draw();
        }
        const suggest = () => { if (!typed) $('fvName').value = `${plain(setName)}_${detail ? plain(level(detail).name) : 'flat'}`.slice(0, 60).replace(/_+$/, ''); };
        $('fvName').addEventListener('input', () => { typed = true; });
        which.addEventListener('change', () => start(from.views.find(v => v.name === which.value)));
        pick.addEventListener('change', () => { detail = pick.value; rows = fresh(); hide(); suggest(); draw(); });
        start(null);

        const asked = () => ({ detail: detail || null, columns: rows.filter(r => r.tick).map(r => ({ level: r.level, name: r.name, as: r.as, once: r.once && r.number && !r.last })) });
        async function preview() {
            const { result, sql } = await call('POST', url + '/preview', asked()), box = $('fvPreview');
            const t = el('table', {}, el('thead', {}, el('tr', {}, ...result.columns.map(c => el('th', { textContent: c.name })))),
                el('tbody', {}, ...result.rows.map(r => el('tr', {}, ...r.map((v, i) => el('td', { textContent: v ?? '', className: result.columns[i].dataType === 'number' ? 'fv-num' : '' }))))));
            box.replaceChildren(el('div', { className: 'fv-list' }, t),
                el('p', { className: 'im-form-note', textContent: result.rows.length ? result.truncated ? `The first ${result.rows.length} rows.` : `All ${result.rows.length} rows.` : 'No rows.' }),
                el('details', {}, el('summary', { textContent: 'SQL' }), el('pre', { textContent: sql })));
            box.hidden = false;
            box.scrollIntoView({ block: 'nearest' });
        }

        let saved = null;
        await imDialog({
            title: 'Flat view of ' + setName, body, picker: true,
            buttons: [{ text: 'Preview', value: 'preview' }, { text: 'Cancel', value: null }, { text: 'Save view', value: 'save', primary: true }],
            validate: async value => {
                try {
                    if (value === 'preview') { await preview(); return false; }
                    const send = confirmed => call('POST', url, { ...asked(), view: editing?.name ?? null, name: $('fvName').value.trim(), description: $('fvNote').value.trim(), showInDashboards: $('fvShow').checked, confirmed });
                    try { saved = (await send(false)).view; }
                    catch (e) {
                        if (!e.data?.confirm) throw e;
                        if (!await imDialog({ title: 'Used elsewhere', body: el('p', { textContent: e.message }), buttons: [{ text: 'Cancel', value: null, primary: true }, { text: 'Save anyway', value: true, danger: true }] })) return false;
                        saved = (await send(true)).view;
                    }
                    return null;
                } catch (e) { return e.message + (e.data?.hint ? ' ' + e.data.hint : ''); }
            },
        });
        return saved;
    }
    return { open };
})();
