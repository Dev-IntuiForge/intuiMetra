// A Data Set's totals (M71): each column has one, used for every group and for the whole grid. A number is
// added up until someone chooses otherwise; right-click a total to change it. A calculated total works its
// formula out from the totals of other columns, so a margin % is right for a store, a brand and the lot.
//   IntuiMetraTotals.summary(fields, totals)   -> the grid's summary option
//   IntuiMetraTotals.menu(fields, totals, field, change)  -> menu items; change(totals) with the new choices
//   IntuiMetraTotals.fit(totals, fields)       -> { totals, lost }: without the columns that are gone
// totals = { field: { type: 'sum'|'avg'|'min'|'max'|'count'|'calc'|'none', formula?, percent? } }, changes only.
window.IntuiMetraTotals = (function () {
    'use strict';

    const NUMBER = '#,##0.##';
    const NAMES = { sum: 'Sum', avg: 'Average', min: 'Minimum', max: 'Maximum', count: 'Count' };
    const KINDS = { number: ['sum', 'avg', 'min', 'max', 'count'], date: ['min', 'max', 'count'], datetime: ['min', 'max', 'count'] };
    const kindsOf = f => KINDS[f.dataType] || ['count'];
    const usual = f => f.dataType === 'number' ? { type: 'sum' } : { type: 'none' };
    const chosen = (f, totals) => (Object.hasOwn(totals, f.field) && totals[f.field]) || usual(f);

    // ---- formulas: [column] + - * / ( ) and numbers. Read here, never run as script. ----
    function parse(text, fields) {
        const numbers = fields.filter(f => f.dataType === 'number');
        const parts = String(text || '').match(/\[[^\]]*\]|\d+(?:\.\d+)?|\.\d+|[-+*/()]|\S/g) || [];
        const uses = new Set();
        let at = 0;
        const next = () => parts[at], fail = m => { throw new Error(m); };
        function one() {
            const p = parts[at++];
            if (p === undefined) fail('The formula stops too soon.');
            if (p === '-') { const v = one(); return s => { const x = v(s); return x == null ? null : -x; }; }
            if (p === '(') { const v = sum(); if (parts[at++] !== ')') fail('A bracket isn’t closed.'); return v; }
            if (p[0] === '[' && p.length > 1) {
                const name = p.slice(1, -1).trim();
                const f = numbers.find(x => x.field === name) || numbers.find(x => x.field.toLowerCase() === name.toLowerCase());
                if (!f) fail(fields.some(x => x.field.toLowerCase() === name.toLowerCase()) ? `${name} isn’t a number.` : `There’s no column called ${name}.`);
                uses.add(f.field);
                return s => s[f.field];
            }
            if (/^[\d.]/.test(p) && p !== '.') { const v = Number(p); return () => v; }
            return fail(p === '[' ? 'A column name needs a ] after it.' : `“${p}” can’t go there. Put column names in [ ].`);
        }
        const join = (level, ops) => () => {
            let left = level();
            while (ops[next()]) {
                const a = left, op = ops[parts[at++]], b = level();
                left = s => { const x = a(s), y = b(s); return x == null || y == null ? null : op(x, y); };
            }
            return left;
        };
        const product = join(one, { '*': (x, y) => x * y, '/': (x, y) => y === 0 ? null : x / y });
        const sum = join(product, { '+': (x, y) => x + y, '-': (x, y) => x - y });
        if (!parts.length) fail('Type a formula.');
        const value = sum();
        if (at < parts.length) fail(`“${parts[at]}” can’t go there. Put column names in [ ].`);
        if (!uses.size) fail('Use at least one column.');
        return { value, uses: [...uses] };
    }

    // ---- the grid's summary ----
    function summary(fields, totals) {
        const calcs = new Map();
        const items = fields.flatMap(f => {
            const t = chosen(f, totals);
            if (t.type === 'none') return [];
            if (t.type === 'calc') {
                const name = 'calc:' + f.field;
                calcs.set(name, parse(t.formula, fields));
                return [{ name, showInColumn: f.field, summaryType: 'custom', displayFormat: t.percent ? '{0}%' : '{0}', valueFormat: NUMBER }];
            }
            const plain = f.dataType === 'number' || t.type === 'count';
            return [{ column: f.field, summaryType: t.type, displayFormat: t.type === 'sum' ? '{0}' : `${NAMES[t.type]}: {0}`,
                valueFormat: plain ? NUMBER : f.dataType === 'date' ? 'shortDate' : 'shortDateShortTime' }];
        });
        return {
            totalItems: [{ column: fields[0]?.field, summaryType: 'count', displayFormat: '{0} rows' }, ...items],
            groupItems: [{ summaryType: 'count', displayFormat: '{0} rows' }, ...items.map(i => ({ ...i, alignByColumn: true, showInGroupFooter: false }))],
            calculateCustomSummary: o => {
                const calc = calcs.get(o.name);
                if (!calc) return;
                if (o.summaryProcess === 'start') o.totalValue = Object.fromEntries(calc.uses.map(u => [u, null]));
                else if (o.summaryProcess === 'calculate') { for (const u of calc.uses) { const v = o.value[u]; if (v != null) o.totalValue[u] = (o.totalValue[u] ?? 0) + Number(v); } }
                else if (o.totalValue && typeof o.totalValue === 'object') o.totalValue = calc.value(o.totalValue);   // the grid also asks with nothing started
            },
        };
    }

    // ---- choosing one ----
    function menu(fields, totals, field, change) {
        const f = fields.find(x => x.field === field);
        if (!f) return [];
        const now = chosen(f, totals);
        const set = t => {
            const all = { ...totals };
            if (t.type === usual(f).type) delete all[field]; else all[field] = t;
            change(all);
        };
        const item = (type, text) => ({ text, icon: now.type === type ? 'check' : 'blank', onItemClick: () => set({ type }) });
        return [...kindsOf(f).map(t => item(t, NAMES[t])),
            ...(f.dataType === 'number' ? [{ text: 'Calculated…', beginGroup: true, icon: now.type === 'calc' ? 'check' : 'blank',
                onItemClick: async () => { const t = await askFormula(f, fields, now); if (t) set(t); } }] : []),
            { ...item('none', 'No total'), beginGroup: true }];
    }

    async function askFormula(f, fields, now) {
        const body = document.createElement('div');
        body.className = 'im-form xg-formula';
        body.innerHTML = `<p>Worked out from the totals of other columns, for each group and for the whole grid.</p>
            <label>Formula<input autocomplete="off" spellcheck="false" autofocus></label>
            <label>Add a column<select><option value="">Choose…</option></select></label>
            <label class="im-check"><input type="checkbox"> Show a % sign</label>
            <p class="im-form-note">For example, margin as a percentage of sales: [margin] / [net_sales] * 100</p>`;
        const input = body.querySelector('input'), pick = body.querySelector('select'), percent = body.querySelector('[type=checkbox]');
        input.value = now.formula || '';
        percent.checked = !!now.percent;
        for (const x of fields) if (x.dataType === 'number') pick.append(new Option(x.caption === x.field ? x.field : `${x.caption} (${x.field})`, x.field));
        pick.addEventListener('change', () => {
            if (pick.value) input.setRangeText(`[${pick.value}]`, input.selectionStart, input.selectionEnd, 'end');
            pick.value = '';
            input.focus();
        });
        const ok = await imDialog({ title: `Calculated total: ${f.caption}`, body, buttons: [{ text: 'Cancel', value: null }, { text: 'OK', value: true, primary: true }],
            validate: () => { try { parse(input.value, fields); return null; } catch (e) { return e.message; } } });
        return ok ? { type: 'calc', formula: input.value.trim(), ...(percent.checked ? { percent: true } : {}) } : null;
    }

    // A calculated total that has lost a column it needs shows nothing: adding its column up instead would be wrong.
    function fit(totals, fields) {
        const out = {}, lost = [];
        for (const f of fields) {
            const t = Object.hasOwn(totals || {}, f.field) ? totals[f.field] : null;
            if (!t) continue;
            if (t.type === 'calc') {
                try { parse(t.formula, fields); out[f.field] = t; }
                catch { out[f.field] = { type: 'none' }; lost.push(f.caption); }
            } else if (t.type === 'none' || kindsOf(f).includes(t.type)) out[f.field] = t;
        }
        return { totals: out, lost };
    }

    return { summary, menu, fit, parse };
})();
