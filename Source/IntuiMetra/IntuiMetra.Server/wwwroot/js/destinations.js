// Where automation sends things (M60, M61): the site's named email lists, FTP sites and folders. Used by
// Options and by a task's own form. A task holds only the name; addresses, paths and passwords stay here.
window.intuiMetraDestinations = (function () {
    const api = '/api/tasks/destinations';
    const esc = s => String(s ?? '').replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[c]);
    const kinds = {
        email: { one: 'email list', a: 'an email list', title: 'Email list' },
        ftp: { one: 'FTP site', a: 'an FTP site', title: 'FTP site' },
        folder: { one: 'folder', a: 'a folder', title: 'Folder' }
    };

    async function send(method, url, body) {
        const r = await fetch(url, { method, headers: body ? { 'Content-Type': 'application/json' } : {}, body: body ? JSON.stringify(body) : undefined });
        const text = await r.text();
        let data = null;
        try { data = text ? JSON.parse(text) : null; } catch { /* a page, not JSON */ }
        if (!r.ok) throw new Error(data?.error || `The server answered ${r.status}.`);
        return data;
    }
    const load = () => send('GET', api);

    const forms = {
        email: x => `
            <label>To<textarea name="to" rows="3" placeholder="manager@example.com; stores@example.com">${esc((x?.to || []).join('\n'))}</textarea></label>
            <div class="im-form-row"><label>Cc<textarea name="cc" rows="2">${esc((x?.cc || []).join('\n'))}</textarea></label>
            <label>Bcc<textarea name="bcc" rows="2">${esc((x?.bcc || []).join('\n'))}</textarea></label></div>
            <p class="im-form-note">One address on a line, or separated by semicolons.</p>`,
        ftp: x => `
            <div class="im-form-row"><label>Type<select name="protocol"><option value="sftp">SFTP (secure)</option><option value="ftps">FTPS (secure)</option><option value="ftp">FTP (not encrypted)</option></select></label>
            <label class="im-short">Port<input name="port" type="number" min="1" max="65535" value="${esc(x?.port)}" placeholder="usual"></label></div>
            <label>Server<input name="host" value="${esc(x?.host)}" placeholder="ftp.example.com" autocomplete="off" spellcheck="false"></label>
            <label>Folder on the server<input name="folder" value="${esc(x?.folder)}" placeholder="where sign-in starts" autocomplete="off" spellcheck="false"></label>
            <div class="im-form-row"><label>User name<input name="userName" value="${esc(x?.userName)}" autocomplete="off" spellcheck="false"></label>
            <label>Password<input name="password" type="password" autocomplete="new-password" placeholder="${x?.passwordLost ? 'enter it again' : x?.hasPassword ? 'saved' : ''}"></label></div>
            ${x?.hasPassword ? '<label class="im-check"><input type="checkbox" name="noPassword"> <span>Remove the saved password</span></label>' : ''}
            <p class="im-form-note">${x?.passwordLost ? 'The saved password can’t be read on this server, so enter it again. ' : ''}The password is encrypted, and is never shown or put in a Custom View.</p>`,
        folder: x => `
            <label>Full path<input name="path" value="${esc(x?.path)}" placeholder="\\\\server\\share\\Reports" autocomplete="off" spellcheck="false"></label>
            <p class="im-form-note">As the IntuiMetra Server PC sees it: a network share, or a folder on that PC’s own disk. A mapped drive such as S: won’t work, because the server runs without anyone signed in.</p>`
    };

    // Adds or changes one. Resolves with its name, or null when cancelled.
    async function edit(kind, x) {
        const body = document.createElement('div');
        body.className = 'im-form im-dest';
        const used = x?.usedBy?.length ? `<p class="im-form-note">Used by the tasks of ${esc(x.usedBy.join(', '))}, so its name stays; other changes apply to them all.</p>` : '';
        body.innerHTML = `<label>Name<input name="name" maxlength="60" value="${esc(x?.name)}" autocomplete="off"${used ? ' readonly' : ' autofocus'}></label>${used}${forms[kind](x)}`;
        const get = n => body.querySelector(`[name=${n}]`);
        if (kind === 'ftp') get('protocol').value = x?.protocol || 'sftp';
        let name = null;
        const ok = await imDialog({
            title: x ? kinds[kind].title : `New ${kinds[kind].one}`, body, wide: true,
            buttons: [{ text: 'Cancel', value: null }, { text: 'Save', value: true, primary: true }],
            validate: async () => {
                const v = n => get(n)?.value ?? null;
                const typed = get('port');
                if (typed && !typed.validity.valid) return 'A port is 1 to 65535. Leave it blank for the usual one.';
                name = v('name').trim();
                try {
                    await send('PUT', `${api}/${kind}`, {
                        was: x?.name ?? null, name, to: v('to'), cc: v('cc'), bcc: v('bcc'), protocol: v('protocol'), host: v('host'), port: typed?.value ? Number(typed.value) : null,
                        folder: v('folder'), userName: v('userName'), password: v('password') || (get('noPassword')?.checked ? '' : null), path: v('path')
                    });
                    return null;
                } catch (e) { return e.message; }
            }
        });
        return ok ? name : null;
    }

    async function remove(kind, x) {
        return !!(await imDialog({
            title: `Delete ${kinds[kind].one}`, body: `<p>Delete <strong>${esc(x.name)}</strong>? This can’t be undone.</p>`,
            buttons: [{ text: 'Cancel', value: null, primary: true }, { text: 'Delete', value: true, danger: true }],
            validate: async () => { try { await send('DELETE', `${api}/${kind}?name=${encodeURIComponent(x.name)}`); return null; } catch (e) { return e.message; } }
        }));
    }

    const about = {
        email: x => { const n = x.to.length + x.cc.length + x.bcc.length; return n <= 2 ? [...x.to, ...x.cc, ...x.bcc].join(', ') : `${n} addresses`; },
        ftp: x => `${x.protocol.toUpperCase()} ${x.host}${x.port ? ':' + x.port : ''}${x.folder ? ', ' + x.folder : ''}${x.passwordLost ? ' (enter the password again)' : ''}`,
        folder: x => x.path
    };

    // Options → Automation: the three lists, one under another.
    async function show(box) {
        let all;
        try { all = await load(); }
        catch (e) { box.textContent = e.message; return; }
        box.replaceChildren(...Object.keys(kinds).map(kind => {
            const part = document.createElement('div');
            part.className = 'im-dest-part';
            const heads = { email: 'Email lists', ftp: 'FTP sites', folder: 'Folders' };
            part.innerHTML = `<div class="im-dest-head"><h2>${heads[kind]}</h2><button type="button" class="opt-button" data-new>Add…</button></div>
                <table class="opt-users"><thead><tr><th>Name</th><th>${kind === 'email' ? 'Addresses' : kind === 'ftp' ? 'Server' : 'Path'}</th><th>Used by</th><th></th></tr></thead><tbody></tbody></table>`;
            const rows = part.querySelector('tbody');
            rows.innerHTML = all[kind].map((x, i) => `<tr><td>${esc(x.name)}</td><td>${esc(about[kind](x))}</td><td>${esc(x.usedBy.join(', ')) || '<span class="opt-hint">nothing yet</span>'}</td>
                <td class="im-dest-act"><button type="button" class="opt-button" data-edit="${i}">Edit…</button> <button type="button" class="opt-button" data-del="${i}"${x.usedBy.length ? ' disabled title="In use, so it can’t be deleted"' : ''}>Delete…</button></td></tr>`).join('')
                || '<tr><td colspan="4" class="opt-hint">None yet.</td></tr>';
            part.addEventListener('click', async e => {
                const b = e.target.closest('button');
                if (!b) return;
                const done = 'new' in b.dataset ? await edit(kind) : 'edit' in b.dataset ? await edit(kind, all[kind][b.dataset.edit]) : await remove(kind, all[kind][b.dataset.del]);
                if (done) show(box);
            });
            return part;
        }));
        // Where the files a task has made are kept (M62).
        let a;
        try { a = await send('GET', '/api/tasks/archive'); } catch { return; }   // a server that doesn't run tasks
        const part = document.createElement('div');
        part.className = 'im-dest-part im-dest-archive';
        part.innerHTML = `<div class="im-dest-head"><h2>Archive</h2></div>
            <p class="opt-note">Once a task has run, the files it made are kept here, each run in a folder of its own; those of a run that failed go in a folder called Failed. Anyone who can open the folder can read them.</p>
            <label class="opt-field">Folder<input name="folder" maxlength="260" autocomplete="off" spellcheck="false" value="${esc(a.folder)}" placeholder="${esc(a.usual)}"></label>
            <p class="opt-hint">Left blank, they stay on the server in ${esc(a.usual)}, which only its administrators can open.</p>
            <label class="opt-field">Keep files for (days)<input name="days" type="number" min="1" max="3650" value="${a.keepDays}"></label>
            <button type="button" class="opt-button opt-primary">Save archive</button> <span class="opt-hint" role="status"></span>`;
        const said = part.querySelector('[role=status]');
        part.querySelector('button').addEventListener('click', async () => {
            said.className = 'opt-hint'; said.textContent = '';
            try { await send('PUT', '/api/tasks/archive', { folder: part.querySelector('[name=folder]').value, keepDays: Math.trunc(Number(part.querySelector('[name=days]').value)) || 0 }); said.textContent = 'Saved.'; }
            catch (e) { said.className = 'opt-error'; said.textContent = e.message; }
        });
        box.append(part);
    }

    return { load, edit, show, kinds, send, esc };
})();
// Options shows them when its Automation section opens.
window.addEventListener('options-section', e => {
    if (e.detail === 'automation') window.intuiMetraDestinations.show(document.getElementById('destinations'));
});
