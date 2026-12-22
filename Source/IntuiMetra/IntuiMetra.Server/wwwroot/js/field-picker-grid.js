// Turns a field picker result (M54, §4.10) into a data source and a grid in the open dashboard.
// It goes in through DevExpress's own model as one undo step: nothing reloads, the rest of the
// design stays as it is, and nothing is kept until the view is saved.
window.intuiMetraPickerGrid = (function () {
    const items = list => Object.fromEntries(list.map((x, i) => [`Item${i + 1}`, x]));
    const values = o => Object.values(o || {});

    // Plain numbers, not money in the page's currency: stores can trade in different ones.
    function numberFormat(field, summary) {
        const whole = /^Count/.test(summary) || (field.format === 'qty' && /^(Sum|Min|Max|Mode)$/.test(summary));
        // A field nobody has described (a site's own view) shows as stored; left out, it would show as money.
        if (!whole && !field.format && /^(Sum|Min|Max|Mode)$/.test(summary)) return { '@FormatType': 'General' };
        return { '@FormatType': 'Number', '@Precision': whole ? '0' : '2', '@Unit': 'Ones', '@IncludeGroupSeparator': 'true' };
    }

    function condition(view, filter) {
        if (!filter) return null;
        const value = filter.numeric ? filter.value : `'${filter.value.replace(/'/g, "''")}'`;
        return `[${view}.${filter.column}] ${filter.operator} ${value}`;
    }

    function dataSource(name, component, view, filter, columns) {
        const query = {
            '@Type': 'SelectQuery', '@Name': name, '@ItemType': 'Query',
            Tables: { SelectedTables: items([{ '@Name': view, '@ItemType': 'Table' }]) },
            Columns: items(columns.map(c => ({ '@Table': view, '@Name': c, '@ItemType': 'Column' })))
        };
        if (filter) query.Filter = { '#text': filter };
        return {
            '@Name': name, '@ComponentName': component, '@ItemType': 'SqlDataSource',
            Connection: { '@Name': 'IntuiMetra', '@FromAppConfig': 'true' },
            Queries: items([query]), ConnectionOptions: { '@CloseConnection': 'true' }
        };
    }

    // A data source this picker made earlier for the same canned query, if it still asks the same thing.
    function existing(json, code, view, filter) {
        return values(json.DataSources).map(s => {
            const q = values(s.Queries);
            const t = values(q[0]?.Tables?.SelectedTables);
            const filterText = q[0]?.Filter?.['#text'] ?? (typeof q[0]?.Filter === 'string' ? q[0].Filter : null);
            const plain = values(q[0]?.Columns);
            return s['@ComponentName']?.replace(/_\d+$/, '') === `im_${code}` && q.length === 1 && t.length === 1 && t[0]['@Name'] === view
                && (filterText || null) === filter && plain.every(c => c['@ItemType'] === 'Column')
                ? { component: s['@ComponentName'], member: q[0]['@Name'], columns: plain.map(c => c['@Name']) } : null;
        }).filter(Boolean);
    }

    function unique(wanted, taken, join) {
        let name = wanted;
        for (let n = 2; taken.includes(name); n++) name = `${wanted}${join}${n}`;
        return name;
    }

    function grid(pick, name, component, member) {
        const shown = pick.fields.filter(f => f.visible);
        const data = [], columns = [];
        shown.forEach((f, i) => {
            const id = { '@DefaultId': `DataItem${i}` };
            const measure = !!f.summary;
            const item = { '@DataMember': f.field.name, '@Name': f.caption, ...id, '@ItemType': measure ? 'Measure' : 'Dimension' };
            if (measure) {
                item['@SummaryType'] = f.summary;
                item.NumericFormat = numberFormat(f.field, f.summary);
            }
            else if (f.field.type === 'date' || f.field.type === 'datetime') item['@DateTimeGroupInterval'] = 'DayMonthYear';
            data.push(item);
            columns.push(measure ? { '@ItemType': 'GridMeasureColumn', Measure: id } : { '@ItemType': 'GridDimensionColumn', Dimension: id });
        });
        const json = { '@ItemType': 'Grid', '@Name': name, '@DataSource': component, '@DataMember': member, DataItems: items(data), GridColumns: items(columns) };
        if (pick.drillDown) json.InteractivityOptions = { '@IsDrillDownEnabled': 'true' };
        return json;
    }

    function place(dashboard, item) {
        const layout = dashboard.layout();
        const group = layout?.childNodes?.()[0];
        const node = dashboard._createDashboardLayoutNode(item);
        const beside = group?.childNodes?.() || [];
        if (!group) { dashboard.rebuildLayout(); return; }   // an empty dashboard
        if (beside.length) node.weight(Math.max(...beside.map(n => n.weight() || 100)));   // as much room as the largest item
        if (group.childNodes) layout._addItem(node); else group.insert(node, 'bottom');
    }

    function add(control, pick) {
        const model = DevExpress.Dashboard.Model, dashboard = control.dashboard();
        const json = dashboard.getJSON();
        const view = `report.${pick.query.view}`, filter = condition(view, pick.query.filter);
        const wanted = [...new Set(pick.fields.map(f => f.field.name))];
        const sources = values(json.DataSources);
        let source = existing(json, pick.query.code, view, filter).find(s => wanted.every(c => s.columns.includes(c)));
        const undo = control.findExtension('undoRedo')?._undoEngine?.();
        undo?.start();
        try {
            if (!source) {
                const name = unique(pick.query.name, sources.map(s => s['@Name']), ' ');
                source = { component: unique(`im_${pick.query.code}`, sources.map(s => s['@ComponentName']), '_'), member: name };
                dashboard.dataSources.push(new model.SqlDataSource(dataSource(name, source.component, view, filter, wanted)));
            }
            const title = unique(pick.query.name, values(json.Items).map(i => i['@Name']), ' ');
            const item = new model.GridItem(grid(pick, title, source.component, source.member));
            dashboard.items.push(item);
            place(dashboard, item);
            return title;
        }
        finally { undo?.end(); }
    }

    async function open(control) {
        const pick = await window.intuiMetraPicker.open({ title: 'Build your own', action: 'Add grid' });
        if (!pick) return;
        const title = add(control, pick);
        DevExpress.ui.notify(`Added “${title}”. Undo takes it off again.`, 'success', 3000);
    }

    return { open, add };
})();
