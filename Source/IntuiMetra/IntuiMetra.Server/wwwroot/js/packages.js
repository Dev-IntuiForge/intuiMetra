// Packages (M34, §5.6): install a .impkg (preview first, with a choice where the site has its own
// or changed an item), export this site's user defined Custom Views and views, and list what's
// installed. Talks to /api/packages (signed-in designers, admin port only).
(function () {
    const $ = id => document.getElementById(id);
    const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);

    async function call(method, url, body) {
        const r = await fetch(url, { method, headers: body ? { 'Content-Type': 'application/json' } : {}, body: body ? JSON.stringify(body) : undefined });
        const text = await r.text();
        let data = null;
        try { data = text ? JSON.parse(text) : null; } catch { data = text; }
        if (!r.ok) throw new Error(data?.error || (typeof data === 'string' && data) || r.statusText);
        return data;
    }

    // ---- tabs ----
    function show(tab) {
        document.querySelectorAll('.pk-tabs button').forEach(b => b.setAttribute('aria-selected', b.dataset.tab === tab ? 'true' : 'false'));
        document.querySelectorAll('.pk-panel').forEach(p => { p.hidden = p.dataset.tab !== tab; });
        if (tab === 'export') loadExport();
        if (tab === 'installed') loadInstalled();
    }
    document.querySelectorAll('.pk-tabs button').forEach(b => b.addEventListener('click', () => show(b.dataset.tab)));
    $('close').addEventListener('click', () => {
        if (window.chrome?.webview) window.chrome.webview.postMessage({ command: 'close' });
        else history.back();
    });

    const kindLabel = { intuiforge: 'IntuiForge', partner: 'business partner', head_office: 'head office', customer: 'this business' };

    // ---- install ----
    let file = null, decisions = {}, preview = null;
    const statusLabel = { new: imTIn('item', 'New'), update: 'Unchanged here: replaced', up_to_date: 'Installed already', changed: 'Changed here', clash: 'This site has its own', refused: 'Refused' };
    const choiceLabel = { install: 'Install', take: 'Take the package\u2019s', keep: 'Keep this site\u2019s', both: 'Keep both', skip: 'Nothing to do', none: '\u2014' };

    function toBase64(buffer) {
        const bytes = new Uint8Array(buffer);
        let s = '';
        for (let i = 0; i < bytes.length; i += 0x8000) s += String.fromCharCode.apply(null, bytes.subarray(i, i + 0x8000));
        return btoa(s);
    }

    $('file').addEventListener('change', async () => {
        const f = $('file').files[0];
        if (!f) return;
        $('fileName').textContent = f.name;
        file = toBase64(await f.arrayBuffer());
        decisions = {};
        $('result').hidden = true;
        $('installStatus').textContent = '';
        await checkPackage();
        $('file').value = '';
    });

    async function checkPackage() {
        $('install').disabled = true;
        $('installStatus').textContent = 'Checking…';
        try { preview = await call('POST', '/api/packages/preview', { file, decisions }); }
        catch (e) { $('preview').hidden = true; $('installStatus').textContent = ''; $('fileName').textContent = e.message; return; }
        $('installStatus').textContent = '';
        drawPreview();
    }

    function drawPreview() {
        const p = preview;
        $('preview').hidden = false;
        $('pkgHead').innerHTML = `<h2>${esc(p.name)} <span class="pk-muted">version ${esc(p.version)}</span></h2>
            <div>By ${esc(p.authorName)} (${esc(kindLabel[p.authorKind] || p.authorKind)})${p.installedVersion ? ` · version ${esc(p.installedVersion)} is installed here` : ' · not installed here yet'}</div>
            ${p.description ? `<div class="pk-muted">${esc(p.description)}</div>` : ''}
            ${p.warning ? `<div class="pk-warn">${esc(p.warning)}</div>` : ''}`;
        $('problems').hidden = !p.problems.length;
        $('problems').innerHTML = p.problems.length ? `<strong>It can't be installed as it is:</strong><ul>${p.problems.map(x => `<li>${esc(x)}</li>`).join('')}</ul>` : '';
        $('items').innerHTML = p.items.map(i => {
            const key = i.kind + ':' + i.key;
            const pick = i.choices.length > 1
                ? `<select data-key="${esc(key)}">${i.choices.map(c => `<option value="${c}"${c === i.choice ? ' selected' : ''}>${choiceLabel[c]}</option>`).join('')}</select>`
                : esc(choiceLabel[i.choice] || i.choice);
            return `<tr><td>${esc(i.name)}<span class="pk-badge">${esc(i.key)}</span>${i.readOnly ? '<span class="pk-badge">read-only</span>' : ''}</td>
                <td>${esc(i.type)}</td><td><span class="pk-status ${esc(i.status)}">${esc(statusLabel[i.status] || i.status)}</span></td>
                <td>${pick}</td><td class="pk-muted">${esc(i.note)}</td></tr>`;
        }).join('');
        const anything = p.items.some(i => ['install', 'take', 'both'].includes(i.choice));
        $('install').disabled = !!p.problems.length || !anything;
        $('installStatus').textContent = p.problems.length ? '' : anything ? '' : 'Nothing to install with these choices.';
    }

    $('items').addEventListener('change', e => {
        const sel = e.target.closest('select[data-key]');
        if (!sel) return;
        decisions[sel.dataset.key] = sel.value;
        checkPackage();   // the check depends on what installs
    });

    async function loadOwners() {
        const owners = await call('GET', '/api/manage/owners').catch(() => []);
        const sel = $('owners');
        sel.innerHTML = '';
        sel.append(new Option('Everyone (published); Data Sets only me', ''));
        for (const o of owners) sel.append(new Option(`${o.key} \u2014 ${o.name} (${o.kind})`, o.key));
    }

    $('install').addEventListener('click', async () => {
        $('install').disabled = true;
        $('installStatus').textContent = 'Installing…';
        try {
            const r = await call('POST', '/api/packages/install', { file, decisions, owners: $('owners').value ? [$('owners').value] : [] });
            await checkPackage();
            $('installStatus').textContent = `${r.name} ${r.version} installed.`;
            $('result').hidden = false;
            $('result').innerHTML = r.lines.map(l => `<li>${esc(l)}</li>`).join('');
        } catch (e) { $('installStatus').textContent = e.message; $('install').disabled = false; }
    });

    // ---- export ----
    let exportable = null;
    const picked = { cv: new Map(), view: new Map() };   // key -> { readOnly }

    async function loadExport() {
        $('exStatus').textContent = '';
        try { exportable = await call('GET', '/api/packages/exportable'); }
        catch (e) { $('exStatus').textContent = e.message; return; }
        const sel = $('exPackage');
        sel.innerHTML = '';
        sel.append(new Option('A new package', ''));
        for (const p of exportable.exported) sel.append(new Option(`${p.name} (last exported as ${p.version})`, p.id));
        drawExport();
    }

    function needed() {
        const by = new Map();   // view -> what needs it
        for (const [code] of picked.cv) {
            const cv = exportable.customViews.find(v => v.code === code);
            for (const u of cv?.uses || []) if (!by.has(u)) by.set(u, cv.name);
        }
        for (const [name] of picked.view) {
            const v = exportable.views.find(x => x.name === name);
            for (const u of v?.uses || []) if (!by.has(u)) by.set(u, v.label);
        }
        return by;
    }

    function drawExport() {
        const cvs = exportable.customViews;
        $('exCvs').innerHTML = cvs.length ? cvs.map(v => {
            const p = picked.cv.get(v.code);
            const ro = p ? p.readOnly : v.readOnly;
            return `<div class="pk-item"><input type="checkbox" data-cv="${esc(v.code)}"${p ? ' checked' : ''} aria-label="Export ${esc(v.name)}">
                <span>${esc(v.name)} <span class="pk-badge">${v.kind === 'explore' ? 'Data Set' : 'Dashboard'}${v.folder ? ' · ' + esc(v.folder) : ''}</span></span>
                <label class="ro"><input type="checkbox" data-cv-ro="${esc(v.code)}"${ro ? ' checked' : ''}${p ? '' : ' disabled'}> Read-only</label>
                ${v.uses.length ? `<small>uses ${v.uses.map(esc).join(', ')}</small>` : ''}</div>`;
        }).join('') : '<div class="pk-empty">No user defined Custom Views yet.</div>';
        const need = needed();
        const views = exportable.views;
        $('exViews').innerHTML = views.length ? views.map(v => {
            const p = picked.view.get(v.name);
            const by = need.get(v.name);
            const on = !!p || !!by;
            const ro = p ? p.readOnly : v.readOnly;
            return `<div class="pk-item${by && !p ? ' needed' : ''}"><input type="checkbox" data-view="${esc(v.name)}"${on ? ' checked' : ''}${by && !p ? ' disabled' : ''} aria-label="Export ${esc(v.label)}">
                <span>${esc(v.label)} <span class="pk-badge">${esc(v.name)}</span></span>
                <label class="ro"><input type="checkbox" data-view-ro="${esc(v.name)}"${ro ? ' checked' : ''}${p ? '' : ' disabled'}> Read-only</label>
                <small>${by && !p ? `included: ${esc(by)} uses it` : ''}${v.uses.length ? `${by && !p ? ' · ' : ''}reads ${v.uses.map(esc).join(', ')}` : ''}${v.description ? `${by || v.uses.length ? ' · ' : ''}${esc(v.description)}` : ''}</small></div>`;
        }).join('') : '<div class="pk-empty">No views of this site\u2019s own yet (saving a Data Set makes one).</div>';
    }

    $('exCvs').addEventListener('change', e => {
        const t = e.target;
        if (t.dataset.cv) {
            if (t.checked) picked.cv.set(t.dataset.cv, { readOnly: exportable.customViews.find(v => v.code === t.dataset.cv)?.readOnly ?? false });
            else picked.cv.delete(t.dataset.cv);
        } else if (t.dataset.cvRo && picked.cv.has(t.dataset.cvRo)) picked.cv.get(t.dataset.cvRo).readOnly = t.checked;
        drawExport();
    });
    $('exViews').addEventListener('change', e => {
        const t = e.target;
        if (t.dataset.view) {
            if (t.checked) picked.view.set(t.dataset.view, { readOnly: exportable.views.find(v => v.name === t.dataset.view)?.readOnly ?? false });
            else picked.view.delete(t.dataset.view);
        } else if (t.dataset.viewRo && picked.view.has(t.dataset.viewRo)) picked.view.get(t.dataset.viewRo).readOnly = t.checked;
        drawExport();
    });

    const bump = v => { const p = String(v || '1.0').split('.').map(Number); p[p.length - 1]++; return p.join('.'); };
    $('exPackage').addEventListener('change', () => {
        const p = exportable.exported.find(x => x.id === $('exPackage').value);
        picked.cv.clear(); picked.view.clear();
        if (p) {
            $('exName').value = p.name; $('exVersion').value = bump(p.version); $('exAuthor').value = p.authorName;
            $('exKind').value = p.authorKind; $('exDesc').value = p.description || '';
            for (const i of p.items.customViews || []) if (exportable.customViews.some(v => v.code === i.key)) picked.cv.set(i.key, { readOnly: !!i.readOnly });
            for (const i of p.items.views || []) if (exportable.views.some(v => v.name === i.key)) picked.view.set(i.key, { readOnly: !!i.readOnly });
        } else { $('exName').value = ''; $('exVersion').value = '1.0'; $('exDesc').value = ''; }
        drawExport();
    });

    $('exForm').addEventListener('submit', async e => {
        e.preventDefault();
        $('exStatus').textContent = 'Exporting…';
        const body = {
            id: $('exPackage').value || null, name: $('exName').value, version: $('exVersion').value,
            authorName: $('exAuthor').value, authorKind: $('exKind').value, description: $('exDesc').value,
            customViews: [...picked.cv].map(([key, p]) => ({ key, readOnly: p.readOnly })),
            views: [...picked.view].map(([key, p]) => ({ key, readOnly: p.readOnly })),
        };
        try {
            const r = await fetch('/api/packages/export', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) });
            if (!r.ok) { const t = await r.text(); let m = t; try { m = JSON.parse(t).error; } catch { } throw new Error(m || r.statusText); }
            const blob = await r.blob();
            const cd = r.headers.get('Content-Disposition') || '';
            const name = decodeURIComponent((/filename\*=UTF-8''([^;]+)/.exec(cd) || [])[1] || (/filename="?([^";]+)"?/.exec(cd) || [])[1] || 'package.impkg');
            const a = document.createElement('a');
            a.href = URL.createObjectURL(blob);
            a.download = name;
            document.body.append(a);
            a.click();
            a.remove();
            setTimeout(() => URL.revokeObjectURL(a.href), 60000);
            const keep = { cv: new Map(picked.cv), view: new Map(picked.view) };
            await loadExport();
            const again = exportable.exported.find(x => x.name === body.name);
            if (again) $('exPackage').value = again.id;
            picked.cv = keep.cv; picked.view = keep.view;
            drawExport();
            $('exStatus').textContent = `Exported ${name}.`;
        } catch (err) { $('exStatus').textContent = err.message; }
    });

    // ---- installed ----
    async function loadInstalled() {
        const list = await call('GET', '/api/packages/installed').catch(e => { $('installedList').textContent = e.message; return null; });
        if (!list) return;
        $('installedList').innerHTML = list.length ? list.map(p => `<div class="pk-installed">
            <h2>${esc(p.name)} <span class="pk-muted">version ${esc(p.version)}</span></h2>
            <div class="pk-muted">By ${esc(p.authorName)} (${esc(kindLabel[p.authorKind] || p.authorKind)}) · installed ${esc(new Date(p.installed).toLocaleString())} by ${esc(p.installedBy)} · ${p.items.length === 1 ? '1 item from it here' : `${p.items.length} items from it here`}</div>
            ${p.lastResult ? `<pre>${esc(p.lastResult)}</pre>` : ''}</div>`).join('')
            : '<div class="pk-empty">No packages installed here yet.</div>';
    }

    // Default author name: the signed-in user's name.
    fetch('/api/session').then(r => r.json()).then(s => { if (!$('exAuthor').value) $('exAuthor').value = s?.name || ''; }).catch(() => { });
    $('exVersion').value = '1.0';
    loadOwners();
    const start = new URLSearchParams(location.search).get('tab');
    if (start) show(start);
})();
