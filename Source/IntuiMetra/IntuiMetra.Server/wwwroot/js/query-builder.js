// Query builder (M68 step 5, §4.9a): DevExpress's own, the one in the dashboard designer, opened from a Data Set.
// It joins views and tables by drawing lines between them; its SQL goes in the SQL box, to be read and changed there.
// It can't read SQL, so a query opens in it again only while the page still has what it was built from.
// The window is DevExpress's internal QueryBuilderPopup (Wizard.Internal): check it at every DevExpress update.
window.intuiMetraQueryBuilder = (function () {
    'use strict';
    const DATES = 'Choose a date column beside Dates instead: the dates then follow the day it’s run.';
    // DevExpress writes these as today's date when it makes the SQL, so a saved view would stay on that day for good.
    const RELATIVE = /\b(LocalDateTime\w+|IsOutlookInterval\w+|IsThis\w+|IsLast(?:Month|Year)|IsNext(?:Month|Year)|IsYearToDate)\s*\(/i;
    // PostgreSQL's reserved words: as a table's name in a query these keep their quotes.
    const RESERVED = new Set(('all analyse analyze and any array as asc asymmetric authorization binary both case cast check collate collation column concurrently constraint create cross ' +
        'current_catalog current_date current_role current_schema current_time current_timestamp current_user default deferrable desc distinct do else end except false fetch for foreign freeze from full ' +
        'grant group having ilike in initially inner intersect into is isnull join lateral leading left like limit localtime localtimestamp natural not notnull null offset on only or order outer overlaps ' +
        'placing primary references returning right select session_user similar some symmetric system_user table tablesample then to trailing true union unique user using variadic verbose when where window with').split(' '));

    const problem = message => Object.assign(new Error(message), { said: true });

    // Its wizard calls go to the dashboard designer's own address, which reads with the reporting login and this user's stores.
    class Requests extends DevExpress.QueryBuilder.Utils.RequestWrapper {
        constructor(known) { super(); this.known = known; }
        sendRequest(action, arg) {
            const done = $.Deferred();
            fetch('/api/designer/data/DataSourceWizardAction', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ actionKey: action, arg }) })
                .then(async r => {
                    const text = await r.text();
                    let answer = null;
                    try { answer = JSON.parse(text); } catch { throw new Error(text.slice(0, 300) || `The server answered ${r.status}.`); }
                    if (!r.ok || !answer.success) throw new Error(answer.error || `The server answered ${r.status}.`);
                    if (action === 'getDBSchema') answer.result.dbSchemaJSON = this.listed(answer.result.dbSchemaJSON);
                    done.resolve(answer.result);
                }).catch(e => done.reject(e.message));
            return done.promise();
        }
        // The same views and tables as the list on the left, without PostgreSQL's partitions.
        listed(json) {
            const schema = JSON.parse(json);
            for (const kind of ['Tables', 'Views']) if (schema[kind]) schema[kind] = schema[kind].filter(t => this.known.has(t.Name));
            return JSON.stringify(schema);
        }
    }

    // DevExpress quotes every name and writes one long line. Text in quotes is never touched.
    function tidy(sql) {
        const parts = sql.replace(/\r\n/g, '\n').trim().match(/\bE'(?:[^'\\]|''|\\[\s\S])*'|'(?:[^']|'')*'|"(?:[^"]|"")*"|[A-Za-z_][A-Za-z0-9_]*|\s+|[\s\S]/g) || [];
        let out = '', depth = 0, list = true;   // list: still in the columns
        for (let i = 0; i < parts.length; i++) {
            const p = parts[i];
            if (p[0] === '"') {
                const name = p.slice(1, -1);
                // An alias that only repeats the table's name says nothing.
                if (out.endsWith(`report.${name} `) || out.endsWith(`core.${name} `)) { out = out.slice(0, -1); continue; }
                out += /^[a-z_][a-z0-9_]*$/.test(name) && (out.endsWith('.') || / AS $/.test(out) || !RESERVED.has(name)) ? name : p;
            } else if (/^(select|distinct|from|where|group|order|by|having|limit|offset|left|right|full|inner|outer|cross|join|on|as|and|or|not|is|null|in|between|asc|desc|nulls|first|last|case|when|then|else|end|like)$/i.test(p)) {
                const word = p.toUpperCase();
                if (depth === 0 && word === 'FROM') { out = out.trimEnd() + '\n  FROM'; list = false; }
                else if (depth === 0 && /^(LIMIT|OFFSET)$/.test(word)) out = out.trimEnd() + '\n' + word;
                else out += word;
            } else if (/^\s+$/.test(p)) out += p.includes('\n') ? '\n' + (depth > 0 ? '  ' : '') : ' ';
            else {
                if (p === '(') depth++;
                if (p === ')') depth--;
                out += p === ',' && depth === 0 && list ? ',\n       ' : p;
            }
        }
        out = out.replace(/\nOFFSET 0$/, '').replace(/[ \t]+\n/g, '\n').trim();
        // All of one view as it is: the way it's written by hand, which uses that view and makes no other.
        const all = out.match(/^SELECT ([a-z_][a-z0-9_]*)\.\*\n  FROM ((?:report|core)\.\1)$/);
        return all ? `SELECT * FROM ${all[2]}` : out;
    }

    // Main and Items could each be called core.sales_document: a short name instead, without the schema, which also goes
    // in the names of columns that both tables have.
    function shortNames(query) {
        const name = table => {
            if (table.alias()) return;
            const used = new Set(query.tables.peek().filter(t => t !== table).map(t => t.actualName())), plain = table.name().split('.').pop();
            let as = plain;
            for (let n = 2; used.has(as); n++) as = `${plain}_${n}`;
            table.alias(as);
        };
        query.tables.peek().forEach(name);
        return query.tables.subscribe(changes => changes.forEach(c => { if (c.status === 'added') name(c.value); }), null, 'arrayChange');
    }

    // from: { name } to start with all of one view, { model } to open a query built before, or null. known: the names it may
    // list. warn: what becomes of the SQL there now. Resolves with { sql, model, columns }, or null when cancelled.
    function open({ from, known, title, warn, call }) {
        return new Promise(resolve => {
            const Data = DevExpress.Analytics.Data, requests = new Requests(known);
            const host = document.createElement('div');
            host.className = 'qb-host dx-designer';
            host.innerHTML = `<div class="dx-designer-viewport" data-bind="template: { name: 'dxrd-querybuilder-popup', data: popup }"></div>`;
            document.body.append(host);
            // Made anew each time: it remembers the columns, and a view may have been saved since.
            const source = new Data.SqlDataSource({ '@Name': 'DataSet', Connection: { '@Name': 'IntuiMetra', '@FromAppConfig': true } }, undefined, requests);
            // Reporting views first, as in the list on the left.
            source.dbSchemaProvider.getDbSchema().done(s => s.tables.sort((a, b) => b.name.startsWith('report.') - a.name.startsWith('report.') || a.name.localeCompare(b.name)));
            let answer = null, naming = null;

            async function make() {
                const model = popup.designer().model().serialize(), text = JSON.stringify(model);
                const conditions = [model.Filter, model.GroupFilter, ...Object.values(model.Columns || {}).map(c => c['#text']), ...Object.values(model.Sorting || {}).map(c => c['#text'])].filter(Boolean);
                // Not in quoted text or [a column's name].
                const relative = conditions.map(c => c.replace(/'(?:[^']|'')*'|\[[^\]]*\]/g, '')).map(c => c.match(RELATIVE)).find(Boolean);
                if (relative) throw problem(`${relative[1]} becomes a fixed date in the SQL, so it would stay on today’s for good. ${DATES}`);
                const r = await new Promise((ok, no) => requests.getSelectStatement(source.connection, JSON.stringify({ Query: model })).done(ok).fail(m => no(new Error(m))));
                if (r.errorMessage || !r.sqlSelectStatement) throw problem(r.errorMessage || 'The query builder made no SQL.');
                const sql = tidy(r.sqlSelectStatement);
                const columns = (await call('POST', '/api/explore/run', { sql, maxRows: 0 })).columns.map(c => c.name);
                const twice = columns.find((c, i) => columns.indexOf(c) !== i);
                if (twice) throw problem(`Two columns are called ${twice}. Tick the columns you want one by one, rather than all (*) of both tables, or give one an alias.`);
                const unnamed = columns.find(c => c === '?column?');
                if (unnamed) throw problem('An expression has no name. Give it an alias.');
                return { sql, model: JSON.parse(text), columns };
            }

            const popup = new DevExpress.Analytics.Wizard.Internal.QueryBuilderPopup((query, loading) => {
                const done = $.Deferred();
                loading(true);
                make().then(made => { answer = made; done.resolve(); })
                    .catch(e => { done.reject(); return imDialog({ title: 'Query builder', body: Object.assign(document.createElement('p'), { textContent: e.message + (e.data?.hint ? ' ' + e.data.hint : '') }), buttons: [{ text: 'Back to the query', value: true, primary: true }] }); })
                    .finally(() => loading(false));
                return done.promise();
            }, false, o => { o.requestWrapper = requests; o.parametersMode = 'Disabled'; return o; });
            const said = popup.getDisplayText.bind(popup);
            popup.getDisplayText = key => key === 'title' ? title + (warn ? ': ' + warn : '') : said(key);

            // OK, Cancel, Esc and the cross all end here.
            const closed = popup.isVisible.subscribe(on => {
                if (on) return;
                closed.dispose();
                naming?.dispose();
                setTimeout(() => { ko.cleanNode(host); host.remove(); source.dispose?.(); resolve(answer); });
            });
            ko.applyBindings({ popup }, host);
            const model = from?.model ? structuredClone(from.model) : { '@Type': 'SelectQuery', '@Name': 'Query', ...(from?.name && known.has(from.name) ? {
                Tables: { SelectedTables: { Item1: { '@Name': from.name, '@Alias': from.name.split('.').pop(), '@X': 30, '@Y': 30 } }, Relations: {} },
                Columns: { Item1: { '@Table': from.name.split('.').pop(), '@ItemType': 'AllColumns' } } } : {}) };
            popup.show(new Data.TableQuery(model, source), source);
            naming = shortNames(popup.designer().model());
            // Two columns side by side: the line being drawn would lie under the pointer, and take the drop itself.
            popup.designer().columnDragHandler.dragDropConnector.subscribe(line => host.classList.toggle('qb-drawing', !!line));
        });
    }

    return { open, tidy };
})();
