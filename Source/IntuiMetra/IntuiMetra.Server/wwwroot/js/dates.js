// The Dates window (M59, design note §5.12): one window for choosing a date range by name in the
// viewer, the designer (the range a dashboard starts with) and Data Sets. X and Y, or a start and end
// date, show only for the ranges that need them. The names and the dates come from the server.
// A period is { range, x, y, start, end }, with dates as yyyy-mm-dd.
window.intuiMetraDates = (function () {
    const esc = s => String(s ?? '').replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[c]);
    let list = null;
    const load = () => list ??= fetch('/api/dates').then(r => { if (!r.ok) throw new Error('The date ranges couldn’t be read from the server.'); return r.json(); })
        .catch(e => { list = null; throw e; });
    // As PostgreSQL reads them: any case, any spaces.
    const plain = s => String(s ?? '').trim().replace(/\s+/g, ' ').toLowerCase();
    const find = (ranges, name) => ranges.find(r => plain(r.name) === plain(name));

    async function resolve(p) {
        const q = new URLSearchParams({ range: p.range });
        for (const k of ['x', 'y', 'start', 'end']) if (p[k] !== null && p[k] !== undefined && p[k] !== '') q.set(k, p[k]);
        const r = await fetch('/api/dates/resolve?' + q), data = await r.json().catch(() => null);
        if (!r.ok) throw new Error(data?.error || 'Those dates can’t be used.');
        return data;
    }

    const day = s => new Date(s + 'T00:00:00').toLocaleDateString(undefined, { day: 'numeric', month: 'short', year: 'numeric' });
    const everything = d => d.end.startsWith('9999');
    const between = d => everything(d) ? 'Every date' : d.start === d.end ? day(d.start) : `${day(d.start)} to ${day(d.end)}`;

    // For a button: the name, or what was filled in.
    function label(p) {
        const unit = /^x (\w+) starting/i.exec(p.range || '')?.[1]?.toLowerCase();
        if (unit) return `${p.x} ${p.x === 1 ? unit.replace(/s$/, '') : unit} starting ${p.y} ${p.y === 1 ? unit.replace(/s$/, '') : unit} ago`;
        if (plain(p.range) === 'custom date range' && p.start && p.end) return between(p);
        return plain(p.range) === 'undefined date range' ? 'Every date' : String(p.range || '').trim().replace(/\s+/g, ' ');
    }

    // Resolves with the period, or null when cancelled. `original` adds a button that goes back to it;
    // `extra` a button of the caller's own, which adds extra: true to the period.
    async function choose({ title = 'Dates', period, note, original, apply = 'Apply', extra }) {
        let ranges;
        try { ranges = (await load()).ranges; }
        catch (e) { await imDialog({ title, body: `<p>${esc(e.message)}</p>` }); return null; }
        const body = document.createElement('div');
        body.className = 'im-form im-dates';
        const groups = [...new Set(ranges.map(r => r.group))];
        const known = find(ranges, period.range);
        body.innerHTML = `${note ? `<p class="im-form-note">${esc(note)}</p>` : ''}
            <label>Date range<select name="range" autofocus>${known ? '' : '<option value="">Choose a range…</option>'}${groups.map(g => `<optgroup label="${esc(g)}">${ranges.filter(r => r.group === g)
                .map(r => `<option value="${esc(r.name)}">${esc(r.name)}${plain(r.name) === 'undefined date range' ? ' (every date)' : ''}</option>`).join('')}</optgroup>`).join('')}</select></label>
            <div class="im-dates-xy"><input name="x" type="number" min="1" max="999" step="1" aria-label="How many"><span></span> starting <input name="y" type="number" min="0" max="999" step="1" aria-label="How long ago"><span></span> ago</div>
            <div class="im-form-row im-dates-custom"><label>From<input name="start" type="date" max="9999-12-31"></label><label>To<input name="end" type="date" max="9999-12-31"></label></div>
            <p class="im-dates-shown" aria-live="polite"></p>`;
        const get = n => body.querySelector(`[name=${n}]`), shown = body.querySelector('.im-dates-shown');
        const fill = p => {
            get('range').value = find(ranges, p.range)?.name ?? '';
            get('x').value = p.x ?? 1; get('y').value = p.y ?? 1;
            get('start').value = p.start || ''; get('end').value = p.end || '';
        };
        const number = n => get(n).value === '' ? null : Number(get(n).value);
        const now = () => ({ range: get('range').value, x: number('x') ?? 1, y: number('y') ?? 1, start: get('start').value || null, end: get('end').value || null });
        const missing = () => {
            const r = find(ranges, get('range').value);
            if (!r) return 'Choose a date range.';
            if (r.unit && !(Number.isInteger(number('x')) && number('x') >= 1 && number('x') <= 999 && number('y') !== null && Number.isInteger(number('y')) && number('y') >= 0 && number('y') <= 999))
                return `Fill in both numbers: how many ${r.unit}, and how many ${r.unit} ago they start.`;
            return r.custom && !(get('start').value && get('end').value) ? 'Fill in both dates.' : null;
        };
        let asked = 0;
        async function draw() {
            const r = find(ranges, get('range').value), mine = ++asked;
            body.querySelector('.im-dates-xy').hidden = !r?.unit;
            body.querySelectorAll('.im-dates-xy span').forEach(s => { s.textContent = ` ${r?.unit || ''}`; });
            body.querySelector('.im-dates-custom').hidden = !r?.custom;
            if (missing()) { shown.textContent = ''; return; }
            let text;
            try { text = between(await resolve(now())); } catch (e) { text = e.message; }
            if (mine === asked) shown.textContent = text;   // a later change has its own answer coming
        }
        fill(period);
        body.addEventListener('input', draw);
        draw();
        const differs = original && JSON.stringify(original) !== JSON.stringify(period);
        const answer = await imDialog({
            title, body,
            buttons: [{ text: 'Cancel', value: null }, ...(differs ? [{ text: 'Back to the usual dates', value: 'original' }] : []), ...(extra ? [{ text: extra, value: 'extra' }] : []), { text: apply, value: 'apply', primary: true }],
            validate: async value => {
                if (value === 'original') return null;
                if (missing()) return missing();
                try { await resolve(now()); return null; } catch (e) { return e.message; }
            }
        });
        if (answer === 'original') return original;
        if (!answer) return null;
        // Only what the range needs is kept, so nothing left over from another choice is saved.
        const p = now(), r = find(ranges, p.range);
        return { range: p.range, x: r.unit ? p.x : 1, y: r.unit ? p.y : 1, start: r.custom ? p.start : null, end: r.custom ? p.end : null, ...(answer === 'extra' ? { extra: true } : {}) };
    }

    // ---- A dashboard's five parameters ----

    const NAMES = { range: 'DateRange', x: 'X', y: 'Y', start: 'CustomStartDate', end: 'CustomEndDate' };
    const two = n => String(n).padStart(2, '0');
    const isoDay = v => !v ? null : v instanceof Date ? `${v.getFullYear()}-${two(v.getMonth() + 1)}-${two(v.getDate())}` : String(v).slice(0, 10);
    // From a function giving each parameter's value by name.
    const read = value => ({ range: value(NAMES.range), x: Number(value(NAMES.x) ?? 1), y: Number(value(NAMES.y) ?? 1), start: isoDay(value(NAMES.start)), end: isoDay(value(NAMES.end)) });
    const parameter = (dashboard, name) => dashboard.parameters().find(p => p.name() === name);
    const complete = dashboard => Object.values(NAMES).every(n => parameter(dashboard, n));
    /** The period a dashboard starts with. */
    const starts = dashboard => complete(dashboard) ? read(n => parameter(dashboard, n).defaultValue()) : null;
    /** For the viewer's setDashboardState: all five at once, so the data is read once. */
    const state = p => ({ DateRange: p.range, X: p.x, Y: p.y, CustomStartDate: p.start && p.start + 'T00:00:00', CustomEndDate: p.end && p.end + 'T00:00:00' });
    const setStart = (dashboard, p) => {
        const values = { DateRange: p.range, X: p.x, Y: p.y, CustomStartDate: p.start && new Date(p.start + 'T00:00:00'), CustomEndDate: p.end && new Date(p.end + 'T00:00:00') };
        for (const [n, v] of Object.entries(values)) parameter(dashboard, n).defaultValue(v ?? null);
    };

    return { load, resolve, label, between, choose, read, starts, state, setStart, complete, NAMES };
})();
