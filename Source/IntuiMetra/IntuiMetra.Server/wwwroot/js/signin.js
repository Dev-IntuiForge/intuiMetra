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
        $('sbUserName').textContent = s.signedIn ? s.name : s.mustSignIn ? 'Not signed in'
            : s.central && s.firstSetup ? `${s.pc} (first setup: no passwords yet)` : `${s.pc} (public)`;
        $('sbUser').title = s.signedIn ? `Signed in as ${s.login} (${s.accessLevel.toLowerCase()})`
            : s.mustSignIn ? 'Sign in to use IntuiMetra' : `Not signed in: the public session for ${s.pc}, published views only`;
        button.title = s.signedIn ? `Signed in as ${s.name}: sign out` : 'Sign in';
        $('signinLabel').textContent = s.signedIn ? 'Sign out' : 'Sign in';
        button.classList.toggle('signed-in', s.signedIn);
    }

    function open() {
        const s = session, signedIn = s.signedIn;
        $('signinBody').hidden = signedIn;
        $('signinSubmit').hidden = signedIn;
        $('signinOut').hidden = !signedIn;
        $('signinCancel').hidden = !signedIn && s.mustSignIn;
        $('signinCancel').textContent = signedIn ? 'Close' : 'Cancel';
        $('signinWho').textContent = signedIn ? `Signed in as ${s.name} (${s.login})` : '';
        // First setup in Central: an administrator chooses their password here (M45).
        const first = s.central && s.firstSetup && !signedIn;
        dlg.querySelectorAll('.signin-first').forEach(e => e.hidden = !first);
        $('signinConfirm').required = first;
        $('signinPassword').autocomplete = first ? 'new-password' : 'current-password';
        $('signinSubmit').textContent = first ? 'Set password and sign in' : 'Sign in';
        $('signinNote').textContent = first
            ? 'First setup: no administrator has a password yet. Enter an administrator\'s user name (e.g. admin) and choose a password of at least 8 characters.'
            : s.central
            ? 'IntuiMetra Central: sign in as a designer or administrator.'
            : s.mustSignIn ? 'Sign in to see your Custom Views.'
            : `Without signing in you're the public session for ${s.pc}, with published views only.`;
        $('signinError').textContent = '';
        // IntuiMetra Central adds Users… here (administrators, or before anyone has a password).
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
        location.reload();
    });
    form.addEventListener('submit', async e => {
        e.preventDefault();
        $('signinError').textContent = '';
        $('signinSubmit').disabled = true;
        try {
            const first = session.central && session.firstSetup;
            const res = await fetch(first ? '/api/session/first-admin' : '/api/session/signin', { method: 'POST', headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({ login: $('signinLogin').value, password: $('signinPassword').value, confirm: $('signinConfirm').value }) });
            $('signinPassword').value = ''; $('signinConfirm').value = '';
            if (!res.ok) { $('signinError').textContent = (await res.json().catch(() => ({}))).error || res.statusText; return; }
            location.reload();   // the views, the seat and Central's options follow the user
        } catch (err) {
            $('signinError').textContent = err.message;
        } finally { $('signinSubmit').disabled = false; }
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
