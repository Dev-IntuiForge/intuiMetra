// A Custom View's automation tasks (M60 to M62): the files each makes, then the steps done with them, in order. Opened from the
// designer and from Data Sets. The tasks are part of the view's definition; each change here saves at once,
// apart from the design. The schedule is the server's, and is given elsewhere.
window.intuiMetraTasks = (function () {
    const D = () => window.intuiMetraDestinations;
    const send = (...a) => D().send(...a), esc = s => D().esc(s);
    const formatNames = { pdf: 'PDF', png: 'Image (PNG)', html: 'Web page (HTML)', xlsx: 'Excel', csv: 'CSV', xml: 'XML', json: 'JSON' };
    const kinds = { email: 'Email', ftp: 'Send to FTP', folder: 'Copy to a folder', printer: 'Print' };
    // As the server's rule: printing takes the PDFs, a web page goes only to folders.
    const takes = (kind, format) => kind === 'printer' ? format === 'pdf' : kind === 'folder' || format !== 'html';
    // What a file calls a detail and its rows, until someone gives it other names: Items and Item.
    const inXml = s => { const n = String(s).trim().replace(/[^\p{L}\p{N}_.-]+/gu, '_'); return /^[\p{L}_]/u.test(n) && !/^xml/i.test(n) ? n : '_' + n; };
    const one = s => /ies$/i.test(s) ? s.replace(/ies$/i, m => m === 'IES' ? 'Y' : 'y') : /[^s]s$/i.test(s) ? s.slice(0, -1) : 'Row';
    const level = (d, format) => ({ id: d.id, name: d.name, list: ['xlsx', 'csv'].includes(format) ? onSheet(d.name, format) : inXml(d.name), row: one(inXml(d.name)) });
    // In Excel it's a sheet's name, and in CSV the end of a file's.
    const onSheet = (s, format) => String(s).replace(/[\\/:*?"<>|{}[\]]+/g, ' ').replace(/\s+/g, ' ').replace(/^['\s]+|['\s]+$/g, '').slice(0, format === 'xlsx' ? 31 : 60).trim() || 'Details';
    const whens = { always: 'Every time', rows: 'Only when there are rows', newRows: 'Only when there are new rows', changedRows: 'Only when there are new or changed rows' };
    const onlyNew = w => w === 'newRows' || w === 'changedRows';
    const safe = s => String(s || '').replace(/[\\/:*?"<>|{}]+/g, ' ').replace(/\s+/g, ' ').trim().slice(0, 80);

    const sourceName = (o, info) => o.source === 'dashboard' ? 'Whole dashboard' : o.source === 'explore' ? 'Its rows' : o.caption || o.ref || '(nothing chosen)';
    const summary = (t, info) => {
        const files = t.outputs.map(o => `${sourceName(o, info)}${o.source === 'explore' && t.layoutName && info.layouts?.length > 1 ? ` (${t.layoutName})` : ''} as ${formatNames[o.format] || o.format || '?'}${o.levels?.length ? ` with ${o.levels.map(l => l.name || '?').join(' and ')}` : ''}`).join(', ');
        const steps = t.steps.map(s => s.kind === 'printer' ? `print on ${s.to}` : s.kind === 'email' ? `email ${s.to}` : s.kind === 'ftp' ? `FTP to ${s.to}` : s.kind === 'folder' ? `copy to ${s.to}` : s.kind || '?').join(', then ');
        return `${files} → ${steps || 'no steps yet'}${t.when !== 'always' ? `. ${whens[t.when] || t.when}` : ''}`;
    };

    // ---- runs ----
    const states = { queued: 'Waiting to run', running: 'Running…', parked: 'Waiting to print', success: 'Done', failed: 'Failed', nothing: 'Nothing to send', missed: 'Missed' };
    const stepStates = { waiting: 'not done', running: 'running', parked: 'waiting', done: imTIn('step', 'done'), failed: 'failed', skipped: 'not done' };
    const busy = r => r && ['queued', 'running', 'parked'].includes(r.status);
    const when = s => s ? new Date(s).toLocaleString([], { dateStyle: 'medium', timeStyle: 'short' }) : '';
    const size = n => n < 1024 ? `${n} bytes` : n < 1048576 ? `${Math.round(n / 1024)} KB` : `${(n / 1048576).toFixed(1)} MB`;
    const lastRun = r => !r ? '' : busy(r) ? states[r.status] : `${states[r.status] || r.status} ${when(r.finishedLocal)}${r.status === 'failed' || r.status === 'missed' ? ': ' + r.message : ''}`;

    async function results(code, task) {
        const body = document.createElement('div');
        body.className = 'im-tasks';
        body.innerHTML = '<p class="im-form-note im-task-sent" hidden></p><div class="im-run-list"></div><div class="im-dlg-error im-task-error" role="alert"></div>';
        const list = body.querySelector('.im-run-list'), error = body.querySelector('.im-task-error');
        const sentUrl = `/api/tasks/views/${encodeURIComponent(code)}/${task.id}/sent`;
        async function draw() {
            const runs = await send('GET', `/api/tasks/views/${encodeURIComponent(code)}/runs?task=${task.id}`);
            const latest = runs.find(r => r.status !== 'missed');
            const row = r => `<div class="im-run im-run-${esc(r.status)}">
                <div class="im-run-head"><strong>${esc(states[r.status] || r.status)}</strong><span>${esc(when(r.occurrenceLocal && r.status === 'missed' ? r.occurrenceLocal : r.startedLocal || r.queuedLocal))}${r.trigger === 'schedule' ? ', on schedule' : r.userName ? ', by ' + esc(r.userName) : ''}</span>
                    ${r === latest && r.status === 'failed' ? `<button type="button" data-retry="${r.id}" title="${r.files.length ? 'Uses the same files, and does only the steps that haven’t worked' : 'Makes the files again'}">Try again</button>` : ''}</div>
                ${r.message ? `<p>${esc(r.message)}</p>` : ''}
                ${r.files.length ? `<p>${r.files.map(f => `${esc(f.name)} (${f.rows != null ? f.rows.toLocaleString() + (f.rows === 1 ? ' row, ' : ' rows, ') : ''}${size(f.bytes)})`).join('<br>')}</p>` : ''}
                ${r.steps.length ? `<ol>${r.steps.map(s => `<li>${esc(kinds[s.kind] || s.kind)}: ${esc(s.to)}, ${esc(stepStates[s.status] || s.status)}${['done', 'parked'].includes(s.status) && s.message ? '. ' + esc(s.message) : ''}</li>`).join('')}</ol>` : ''}
                ${r.keptIn && !busy(r) ? `<p class="im-form-note">Files kept in ${esc(r.keptIn)}</p>` : ''}</div>`;
            list.innerHTML = runs.map(row).join('') || '<p class="im-task-none">It hasn’t run yet.</p>';
            if (onlyNew(task.when)) {
                const { count } = await send('GET', sentUrl), at = body.querySelector('.im-task-sent');
                at.hidden = false;
                at.innerHTML = `${count === 1 ? 'One row is remembered as sent.' : `${count.toLocaleString()} rows are remembered as sent.`} ${count && !busy(runs[0]) ? '<button type="button" class="im-link" data-forget>Send everything again next time</button>' : ''}`;
            }
            if (busy(runs[0])) setTimeout(() => { if (body.isConnected) draw().catch(e => { error.textContent = e.message; }); }, 1000);
        }
        try { await draw(); } catch (e) { error.textContent = e.message; }
        body.addEventListener('click', async e => {
            if (e.target.closest('[data-forget]')) {
                if (!await imDialog({ title: 'Send everything again', body: '<p>IntuiMetra forgets what this task has sent, so its next run sends every row in the view.</p>', buttons: [{ text: 'Cancel', value: null, primary: true }, { text: 'Forget them', value: true, danger: true }] })) return;
                error.textContent = '';
                try { await send('DELETE', sentUrl); await draw(); } catch (x) { error.textContent = x.message; }
                return;
            }
            const b = e.target.closest('button[data-retry]');
            if (!b) return;
            b.disabled = true;
            error.textContent = '';
            try { await send('POST', `/api/tasks/runs/${b.dataset.retry}/retry`); await draw(); }
            catch (x) { error.textContent = x.message; b.disabled = false; }
        });
        await imDialog({ title: `Results: ${task.name}`, body, wide: true, buttons: [{ text: 'Close', value: null }] });
    }

    // ---- a test ----
    // Makes the files as a run would, to look at. No step is done, and nothing is remembered.
    async function test(code, task) {
        const body = document.createElement('div');
        body.className = 'im-tasks';
        body.innerHTML = '<p class="im-form-note" role="status">Making the files…</p>';
        const does = { email: 'Email to', ftp: 'Send by FTP to', folder: 'Copy to', printer: 'Print on' };
        send('POST', `/api/tasks/views/${encodeURIComponent(code)}/${task.id}/test`).then(r => {
            const rows = n => n === 1 ? '1 row' : `${n.toLocaleString()} rows`, all = r.seenRows?.toLocaleString();
            const fresh = task.when === 'changedRows' ? (r.newRows === 1 ? `1 row out of ${all} is new or changed.` : `${r.newRows?.toLocaleString()} rows out of ${all} are new or changed.`)
                : r.newRows === 1 ? `1 row out of ${all} is new.` : `${r.newRows?.toLocaleString()} rows out of ${all} are new.`;
            body.innerHTML = `<p class="im-form-note">These are the files a run would make now, with the data you can see. A scheduled run uses the data of whoever last saved its schedule. Nothing has been sent, and the task doesn’t count this as a run.</p>
                ${r.nothing ? `<p class="im-test-nothing"><strong>A run would send nothing now.</strong> ${esc(r.nothing)} ${r.seenRows ? 'The files below were made only for you to look at, with every row.' : 'The files below were made only for you to look at.'}</p>`
                    : r.newRows != null ? `<p>${fresh}${task.allRows || task.outputs[0].source !== 'explore' ? ' The files have every row.' : ''}</p>` : ''}
                <div class="im-form-label">Files</div>
                <div class="im-test-files">${r.files.map((f, i) => `<div><span>${esc(f.name)}</span><i>${f.rows == null ? '' : rows(f.rows) + ', '}${size(f.bytes)}</i><button type="button" data-save="${i}" aria-label="Save ${esc(f.name)}">Save</button></div>`).join('')}</div>
                <div class="im-form-label">A run would then</div>
                <ol class="im-test-steps">${r.steps.map(s => `<li>${esc(does[s.kind] || s.kind)} ${esc(s.to)}: ${s.files.map(esc).join(', ') || 'none of these files'}</li>`).join('')}</ol>
                ${r.notYet ? `<p class="im-task-problem">It can’t run yet. ${esc(r.notYet)}</p>` : ''}
                <div class="im-dlg-error im-task-error" role="alert"></div>`;
            body.addEventListener('click', async e => {
                const b = e.target.closest('button[data-save]'), error = body.querySelector('.im-task-error');
                if (!b) return;
                b.disabled = true;
                error.textContent = '';
                try {
                    const got = await fetch(`/api/tasks/tests/${r.id}/${b.dataset.save}`);
                    if (!got.ok) throw new Error((await got.json().catch(() => null))?.error || `The server answered ${got.status}.`);
                    const a = document.createElement('a');
                    a.href = URL.createObjectURL(await got.blob());
                    a.download = r.files[b.dataset.save].name;
                    a.click();
                    setTimeout(() => URL.revokeObjectURL(a.href), 60000);
                } catch (x) { error.textContent = x.message; }
                b.disabled = false;
            });
        }).catch(e => { body.innerHTML = `<p class="im-dlg-error" role="alert">${esc(e.message)}</p>`; });
        await imDialog({ title: `Test: ${task.name}`, body, wide: true, buttons: [{ text: 'Close', value: null }] });
    }

    // ---- the list ----
    async function open(code) {
        const url = `/api/tasks/views/${encodeURIComponent(code)}`;
        let info;
        try { info = await send('GET', url); }
        catch (e) { await imDialog({ title: 'Automation tasks', body: `<p>${esc(e.message)}</p>` }); return; }
        const v = info.view;
        if (!v.designed) { await imDialog({ title: 'Automation tasks', body: '<p>Design and save this Custom View first, then add its tasks.</p>' }); return; }

        const body = document.createElement('div');
        body.className = 'im-tasks';
        const locked = !v.isEditable;
        body.innerHTML = `<p class="im-form-note">The files IntuiMetra makes from “${esc(v.name)}” by itself, and what it does with them. Each change is saved straight away.</p>
            ${locked ? `<p class="im-form-note im-tasks-locked">${v.isUserDefined ? 'This view is set read-only, so its tasks can’t be changed. Set it back first, or use Save as to make a copy.' : 'This view comes with IntuiMetra, so its tasks can’t be changed. Use Save as to make your own copy, then add tasks to that.'}</p>` : ''}
            <p class="im-form-note im-tasks-soon">Test makes a task’s files for you to look at, and sends nothing. Tasks run for real when you choose Run now, or at the times given to them in the automation schedule: open it from IntuiMetra’s icon beside the clock on the server’s PC.</p>
            <div class="im-task-list"></div>
            <div class="im-task-add"><button type="button" data-act="add">Add task…</button><button type="button" data-act="from">Copy from another view…</button></div>
            <div class="im-dlg-error im-task-error" role="alert"></div>`;
        const list = body.querySelector('.im-task-list'), error = body.querySelector('.im-task-error');
        body.querySelector('.im-task-add').hidden = locked;

        function draw() {
            const n = info.tasks.length;
            list.innerHTML = info.tasks.map(({ task: t, problem, notYet, last, next }, i) => `<div class="im-task${problem ? ' im-task-bad' : ''}" data-id="${t.id}">
                <div class="im-task-what"><strong>${esc(t.name)}</strong><span>${esc(summary(t, info))}</span>${problem ? `<span class="im-task-problem">${esc(problem)}</span>` : ''}${notYet ? `<span>${esc(notYet)}</span>` : ''}${last ? `<span class="im-task-last${last.status === 'failed' || last.status === 'missed' ? ' im-task-problem' : ''}">${esc(lastRun(last))}</span>` : ''}${next ? `<span>Next run ${esc(when(next))}</span>` : ''}</div>
                <div class="im-task-act">${info.runs ? `<button type="button" data-act="test" title="Makes the files for you to look at. Sends nothing."${problem ? ' disabled' : ''}>Test…</button><button type="button" data-act="run" title="Makes the files and does every step, for real"${problem || notYet || busy(last) ? ' disabled' : ''}>Run now</button><button type="button" data-act="results"${last ? '' : ' disabled'}>Results…</button>` : ''}
                ${locked ? '</div>' : `
                    <button type="button" data-act="up" title="Move up" aria-label="Move ${esc(t.name)} up"${i ? '' : ' disabled'}>↑</button>
                    <button type="button" data-act="down" title="Move down" aria-label="Move ${esc(t.name)} down"${i < n - 1 ? '' : ' disabled'}>↓</button>
                    <button type="button" data-act="edit">Edit…</button><button type="button" data-act="copy">Copy</button><button type="button" data-act="delete">Delete</button></div>`}
            </div>`).join('') || '<p class="im-task-none">No tasks yet.</p>';
        }
        draw();
        // While one runs, its line follows it.
        let watching = false;
        function watch() {
            if (watching || !info.tasks.some(x => busy(x.last))) return;
            watching = true;
            setTimeout(async () => {
                watching = false;
                if (!body.isConnected) return;
                const at = document.activeElement?.closest?.('.im-task button[data-act]'), id = at?.closest('.im-task').dataset.id, act = at?.dataset.act;
                try { info = await send('GET', url); draw(); if (id) list.querySelector(`[data-id="${id}"] [data-act=${act}]`)?.focus(); } catch (e) { error.textContent = e.message; }
                watch();
            }, 1000);
        }
        watch();

        async function change(method, path, data) {
            error.textContent = '';
            try { info = await send(method, url + path, data); draw(); }
            catch (e) { error.textContent = e.message; }
        }
        body.addEventListener('click', async e => {
            const b = e.target.closest('button[data-act]');
            if (!b) return;
            const id = Number(b.closest('.im-task')?.dataset.id), at = info.tasks.findIndex(x => x.task.id === id), t = info.tasks[at]?.task;
            const save = task => send('PUT', url, task).then(r => { info = r; draw(); });
            switch (b.dataset.act) {
                case 'run':
                    b.disabled = true;
                    error.textContent = '';
                    try { await send('POST', `${url}/${id}/run`); info = await send('GET', url); draw(); watch(); }
                    catch (x) { error.textContent = x.message; b.disabled = false; }
                    break;
                case 'test': await test(v.code, t); break;
                case 'results': await results(v.code, t); info = await send('GET', url).catch(() => info); draw(); watch(); break;
                case 'add': await edit(info, null, save); break;
                case 'edit': await edit(info, t, save); break;
                case 'copy': await change('POST', '/copy', { from: v.code, taskId: id }); break;
                case 'from': { const pick = await choose(v.code); if (pick) await change('POST', '/copy', pick); break; }
                case 'up': case 'down': {
                    const ids = info.tasks.map(x => x.task.id), to = at + (b.dataset.act === 'up' ? -1 : 1);
                    [ids[at], ids[to]] = [ids[to], ids[at]];
                    await change('PUT', '/order', { ids });
                    list.querySelector(`[data-id="${id}"] [data-act="${b.dataset.act}"]:not(:disabled), [data-id="${id}"] [data-act=edit]`)?.focus();
                    break;
                }
                case 'delete':
                    if (await imDialog({ title: 'Delete task', body: `<p>Delete the task <strong>${esc(t.name)}</strong>? This can’t be undone.${info.tasks[at].next ? ' It’s on the automation schedule, and won’t run from there again.' : ''}</p>`,
                        buttons: [{ text: 'Cancel', value: null, primary: true }, { text: 'Delete', value: true, danger: true }] })) await change('DELETE', '/' + id);
            }
        });
        await imDialog({ title: 'Automation tasks', body, wide: true, buttons: [{ text: 'Close', value: null }] });
    }

    // Another view's task to copy.
    async function choose(code) {
        let views;
        try { views = (await send('GET', '/api/tasks/views')).filter(v => v.code !== code); }
        catch (e) { await imDialog({ title: 'Copy from another view', body: `<p>${esc(e.message)}</p>` }); return null; }
        if (!views.length) { await imDialog({ title: 'Copy from another view', body: '<p>No other Custom View has tasks yet.</p>' }); return null; }
        const body = document.createElement('div');
        body.className = 'im-form';
        body.innerHTML = `<label>Task<select name="task" autofocus>${views.map((v, i) => `<optgroup label="${esc(v.name)}">${v.tasks.map(t => `<option value="${i}:${t.id}">${esc(t.name)}</option>`).join('')}</optgroup>`).join('')}</select></label>
            <p class="im-form-note">An element is matched by its caption. If this view has none with that caption, the copy says so, and you choose another.</p>`;
        const ok = await imDialog({ title: 'Copy from another view', body, buttons: [{ text: 'Cancel', value: null }, { text: 'Copy', value: true, primary: true }] });
        if (!ok) return null;
        const [i, id] = body.querySelector('select').value.split(':');
        return { from: views[i].code, taskId: Number(id) };
    }

    // ---- one task ----
    async function edit(info, t, save) {
        const v = info.view, explore = v.isExplore;
        let places;
        try { places = await D().load(); }
        catch (e) { await imDialog({ title: 'Task', body: `<p>${esc(e.message)}</p>` }); return; }
        const layoutId = !explore ? null : !t || !t.layoutId && !t.layoutName ? info.defaultLayout : t.layoutId, layoutGone = explore && !info.layouts.some(l => l.id === layoutId);
        const body = document.createElement('div');
        body.className = 'im-form im-task-form';
        body.innerHTML = `<label>Task name<input name="name" maxlength="100" autocomplete="off" autofocus value="${esc(t?.name)}" placeholder="Such as Weekly sales to managers"></label>
            ${explore ? `<label>Layout<select name="layout">${layoutGone ? `<option value="">${esc(t.layoutName || 'Deleted')} (no longer there)</option>` : ''}${info.layouts.map(l => `<option value="${l.id}">${esc(l.name)}${l.id === info.defaultLayout && info.layouts.length > 1 ? ' (opens first)' : ''}</option>`).join('')}</select></label>
            <p class="im-form-note">The files have the columns, order, grouping, filter and dates of this layout, as it is when the task runs.</p><p class="im-form-note im-task-details" hidden></p>` : ''}
            <div class="im-form-label">Files to make</div><div class="im-task-files"></div>
            <button type="button" class="im-link" data-act="add-file">Add another file</button>
            <p class="im-form-note">In a file name, and in an email’s subject and message, <code>{date}</code>, <code>{time}</code> and <code>{view}</code> are filled in when it runs.<span class="im-task-counts" hidden> In the email, <code>{new}</code> is the number of rows found and <code>{before}</code> the number there that were sent before.</span></p>
            <p class="im-form-note im-task-set">${explore && info.details.length ? 'In XML and JSON each row is a record, with the details ticked above inside it.' : 'In XML and JSON each row is a record.'} For a layout someone else has set and this can’t match, write the SQL so it returns one JSON or XML column (json_build_object, json_agg, xmlelement, xmlagg): the file is then exactly what the SQL builds.</p>
            <p class="im-form-note im-task-page">A web page keeps its name and each run replaces it. It only goes in a folder, and anyone who can open the folder can read it, with no sign-in.</p>
            <div class="im-form-row im-task-when"><label>When<select name="when">${Object.entries(whens).map(([k, n]) => `<option value="${k}">${n}</option>`).join('')}</select></label>
            <label class="im-task-test">Look for rows in<select name="test"></select></label></div>
            <div class="im-task-new" hidden></div>
            <div class="im-form-label">Then, once every file is made</div><div class="im-task-steps"></div>
            <button type="button" class="im-link" data-act="add-step">Add another step</button>`;
        const get = n => body.querySelector(`[name=${n}]`), files = body.querySelector('.im-task-files'), stepBox = body.querySelector('.im-task-steps');
        const NEW = '\u0000new';
        if (explore) get('layout').value = layoutGone ? '' : layoutId;

        const elementOf = o => info.elements.find(e => e.ref === o.ref);
        const formatsOf = o => o.source === 'element' ? elementOf(o)?.formats || [] : info.wholeFormats;
        const usual = o => { const what = safe(o.source === 'element' ? elementOf(o)?.caption : v.name) || 'Report'; return o.format === 'html' ? what : `${what} {date}`; };
        // auto: still the name we suggested, so it follows the choices until someone types one.
        let outputs = t ? t.outputs.map(o => ({ ...o, auto: !o.fileName })) : [];
        // XML and JSON can hold each row's details (M68), under the names whoever reads the file expects. Excel has a sheet
        // for each and CSV a file (M75).
        const shaped = o => o.source === 'explore' && ['xml', 'json'].includes(o.format);
        const holds = o => shaped(o) || o.source === 'explore' && ['xlsx', 'csv'].includes(o.format);
        const below = (o, id) => { const gone = [id]; for (const x of gone) gone.push(...info.details.filter(d => d.parent === x).map(d => d.id)); return (o.levels || []).filter(l => !gone.includes(l.id)); };
        const first = () => { const o = { id: null, source: explore ? 'explore' : 'dashboard', ref: null, caption: null, format: explore ? info.exportType || 'xlsx' : 'pdf', nest: false, root: null, row: null, levels: [], auto: true }; if (holds(o)) o.levels = info.details.map(d => level(d, o.format)); o.fileName = usual(o); return o; };
        if (!outputs.length) outputs.push(first());

        let steps = t ? t.steps.map(s => ({ ...s })) : [];
        const newStep = kind => ({ id: null, kind, to: kind === 'printer' ? 'Printer 1' : '', subject: '', body: '', onFail: 'stop' });
        if (!steps.length) steps.push(newStep('email'));

        // Each step's values stay in `steps`, so adding, moving or redrawing never loses what was typed.
        function drawSteps(row, control) {
            stepBox.replaceChildren(...steps.map((s, i) => {
                const row = document.createElement('div'), known = !!kinds[s.kind], last = steps.length - 1;
                row.className = 'im-task-step';
                const offered = Object.entries(kinds).filter(([k]) => k !== 'printer' || !explore || s.kind === 'printer');
                const places_ = s.kind === 'printer' ? ['Printer 1', 'Printer 2', 'Printer 3'] : (places[s.kind] || []).map(x => x.name);
                const at = places_.find(p => p.toLowerCase() === (s.to || '').toLowerCase());
                if (at) s.to = at;
                row.innerHTML = `<b>${i + 1}</b>
                    <select data-in="kind" aria-label="Step ${i + 1}">${known ? '' : `<option value="${esc(s.kind)}">${esc(s.kind || 'Choose…')}</option>`}${offered.map(([k, n]) => `<option value="${k}">${n}</option>`).join('')}</select>
                    <select data-in="to" aria-label="Step ${i + 1}: where to">${s.kind === 'printer' ? '' : known ? `<option value="">${D().kinds[s.kind].choose}</option>` : ''}${places_.map(p => `<option>${esc(p)}</option>`).join('')}${s.to && !at ? `<option value="${esc(s.to)}">${esc(s.to)} (not set up here)</option>` : ''}${known && s.kind !== 'printer' ? `<option value="new">${D().kinds[s.kind].add}</option>` : ''}</select>
                    <span class="im-task-moves"><button type="button" data-do="up" title="Move up" aria-label="Move step ${i + 1} up"${i ? '' : ' disabled'}>↑</button>
                    <button type="button" data-do="down" title="Move down" aria-label="Move step ${i + 1} down"${i < last ? '' : ' disabled'}>↓</button>
                    <button type="button" data-do="remove" title="Remove" aria-label="Remove step ${i + 1}"${last ? '' : ' disabled'}>×</button></span>
                    <div class="im-task-more">${s.kind === 'email' ? `<label>Subject<input data-in="subject" maxlength="200" autocomplete="off" value="${esc(s.subject)}"></label>
                        <label>Message<textarea data-in="body" rows="2">${esc(s.body)}</textarea></label>` : ''}
                        ${s.kind === 'printer' ? '<p class="im-form-note">The automation app prints it on the server’s PC, on the printers of whoever the task runs as (Options → Printers). It waits up to an hour for that app.</p>' : ''}
                        <p class="im-form-note im-task-takes"></p>
                        ${i < last ? `<label class="im-check"><input type="checkbox" data-in="onFail"${s.onFail === 'continue' ? ' checked' : ''}> <span>If this fails, carry on with the next step</span></label>` : ''}</div>`;
                const part = n => row.querySelector(`[data-in=${n}]`), kind = part('kind'), to = part('to');
                const news = to.querySelector('option[value=new]');
                if (news) news.value = NEW;   // a list may itself be called "new"
                kind.value = s.kind || '';
                to.value = s.to || (s.kind === 'printer' ? 'Printer 1' : '');
                kind.addEventListener('change', () => { Object.assign(s, { kind: kind.value, to: kind.value === 'printer' ? 'Printer 1' : '' }); drawSteps(i, 0); });
                to.addEventListener('change', async () => {
                    if (to.value !== NEW) { s.to = to.value; return; }
                    to.value = s.to || '';
                    const made = await D().edit(s.kind);
                    if (made) { places = await D().load().catch(() => places); s.to = made; }
                    drawSteps(steps.indexOf(s), 1);
                });
                part('subject')?.addEventListener('input', e => { s.subject = e.target.value; });
                part('body')?.addEventListener('input', e => { s.body = e.target.value; });
                part('onFail')?.addEventListener('change', e => { s.onFail = e.target.checked ? 'continue' : 'stop'; });
                row.addEventListener('click', e => {
                    const what = e.target.closest('button[data-do]')?.dataset.do;
                    if (!what) return;
                    steps.splice(i, 1);
                    const now = what === 'remove' ? Math.min(i, steps.length - 1) : i + (what === 'up' ? -1 : 1);
                    if (what !== 'remove') steps.splice(now, 0, s);
                    drawSteps(now, 0);
                });
                return row;
            }));
            drawTakes();
            if (row != null) stepBox.children[row]?.querySelectorAll('select')[control]?.focus();
        }

        // Which files a step takes, when it isn't all of them.
        function drawTakes() {
            const name = o => `${o.fileName || '(no name)'}.${o.format}${o.format === 'csv' && o.levels?.length ? ' and its details' : ''}`;
            [...stepBox.children].forEach((row, i) => {
                const mine = outputs.filter(o => takes(steps[i].kind, o.format)), kind = steps[i].kind;
                row.querySelector('.im-task-takes').textContent = !kinds[kind] || mine.length === outputs.length ? ''
                    : !mine.length ? kind === 'printer' ? 'Only PDF files can be printed, and there are none.' : 'A web page only goes in a folder, so there’s nothing to send here.'
                        : `Takes only ${mine.map(name).join(', ')}${kind === 'printer' ? ': only PDF files are printed.' : ': a web page only goes in a folder.'}`;
            });
        }

        function shape(o) {
            const xml = o.format === 'xml', name = (label, what, value, usual, id) => `<label>${label}<input data-name="${what}"${id ? ` data-level="${esc(id)}"` : ''} maxlength="60" autocomplete="off" spellcheck="false" value="${esc(value)}" placeholder="${esc(usual)}"></label>`;
            const depth = d => d.parent ? 1 + depth(info.details.find(p => p.id === d.parent)) : 0;
            const kids = p => info.details.filter(d => (d.parent || null) === p).flatMap(d => [d, ...kids(d.id)]);
            const here = id => info.details.some(d => d.id === id);
            const flat = !shaped(o), label = !flat ? 'Name of the list' : o.format === 'csv' ? 'End of the file’s name' : 'Name of the sheet';
            if (flat && !info.details.length && !o.levels?.length) return '';
            return `<div class="im-task-shape">
                ${flat ? `<p class="im-form-note">${o.format === 'csv' ? 'A file for each detail ticked, named after this one.' : 'A sheet for each detail ticked, after the main rows.'} The columns that link them are in both.</p>` : `<div class="im-task-level"><span>${esc(v.name)}</span>${name('Name of the whole', 'root', o.root, xml ? 'Data' : 'None: a plain list')}${xml ? name('Each row', 'row', o.row, 'Row') : ''}</div>`}
                ${kids(null).map(d => { const l = o.levels?.find(l => l.id === d.id); return `<div class="im-task-level"><label class="im-check" style="padding-left:${depth(d) * 18}px"><input type="checkbox" data-detail="${esc(d.id)}"${l ? ' checked' : ''}> <span>${esc(d.name)}</span></label>${l ? name(label, 'list', l.list, '', d.id) + (xml ? name('Each row', 'row', l.row, '', d.id) : '') : ''}</div>`; }).join('')}
                ${(o.levels || []).map((l, n) => here(l.id) ? '' : `<div class="im-task-level"><label class="im-check"><input type="checkbox" data-detail="gone${n}" checked> <span>${esc(l.name || 'A detail')} (no longer in the Data Set)</span></label></div>`).join('')}
                ${flat ? '' : '<div><button type="button" class="im-link" data-act="preview">Preview…</button></div>'}</div>`;
        }

        // The first few rows as the file would have them. Sends and saves nothing.
        async function preview(o) {
            const box = document.createElement('div');
            box.innerHTML = '<p class="im-form-note">Reading…</p>';
            const { auto, ...file } = o;
            send('POST', `/api/tasks/views/${encodeURIComponent(v.code)}/preview`, { file, layoutId: Number(get('layout').value) || null }).then(r => {
                // Out of a large view only some rows are read here, so which come first, or whether any do, isn't known.
                const n = r.rows, of = r.partOf?.toLocaleString();
                const which = r.partOf ? (!n ? `No rows to show, from the first ${of} read.` : n === 1 ? `One row as the file would have it, from the first ${of} read.` : `${n} rows as the file would have them, from the first ${of} read.`)
                        + ' The task filters and sorts all of them, so its file can start with others. Nothing has been sent.'
                    : !n ? 'There are no rows for this layout’s dates and filter.'
                    : (r.more ? (n === 1 ? 'The first row, as the file would have it now.' : `The first ${n} rows, as the file would have them now.`)
                        : n === 1 ? 'The only row, as the file would have it now.' : `All ${n} rows, as the file would have them now.`) + ' Nothing has been sent.';
                box.innerHTML = `<p class="im-form-note">${which}${r.cut ? ' It’s cut short here.' : ''}</p><pre class="im-preview" tabindex="0"></pre>`;
                box.querySelector('pre').textContent = r.text;
            }).catch(e => { box.innerHTML = `<p class="im-dlg-error">${esc(e.message)}</p>`; });
            await imDialog({ title: `Preview: ${o.fileName || 'file'}.${o.format}`, body: box, wide: true, buttons: [{ text: 'Close', value: null, primary: true }] });
        }

        function drawFiles() {
            files.replaceChildren(...outputs.map((o, i) => {
                const row = document.createElement('div');
                row.className = 'im-task-file';
                const formats = formatsOf(o);
                if (!formats.includes(o.format) && formats.length) { o.format = formats[0]; if (o.auto) o.fileName = usual(o); }
                const gone = o.source === 'element' && !elementOf(o) || o.source !== 'element' && o.source !== (explore ? 'explore' : 'dashboard');
                row.innerHTML = `<select aria-label="What the file holds">${gone ? '<option value="gone">' + esc(sourceName(o)) + ' (not in this view)</option>' : ''}
                        <option value="${explore ? 'explore' : 'dashboard'}">${explore ? 'Its rows' : 'Whole dashboard'}</option>${info.elements.map(e => `<option value="e:${esc(e.ref)}">${esc(e.caption)}</option>`).join('')}</select>
                    <select aria-label="Format">${formats.map(f => `<option value="${f}">${formatNames[f]}</option>`).join('')}</select>
                    <span class="im-task-name"><input aria-label="File name" autocomplete="off" spellcheck="false" value="${esc(o.fileName)}"><i>.${esc(o.format)}</i></span>
                    <button type="button" aria-label="Remove this file" title="Remove"${outputs.length > 1 ? '' : ' disabled'}>×</button>
                    ${shaped(o) ? `<label class="im-check"><input type="checkbox" data-nest${o.nest ? ' checked' : ''}> <span>Nest the rows by the grid’s grouping</span></label>` : ''}${holds(o) ? shape(o) : ''}`;
                const [what, format] = row.querySelectorAll('select');
                what.value = gone ? 'gone' : o.source === 'element' ? 'e:' + o.ref : o.source;
                format.value = o.format;
                what.addEventListener('change', () => {
                    if (what.value === 'gone') return;
                    const ref = what.value.startsWith('e:') ? what.value.slice(2) : null;
                    Object.assign(o, { source: ref ? 'element' : what.value, ref, caption: ref ? info.elements.find(e => e.ref === ref).caption : null });
                    if (o.auto) o.fileName = usual(o);
                    drawAll(i, 0);
                });
                format.addEventListener('change', () => {
                    const was = holds(o), had = o.format;
                    o.format = format.value;
                    // New to details: with all of them, which can be unticked. So is a saved file with none that becomes XML or JSON.
                    if (holds(o) && !o.levels?.length && (!was || shaped(o) && !['xml', 'json'].includes(had))) o.levels = info.details.map(d => level(d, o.format));
                    // A name someone typed stays, if the new type can have it.
                    o.levels?.forEach(l => {
                        const d = info.details.find(d => d.id === l.id);
                        if (holds(o) && d && l.list === level(d, had).list) l.list = level(d, o.format).list;
                        else if (l.list && holds(o)) l.list = o.format === 'xml' ? inXml(l.list) : o.format === 'json' ? l.list : onSheet(l.list, o.format);
                        l.row ||= one(inXml(l.list || l.name));
                    });
                    if (o.auto) o.fileName = usual(o);
                    drawAll(i, 1);
                });
                const name = row.querySelector('.im-task-name input');
                name.addEventListener('input', () => { o.fileName = name.value; o.auto = !name.value; drawTest(); drawTakes(); });
                row.querySelector('[data-nest]')?.addEventListener('change', e => { o.nest = e.target.checked; });
                row.querySelectorAll('[data-name]').forEach(x => x.addEventListener('input', () => {
                    const l = x.dataset.level ? o.levels.find(l => l.id === x.dataset.level) : o;
                    l[x.dataset.name] = x.value || null;
                }));
                row.querySelectorAll('[data-detail]').forEach(x => x.addEventListener('change', () => {
                    const id = x.dataset.detail, d = info.details.find(d => d.id === id);
                    if (x.checked) {
                        // One inside another needs that too.
                        for (let at = d; at; at = info.details.find(p => p.id === at.parent)) if (!o.levels?.some(l => l.id === at.id)) (o.levels ||= []).push(level(at, o.format));
                    }
                    else o.levels = d ? below(o, id) : o.levels.filter((l, n) => 'gone' + n !== id);
                    drawAll();
                    files.children[i].querySelector(`[data-detail="${CSS.escape(id)}"]`)?.focus();
                }));
                row.querySelector('[data-act=preview]')?.addEventListener('click', () => preview(o));
                row.querySelector('button[title=Remove]').addEventListener('click', () => {
                    if (testOf === o) testOf = null;
                    outputs.splice(i, 1);
                    drawAll(Math.min(i, outputs.length - 1), 0);
                });
                return row;
            }));
            body.querySelector('.im-task-page').hidden = !outputs.some(o => o.format === 'html');
            body.querySelector('.im-task-set').hidden = !outputs.some(shaped);
            const flat = [...new Set(outputs.filter(o => !holds(o) || !shaped(o) && !o.levels?.length).map(o => formatNames[o.format]))], note = body.querySelector('.im-task-details');
            if (note) {
                note.hidden = !info.details.length || !flat.length;
                note.textContent = `${flat.join(', ')}: the main rows only, without ${info.details.map(d => d.name).join(', ')}.${outputs.some(o => o.format === 'html') ? ' A web page can’t hold them.' : ' Tick them under the file to send them too.'}`;
            }
        }

        // Rows are looked for in one file's data: a whole dashboard has no single set of rows.
        const hasRows = o => o.source === 'explore' || o.source === 'element' && !!elementOf(o)?.hasData;
        // What was asked for is kept apart from what the files allow just now: a task whose element has gone
        // must not turn into "every time" by being opened, or while another element is being chosen.
        let testOf = t?.testIndex != null ? outputs[t.testIndex] : null, wanted = whens[t?.when] ? t.when : 'always';
        function drawTest() {
            const when = get('when'), broken = o => o === testOf && o.source === 'element' && !elementOf(o);
            const hasNew = o => o.source === 'explore' || !!elementOf(o)?.hasKeys;
            const able = w => outputs.filter(o => (onlyNew(w) ? hasNew(o) && (w !== 'changedRows' || explore) : hasRows(o)) || broken(o));
            [...when.options].forEach(o => { o.hidden = o.value === 'changedRows' && !explore && wanted !== 'changedRows'; o.disabled = o.value !== 'always' && !able(o.value).length; });
            // Rows of some kind can still be looked for, when new ones can't.
            const can = able(wanted);
            when.value = can.length ? wanted : 'always';
            when.title = can.length ? '' : 'Make a file from an element with data to choose this: a whole dashboard has no single set of rows';
            const at = can.includes(testOf) ? testOf : can[0];
            get('test').replaceChildren(...can.map(o => new Option(`${sourceName(o)}${can.filter(x => sourceName(x) === sourceName(o)).length > 1 ? ` (${o.fileName || formatNames[o.format]})` : ''}`, outputs.indexOf(o))));
            if (at) get('test').value = outputs.indexOf(at);
            body.querySelector('.im-task-test').hidden = when.value === 'always' || explore || can.length < 2;
            drawNew();
        }

        // Only new rows (M67): what tells one row from another, and what the file holds.
        let keys = t?.keys?.length ? [...t.keys] : null, allRows = !!t?.allRows, columns = null, asked = false;
        function drawNew() {
            const box = body.querySelector('.im-task-new'), w = get('when').value, on = onlyNew(w);
            box.hidden = !on;
            body.querySelector('.im-task-counts').hidden = !on;
            if (!on) return;
            const first = `<p class="im-form-note">The first run finds every row new. A row counts as sent once the steps have worked. ${explore ? 'Only rows inside the layout’s own dates are looked at.' : 'Only rows inside the view’s own dates are looked at.'}</p>`;
            if (!explore) {
                box.innerHTML = `<p class="im-form-note">A row of the grid is new when its columns, leaving out the totals, haven’t been sent together before, or have gone and come back. The files hold everything, as the dashboard shows it, not only the new rows.</p>${first}`;
                return;
            }
            if (!columns) {
                box.innerHTML = '<p class="im-form-note">Reading the view’s columns…</p>';
                if (asked) return;
                asked = true;
                send('GET', `/api/tasks/views/${encodeURIComponent(v.code)}/columns`).then(list => {
                    columns = list;
                    const usual = ['row_id', 'id', ...(info.details.length ? ['document_id'] : [])].find(n => list.some(c => c.name === n));
                    // Untouched so far, so choosing the usual column isn't an unsaved change.
                    if (!keys && usual) keys = [usual];
                    drawNew();
                }).catch(e => { asked = false; box.innerHTML = `<p class="im-dlg-error">${esc(e.message)}</p>`; });
                return;
            }
            const gone = (keys || []).filter(k => !columns.some(c => c.name === k)), own = keys?.length === 1 && ['row_id', 'id', 'document_id'].includes(keys[0]);
            box.innerHTML = `<div class="im-form-label">What tells one row from another</div>
                <div class="im-task-keys">${[...gone.map(name => ({ name, gone: true })), ...columns].map(c => `<label class="im-check"><input type="checkbox" data-key="${esc(c.name)}"${keys?.includes(c.name) ? ' checked' : ''}> <span>${esc(c.name)}${c.gone ? ' (no longer in the view)' : ''}</span></label>`).join('')}</div>
                <p class="im-form-note">${own ? 'Each row has an id of its own, so it’s sent once.' : keys?.length ? 'A row that goes and later comes back counts as new again.' : 'Tick row_id if the view has it. Otherwise tick the columns that together name one row, such as the store and the item.'} Changing these sends every row again.</p>
                ${w === 'changedRows' && !columns.some(c => c.name === 'loaded_local') ? '<p class="im-task-problem">To find changed rows, add loaded_local to the view’s SQL: the time IntuiMetra last wrote the row.</p>' : ''}
                <label class="im-check"><input type="checkbox" name="allRows"${allRows ? ' checked' : ''}> <span>${w === 'changedRows' ? 'Put every row in the file, not only the new and changed ones' : 'Put every row in the file, not only the new ones'}</span></label>${info.details.length ? '<p class="im-form-note">A new row goes with all of its details. To send one again when only a detail has changed, choose new or changed rows: for documents, loaded_local moves when a line or tender changes.</p>' : ''}${first}`;
            box.querySelectorAll('[data-key]').forEach(x => x.addEventListener('change', () => {
                keys = [...box.querySelectorAll('[data-key]:checked')].map(k => k.dataset.key);
                const at = x.dataset.key, scroll = box.querySelector('.im-task-keys').scrollTop;
                drawNew();
                box.querySelector('.im-task-keys').scrollTop = scroll;
                box.querySelector(`[data-key="${CSS.escape(at)}"]`)?.focus({ preventScroll: true });
            }));
            box.querySelector('[name=allRows]').addEventListener('change', e => { allRows = e.target.checked; });
        }
        function drawAll(row, control) {
            drawFiles();
            drawTest();
            drawTakes();
            if (row != null) files.children[row]?.querySelectorAll('select')[control]?.focus();
        }

        drawSteps();
        drawAll();
        get('when').addEventListener('change', () => { wanted = get('when').value; drawTest(); });
        get('test').addEventListener('change', () => { testOf = outputs[get('test').value]; });
        body.querySelector('[data-act=add-step]').addEventListener('click', () => {
            steps.push(newStep(['email', 'ftp', 'folder'].find(k => !steps.some(s => s.kind === k)) || 'folder'));
            drawSteps(steps.length - 1, 0);
        });
        body.querySelector('[data-act=add-file]').addEventListener('click', () => {
            const o = first();
            // Another of the same would need another name: start on an element not sent yet.
            const next = info.elements.find(e => !outputs.some(x => x.ref === e.ref));
            if (next) { Object.assign(o, { source: 'element', ref: next.ref, caption: next.caption }); o.fileName = usual(o); }
            outputs.push(o);
            drawAll(outputs.length - 1, 0);
        });

        const read = () => ({
            id: t?.id ?? null, name: get('name').value, when: get('when').value,
            testIndex: get('when').value === 'always' ? null : Number(get('test').value),
            keys: explore && onlyNew(get('when').value) ? keys || [] : null, allRows: explore && onlyNew(get('when').value) && allRows,
            layoutId: explore && Number(get('layout').value) || null, layoutName: explore && !get('layout').value ? t.layoutName || 'Deleted' : null,
            outputs: outputs.map(({ auto, ...o }) => o),
            steps: steps.map((s, i) => ({ ...s, onFail: i < steps.length - 1 ? s.onFail : 'stop' }))
        });
        const start = JSON.stringify(read());
        await imDialog({
            title: t ? 'Edit task' : 'Add task', body, wide: true,
            buttons: [{ text: 'Cancel', value: null }, { text: 'Save task', value: true, primary: true }],
            validate: async () => { try { await save(read()); return null; } catch (e) { return e.message; } },
            beforeClose: async () => JSON.stringify(read()) === start || !!(await imDialog({
                title: 'Not saved', body: '<p>Discard the changes to this task?</p>',
                buttons: [{ text: 'Keep editing', value: null, primary: true }, { text: 'Discard', value: true, danger: true }]
            }))
        });
    }

    return { open, level };
})();
