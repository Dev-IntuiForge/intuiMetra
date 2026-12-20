// IntuiMetra viewer shell: Category -> Subcategory -> View. Each list narrows the next;
// choosing a view selects it and the play button runs it in the one viewer-only dashboard
// control, at /view/{code}. Play again on the running view refreshes its data.
// Automatic refresh (M36) is an IntuiMetra Central feature: only when Central shows this page
// (it sets window.intuiMetraCentral) does a view set to refresh "when its data changes" refresh
// when the server reports an agent changed its data, or "every N minutes" on a timer. Refreshes
// keep the user's filters and selections, are at least intuiMetraMinRefreshSeconds apart, and
// wait while hidden. In a browser, people refresh with ▶; the top bar says when data was loaded.
window.intuiMetra = (function () {
    const views = window.intuiMetraViews || [];
    const $ = id => document.getElementById(id);
    const cat = $('category'), sub = $('subcategory'), view = $('view');
    const play = $('play');
    let control = null, loaded = null, loadedKind = null, cued = null;

    // ---- Explore Custom Views (M48): the saved SQL's rows, in its saved grid or pivot layout ----
    let explore = null;
    async function loadExplore(v) {
        // No automatic refresh for an Explore view: stop the last dashboard's timers.
        clearInterval(intervalTimer); intervalTimer = null;
        clearTimeout(gapTimer); gapTimer = null; pending = false;
        events?.close(); events = null;
        $('dashboardHost').hidden = true;
        const host = $('exploreHost');
        host.hidden = false;
        explore = explore || IntuiMetraExploreGrid.create(host, { name: () => v.name, noChooser: true });
        loaded = v.code;
        loadedKind = 'explore';
        play.classList.remove('ready', 'pulse');
        host.classList.add('loading');
        try {
            const r = await fetch('/api/explore/data/' + encodeURIComponent(v.code));
            const d = await r.json();
            if (!r.ok) throw new Error(d.error || r.statusText);
            explore.show(d.result, d.layout ? JSON.parse(d.layout) : undefined);
            showUpdated();
        } catch (e) {
            explore.clear();
            host.textContent = e.message;
            explore = null;
        } finally { host.classList.remove('loading'); }
    }

    const unique = list => [...new Set(list)];
    function fill(select, items, placeholder, selected) {
        select.replaceChildren(new Option(placeholder, ''), ...items.map(i => new Option(i.text, i.value)));
        select.value = items.some(i => i.value === selected) ? selected : '';
    }

    function fillCategories(selected) {
        fill(cat, unique(views.map(v => v.category)).map(c => ({ text: c, value: c })), 'All', selected);
    }
    function fillSubcategories(selected) {
        const subs = unique(views.filter(v => !cat.value || v.category === cat.value).map(v => v.subcategory).filter(Boolean));
        fill(sub, subs.map(s => ({ text: s, value: s })), subs.length ? 'All' : '—', selected);
        sub.disabled = subs.length === 0;
        $('subcategoryPicker').classList.toggle('disabled', sub.disabled);
    }
    function fillViews(selected) {
        const list = views.filter(v => (!cat.value || v.category === cat.value) && (!sub.value || v.subcategory === sub.value));
        fill(view, list.map(v => ({ text: v.name, value: v.code })), list.length ? 'Choose a view…' : 'No views', selected);
    }

    function load(code, push) {
        const v = views.find(x => x.code === code);
        if (!v) return;
        $('placeholder').hidden = true;
        $('dashboardHost').hidden = false;
        document.title = v.name + ' \u2014 IntuiMetra';
        if (push) history.pushState({ code }, '', '/view/' + encodeURIComponent(code));
        if (v.kind === 'explore') { loadExplore(v); return; }
        $('exploreHost').hidden = true;
        if (!control) return;
        if (loaded === code && loadedKind === 'dashboard') control.reloadData();
        else control.loadDashboard(code);
        loaded = code;
        loadedKind = 'dashboard';
        play.classList.remove('ready', 'pulse');
        startAuto();
    }

    // ---- Automatic refresh ----
    const minGap = (window.intuiMetraMinRefreshSeconds || 30) * 1000;
    const live = window.intuiMetraCentral === true;   // automatic refresh only inside IntuiMetra Central
    const updated = $('updated');
    let lastRefresh = 0, pending = false, gapTimer = null, intervalTimer = null, events = null;

    const hhmm = d => d.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });
    function showUpdated(asAt) {
        const v = views.find(x => x.code === loaded);
        const auto = live && v && v.refreshMode !== 'off';
        updated.hidden = !loaded;
        updated.classList.toggle('live', !!auto);
        updated.textContent = `Updated ${hhmm(asAt || new Date())}`;
        updated.title = !auto ? 'Data as at this time. Press ▶ to refresh.'
            : v.refreshMode === 'changes' ? 'Refreshes automatically when its data changes.'
            : `Refreshes automatically every ${v.refreshMinutes} minute(s).`;
    }

    // Ask for a refresh; it happens when the gap since the last one allows and the tab is visible.
    function requestRefresh(asAt) {
        pending = true;
        if (asAt) pending = asAt;
        if (document.hidden || gapTimer) return;
        const wait = Math.max(0, lastRefresh + minGap - Date.now());
        gapTimer = setTimeout(doRefresh, wait);
    }
    function doRefresh() {
        gapTimer = null;
        if (!pending || !control || !loaded || document.hidden) return;
        const asAt = pending instanceof Date ? pending : null;
        pending = false;
        lastRefresh = Date.now();
        control.refresh();   // re-reads through the shared cache; the server gave changed views a new cache version
        showUpdated(asAt);
    }

    function startAuto() {
        clearInterval(intervalTimer); intervalTimer = null;
        clearTimeout(gapTimer); gapTimer = null; pending = false;
        lastRefresh = Date.now();
        showUpdated();
        const v = views.find(x => x.code === loaded);
        if (!v || !live) return;
        if (v.refreshMode === 'interval' && v.refreshMinutes)
            intervalTimer = setInterval(() => { pending = true; requestRefresh(); }, v.refreshMinutes * 60000);
        if (v.refreshMode === 'changes' && !events) {
            events = new EventSource('/api/events');
            events.addEventListener('changed', e => {
                const msg = JSON.parse(e.data);
                const cur = views.find(x => x.code === loaded);
                if (cur && cur.refreshMode === 'changes' && msg.views.includes(loaded))
                    requestRefresh(msg.asAt ? new Date(msg.asAt) : null);
            });
        }
    }
    document.addEventListener('visibilitychange', () => { if (!document.hidden && pending) requestRefresh(); });

    function updatePlay() {
        play.disabled = !view.value;
        const ready = !!view.value && view.value !== loaded;
        play.classList.toggle('ready', ready);
        play.classList.remove('pulse');
        if (ready && view.value !== cued) {
            void play.offsetWidth;   // restart the animation
            play.classList.add('pulse');
        }
        cued = ready ? view.value : null;
    }

    // Set all three lists to match a view (direct link, Back/Forward).
    function select(code) {
        const v = views.find(x => x.code === code);
        fillCategories(v?.category);
        fillSubcategories(v?.subcategory);
        fillViews(v?.code);
    }

    cat.addEventListener('change', () => { fillSubcategories(); fillViews(view.value); updatePlay(); });
    sub.addEventListener('change', () => { fillViews(view.value); updatePlay(); });
    view.addEventListener('change', () => {
        // Choosing a view also settles the lists above it; the play button runs it.
        const v = views.find(x => x.code === view.value);
        if (v && !cat.value) { cat.value = v.category; fillSubcategories(v.subcategory); fillViews(v.code); }
        updatePlay();
        if (v) play.focus();
    });
    play.addEventListener('click', () => { if (view.value) load(view.value, view.value !== loaded); });
    window.addEventListener('popstate', () => {
        const code = decodeURIComponent(location.pathname.replace(/^\/view\//, ''));
        select(code);
        load(code, false);
        updatePlay();
    });

    // ---- Status bar (M39) ----
    // Desktop / Mobile: DevExpress's phone layout. Nothing chosen = DevExpress decides (phones get
    // Mobile). On a wide screen Mobile shows at phone width, so a designer can check a view.
    const layoutKey = 'intuimetra.layout';
    const btnDesktop = $('layoutDesktop'), btnMobile = $('layoutMobile');
    const content = document.querySelector('.content');
    function isMobile() { return !!control?.findExtension('mobileLayout')?.mobileLayoutEnabled?.(); }
    function showLayout() {
        const mobile = isMobile();
        btnDesktop.setAttribute('aria-pressed', String(!mobile));
        btnMobile.setAttribute('aria-pressed', String(mobile));
        content.classList.toggle('phone', mobile && localStorage.getItem(layoutKey) === 'mobile');
    }
    function setLayout(choice) {
        localStorage.setItem(layoutKey, choice);
        content.classList.toggle('phone', choice === 'mobile');
        control?.option('extensions.mobileLayout.mobileLayoutEnabled', choice === 'mobile' ? 'Always' : 'Never');
        setTimeout(() => { window.dispatchEvent(new Event('resize')); showLayout(); }, 50);
    }
    btnDesktop.addEventListener('click', () => setLayout('desktop'));
    btnMobile.addEventListener('click', () => setLayout('mobile'));

    // About: version, server and the licences, read from the server.
    const about = $('about');
    $('aboutButton').addEventListener('click', async () => {
        const facts = $('aboutFacts'), lic = $('aboutLicences'), actions = $('aboutActions');
        facts.replaceChildren(); lic.replaceChildren(); actions.replaceChildren();
        about.showModal();
        try {
            const r = await fetch('/api/about');
            const info = await r.json();
            const fact = (k, v) => { const dt = document.createElement('dt'), dd = document.createElement('dd'); dt.textContent = k; dd.textContent = v; facts.append(dt, dd); };
            fact('Version', info.version);
            fact('Server', info.server);
            fact('Database', info.database);
            fact('Dashboards', 'DevExpress ' + info.devExpress);
            fact('Licence Server', info.licenceServer);
            for (const l of info.licences) {
                const card = document.createElement('div');
                card.className = 'about-licence';
                card.dataset.state = l.licence?.state ?? '';
                card.innerHTML = '<strong></strong><span class="state"></span><small></small>';
                card.querySelector('strong').textContent = l.product;
                card.querySelector('.state').textContent = l.status;
                card.querySelector('small').textContent = l.detail;
                lic.append(card);
            }
            const note = $('aboutLicenceNote');
            note.hidden = info.licenceMode !== 'Report';
            note.textContent = 'Report only: IntuiMetra shows the licence state but doesn\'t refuse anyone (IntuiMetra:Licensing:Mode).';
            // IntuiMetra Central adds its own actions here (Apply licence…); a browser has none.
            window.intuiMetraAboutExtras?.(actions, info);
        } catch (e) {
            lic.textContent = 'Could not read the details from the server.';
        }
    });

    select(window.intuiMetraCurrent);
    loaded = window.intuiMetraCurrent;   // a direct link opens running
    loadedKind = loaded ? (views.find(x => x.code === loaded)?.kind ?? 'dashboard') : null;
    updatePlay();
    if (loadedKind === 'explore') loadExplore(views.find(x => x.code === loaded));
    else if (loaded) startAuto();
    return {
        onBeforeRender: dashboardControl => {
            control = dashboardControl;
            const choice = localStorage.getItem(layoutKey);
            if (choice) control.option('extensions.mobileLayout.mobileLayoutEnabled', choice === 'mobile' ? 'Always' : 'Never');
            setTimeout(showLayout, 0);
        },
        /** The Custom View shown now, or null (IntuiMetra Central asks this for Design). */
        current: () => loaded,
        /** dashboard or explore: Central's Design opens Explore for an Explore view (M48). */
        currentKind: () => loadedKind,
        /** Reloads the dashboard (after a seat is granted in Enforce mode). */
        reload: () => control?.refresh(),
    };
})();
