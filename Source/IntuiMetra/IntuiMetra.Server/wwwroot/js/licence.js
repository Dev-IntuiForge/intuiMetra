// The licence key on the status bar (M44). The page asks the server for a seat when it opens
// and keeps it with a heartbeat while open: a viewer seat in a browser, a Central seat in
// IntuiMetra Central (which says which Windows user it is). The key shows the licence's state;
// clicking it opens About, which has the details. Closing the page gives the seat back.
(function () {
    const key = document.getElementById('licenceButton');
    if (!key) return;
    const central = !!window.intuiMetraCentral;
    const body = () => JSON.stringify(central ? { product: 'central', user: window.intuiMetraCentralUser || '' } : { product: 'viewer' });
    const name = central ? 'IntuiMetra Central' : 'IntuiMetra';
    let every = 60, granted = false, block = null;

    function show(r) {
        const l = r.licence;
        const state = !l ? 'bad'
            : l.state === 'Valid' ? (r.granted || r.mode === 'Report' ? 'ok' : 'bad')
            : l.state === 'Expiring' || (l.state === 'Unreachable' && l.usable) ? 'warn'
            : l.state === 'NotChecked' ? 'checking' : 'bad';
        key.dataset.state = state;
        const seats = l?.quantity != null ? ` · ${l.inUse ?? 0} of ${l.quantity} seats in use` : '';
        const seat = r.granted ? ' · this seat held' : '';
        const mode = r.mode === 'Report' ? ' (report only)' : '';
        key.title = `${name} licence: ${l?.state === 'Valid' ? 'valid' : r.message}${seats}${seat}${mode}`;

        // Enforce mode: no seat, no dashboard.
        if (!r.allowed && !block) {
            block = document.createElement('div');
            block.className = 'licence-block';
            block.innerHTML = '<div><strong></strong><span></span></div>';
            document.body.append(block);
        }
        if (block) {
            if (r.allowed) { block.remove(); block = null; }
            else {
                block.querySelector('strong').textContent = `No ${name} seat`;
                block.querySelector('span').textContent = r.message;
            }
        }
        if (r.granted && !granted && r.mode === 'Enforce') window.intuiMetra?.reload?.();
        granted = r.granted;
    }

    async function beat() {
        try {
            const res = await fetch('/api/licence/seat', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: body() });
            const r = await res.json();
            if (!res.ok) throw new Error(r.error || res.statusText);
            show(r);
        } catch (e) {
            key.dataset.state = 'warn';
            key.title = `${name} licence: couldn't ask IntuiMetra Server (${e.message})`;
        }
    }

    key.addEventListener('click', () => document.getElementById('aboutButton').click());
    window.addEventListener('pagehide', () => navigator.sendBeacon('/api/licence/seat/release', new Blob([body()], { type: 'application/json' })));
    fetch('/api/licence').then(r => r.json()).then(i => { every = i.pageBeatSeconds || 60; }).catch(() => { }).finally(() => {
        beat();
        setInterval(beat, every * 1000);
    });
    window.intuiMetraLicence = { beat };
})();
