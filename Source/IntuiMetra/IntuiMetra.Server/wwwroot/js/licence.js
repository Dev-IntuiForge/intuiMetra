// The page's seat (M44). The page asks the server for a seat when it opens and keeps it with a
// heartbeat while open: a viewer seat in a browser, a Central seat in IntuiMetra Central. The
// licence's state is in About. Closing the page sends nothing: every tab in a browser shares
// the device's seat, so the server releases it once all of them have gone quiet. In Enforce mode
// a page without a seat is covered with the reason. Signed out where sign-in is needed, the page
// takes no seat (signin.js shows the sign-in screen).
(function () {
    if (window.top !== window) return;   // a preview inside Options holds no seat of its own
    const central = !!window.intuiMetraCentral;
    const body = () => JSON.stringify(central ? { product: 'central', user: window.intuiMetraCentralUser || '' } : { product: 'viewer' });
    const name = central ? 'IntuiMetra Central' : 'IntuiMetra';
    let every = 60, granted = false, block = null;
    const note = document.getElementById('sbLicence');
    note?.addEventListener('click', () => document.getElementById('aboutButton').click());

    // A licence problem shows on the status bar (M44), e.g. Central with no Central licence
    // applied: Central still opens, because the licence is applied from its About.
    function notice(r) {
        const l = r.licence;
        if (!note) return;
        let text = null, level = 'bad';
        if (r.signIn || !l) text = null;
        else if (l.state === 'NotApplied') text = central ? imT('No IntuiMetra Central licence: apply it in About') : imT('No IntuiMetra licence: it is applied in IntuiMetra Central');
        else if (l.state === 'Invalid') text = imT`The ${name} licence isn't valid: ${l.message}`;
        else if (l.state === 'Unreachable') { text = l.usable ? imT("Can't reach the Licence Server (using the last check)") : imT("Can't reach the Licence Server"); level = l.usable ? 'warn' : 'bad'; }
        else if (l.state === 'Expiring') { text = imT`The ${name} licence expires soon`; level = 'warn'; }
        else if (!r.granted && l.state === 'Valid') text = imT`No ${name} seat free: ${r.message}`;
        note.hidden = !text;
        if (!text) return;
        note.textContent = '⚠ ' + (r.mode === 'Report' && level === 'bad' ? `${text} ${imT('(not enforced yet)')}` : text);
        note.title = imT`${text}. Click for the licence details.`;
        note.dataset.level = level;
    }

    function show(r) {
        notice(r);
        const cover = !r.allowed && !r.signIn;
        if (cover && !block) {
            block = document.createElement('div');
            block.className = 'licence-block';
            block.innerHTML = '<div><strong></strong><span></span></div>';
            document.body.append(block);
        }
        if (block) {
            if (!cover) { block.remove(); block = null; }
            else {
                block.querySelector('strong').textContent = imT`No ${name} seat`;
                block.querySelector('span').textContent = central && r.licence?.state === 'NotApplied' ? `${r.message} ${imT('Apply the licence in About (ⓘ, bottom right).')}` : r.message;
            }
        }
        if (r.granted && !granted && r.mode === 'Enforce') window.intuiMetra?.reload?.();
        granted = r.granted;
    }

    async function beat() {
        try {
            const res = await fetch('/api/licence/seat', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: body() });
            const r = await res.json();
            if (res.ok) show(r);
        } catch { /* the next heartbeat tries again */ }
    }

    fetch('/api/licence').then(r => r.json()).then(i => { every = i.pageBeatSeconds || 60; }).catch(() => { }).finally(() => {
        beat();
        setInterval(beat, every * 1000);
    });
    window.intuiMetraLicence = { beat };
})();
