// Sign-in (M45). The Sign in button at the far left of the status bar opens the sign-in screen; signed in, it
// shows who you are and offers Sign out. Without signing in a browser is the public PC session
// (named after the PC, published views only). Where sign-in is needed (IntuiMetra Central always,
// a browser when Options require it) the screen shows at once and can't be dismissed.
(function () {
    const $ = id => document.getElementById(id);
    const dlg = $('signin'), form = $('signinForm'), button = $('signinButton');
    if (!dlg || !button) return;
    let session = null;

    function showName() {
        const s = session;
        $('sbUserName').textContent = s.signedIn ? s.noPassword ? imT`${s.name} (no password yet)` : s.name
            : s.mustSignIn ? imT('Not signed in') : imT`${s.pc} (public)`;
        $('sbUser').title = s.signedIn ? imT`Signed in as ${s.login} (${{ ADMIN: imT('Administrator'), DESIGNER: imT('Designer'), VIEWER: imTIn('access', 'Viewer') }[s.accessLevel].toLowerCase()})`
            : s.mustSignIn ? imT('Sign in to use IntuiMetra') : imT`Not signed in: the public session for ${s.pc}, published views only`;
        button.title = s.signedIn ? imT`Signed in as ${s.name}: sign out` : imT('Sign in');
        $('signinLabel').textContent = s.signedIn ? imT('Sign out') : imT('Sign in');
        button.classList.toggle('signed-in', s.signedIn);
    }

    function open() {
        const s = session, signedIn = s.signedIn;
        $('signinBody').hidden = signedIn;
        $('signinSubmit').hidden = signedIn;
        $('signinOut').hidden = !signedIn;
        $('signinCancel').hidden = !signedIn && s.mustSignIn;
        $('signinCancel').textContent = signedIn ? imT('Close') : imT('Cancel');
        $('signinWho').textContent = signedIn ? imT`Signed in as ${s.name} (${s.login})` : '';
        // A new installation ships with an admin user and no password (M45): sign in as admin with the
        // password left blank, then set passwords (and admin's own name) in Users….
        $('signinNote').textContent = s.central && s.firstSetup && !signedIn
            ? imT('New installation: sign in as admin and leave the password blank. Then set the passwords in Users….')
            : signedIn && s.noPassword
            ? imT('You have no password yet: set one in Users… (IntuiMetra Central).')
            : s.central
            ? imT('IntuiMetra Central: sign in as a designer or administrator.')
            : s.mustSignIn ? imT('Sign in to see your Custom Views.')
            : imT`Without signing in you're the public session for ${s.pc}, with published views only.`;
        $('signinError').textContent = '';
        // Your own language (M77). Central has none yet: it's in English.
        $('signinMine').hidden = !signedIn || s.central || s.languages.length < 2;
        $('signinLanguage').replaceChildren(new Option(imT('The site’s'), ''), ...s.languages.map(l => new Option(l.name, l.code)));
        $('signinLanguage').value = s.language ?? '';
        $('signinLanguageError').textContent = '';
        // IntuiMetra Central adds Users… here (administrators).
        dlg.querySelectorAll('.signin-extra').forEach(e => e.remove());
        window.intuiMetraSigninExtras?.($('signinOut'), s);
        if (!dlg.open) dlg.showModal();
        if (!signedIn) $('signinLogin').focus();
    }

    // Where sign-in is needed, Escape doesn't close the screen.
    // (Chrome can still close it on Escape before the page has been clicked, so it reopens.)
    const required = () => session && !session.signedIn && session.mustSignIn;
    dlg.addEventListener('cancel', e => { if (required()) e.preventDefault(); });
    dlg.addEventListener('close', () => { if (required()) setTimeout(open, 0); });
    $('signinCancel').addEventListener('click', () => dlg.close());
    $('signinOut').addEventListener('click', async () => {
        await fetch('/api/session/signout', { method: 'POST' });
        // In IntuiMetra Central the session's other windows (designers, Explore, Options…) close too (M50).
        window.chrome?.webview?.postMessage({ command: 'signedout' });
        location.reload();
    });
    form.addEventListener('submit', async e => {
        e.preventDefault();
        $('signinError').textContent = '';
        $('signinSubmit').disabled = true;
        try {
            const res = await fetch('/api/session/signin', { method: 'POST', headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({ login: $('signinLogin').value, password: $('signinPassword').value }) });
            $('signinPassword').value = '';
            if (!res.ok) { $('signinError').textContent = (await res.json().catch(() => ({}))).error || res.statusText; return; }
            location.reload();   // the views, the seat and Central's options follow the user
        } catch (err) {
            $('signinError').textContent = err.message;
        } finally { $('signinSubmit').disabled = false; }
    });
    $('signinLanguage').addEventListener('change', async () => {
        const res = await fetch('/api/session/language', { method: 'PUT', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ language: $('signinLanguage').value || null }) }).catch(err => ({ error: err.message }));
        if (res.ok) location.reload();
        else $('signinLanguageError').textContent = res.error ?? (await res.json().catch(() => ({}))).error ?? res.statusText;
    });
    button.addEventListener('click', () => session && open());

    fetch('/api/session').then(r => r.json()).then(s => {
        session = s;
        window.intuiMetraSession = s;
        showName();
        if (s.mustSignIn && !s.signedIn) open();
        window.dispatchEvent(new CustomEvent('intuimetra-session', { detail: s }));
    });
})();
