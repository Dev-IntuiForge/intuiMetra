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

    function show(r) {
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
            if (res.ok) show(r);
        } catch { /* the next heartbeat tries again */ }
    }

    fetch('/api/licence').then(r => r.json()).then(i => { every = i.pageBeatSeconds || 60; }).catch(() => { }).finally(() => {
        beat();
        setInterval(beat, every * 1000);
    });
    window.intuiMetraLicence = { beat };
})();
