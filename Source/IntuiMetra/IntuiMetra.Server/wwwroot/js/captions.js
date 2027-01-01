// The captions a field can have (M73, design note §4.8), and the menu that chooses one: every caption the
// field has, one of them the default, and room to type a new one, which is kept for the field and used here.
// For Data Sets (grid, details and pivot) and the designer's elements.
//   await intuiMetraCaptions.ready;                    the list is read (or couldn't be: fields go by their names)
//   intuiMetraCaptions.usual(column, view)             the default caption, a view's own first; null: none
//   intuiMetraCaptions.pick({ column, view, own, suffix, note, check, choose, fields, start, at })
//       own: the caption it has here, '' when it uses the default; suffix: added to a listed one, " (average)";
//       check(text): why a new caption can't be used here, asked before it's kept;
//       choose(text): '' goes back to the default; a message it returns is shown and keeps the menu open;
//       fields: [{ column, title, own, suffix, choose }] with start: the one to begin with, when there are several;
//       at: a rectangle to open under, instead of where the pointer was
window.intuiMetraCaptions = (function () {
    const esc = s => String(s ?? '').replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[c]);
    const same = (a, b) => a.toLowerCase() === b.toLowerCase();
    let all = [], pointer = { x: 40, y: 40 }, close = null;

    async function call(method, url, body) {
        const r = await fetch(url, { method, headers: body ? { 'Content-Type': 'application/json' } : {}, body: body ? JSON.stringify(body) : undefined });
        const data = r.status === 204 ? null : await r.json().catch(() => null);
        if (!r.ok) throw new Error(data?.error || r.statusText);
        return data;
    }
    const load = async () => { all = await call('GET', '/api/translations?type=column'); };
    const ready = load().catch(() => { });

    const of = (column, view) => all.filter(x => x.source === column && (!x.view || x.view === view));
    const usual = (column, view) => { const d = of(column, view).filter(x => x.isDefault); return (d.find(x => x.view) || d[0])?.text || null; };
    async function add(column, text, isDefault) {
        const made = await call('POST', '/api/translations', { type: 'column', source: column, text, isDefault });
        await load();
        return made.text;   // as it was written the first time
    }

    // Menus open where the pointer was; the grids' own menus don't say.
    document.addEventListener('contextmenu', e => { pointer = { x: e.clientX, y: e.clientY }; }, true);

    function pick(o) {
        close?.();
        const fields = o.fields || [o], box = document.createElement('div'), before = document.activeElement;
        const where = o.at ? { x: o.at.left, y: o.at.bottom } : pointer;   // where it was asked for
        let f = fields[o.start > 0 ? o.start : 0], busy = false;
        box.className = 'im-caps';
        box.setAttribute('role', 'dialog');
        box.setAttribute('aria-label', 'Caption');
        document.body.append(box);
        imDialog.stack.push(box);   // a dialog underneath leaves the keyboard alone
        const say = text => { box.querySelector('.im-caps-error').textContent = text || ''; };

        function draw() {
            const view = f.view ?? o.view, standard = usual(f.column, view), texts = [];
            // A view's own default is the one in use here, so it's the one marked.
            for (const x of of(f.column, view)) if (!texts.some(t => same(t, x.text))) texts.push(x.text);
            texts.sort((a, b) => (b === standard) - (a === standard) || a.localeCompare(b));
            // A caption typed for an average, say, is used here as it was typed.
            const label = t => f.own === t ? t : t + (f.suffix || '');
            const used = t => f.own ? f.own === label(t) : t === standard;
            box.innerHTML = `${fields.length > 1 ? `<select aria-label="Field">${fields.map((x, i) => `<option value="${i}"${x === f ? ' selected' : ''}>${esc(x.title)}</option>`).join('')}</select>`
                    : `<div class="im-caps-head">Caption of ${esc(f.column)}</div>`}
                <div class="im-caps-list">${texts.map((t, i) => `<button type="button" data-i="${i}" aria-pressed="${used(t)}"><span>${esc(label(t))}</span>${t === standard ? '<small>default</small>' : ''}</button>`).join('')
                    || `<p>No captions yet, so it shows the field name.</p>`}</div>
                ${f.own ? `<button type="button" class="im-caps-back">Back to ${standard ? `the default, ${esc(standard + (f.suffix || ''))}` : `the field name, ${esc(f.column)}`}</button>` : ''}
                <div class="im-caps-new"><input type="text" maxlength="100" autocomplete="off" placeholder="New caption" aria-label="New caption"><button type="button">Add</button></div>
                ${f.suffix ? '' : '<label><input type="checkbox"> Make it the default</label>'}
                <div class="im-caps-error" role="alert"></div>${o.note ? `<p class="im-caps-note">${esc(o.note)}</p>` : ''}`;
            box.querySelectorAll('.im-caps-list button').forEach(b => b.addEventListener('click', () => finish(label(texts[b.dataset.i]))));
            box.querySelector('.im-caps-back')?.addEventListener('click', () => finish(''));
            box.querySelector('select')?.addEventListener('change', e => { f = fields[e.target.value]; draw(); });
            box.querySelector('.im-caps-new button').addEventListener('click', fresh);
            const w = box.offsetWidth, h = box.offsetHeight;
            box.style.left = Math.max(8, Math.min(where.x, innerWidth - w - 8)) + 'px';
            box.style.top = Math.max(8, Math.min(where.y, innerHeight - h - 8)) + 'px';
            box.querySelector('.im-caps-new input').focus();
        }

        function finish(text) {
            const problem = f.choose(text);
            if (problem) say(problem); else done();
        }

        async function fresh() {
            const text = box.querySelector('.im-caps-new input').value.trim();
            if (!text) return say('Type a caption first.');
            if (busy) return;
            // Asked before it's kept: one that can't be used here isn't left behind in the list.
            const problem = f.check?.(text);
            if (problem) return say(problem);
            busy = true;
            // The default is for the plain value, so one typed for its average isn't offered as that, nor kept with the word.
            const bare = f.suffix && text.endsWith(f.suffix) ? text.slice(0, -f.suffix.length).trim() : '';
            try {
                const kept = await add(f.column, bare || text, !!box.querySelector('[type=checkbox]')?.checked);
                if (box.isConnected) finish(bare ? kept + f.suffix : kept);
            }
            catch (e) { say(e.message); }
            finally { busy = false; }
        }

        const onKey = e => {
            if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); done(); }
            else if (e.key === 'Enter' && e.target.matches?.('.im-caps-new input')) { e.preventDefault(); e.stopPropagation(); fresh(); }
            else if (/^Arrow(Up|Down)$/.test(e.key) && !e.target.matches?.('select')) {
                const stops = [...box.querySelectorAll('.im-caps-list button, .im-caps-back, .im-caps-new input')];
                stops[(stops.indexOf(document.activeElement) + (e.key === 'ArrowDown' ? 1 : stops.length - 1)) % stops.length]?.focus();
                e.preventDefault();
            }
            if (box.contains(e.target)) e.stopPropagation();   // Delete, Ctrl+Z and the like are for the page
        };
        const onDown = e => { if (!box.contains(e.target)) done(); };
        function done() {
            document.removeEventListener('pointerdown', onDown, true);
            box.removeEventListener('keydown', onKey);
            const at = imDialog.stack.indexOf(box);
            if (at >= 0) imDialog.stack.splice(at, 1);
            box.remove();
            close = null;
            if (before?.isConnected && before !== document.body) before.focus({ preventScroll: true });
        }
        close = done;
        document.addEventListener('pointerdown', onDown, true);
        box.addEventListener('keydown', onKey);
        draw();
        // Another window may have added some since; nothing typed so far is lost.
        const had = JSON.stringify(all);
        load().then(() => {
            const input = box.isConnected && !busy && box.querySelector('.im-caps-new input');
            if (!input || JSON.stringify(all) === had) return;
            const typed = input.value, ticked = box.querySelector('[type=checkbox]')?.checked;
            draw();
            box.querySelector('.im-caps-new input').value = typed;
            if (ticked) box.querySelector('[type=checkbox]').checked = true;
        }).catch(() => { });
    }

    return { ready, usual, pick };
})();
