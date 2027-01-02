// Add element and Edit element (M57, design note §5.1b): the form is element-form.js; this reads
// the open dashboard for it and puts the result back. It works through DevExpress's own model, as
// one undo step: nothing reloads, the rest of the design stays as it is, and nothing is kept until
// the Custom View is saved.
//
// A query is its set of fields and its condition: SELECT <unique fields> FROM <view>. Visible,
// caption, summary, order and where a field goes belong to the element (Jeff, 2026-12-23).
// Elements: grids, pivots and charts (Jeff: for unskilled users; the rest stay on the Insert tab).
window.intuiMetraElement = (function () {
    const SOURCE = 'intuiMetraData';   // the one data source of a new Custom View (its template has it)
    const items = list => Object.fromEntries(list.map((x, i) => [`Item${i + 1}`, x]));
    const values = o => Object.values(o || {});
    const model = () => DevExpress.Dashboard.Model;
    const notify = text => DevExpress.ui.notify(text, 'success', 3000);

    function unique(wanted, taken, join = ' ') {
        const used = taken.map(t => String(t).toLowerCase());
        const first = wanted.replace(/ \d+$/, ''), base = used.includes(first.toLowerCase()) ? first : wanted;   // "Sales 2" is followed by "Sales 3"
        let name = wanted;
        for (let n = 2; used.includes(name.toLowerCase()); n++) name = `${base}${join}${n}`;
        return name;
    }

    // Everything done inside is one step for Undo.
    function step(control, work) {
        const undo = control.findExtension('undoRedo')?._undoEngine?.();
        undo?.start();
        try { return work(); }
        finally { undo?.end(); }
    }

    // Plain numbers, not money in the page's currency: stores can trade in different ones.
    function numberFormat(field, summary) {
        const whole = /^Count/.test(summary) || (field.format === 'qty' && /^(Sum|Min|Max|Mode)$/.test(summary));
        // A field nobody has described (a site's own view) shows as stored; left out, it would show as money.
        if (!whole && !field.format && /^(Sum|Min|Max|Mode)$/.test(summary)) return { '@FormatType': 'General' };
        return { '@FormatType': 'Number', '@Precision': whole ? '0' : '2', '@Unit': 'Ones', '@IncludeGroupSeparator': 'true' };
    }

    // ---- Queries ----

    const filterText = q => (typeof q.Filter === 'string' ? q.Filter : q.Filter?.['#text']) || null;
    function condition(view, filter) {
        if (!filter) return null;
        const value = filter.numeric ? filter.value : `'${filter.value.replace(/'/g, "''")}'`;
        return `[${view}.${filter.column}] ${filter.operator} ${value}`;
    }

    // The dashboard's dates (M59): a query follows them through one condition on a date field, which the
    // server turns into PostgreSQL's date functions, and five parameters linked to the dashboard's own.
    const DATES = [['DateRange', 'System.String'], ['X', 'System.Int32'], ['Y', 'System.Int32'], ['CustomStartDate', 'System.DateTime'], ['CustomEndDate', 'System.DateTime']];
    const inPeriod = (view, column) => `InPeriod([report.${view}.${column}], ${DATES.map(([n]) => '?' + n).join(', ')})`;
    const dateParameters = () => items(DATES.map(([n, type]) => ({ '@Type': 'DevExpress.DataAccess.Expression', '@ResultType': type, '@Name': n, '#text': '?' + n, '@ItemType': 'Parameter' })));
    const ownDates = q => values(q.Parameters).every(p => DATES.some(([n]) => n === p['@Name'] && p['#text'] === '?' + n));
    // The parts of a condition outside any brackets or quotes, to see what joins it together.
    function outside(text) {
        let depth = 0;
        return text.replace(/'(?:[^']|'')*'|\[[^\]]*\]/g, m => '_'.repeat(m.length)).replace(/[()]|[^()]+/g, m => {
            if (m === '(') return depth++ ? '_' : '(';
            if (m === ')') return --depth ? '_' : ')';
            return depth ? '_'.repeat(m.length) : m;
        });
    }
    const hasOr = text => /\bor\b/i.test(outside(text));
    // A condition as the form shows it: the date field it follows, if any, and the rest.
    function splitFilter(text) {
        const m = /^\s*InPeriod\(\[(?:[^\]]*\.)?([^\].]+)\]((?:\s*,\s*\?\w+){5})\s*\)(?:\s+And\s+([\s\S]+?))?\s*$/i.exec(text || '');
        // "dates And a Or b" isn't the dates and the rest: b would come through on any date.
        if (!m || m[2].replace(/\s/g, '') !== ',?' + DATES.map(d => d[0]).join(',?') || hasOr(m[3] || '')) return { period: null, rest: text || null };
        const rest = m[3] || null, wrapped = rest && /^\(_*\)$/.test(outside(rest)) && hasOr(rest.slice(1, -1));
        return { period: m[1], rest: wrapped ? rest.slice(1, -1).trim() : rest };
    }
    const joinFilter = (view, period, rest) => !period ? rest : inPeriod(view, period) + (!rest ? '' : hasOr(rest) ? ` And (${rest})` : ` And ${rest}`);

    // What the form can work with: one report view, plain fields. Joins, custom SQL, aliases,
    // grouping and the rest stay with DevExpress's own query editor.
    function readQuery(source, q) {
        const tables = values(q.Tables?.SelectedTables), columns = values(q.Columns);
        const at = { source: source['@ComponentName'], query: q['@Name'] };
        // A date condition written another way, or beside a mention of it, isn't the form's to change.
        if (/InPeriod/i.test(splitFilter(filterText(q)).rest || '')) return { ...at, plain: false };
        const plain = source['@ItemType'] === 'SqlDataSource' && q['@Type'] === 'SelectQuery' && tables.length === 1
            && !values(q.Tables?.Relations).length && !tables[0]['@Alias'] && /^report\./.test(tables[0]['@Name'] || '')
            && !values(q.Grouping).length && ownDates(q) && !q.GroupFilter && !q['@Distinct']
            && columns.every(c => c['@ItemType'] === 'AllColumns' || (c['@ItemType'] === 'Column' && !c['@Alias'] && !c['@Aggregate']));
        if (!plain) return { ...at, plain: false };
        const all = !columns.length || columns.some(c => c['@ItemType'] === 'AllColumns');
        return { ...at, plain: true, view: tables[0]['@Name'].slice('report.'.length), all, fields: all ? null : columns.map(c => c['@Name']), filter: splitFilter(filterText(q)).rest, period: splitFilter(filterText(q)).period };
    }
    const queries = json => values(json.DataSources).flatMap(s => values(s.Queries).map(q => readQuery(s, q)));
    const uses = (item, q, json) => item['@DataSource'] === q.source
        && (item['@DataMember'] ? item['@DataMember'] === q.query : queries(json).filter(x => x.source === q.source).length === 1);

    // Where an element keeps its fields, in the form's order: [{ id, holder, across }]. The holder
    // may have a caption of its own; across is a pivot's Columns or what a chart is split by.
    const series = i => values(values(i.Panes)[0]?.Series);
    function bindings(i) {
        const links = (list, across) => values(list).map(l => ({ id: l['@DefaultId'], holder: l, across: !!across }));
        if (i['@ItemType'] === 'Pivot') return [...links(i.Rows), ...links(i.Columns, true), ...links(i.Values)];
        if (i['@ItemType'] === 'Chart') return [...links(i.Arguments), ...links(i.SeriesDimensions, true),
            ...values(i.Panes).flatMap(p => values(p.Series)).map(s => ({ id: s.Value?.['@DefaultId'], holder: s, across: false }))];
        return values(i.GridColumns).map(c => ({ id: (c.Dimension || c.Measure)?.['@DefaultId'], holder: c, across: false }));
    }

    // Who needs this field, apart from the columns of the element being edited.
    function neededBy(json, q, field, editing) {
        const names = new RegExp(`\\[(?:[^\\]]*\\.)?${field}\\]`);
        for (const i of values(json.Items).filter(i => uses(i, q, json))) {
            const own = i['@ComponentName'] === editing;
            const shown = new Set(own ? bindings(i).map(b => b.id) : []);
            if (values(i.DataItems).some(d => (d['@DataMember'] === field && !shown.has(d['@DefaultId'])) || names.test(d['@Expression'] || ''))
                || names.test(i['@FilterString'] || '') || names.test(JSON.stringify(i.FormatRules || {})))
                return own ? { own } : { element: i['@Name'] };
        }
        const source = values(json.DataSources).find(s => s['@ComponentName'] === q.source);
        const calculated = values(source?.CalculatedFields).find(c => (!c['@DataMember'] || c['@DataMember'] === q.query) && names.test(c['@Expression'] || ''));
        return calculated ? { calculated: calculated['@Name'] } : null;
    }

    function queryJson(name, view, fields, filter, from, period) {
        const table = `report.${view}`;
        const q = { ...(from || { '@Type': 'SelectQuery', '@ItemType': 'Query', Tables: { SelectedTables: items([{ '@Name': table, '@ItemType': 'Table' }]) } }), '@Name': name,
            Columns: items(fields.map(f => ({ '@Table': table, '@Name': f, '@ItemType': 'Column' }))) };
        const rest = from ? splitFilter(filterText(from)).rest : filter, text = joinFilter(view, period, rest);
        if (text) q.Filter = { '#text': text }; else delete q.Filter;
        if (period) q.Parameters = dateParameters(); else delete q.Parameters;
        return q;
    }
    const sourceJson = (name, component, list) => ({
        '@Name': name, '@ComponentName': component, '@ItemType': 'SqlDataSource',
        Connection: { '@Name': 'IntuiMetra', '@FromAppConfig': 'true' }, Queries: items(list), ConnectionOptions: { '@CloseConnection': 'true' }
    });
    const queryModel = json => new (model().SqlDataSource)(sourceJson('x', 'x', [json])).queries()[0];

    const fieldsIn = expression => [...(expression || '').matchAll(/\[(?:[^\]]*\.)?([^\]]+)\]/g)].map(m => m[1]);
    const calculatedFor = (json, q) => values(values(json.DataSources).find(s => s['@ComponentName'] === q.source)?.CalculatedFields).filter(c => c['@DataMember'] === q.query);

    // From another query (Save as): beside it, with its condition, sorting and calculated fields.
    function addQuery(dashboard, name, view, fields, filter, from, period) {
        const all = dashboard.getJSON();
        const old = from && values(values(all.DataSources).find(s => s['@ComponentName'] === from.source).Queries).find(x => x['@Name'] === from.query);
        const json = queryJson(name, view, fields, filter, old, period);
        const source = dashboard.dataSources().find(s => s.componentName() === (from ? from.source : SOURCE));
        if (from) {
            source.queries.push(queryModel(json));
            // Their names are unique across the data source, so the copies get their own.
            const calculated = calculatedFor(all, from), names = calculated.map(c => c['@Name']);
            const taken = source.calculatedFields().map(c => c.name()), renamed = {};
            const copied = calculated.filter(c => fieldsIn(c['@Expression']).every(f => fields.includes(f) || names.includes(f)));
            copied.forEach(c => { taken.push(renamed[c['@Name']] = unique(c['@Name'], taken)); });
            copied.forEach(c => source.calculatedFields.push(new (model().CalculatedField)({
                ...c, '@Name': renamed[c['@Name']], '@DataMember': name,
                '@Expression': c['@Expression'].replace(/\[([^\]]+)\]/g, (all, n) => renamed[n] ? `[${renamed[n]}]` : all)
            })));
            return { source: from.source, query: name, renamed };
        }
        if (source) source.queries.push(queryModel(json));
        else dashboard.dataSources.push(new (model().SqlDataSource)(sourceJson(
            unique('IntuiMetra', dashboard.dataSources().map(s => s.name())), SOURCE, [json])));
        return { source: SOURCE, query: name };
    }

    function changeQuery(dashboard, q, fields, period) {
        const source = dashboard.dataSources().find(s => s.componentName() === q.source);
        const at = source.queries().findIndex(x => x.name() === q.query);
        const old = values(values(dashboard.getJSON().DataSources).find(s => s['@ComponentName'] === q.source).Queries).find(x => x['@Name'] === q.query);
        source.queries.splice(at, 1, queryModel(queryJson(q.query, q.view, fields, null, old, period)));
    }

    // ---- Elements ----

    // The element as the form's rows, or why it can't be edited there.
    function readElement(json, item) {
        const i = values(json.Items).find(x => x['@ComponentName'] === item.componentName());
        const type = i['@ItemType'], columns = bindings(i);
        if (!['Grid', 'Pivot', 'Chart'].includes(type)) return { problem: 'Only grids, pivots and charts can be edited here.' };
        if (type === 'Chart' && values(i.Panes).slice(1).some(p => values(p.Series).length)) return { problem: 'It has more than one chart pane, which this form doesn’t show.' };
        if (type === 'Chart' && columns.some(b => 'Value' in b.holder ? b.holder['@ItemType'] !== 'Simple' : !b.id)) return { problem: 'It has a range, bubble or financial series, which this form doesn’t show.' };
        if (type === 'Grid' && values(i.GridColumns).some(c => !['GridDimensionColumn', 'GridMeasureColumn'].includes(c['@ItemType'])))
            return { problem: 'It has a comparison, sparkline or link column, which this form doesn’t show.' };
        const q = queries(json).find(x => uses(i, x, json)) || null;
        if (columns.length && !q) return { problem: 'Its query isn’t in this dashboard.' };
        if (q && !q.plain) return { problem: 'It uses custom SQL or a query over several tables.' };
        // DevExpress heads an uncaptioned value "net_sales (Sum)", but a calculation that sums by itself just by its name.
        const totals = new Set(q ? calculatedFor(json, q).filter(c => /\b(Sum|Avg|Count|CountDistinct|CountNotNull|Min|Max|Median|Mode|StdDevp?|Varp?|Aggr)\s*\(/i.test(c['@Expression'] || '')).map(c => c['@Name']) : []);
        const data = Object.fromEntries(values(i.DataItems).map(d => [d['@DefaultId'], d]));
        const rows = columns.map(c => {
            const id = c.id, d = data[id];
            if (!d) return null;
            const measure = d['@ItemType'] === 'Measure';
            return {
                id, name: d['@DataMember'], across: c.across, caption: c.holder['@Name'] || d['@Name'] || '', summary: measure ? d['@SummaryType'] || 'Sum' : '',
                heading: measure && !totals.has(d['@DataMember']) ? `${d['@DataMember']} (${d['@SummaryType'] || 'Sum'})` : d['@DataMember'],
                fixed: !!(d['@Expression'] || d.Calculation || d.WindowDefinition || d.FilterString || d['@FilterString']),   // a calculation: its summary stays as it is
                windowed: !!(d.Calculation || d.WindowDefinition)   // it only works in the type of element it was made for
            };
        }).filter(Boolean);
        const kinds = [...new Set(type === 'Chart' ? series(i).map(s => s['@SeriesType'] || 'Bar') : [])];
        const o = i.InteractivityOptions || {};
        return {
            query: q, rows, title: i['@Name'], type, kind: kinds.length > 1 ? 'Mixed' : kinds[0] || 'Bar', drillDown: o['@IsDrillDownEnabled'] === 'true',
            filters: !!(o['@MasterFilterMode'] && o['@MasterFilterMode'] !== 'None') || o['@IsMasterFilter'] === 'true', rules: values(i.FormatRules).length > 0
        };
    }

    function dataItem(row, id) {
        const measure = !!row.summary;
        const json = { '@DataMember': row.field.name, '@Name': row.caption, '@DefaultId': id, '@ItemType': measure ? 'Measure' : 'Dimension' };
        if (measure) { json['@SummaryType'] = row.summary; json.NumericFormat = numberFormat(row.field, row.summary); }
        else if (row.field.type === 'date' || row.field.type === 'datetime') json['@DateTimeGroupInterval'] = 'DayMonthYear';
        return json;
    }
    const column = (row, id) => row.summary ? { '@ItemType': 'GridMeasureColumn', Measure: { '@DefaultId': id } } : { '@ItemType': 'GridDimensionColumn', Dimension: { '@DefaultId': id } };

    function place(dashboard, item) {
        const layout = dashboard.layout();
        const group = layout?.childNodes?.()[0];
        const node = dashboard._createDashboardLayoutNode(item);
        const beside = group?.childNodes?.() || [];
        if (!group) { dashboard.rebuildLayout(); return; }   // an empty dashboard
        if (beside.length) node.weight(Math.max(...beside.map(n => n.weight() || 100)));   // as much room as the largest item
        if (group.childNodes) layout._addItem(node); else group.insert(node, 'bottom');
    }

    // Puts the shown rows, [{ id, row, holder }], where the kind of element keeps them.
    function bind(json, type, shown, kind) {
        const text = across => shown.filter(x => !x.row.summary && !!x.row.across === across), numbers = shown.filter(x => x.row.summary);
        const links = (list, name) => items(list.map(x => ({ '@ItemType': name, '@DefaultId': x.id })));
        if (type === 'Grid') json.GridColumns = items(shown.map(x => column(x.row, x.id)));
        if (type === 'Pivot') Object.assign(json, { Rows: links(text(false), 'Row'), Columns: links(text(true), 'Column'), Values: links(numbers, 'Value') });
        if (type === 'Chart') {
            const pane = values(json.Panes)[0] || { '@ItemType': 'Pane', '@Name': 'Pane 1' };
            const like = values(pane.Series)[0]?.['@SeriesType'] || 'Bar';
            pane.Series = items(numbers.map(x => {
                const s = x.holder || { '@ItemType': 'Simple', '@SeriesType': like, Value: { '@DefaultId': x.id } };
                if (kind !== 'Mixed') s['@SeriesType'] = kind;
                return s;
            }));
            Object.assign(json, { Arguments: links(text(false), 'Argument'), SeriesDimensions: links(text(true), 'SeriesDimension'), Panes: items([pane, ...values(json.Panes).slice(1)]) });
        }
    }
    // A new pivot opens with everything ticked in view, as a grid does.
    const opened = type => type === 'Pivot' ? { AutoExpandColumnGroups: 'true', AutoExpandRowGroups: 'true' } : {};

    function create(dashboard, at, r) {
        const shown = r.rows.filter(x => x.visible).map((row, n) => ({ row, id: `DataItem${n}` }));
        const title = unique(at.query, dashboard.items().map(i => i.name()));
        const json = {
            '@ItemType': r.type, '@Name': title, '@DataSource': at.source, '@DataMember': at.query,
            DataItems: items(shown.map(x => dataItem(x.row, x.id))), ...opened(r.type)
        };
        bind(json, r.type, shown, r.kind);
        if (r.drillDown) json.InteractivityOptions = { '@IsDrillDownEnabled': 'true' };
        const item = new (model()[`${r.type}Item`])(json);
        dashboard.items.push(item);
        place(dashboard, item);
        return item;
    }

    // Takes a column's data item off with whatever relied on it: filters, sorting by it and, which DevExpress
    // leaves behind, formatting rules (a later field could get the same id, and with it the rule).
    function dropData(item, d) {
        const id = d.uniqueName();
        item._removeFromFilters(d);
        item._removeDataItemCore(d);
        // Chart rules also name the series they colour, pivot rules the row or column they work at.
        const by = f => [f.dataItemName?.(), !f._dataItemApplyToName && f.dataItemApplyToName?.(), f.level?.row?.(), f.level?.column?.()];
        item.formatRules().filter(f => by(f).includes(id)).forEach(f => item.formatRules.remove(f));
        item.formatRules().filter(f => f._dataItemApplyToName?.() === id).forEach(f => f._dataItemApplyToName(undefined));
    }

    // Changes only what the form shows. A column that stays keeps its own object, and with it its
    // width, totals, sorting, formatting and rules.
    function change(item, at, r, before) {
        const M = model(), was = Object.fromEntries(before.rows.map(x => [x.id, x]));
        const old = item.columns().slice(), idOf = c => c.actualDataItem?.uniqueName();
        let next = Math.max(-1, ...item.dataItems().map(d => +/^DataItem(\d+)$/.exec(d.uniqueName())?.[1]).filter(n => !isNaN(n))) + 1;
        const columns = r.rows.filter(x => x.visible).map(x => {
            const w = x.id && was[x.id], have = w && old.find(c => idOf(c) === x.id);
            if (!have || !!w.summary !== !!x.summary) {   // new, or changed between a value and a count
                const id = `DataItem${next++}`, json = dataItem(x, id);
                item.dataItems.push(x.summary ? new M.Measure(json) : new M.Dimension(json));
                return item._createGridColumn(column(x, id));
            }
            const d = have.actualDataItem;
            const field = at.renamed?.[x.field.name] || x.field.name;   // a calculated field's copy, after Save as
            const caption = x.caption || (field !== d.dataMember() ? x.had.shown : '');   // it keeps its heading
            if (field !== d.dataMember()) d.dataMember(field);
            if (caption !== w.caption) (have.name() ? have : d).name(caption);
            if (x.summary !== w.summary) {
                d.summaryType(x.summary);
                const f = numberFormat(x.field, x.summary), n = d.numericFormat;
                n.formatType(f['@FormatType']);
                if (f['@Precision']) { n.precision(+f['@Precision']); n.unit('Ones'); n.includeGroupSeparator(true); }
            }
            return have;
        });
        const gone = old.filter(c => !columns.includes(c));
        if (gone.length || columns.length !== old.length || columns.some((c, n) => c !== old[n])) item.columns(columns);
        gone.forEach(c => { const d = c.actualDataItem; if (d && !columns.some(x => x.actualDataItem === d)) dropData(item, d); });
        if (item.dataSource() !== at.source) item.dataSource(at.source);
        if (item.dataMember() !== at.query) item.dataMember(at.query);
        if (r.drillDown !== before.drillDown) item.interactivityOptions.isDrillDownEnabled(r.drillDown);
    }

    // A pivot, a chart, or one kind of element turned into another: made again from its own description
    // and swapped in where it was. Fields that stay keep their ids, which filters and sorting go by.
    // Under a name it had before, the screen isn't redrawn: so always one not used since the page opened.
    let last = 0;
    function newName(dashboard, type) {
        const stem = `${type.toLowerCase()}DashboardItem`;
        last = Math.max(last, ...dashboard.items().map(i => +/(\d+)$/.exec(i.componentName())?.[1] || 0)) + 1;
        return stem + last;
    }
    const KEPT = ['@Name', '@ShowCaption', '@ParentContainer', '@DataSource', '@DataMember', '@FilterString', '@VisibleDataFilterString',
        '@IsMasterFilterCrossDataSource', 'DataItems', 'HiddenDimensions', 'HiddenMeasures'];
    function rebuild(dashboard, item, at, r, before) {
        const old = JSON.parse(JSON.stringify(values(dashboard.getJSON().Items).find(i => i['@ComponentName'] === item.componentName())));
        const same = r.type === before.type, was = Object.fromEntries(before.rows.map(x => [x.id, x]));
        const data = values(old.DataItems), held = bindings(old);
        let next = Math.max(-1, ...data.map(d => +/^DataItem(\d+)$/.exec(d['@DefaultId'])?.[1]).filter(n => !isNaN(n))) + 1;
        const shown = r.rows.filter(x => x.visible).map(x => {
            const w = x.id && was[x.id], d = w && !!w.summary === !!x.summary && data.find(d => d['@DefaultId'] === x.id);
            if (!d) {   // new, or changed between a value and a count
                const id = `DataItem${next++}`;
                data.push(dataItem(x, id));
                return { row: x, id };
            }
            const holder = held.find(h => h.id === x.id)?.holder, field = at.renamed?.[x.field.name] || x.field.name;
            const caption = x.caption || (field !== d['@DataMember'] ? x.had.shown : '');
            d['@DataMember'] = field;
            if (caption !== w.caption || !same) {
                if (same && holder?.['@Name']) holder['@Name'] = caption; else d['@Name'] = caption;
            }
            if (x.summary !== w.summary) { d['@SummaryType'] = x.summary; d.NumericFormat = { ...d.NumericFormat, ...numberFormat(x.field, x.summary) }; }
            return { row: x, id: x.id, holder: same ? holder : null };
        });
        const gone = held.map(h => h.id).filter(id => id && !shown.some(x => x.id === id));
        const json = same ? old : { ...Object.fromEntries(KEPT.filter(k => k in old).map(k => [k, old[k]])), ...opened(r.type) };
        Object.assign(json, { '@ItemType': r.type, '@DataSource': at.source, '@DataMember': at.query, DataItems: items(data) });
        // A pivot can only be filtered by others: it has no drill-down or filtering of its own.
        const can = { ...old.InteractivityOptions };
        if (r.type === 'Pivot') Object.keys(can).filter(k => k !== '@IgnoreMasterFilters').forEach(k => delete can[k]);
        else if (r.drillDown) can['@IsDrillDownEnabled'] = 'true'; else delete can['@IsDrillDownEnabled'];
        if (Object.keys(can).length) json.InteractivityOptions = can; else delete json.InteractivityOptions;
        // A chart's trend lines and such go with the value they were drawn from.
        if (json.Indicators) json.Indicators = items(values(json.Indicators).filter(i => !gone.some(id => JSON.stringify(i).includes(`"${id}"`))));
        json['@ComponentName'] = newName(dashboard, r.type);
        bind(json, r.type, shown, r.kind);
        const made = new (model()[`${r.type}Item`])(json);
        gone.forEach(id => { const d = made.dataItems().find(x => x.uniqueName() === id); if (d) dropData(made, d); });
        dashboard._changeItem(item, made);
        return made;
    }

    // Too many points or colours to read: says so once the chart has its figures, naming the field to untick.
    function tooMany(control, item, r) {
        const shown = r.rows.filter(x => x.visible && !x.summary);
        const check = (axis, rows, most) => {
            const n = axis?.getPoints().length || 0;
            // Dates on their own are drawn to scale, however many there are.
            if (n <= most || !rows.length || (axis === along && rows.length === 1 && /^date/.test(rows[0].field.type))) return null;
            const count = x => new Set(axis.getPoints().map(p => { for (let q = p; q; q = q.getParent?.()) if (q.getDimension?.()?.id === x.id) return String(q.getUniqueValue()); return ''; })).size;
            return { n, worst: rows.map(x => ({ x, n: count(x) })).sort((a, b) => b.n - a.n)[0].x, only: rows.length === 1 };
        };
        let along;
        const data = item._dataManager?.()?.getItemData?.();
        if (!data) return undefined;   // not here yet
        along = data.getAxis('Argument');
        const points = check(along, shown.filter(x => !x.across), 60), split = check(data.getAxis('Series'), shown.filter(x => x.across), 15);
        return points ? { ...points, points: true } : split ? split : null;
    }
    async function warnTooMany(control, item, r) {
        let found;
        for (let n = 0; n < 60 && found === undefined; n++) {
            await new Promise(ok => setTimeout(ok, 250));
            if (!control.dashboard()?.items().includes(item)) return;
            found = tooMany(control, item, r);
        }
        if (!found || imDialog.stack?.length) return;
        const esc = t => String(t).replace(/[&<]/g, c => c === '&' ? '&amp;' : '&lt;');
        const again = await imDialog({
            title: 'A lot to read', body: `<p>${esc(found.points ? `“${item.name()}” has ${found.n.toLocaleString()} points along the bottom, which is hard to read.` : `“${item.name()}” has ${found.n.toLocaleString()} different colours, which is hard to read.`)}</p><p>${found.only
                ? `Choose a field with fewer values than “${esc(found.worst.caption || found.worst.field.name)}”, or show it as a grid or pivot.` : `Try unticking “${esc(found.worst.caption || found.worst.field.name)}”.`}</p>`,
            buttons: [{ text: 'Keep it', value: null }, { text: 'Edit element', value: true, primary: true }]
        });
        if (again && control.dashboard()?.items().includes(item)) run(control, item);
    }

    // Focuses the element, so Edit element carries on with it.
    function focus(control, item) {
        setTimeout(() => {
            const layout = control._actualLayoutController?.();
            const at = layout?.rootItem?.findLayoutItem?.(l => l.viewModel.item?.() === item);
            if (at) layout.select(at);
        });
    }

    // The rows with the ids they have in the element now.
    function idsOf(item, r) {
        const ids = [...item.arguments(), ...item.seriesDimensions()].map(d => [d.uniqueName(), d.dataMember()]);
        return r.rows.map(x => ({ ...x, id: ids.find(d => d[1] === x.field.name)?.[0] }));
    }

    // ---- The form's way into the dashboard ----

    async function run(control, item) {
        const dashboard = control.dashboard();
        const read = () => queries(dashboard.getJSON());
        const before = item ? readElement(dashboard.getJSON(), item) : null;
        if (before?.problem) {
            await imDialog({
                title: 'Edit element',
                body: `<p>“${item.name().replace(/[&<]/g, c => c === '&' ? '&amp;' : '&lt;')}” can’t be edited with this form.</p><p>${before.problem} Use the buttons beside the element in the dashboard instead.</p>`
            });
            return;
        }
        const problems = (q, removed, label) => {
            const json = dashboard.getJSON();
            for (const f of removed) {
                const who = neededBy(json, q, f, item?.componentName());
                if (who) return (who.own ? `“${label(f)}” can’t be taken out of “${q.query}”: a filter, a sort or a hidden item of this element uses it.`
                    : who.element ? `“${label(f)}” can’t be taken out of “${q.query}”: “${who.element}” uses it.` : `“${label(f)}” can’t be taken out of “${q.query}”: the calculated field “${who.calculated}” uses it.`) + ' Use Save as for a query without it.';
            }
            return null;
        };
        // Taking a field out of a saved query takes this element's own columns for it too, so it's
        // never left pointing at a missing field, even if the form is then cancelled.
        const dropColumns = removed => {
            if (!item || !removed.length) return;
            if (before.type !== 'Grid') {
                const rows = before.rows.filter(x => !removed.includes(x.name)).map(x => ({ ...x, visible: true, field: { name: x.name } }));
                if (rows.length < before.rows.length) item = rebuild(dashboard, item, { source: item.dataSource(), query: item.dataMember() }, { ...before, rows }, before);
                return;
            }
            const gone = item.columns().filter(c => removed.includes(c.actualDataItem?.dataMember()));
            if (!gone.length) return;
            item.columns(item.columns().filter(c => !gone.includes(c)));
            gone.forEach(c => { if (c.actualDataItem) dropData(item, c.actualDataItem); });
        };
        const host = {
            queries: () => read().filter(q => q.plain),
            names: () => read().map(q => q.query),
            others: q => values(dashboard.getJSON().Items).filter(i => i['@ComponentName'] !== item?.componentName() && uses(i, q, dashboard.getJSON())).map(i => i['@Name']),
            removable: problems,
            dates: !!window.intuiMetraDates?.complete(dashboard),
            save: (q, fields, removed, period) => step(control, () => { changeQuery(dashboard, q, fields, period); dropColumns(removed); }),
            saveAs: (name, view, fields, filter, from, period) => step(control, () => addQuery(dashboard, name, view, fields, filter, from, period)),
            filterOf: ready => condition(`report.${ready.view}`, ready.filter),
            calculated: (q, fields, shown, label) => {
                const all = calculatedFor(dashboard.getJSON(), q);
                for (const c of all.filter(c => shown.includes(c['@Name']))) {
                    const missing = fieldsIn(c['@Expression']).find(f => !fields.includes(f) && !all.some(o => o['@Name'] === f));
                    if (missing) return `“${c['@Name']}” is calculated from “${label(missing)}”, so the query needs that field too.`;
                }
                return null;
            }
        };
        const r = await window.intuiMetraElementForm.open({ host, element: before });
        if (!r) { if (item) focus(control, item); return; }
        // The query (if it has to be saved) and the element are one step together.
        let filterGone = false;
        const title = step(control, () => {
            const at = r.saveAs ? addQuery(dashboard, r.saveAs.name, r.saveAs.view, r.saveAs.fields, r.saveAs.filter, r.saveAs.from, r.saveAs.period) : r.at;
            if (r.save) changeQuery(dashboard, r.at, r.save.fields, r.save.period);
            if (item) {
                const filters = () => (item.filterString() || '') + (item.visibleDataFilterString?.() || '');
                const had = filters();
                if (r.type === 'Grid' && before.type === 'Grid') change(item, at, r, before);
                else item = rebuild(dashboard, item, at, r, before);
                filterGone = filters() !== had;   // the figures can change with it, so say so
                return item.name();
            }
            item = create(dashboard, at, r);
            return null;
        });
        focus(control, item);
        notify(title ? `Changed “${title}”.${filterGone ? ' Its filter on a removed column went too.' : ''} Undo puts it back.` : `Added “${item.name()}”. Undo takes it off again.`);
        const layout = x => JSON.stringify(x.filter(c => c.visible !== false && !c.summary).map(c => [c.field?.name || c.name, !!c.across]));
        if (r.type === 'Chart' && !(before?.type === 'Chart' && layout(r.rows) === layout(before.rows))) warnTooMany(control, item, { rows: idsOf(item, r) });
    }

    // ---- A field's caption, by right-clicking the element (M73) ----

    // The heading clicked on is the field to begin with; anywhere else, the first. The list has them all.
    function captionMenu(control, name, e) {
        const dashboard = control.dashboard(), json = dashboard.getJSON();
        const item = dashboard.items().find(i => i.componentName() === name), i = values(json.Items).find(x => x['@ComponentName'] === name);
        if (!item || !i || !['Grid', 'Pivot', 'Chart'].includes(i['@ItemType'])) return false;
        const data = Object.fromEntries(values(i.DataItems).map(d => [d['@DefaultId'], d])), q = queries(json).find(x => uses(i, x, json));
        const WORDS = { Min: 'lowest', Max: 'highest', CountDistinct: 'number of different' };
        // What can carry the caption: a grid's column or a chart's series when it has one already, else the field itself.
        const holders = [...(item.columns?.() || []), ...(item.panes?.() || []).flatMap(p => p.series())];
        const fields = bindings(i).filter(b => data[b.id]?.['@DataMember']).map(b => {
            const d = data[b.id], how = d['@ItemType'] === 'Measure' ? d['@SummaryType'] || 'Sum' : '', own = b.holder['@Name'] || d['@Name'] || '';
            const suffix = how && how !== 'Sum' ? ` (${WORDS[how] || how.replace(/([a-z])([A-Z])/g, '$1 $2').toLowerCase()})` : '';
            return {
                column: d['@DataMember'], own, suffix, title: own || d['@DataMember'] + suffix,
                heads: [own, d['@DataMember'], `${d['@DataMember']} (${how})`].filter(Boolean),
                choose: text => step(control, () => {
                    const holder = holders.find(h => h.name?.() && (h.actualDataItem || h.value?.() || h.dataItems?.()[0])?.uniqueName?.() === b.id);
                    if (holder) holder.name(text || undefined);
                    if (!holder || !text) item.dataItems().find(x => x.uniqueName() === b.id).name(text || undefined);
                })
            };
        });
        if (!fields.length) return false;
        const clicked = e.target.closest('td, .dx-area-field-content')?.textContent.trim();
        window.intuiMetraCaptions.pick({ fields, view: q?.view, start: ((i => i >= 0 ? i : fields.findIndex(f => clicked?.startsWith(f.column + ' (')))(fields.findIndex(f => f.heads.includes(clicked)))) });
        return true;
    }

    return { captionMenu, add: control => run(control, null), edit: (control, item) => item && run(control, item) };
})();
