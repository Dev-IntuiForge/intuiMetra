// IntuiMetra Central's additions to the viewer page (M39). Central injects this script; the
// viewer page itself has no Central options, so a browser never shows them. It adds Central's
// options to the page's status bar and passes clicks to Central, which does the work.
(function () {
    window.intuiMetraCentral = true;   // automatic refresh (M36) runs only in Central
    const send = (command, extra) => window.chrome.webview.postMessage(Object.assign({ command }, extra));

    // About: Central applies licences (M44). The form posts the licence ID and activation
    // password to IntuiMetra Server, which passes them to the Licence Server (never stored).
    window.intuiMetraAboutExtras = (actions) => {
        if (!window.intuiMetraSession?.signedIn) return;
        const b = document.createElement('button');
        b.type = 'button';
        b.textContent = 'Apply licence…';
        b.title = 'Apply an IntuiMetra User or Central User licence in the Licence Server';
        b.addEventListener('click', () => showApply(b));
        actions.append(b);
    };

    // The sign-in screen (M45): Users… opens Options at Users (M46). For an
    // administrator (a new installation's admin signs in with no password first).
    window.intuiMetraSigninExtras = (before, s) => {
        if (s.accessLevel !== 'ADMIN') return;
        const b = document.createElement('button');
        b.type = 'button';
        b.className = 'signin-extra';
        b.textContent = 'Users…';
        b.title = 'Users and their passwords, and whether browsers must sign in';
        b.addEventListener('click', () => { document.getElementById('signin').close(); send('users', { code: window.intuiMetra?.current?.() ?? null }); });
        before.before(b);
    };

    function showApply(button) {
        const licences = document.getElementById('aboutLicences');
        if (!licences || document.getElementById('aboutApply')) return;
        button.disabled = true;
        const form = document.createElement('div');
        form.className = 'about-apply';
        form.id = 'aboutApply';
        form.innerHTML = '<label for="applyId">Licence ID</label><input id="applyId" autocomplete="off" inputmode="numeric">'
            + '<label for="applyPw">Activation password</label><input id="applyPw" type="password" autocomplete="off">'
            + '<div class="row"><span class="msg" aria-live="polite"></span><button type="button" data-act="cancel">Cancel</button><button type="button" data-act="apply">Apply</button></div>';
        licences.after(form);
        const msg = form.querySelector('.msg');
        const id = form.querySelector('#applyId'), pw = form.querySelector('#applyPw');
        id.focus();
        const close = () => { form.remove(); button.disabled = false; };
        form.querySelector('[data-act="cancel"]').addEventListener('click', close);
        const apply = async () => {
            msg.className = 'msg'; msg.textContent = 'Applying…';
            try {
                const res = await fetch('/api/manage/licence/apply', { method: 'POST', headers: { 'Content-Type': 'application/json' },
                    body: JSON.stringify({ licenceId: id.value, password: pw.value }) });
                const r = await res.json();
                pw.value = '';
                if (!res.ok) { msg.className = 'msg err'; msg.textContent = r.error || res.statusText; return; }
                msg.className = 'msg ok'; msg.textContent = r.message;
                window.intuiMetraLicence?.beat();
                setTimeout(() => { close(); document.getElementById('about').close(); document.getElementById('aboutButton').click(); }, 1500);
            } catch (e) { msg.className = 'msg err'; msg.textContent = e.message; }
        };
        form.querySelector('[data-act="apply"]').addEventListener('click', apply);
        pw.addEventListener('keydown', e => { if (e.key === 'Enter') { e.preventDefault(); apply(); } });
    }

    function addOptions() {
        const right = document.getElementById('sbRight');
        if (!right || right.querySelector('.sb-central')) return;
        const icon = path => `<svg viewBox="0 0 24 24" width="13" height="13" aria-hidden="true"><path d="${path}" fill="currentColor"/></svg>`;
        const items = [
            ['design', 'Design', 'Design the view shown, or start a new one (IntuiMetra Central)', 'M3 17.3V21h3.7l11-11-3.7-3.7-11 11ZM20.7 7a1 1 0 0 0 0-1.4l-2.3-2.3a1 1 0 0 0-1.4 0l-1.8 1.8 3.7 3.7L20.7 7Z'],
            ['explore', 'Data Sets', 'Your data in a grid or pivot, with saved layouts, for files and for dashboards', 'M15.5 14h-.8l-.3-.3A6.5 6.5 0 1 0 14 15.5l.3.3v.8l5 5 1.5-1.5-5-5Zm-6 0a4.5 4.5 0 1 1 0-9 4.5 4.5 0 0 1 0 9Z'],
            ['manage', 'Manage views', 'New, delete and review Custom Views', 'M4 5h16v2H4V5Zm0 6h16v2H4v-2Zm0 6h16v2H4v-2Z'],
            ['packages', 'Packages', 'Install a Custom View package, or export your own', 'M21 7.5 12 2 3 7.5v9L12 22l9-5.5v-9ZM12 4.3l6.4 3.9L12 12 5.6 8.2 12 4.3ZM5 9.9l6 3.6v6.1l-6-3.7v-6Zm8 9.7v-6.1l6-3.6v6l-6 3.7Z'],
            ['translations', 'Translations', 'Column captions, and the site’s other words', 'M12.9 15.1 10.4 12.6l0-.1A17.5 17.5 0 0 0 14.1 6H17V4h-7V2H8v2H1v2h11.2A15.6 15.6 0 0 1 9 11.4 15.5 15.5 0 0 1 6.7 8h-2a17.6 17.6 0 0 0 3 4.6L2.6 17.6 4 19l5-5 3.1 3.1.8-2ZM18.5 10h-2L12 22h2l1.1-3h4.8l1.1 3h2l-4.5-12Zm-2.6 7 1.6-4.3 1.6 4.3h-3.2Z'],
            ['options', 'Options', 'Themes, custom CSS and the loading image', 'M19.4 13a7.5 7.5 0 0 0 0-2l2.1-1.6-2-3.5-2.5 1a7.3 7.3 0 0 0-1.7-1L15 3h-4l-.3 2.9a7.3 7.3 0 0 0-1.7 1l-2.5-1-2 3.5L6.6 11a7.5 7.5 0 0 0 0 2l-2.1 1.6 2 3.5 2.5-1a7.3 7.3 0 0 0 1.7 1L11 21h4l.3-2.9a7.3 7.3 0 0 0 1.7-1l2.5 1 2-3.5-2.1-1.6ZM13 15.5a3.5 3.5 0 1 1 0-7 3.5 3.5 0 0 1 0 7Z'],
        ];
        const group = document.createElement('span');
        group.className = 'sb-central';
        group.style.display = 'inline-flex';
        group.style.alignItems = 'center';
        group.style.gap = '2px';
        for (const [command, text, title, path] of items) {
            const b = document.createElement('button');
            b.type = 'button';
            b.className = 'sb-cmd';
            b.title = title;
            b.innerHTML = icon(path) + '<span></span>';
            b.querySelector('span').textContent = text;
            // The view shown, or the one chosen but not run yet.
            // Explore opens empty: the viewer shows dashboards only (Explore views are opened in Explore, M48).
            b.addEventListener('click', () => send(command, { code: command === 'explore' ? null : window.intuiMetra?.current?.() ?? (document.getElementById('view')?.value || null) }));
            group.append(b);
        }
        const sep = document.createElement('span');
        sep.className = 'sb-sep';
        group.append(sep);
        right.prepend(group);
        addScopeSwitch(group);
    }

    // The administrator's override (M50): compliance first, so an administrator sees their own data
    // scope until they switch All data on. It's off at every sign-in, stays visible while on, and the
    // server logs each switch. Only Central offers it; a browser never can.
    async function addScopeSwitch(group) {
        let s;
        try { s = await (await fetch('/api/session/scope')).json(); } catch { return; }
        if (!s.canOverride || group.querySelector('.sb-scope')) return;
        const b = document.createElement('button');
        b.type = 'button';
        b.className = 'sb-cmd sb-scope';
        const draw = on => {
            b.setAttribute('aria-pressed', on ? 'true' : 'false');
            b.innerHTML = '<svg viewBox="0 0 24 24" width="13" height="13" aria-hidden="true"><path fill="currentColor" d="'
                + (on ? 'M12 2 4 5v6c0 5 3.4 9.7 8 11 4.6-1.3 8-6 8-11V5l-8-3Zm-1 14-4-4 1.4-1.4 2.6 2.6 5.6-5.6L18 9l-7 7Z'
                      : 'M12 2 4 5v6c0 5 3.4 9.7 8 11 4.6-1.3 8-6 8-11V5l-8-3Zm0 2.2 6 2.2V11c0 4-2.6 7.7-6 8.9C8.6 18.7 6 15 6 11V6.4l6-2.2Z')
                + '"/></svg><span></span>';
            b.querySelector('span').textContent = on ? 'All data' : 'My data';
            b.title = on ? 'Showing every location\'s data (administrator override). Click to go back to your own data scope.'
                : s.restricted ? s.siteCount === 1 ? 'Showing your data scope (1 location). Click to see all data.' : `Showing your data scope (${s.siteCount} locations). Click to see all data.`
                : 'Your data scope covers every location. Click to switch the override on anyway.';
            b.style.background = on ? '#b26a00' : '';
            b.style.color = on ? '#fff' : '';
            b.style.borderRadius = '4px';
        };
        draw(s.allData);
        b.addEventListener('click', async () => {
            const on = b.getAttribute('aria-pressed') !== 'true';
            const r = await fetch('/api/session/scope', { method: 'PUT', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ allData: on }) });
            if (!r.ok) { alert((await r.json().catch(() => ({}))).error || r.statusText); return; }
            draw(on);
            location.reload();   // the view's data again, with the new scope
        });
        group.insertBefore(b, group.querySelector('.sb-sep'));
    }
    // Central's options appear once a user is signed in (M45), or before anyone has a password,
    // so Options can set the first ones. The page tells us who is signed in (signin.js).
    window.addEventListener('intuimetra-session', e => {
        if (e.detail.signedIn) addOptions();
    });
})();
