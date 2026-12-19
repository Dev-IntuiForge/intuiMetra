// Options (M39): appearance settings (M38) as sections, with a live preview of the draft.
// Theme changes reload the preview with ?theme=; CSS edits are put into the preview's page as
// you type (same site, so the page can reach into the frame). Save writes everything at once.
(function () {
    const $ = id => document.getElementById(id);
    const code = window.intuiMetraPreviewCode;
    const preview = $('preview'), status = $('status');
    let loaded = null, section = 'viewer', newSpinner = null, resetSpinner = false, spinnerInfo = null;
    const editors = {};

    function say(text, error) { status.textContent = text; status.classList.toggle('error', !!error); }

    function makeEditor(id) {
        const ed = ace.edit(id, {
            mode: 'ace/mode/css', tabSize: 2, useSoftTabs: true, showPrintMargin: false, fontSize: '13px',
            theme: document.documentElement.dataset.imTone === 'dark' ? 'ace/theme/tomorrow_night' : 'ace/theme/chrome',
            placeholder: '/* No custom CSS: the standard look. */',
        });
        ace.config.set('basePath', '/lib/ace');
        let timer = null;
        ed.session.on('change', () => { clearTimeout(timer); timer = setTimeout(injectCss, 250); });
        return ed;
    }

    function fillThemes(select, themes, value) {
        const groups = [['Generic', themes.filter(t => !t.id.startsWith('material'))], ['Material', themes.filter(t => t.id.startsWith('material'))]];
        select.replaceChildren(...groups.filter(g => g[1].length).map(([label, list]) => {
            const og = document.createElement('optgroup');
            og.label = label;
            og.append(...list.map(t => new Option(t.label.replace(/^Material /, ''), t.id)));
            return og;
        }));
        select.value = value;
    }

    function showSection(name) {
        section = name;
        document.querySelectorAll('.opt-nav button').forEach(b => {
            if (b.dataset.section === name) b.setAttribute('aria-current', 'page'); else b.removeAttribute('aria-current');
        });
        document.querySelectorAll('.opt-main section').forEach(s => s.hidden = s.dataset.section !== name);
        editors[name]?.resize();
        showPreview();
    }

    // The preview: the viewer, or the designer, in the draft theme; the loading image on its own.
    function showPreview() {
        if (section === 'signin') {
            preview.removeAttribute('srcdoc');
            preview.src = '/';
            $('previewTitle').textContent = 'Preview: viewer';
            return;
        }
        if (section === 'spinner') {
            $('previewTitle').textContent = 'Preview: loading image';
            preview.srcdoc = `<body style="margin:0;height:100vh;display:grid;place-content:center;justify-items:center;gap:8px;font:600 12px Segoe UI,sans-serif;color:#4d5b6a">
                <img src="${$('spinnerImage').src}" style="width:56px;height:56px;object-fit:contain">Loading…</body>`;
            return;
        }
        preview.removeAttribute('srcdoc');
        const theme = encodeURIComponent($(section + 'Theme').value);
        if (!code) { preview.src = `/?theme=${theme}`; $('previewTitle').textContent = 'Preview: viewer'; return; }
        preview.src = section === 'designer' ? `/design/${encodeURIComponent(code)}?theme=${theme}` : `/view/${encodeURIComponent(code)}?theme=${theme}`;
        $('previewTitle').textContent = `Preview: ${section === 'designer' ? 'designer' : 'viewer'}`;
    }

    function injectCss() {
        if (section === 'spinner' || section === 'signin') return;
        const doc = preview.contentDocument;
        if (!doc || !doc.head) return;
        doc.getElementById('im-site-css')?.remove();
        let s = doc.getElementById('im-draft-css');
        if (!s) { s = doc.createElement('style'); s.id = 'im-draft-css'; doc.head.appendChild(s); }
        s.textContent = editors[section].getValue();
    }
    preview.addEventListener('load', injectCss);

    function showSpinner(src, text) {
        $('spinnerImage').src = src;
        $('spinnerText').textContent = text;
        if (section === 'spinner') showPreview();
    }

    async function load() {
        say('Loading…');
        const [a, s] = await Promise.all([fetch('/api/manage/appearance').then(r => r.json()), fetch('/api/manage/appearance/spinner').then(r => r.json())]);
        loaded = a; spinnerInfo = s;
        fillThemes($('viewerTheme'), a.themes, a.viewerTheme);
        fillThemes($('designerTheme'), a.themes, a.designerTheme);
        editors.viewer = makeEditor('viewerCss');
        editors.designer = makeEditor('designerCss');
        editors.viewer.setValue(a.viewerCss, -1);
        editors.designer.setValue(a.designerCss, -1);
        showSpinner(s.url, s.custom ? "The site's own loading image." : 'Blank: the spinning IntuiMetra mark is used.');
        say('');
        const want = new URLSearchParams(location.search).get('section');
        if (want && document.querySelector(`.opt-nav button[data-section="${want}"]`)) showSection(want);
        else showPreview();
    }

    document.querySelectorAll('.opt-nav button').forEach(b => b.addEventListener('click', () => showSection(b.dataset.section)));
    for (const name of ['viewer', 'designer']) $(name + 'Theme').addEventListener('change', showPreview);
    document.querySelectorAll('[data-reset]').forEach(b => b.addEventListener('click', () => {
        const name = b.dataset.reset;
        $(name + 'Theme').value = loaded.standardTheme;
        editors[name].setValue('', -1);
        showPreview();
    }));
    $('spinnerFile').addEventListener('change', e => {
        const file = e.target.files[0];
        if (!file) return;
        if (file.size > 1024 * 1024) { say('The image is limited to 1 MB.', true); return; }
        newSpinner = file; resetSpinner = false;
        showSpinner(URL.createObjectURL(file), `${file.name}: saved when you press Save.`);
    });
    $('spinnerStandard').addEventListener('click', () => {
        newSpinner = null; resetSpinner = true;
        showSpinner('/img/intuimetra-spinner.gif', 'Blank: the spinning IntuiMetra mark is used. Saved when you press Save.');
    });

    async function check(r) { if (!r.ok) throw new Error((await r.text()).replace(/^"|"$/g, '') || r.statusText); }
    $('save').addEventListener('click', async () => {
        try {
            say('Saving…');
            await check(await fetch('/api/manage/appearance', {
                method: 'PUT', headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({
                    viewerTheme: $('viewerTheme').value, designerTheme: $('designerTheme').value,
                    viewerCss: editors.viewer.getValue(), designerCss: editors.designer.getValue(),
                }),
            }));
            if (newSpinner) await check(await fetch('/api/manage/appearance/spinner', { method: 'PUT', body: newSpinner }));
            else if (resetSpinner) await check(await fetch('/api/manage/appearance/spinner', { method: 'DELETE' }));
            newSpinner = null; resetSpinner = false;
            if (signin && $('requireSignIn').checked !== signin.required) {
                await check(await fetch('/api/manage/signin', { method: 'PUT', headers: { 'Content-Type': 'application/json' },
                    body: JSON.stringify({ required: $('requireSignIn').checked }) }));
                signin.required = $('requireSignIn').checked;
            }
            say('Saved: pages opened from now on use these settings.');
        } catch (e) {
            say('Not saved: ' + e.message, true);
        }
    });
    // In IntuiMetra Central, Close closes the window; in a browser it goes back.
    $('close').addEventListener('click', () => window.chrome?.webview ? window.chrome.webview.postMessage({ command: 'close' }) : history.back());

    // Sign-in (M45): whether browsers must sign in, and the users' passwords.
    let signin = null;
    async function loadSignin() {
        const r = await fetch('/api/manage/signin');
        if (r.status === 403) {   // not an administrator: the section explains, nothing to change
            $('requireSignIn').disabled = true;
            $('userRows').innerHTML = '<tr><td colspan="5"></td></tr>';
            $('userRows').querySelector('td').textContent = (await r.json()).error;
            signin = null;
            return;
        }
        if (!r.ok) throw new Error(r.statusText);
        signin = await r.json();
        $('requireSignIn').checked = signin.required;
        $('userRows').replaceChildren(...signin.users.map(u => {
            const tr = document.createElement('tr');
            tr.innerHTML = '<td></td><td></td><td></td><td></td><td><button type="button" class="opt-link"></button> <button type="button" class="opt-link">Rename…</button></td>';
            const td = tr.querySelectorAll('td');
            td[0].textContent = u.login; td[1].textContent = u.displayName;
            td[2].textContent = u.accessLevel.charAt(0) + u.accessLevel.slice(1).toLowerCase() + (u.active ? '' : ' (inactive)');
            td[3].textContent = u.hasPassword ? 'Set' : 'None';
            const [b, ren] = td[4].querySelectorAll('button');
            b.textContent = u.hasPassword ? 'Change password…' : 'Set password…';
            b.addEventListener('click', () => setPassword(u, td[4]));
            ren.addEventListener('click', () => rename(u, td[0]));
            return tr;
        }));
    }
    // A user's login name (e.g. a new installation's admin), and their owner name with it.
    function rename(u, cell) {
        cell.innerHTML = '<input autocomplete="off" spellcheck="false"> <button type="button" class="opt-link">Rename</button> <button type="button" class="opt-link">Cancel</button>';
        const [input, ok, cancel] = cell.querySelectorAll('input, button');
        input.value = u.login; input.select();
        cancel.addEventListener('click', () => loadSignin());
        const go = async () => {
            const r = await fetch(`/api/manage/users/${encodeURIComponent(u.login)}/login`, { method: 'PUT', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ login: input.value }) });
            if (!r.ok) { say((await r.json().catch(() => ({}))).error || r.statusText, true); return; }
            say(`${u.login} is now ${input.value.trim()}. They sign in with the new name.`);
            loadSignin();
        };
        ok.addEventListener('click', go);
        input.addEventListener('keydown', e => { if (e.key === 'Enter') go(); });
    }
    function setPassword(u, cell) {
        cell.innerHTML = '<input type="password" autocomplete="new-password" placeholder="New password"> <button type="button" class="opt-link">Set</button> <button type="button" class="opt-link">Cancel</button>';
        const [input, set, cancel] = cell.querySelectorAll('input, button');
        input.focus();
        cancel.addEventListener('click', () => loadSignin());
        const go = async () => {
            const r = await fetch(`/api/manage/users/${encodeURIComponent(u.login)}/password`, { method: 'PUT', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ password: input.value }) });
            input.value = '';
            if (!r.ok) { say((await r.json().catch(() => ({}))).error || r.statusText, true); return; }
            say(`Password set for ${u.login}.`);
            loadSignin();
        };
        set.addEventListener('click', go);
        input.addEventListener('keydown', e => { if (e.key === 'Enter') go(); });
    }

    load().catch(e => say('Could not load the options: ' + e.message, true));
    loadSignin().catch(e => say('Could not load the sign-in options: ' + e.message, true));
})();
