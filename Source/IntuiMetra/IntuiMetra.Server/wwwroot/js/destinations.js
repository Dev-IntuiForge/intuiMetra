// Where automation sends things (M60, M61): the site's named email lists, FTP sites and folders. Used by
// Options and by a task's own form. A task holds only the name; addresses, paths and passwords stay here.
window.intuiMetraDestinations = (function () {
    const api = '/api/tasks/destinations';
    const esc = s => String(s ?? '').replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[c]);
    const kinds = {
        email: { title: 'Email list', newTitle: 'New email list', deleteTitle: 'Delete email list', choose: 'Choose an email list…', add: 'New email list…' },
        ftp: { title: 'FTP site', newTitle: 'New FTP site', deleteTitle: 'Delete FTP site', choose: 'Choose an FTP site…', add: 'New FTP site…' },
        folder: { title: 'Folder', newTitle: 'New folder', deleteTitle: 'Delete folder', choose: 'Choose a folder…', add: 'New folder…' }
    };

    async function send(method, url, body) {
        const r = await fetch(url, { method, headers: body ? { 'Content-Type': 'application/json' } : {}, body: body ? JSON.stringify(body) : undefined });
        const text = await r.text();
        let data = null;
        try { data = text ? JSON.parse(text) : null; } catch { /* a page, not JSON */ }
        if (!r.ok) throw Object.assign(new Error(data?.error || `The server answered ${r.status}.`), { identity: data?.identity });
        return data;
    }
    const load = () => send('GET', api);

    const forms = {
        email: x => `
            <label>${imTIn('email', 'To')}<textarea name="to" rows="3" placeholder="manager@example.com; stores@example.com">${esc((x?.to || []).join('\n'))}</textarea></label>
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
            <label class="im-check"><input type="checkbox" name="renameAfter"${x?.renameAfter === false ? '' : ' checked'}> <span>Upload under a temporary name first, then rename, so nothing picks up half a file</span></label>
            <div class="im-dest-check"><button type="button" class="opt-button" data-check>Check connection</button> <span role="status"></span></div>
            <p class="im-form-note">${x?.passwordLost ? 'The saved password can’t be read on this server, so enter it again. ' : ''}The password is encrypted, and is never shown or put in a Custom View.</p>`,
        folder: x => `
            <label>Full path<input name="path" value="${esc(x?.path)}" placeholder="\\\\server\\share\\Reports" autocomplete="off" spellcheck="false"></label>
            <p class="im-form-note">As the IntuiMetra Server PC sees it: a network share, or a folder on that PC’s own disk. A mapped drive such as S: won’t work, because the server runs without anyone signed in.</p>`
    };

    // A server that has to be recognised before anything is sent to it. Resolves with its key when approved.
    async function approve(identity, host) {
        const key = identity.kind === 'key';
        const yes = await imDialog({
            title: identity.changed ? 'This server has changed' : 'Is this the right server?', wide: true,
            body: `<div class="im-form"><p>${identity.changed ? `<strong>${esc(host)}</strong> no longer shows the ${identity.kind} you approved before. Its owner may have replaced it, or this may be another server in its place.`
                : key ? `<strong>${esc(host)}</strong> hasn’t been used before. SFTP servers have no certificate, so IntuiMetra can’t tell by itself that it’s the right one.`
                : `<strong>${esc(host)}</strong>: ${esc(identity.detail)}`}</p>
                <p>Its fingerprint is</p><p><code class="im-print">${esc(identity.fingerprint)}</code></p>
                <p>Check it with whoever runs the server. Once approved, IntuiMetra sends nothing, not even the password, to a server that shows a different one.</p></div>`,
            buttons: [{ text: 'Cancel', value: null, primary: true }, { text: 'Approve', value: true }]
        });
        return yes ? identity.fingerprint : null;
    }

    // Tries something, asking about a server that isn't known yet and then trying again with its key.
    async function attempt(status, busy, done, host, approved, go) {
        const say = (text, bad) => { status.className = bad ? 'opt-error' : 'opt-hint'; status.textContent = text; };
        say(busy);
        try { await go(); say(done); }
        catch (e) {
            if (!e.identity) { say(e.message, true); return; }
            const key = await approve(e.identity, host);
            if (!key) { say('Not approved, so nothing was sent.', true); return; }
            approved(key);
            say(busy);
            try { await go(); say(done + ' Save to keep the approval.'); } catch (again) { say(again.message, true); }
        }
    }

    // Adds or changes one. Resolves with its name, or null when cancelled.
    async function edit(kind, x) {
        const body = document.createElement('div');
        body.className = 'im-form im-dest';
        const used = x?.usedBy?.length ? `<p class="im-form-note">Used by the tasks of ${esc(x.usedBy.join(', '))}, so its name stays; other changes apply to them all.</p>` : '';
        body.innerHTML = `<label>Name<input name="name" maxlength="60" value="${esc(x?.name)}" autocomplete="off"${used ? ' readonly' : ' autofocus'}></label>${used}${forms[kind](x)}`;
        const get = n => body.querySelector(`[name=${n}]`);
        const v = n => get(n)?.value ?? null;
        let trusted = null;   // a key approved in this form
        const request = () => ({
            was: x?.name ?? null, name: v('name').trim(), to: v('to'), cc: v('cc'), bcc: v('bcc'), protocol: v('protocol'), host: v('host'), port: get('port')?.value ? Number(get('port').value) : null,
            folder: v('folder'), userName: v('userName'), password: v('password') || (get('noPassword')?.checked ? '' : null), path: v('path'), trustedKey: trusted, renameAfter: get('renameAfter')?.checked ?? null
        });
        if (kind === 'ftp') {
            get('protocol').value = x?.protocol || 'sftp';
            const check = body.querySelector('[data-check]'), status = body.querySelector('.im-dest-check [role=status]');
            for (const n of ['protocol', 'host', 'port']) get(n).addEventListener('input', () => { trusted = null; status.textContent = ''; });
            check.addEventListener('click', async () => {
                check.disabled = true;
                await attempt(status, 'Connecting…', v('folder') ? 'Signed in and found the folder. Nothing was written.' : 'Signed in. Nothing was written.', v('host'), key => { trusted = key; }, () => send('POST', `${api}/ftp/check`, request()));
                check.disabled = false;
            });
        }
        let name = null;
        const ok = await imDialog({
            title: x ? kinds[kind].title : kinds[kind].newTitle, body, wide: true,
            buttons: [{ text: 'Cancel', value: null }, { text: 'Save', value: true, primary: true }],
            validate: async () => {
                const typed = get('port');
                if (typed && !typed.validity.valid) return 'A port is 1 to 65535. Leave it blank for the usual one.';
                name = v('name').trim();
                try {
                    await send('PUT', `${api}/${kind}`, request());
                    return null;
                } catch (e) { return e.message; }
            }
        });
        return ok ? name : null;
    }

    async function remove(kind, x) {
        return !!(await imDialog({
            title: kinds[kind].deleteTitle, body: `<p>Delete <strong>${esc(x.name)}</strong>? This can’t be undone.</p>`,
            buttons: [{ text: 'Cancel', value: null, primary: true }, { text: 'Delete', value: true, danger: true }],
            validate: async () => { try { await send('DELETE', `${api}/${kind}?name=${encodeURIComponent(x.name)}`); return null; } catch (e) { return e.message; } }
        }));
    }

    const about = {
        email: x => { const n = x.to.length + x.cc.length + x.bcc.length; return n <= 2 ? [...x.to, ...x.cc, ...x.bcc].join(', ') : `${n} addresses`; },
        ftp: x => `${x.protocol.toUpperCase()} ${x.host}${x.port ? ':' + x.port : ''}${x.folder ? ', ' + x.folder : ''}${x.passwordLost ? ' (enter the password again)' : x.protocol === 'sftp' && x.trustedKey === null ? ' (not approved yet: edit it and press Check connection)' : ''}`,
        folder: x => x.path
    };

    // ---- the mail server: one for the site, set by an administrator (M63) ----
    const mailApi = '/api/tasks/mail', usualPort = { tls: 465, starttls: 587, none: 25 };

    async function editMail(m) {
        const body = document.createElement('div');
        body.className = 'im-form im-dest';
        body.innerHTML = `
            <label>Sign in<select name="signIn" autofocus><option value="password">With a user name and password</option><option value="microsoft">Microsoft 365, as an app</option><option value="none">Not needed (a mail relay on this network)</option></select></label>
            <div class="im-form-row"><label>Mail server<input name="host" value="${esc(m?.host)}" placeholder="smtp.example.com" autocomplete="off" spellcheck="false"></label>
            <label class="im-short">Port<input name="port" type="number" min="1" max="65535" value="${esc(m?.port)}"></label></div>
            <label>Connection<select name="security"><option value="starttls">Encrypted (STARTTLS)</option><option value="tls">Encrypted from the start (TLS)</option><option value="none">Not encrypted</option></select></label>
            <div data-for="microsoft"><div class="im-form-row"><label>Directory (tenant) ID<input name="tenant" value="${esc(m?.tenant)}" autocomplete="off" spellcheck="false"></label>
            <label>Application (client) ID<input name="clientId" value="${esc(m?.clientId)}" autocomplete="off" spellcheck="false"></label></div></div>
            <div class="im-form-row" data-for="password microsoft"><label><span data-user></span><input name="userName" value="${esc(m?.userName)}" autocomplete="off" spellcheck="false"></label>
            <label><span data-secret></span><input name="secret" type="password" autocomplete="new-password" placeholder="${m?.hasSecret ? 'saved' : ''}"></label></div>
            <details data-for="microsoft"><summary>Setting this up in Microsoft 365</summary><ol>
                <li>In Microsoft Entra, register an app for IntuiMetra and add a client secret. Note when the secret ends: emails stop until a new one is entered here.</li>
                <li>Give the app the <em>Office 365 Exchange Online</em> application permission <code>SMTP.SendAsApp</code>, and grant admin consent.</li>
                <li>In Exchange Online PowerShell, add the app with <code>New-ServicePrincipal</code>, then give it the one mailbox it sends as with <code>Add-MailboxPermission</code>.</li>
                <li>Turn on <em>Authenticated SMTP</em> for that mailbox.</li></ol></details>
            <div class="im-form-row"><label>Emails come from<input name="fromAddress" value="${esc(m?.fromAddress)}" placeholder="reports@example.com" autocomplete="off" spellcheck="false"></label>
            <label>Sender’s name<input name="fromName" maxlength="100" value="${esc(m ? m.fromName : 'IntuiMetra')}" autocomplete="off"></label></div>
            <div class="im-form-row im-dest-test"><label>Send a test to<input name="testTo" placeholder="you@example.com" autocomplete="off" spellcheck="false"></label><button type="button" class="opt-button" data-test>Send test</button></div>
            <p class="opt-hint" role="status"></p>
            <p class="im-form-note">The password or secret is encrypted, and is never shown.</p>`;
        const get = n => body.querySelector(`[name=${n}]`), status = body.querySelector('[role=status]');
        get('signIn').value = m?.signIn || 'password'; get('security').value = m?.security || 'starttls';
        let trusted = null;
        const drawn = () => {
            const how = get('signIn').value;
            body.querySelectorAll('[data-for]').forEach(e => { e.hidden = !e.dataset.for.split(' ').includes(how); });
            body.querySelector('[data-user]').textContent = how === 'microsoft' ? 'Mailbox it sends as' : 'User name';
            body.querySelector('[data-secret]').textContent = how === 'microsoft' ? 'Client secret' : 'Password';
            get('port').placeholder = usualPort[get('security').value];
        };
        get('signIn').addEventListener('change', () => {
            if (get('signIn').value === 'microsoft' && !get('host').value) { get('host').value = 'smtp.office365.com'; get('security').value = 'starttls'; }
            drawn();
        });
        for (const n of ['host', 'port', 'security']) get(n).addEventListener('input', () => { trusted = null; drawn(); });
        drawn();
        const request = () => {
            const r = { port: get('port').value ? Number(get('port').value) : null, trustedKey: trusted, secret: get('secret').value || null };
            for (const n of ['host', 'security', 'signIn', 'userName', 'tenant', 'clientId', 'fromAddress', 'fromName', 'testTo']) r[n] = get(n).value;
            return r;
        };
        const test = body.querySelector('[data-test]');
        test.addEventListener('click', async () => {
            test.disabled = true;
            await attempt(status, 'Sending…', `Sent to ${get('testTo').value}: check that it arrives.`, get('host').value, key => { trusted = key; }, () => send('POST', mailApi + '/test', request()));
            test.disabled = false;
        });
        return imDialog({
            title: 'Mail server', body, wide: true, buttons: [{ text: 'Cancel', value: null }, { text: 'Save', value: true, primary: true }],
            validate: async () => {
                if (!get('port').validity.valid) return 'A port is 1 to 65535. Leave it blank for the usual one.';
                try { await send('PUT', mailApi, request()); return null; } catch (e) { return e.message; }
            }
        });
    }

    function mailPart(m, box) {
        const part = document.createElement('div'), s = m.server;
        part.className = 'im-dest-part';
        part.innerHTML = `<div class="im-dest-head"><h2>Mail server</h2>${m.mayChange ? `<span>${m.set ? '<button type="button" class="opt-button" data-remove>Remove</button> ' : ''}<button type="button" class="opt-button" data-set>${m.set ? 'Change…' : 'Set up…'}</button></span>` : ''}</div>
            <p class="opt-note">${m.set ? (!s ? `Emails are sent from <strong>${esc(m.fromAddress)}</strong>.` : s.signIn === 'microsoft' ? `Emails are sent from <strong>${esc(m.fromAddress)}</strong> through ${esc(s.host)}, signed in to Microsoft 365.` : `Emails are sent from <strong>${esc(m.fromAddress)}</strong> through ${esc(s.host)}.`) : `There isn’t one yet, so email steps can’t run.${m.mayChange ? '' : ' An administrator sets it up here.'}`}
            ${m.secretLost ? ' <span class="opt-error">Its password can’t be read on this server: enter it again.</span>' : ''}</p>`;
        part.querySelector('[data-set]')?.addEventListener('click', async () => { if (await editMail(s)) show(box); });
        part.querySelector('[data-remove]')?.addEventListener('click', async () => {
            if (await imDialog({
                title: 'Remove the mail server', body: '<p>Remove the mail server and its password? Tasks that send email can’t run until one is set up again.</p>',
                buttons: [{ text: 'Cancel', value: null, primary: true }, { text: 'Remove', value: true, danger: true }],
                validate: async () => { try { await send('DELETE', mailApi); return null; } catch (e) { return e.message; } }
            })) show(box);
        });
        return part;
    }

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
        try { box.prepend(mailPart(await send('GET', mailApi), box)); } catch { /* a server that doesn't send email */ }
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
