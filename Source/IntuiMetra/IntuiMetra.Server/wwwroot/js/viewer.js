// IntuiMetra viewer shell: Category -> Subcategory -> View. Each list narrows the next; the first
// two are the user's filters, and only the user changes them (kept for the session, so a reload,
// Back or closing the designer leaves them as they were);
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
    let control = null, loaded = null, cued = null;

    const unique = list => [...new Set(list)];
    function fill(select, items, placeholder, selected) {
        select.replaceChildren(new Option(placeholder, ''), ...items.map(i => new Option(i.text, i.value)));
        select.value = items.some(i => i.value === selected) ? selected : '';
    }

    function fillCategories(selected) {
        fill(cat, unique(views.map(v => v.category)).map(c => ({ text: c, value: c })), imT('All'), selected);
    }
    function fillSubcategories(selected) {
        const subs = unique(views.filter(v => !cat.value || v.category === cat.value).map(v => v.subcategory).filter(Boolean));
        fill(sub, subs.map(s => ({ text: s, value: s })), subs.length ? imT('All') : '—', selected);
        sub.disabled = subs.length === 0;
        $('subcategoryPicker').classList.toggle('disabled', sub.disabled);
    }
    // `running`: a view shown by a link, Back or the designer is listed even when the filters leave it out.
    function fillViews(selected, running) {
        const list = views.filter(v => (!cat.value || v.category === cat.value) && (!sub.value || v.subcategory === sub.value) || (running && v.code === selected));
        fill(view, list.map(v => ({ text: v.name, value: v.code })), list.length ? imT('Choose a view…') : imT('No views'), selected);
    }

    function load(code, push) {
        const v = views.find(x => x.code === code);
        if (!v) return;
        $('placeholder').hidden = true;
        $('dashboardHost').hidden = false;
        document.title = v.name + ' \u2014 IntuiMetra';
        if (push) history.pushState({ code }, '', '/view/' + encodeURIComponent(code));
        if (!control) return;
        const again = loaded === code;
        loaded = code;
        if (again) control.reloadData();
        else control.loadDashboard(code);   // with the dates chosen for it, if any
        showDates();
        updatePrint();
        play.classList.remove('ready', 'pulse');
        startAuto();
    }

    // ---- Dates (M59) ----
    // Shown when the view's queries follow the dashboard's dates; the server says so, as the browser
    // isn't told what the queries are. Setting all five parameters at once reads the data once.
    const btnDates = $('dates'), dates = window.intuiMetraDates;
    const follows = {};   // by view, for this visit: { uses, starts }
    const chosen = {};    // by view: dates chosen before running it
    // The view the button is for: like ▶, the one selected, which may not be running yet.
    const datesFor = () => view.value || loaded;
    const periodNow = () => {
        const p = JSON.parse(control?.getDashboardState() || '{}').Parameters;
        return p && dates.NAMES.range in p ? dates.read(n => p[n]) : null;
    };
    const running = code => code === loaded && control?.getDashboardId?.() === code;
    const periodFor = code => !follows[code]?.uses ? null : (running(code) && periodNow()) || chosen[code] || follows[code].starts || null;
    async function showDates() {
        if (!btnDates || !dates) return;
        const code = datesFor();
        if (!code) { btnDates.hidden = true; return; }
        if (!follows[code]) {
            btnDates.hidden = true;   // until the server says this view has dates
            try {
                const r = await fetch('/api/dates/view/' + encodeURIComponent(code));
                if (!r.ok) return;
                follows[code] = await r.json();
            } catch { return; }
            if (code !== datesFor()) return;   // another view was selected meanwhile
        }
        const p = periodFor(code);
        btnDates.hidden = !p;
        if (!p) return;
        $('datesLabel').textContent = dates.label(p);
        btnDates.title = imT('Change the dates');
        btnDates.setAttribute('aria-label', imT`Dates: ${dates.label(p)}. Change them`);
        dates.resolve(p).then(d => { btnDates.title = imT`${dates.between(d)}. Click to change the dates.`; }, () => { });
    }
    btnDates?.addEventListener('click', async () => {
        const code = datesFor(), now = running(code);
        const p = await dates.choose({ period: periodFor(code), original: follows[code].starts, apply: now ? imT('Show') : imT('Run'), extra: now ? null : imT('OK') });
        if (!p || code !== datesFor()) return;
        const { extra, ...period } = p;
        if (running(code)) control.setDashboardState({ Parameters: dates.state(period) });   // filters and selections stay
        else {
            chosen[code] = period;   // OK keeps them for when ▶ is pressed
            if (!extra && loaded !== code) { load(code, true); updatePlay(); }
        }
        showDates();
    });

    // ---- Automatic refresh ----
    const minGap = (window.intuiMetraMinRefreshSeconds || 30) * 1000;
    const live = window.intuiMetraCentral === true;   // automatic refresh only inside IntuiMetra Central
    const updated = $('updated');
    let lastRefresh = 0, pending = false, gapTimer = null, intervalTimer = null, events = null;

    const hhmm = d => d.toLocaleTimeString(window.imLocale, { hour: '2-digit', minute: '2-digit' });
    function showUpdated(asAt) {
        const v = views.find(x => x.code === loaded);
        const auto = live && v && v.refreshMode !== 'off';
        updated.hidden = !loaded;
        updated.classList.toggle('live', !!auto);
        updated.textContent = imT`Updated ${hhmm(asAt || new Date())}`;
        updated.title = !auto ? imT('Data as at this time. Press ▶ to refresh.')
            : v.refreshMode === 'changes' ? imT('Refreshes automatically when its data changes.')
            : imT`Refreshes automatically every ${v.refreshMinutes} minute(s).`;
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
        showDates();
    }

    // Shows a view as the one chosen (direct link, Back/Forward), leaving the filters alone.
    const filterKey = 'intuimetra.filters';
    function select(code) { fillViews(code, true); }
    function restoreFilters() {
        let kept = {};
        try { kept = JSON.parse(sessionStorage.getItem(filterKey)) || {}; } catch { /* none kept */ }
        fillCategories(kept.category);
        fillSubcategories(kept.subcategory);
    }
    function keepFilters() {
        try { sessionStorage.setItem(filterKey, JSON.stringify({ category: cat.value, subcategory: sub.value })); } catch { /* private window */ }
    }

    cat.addEventListener('change', () => { fillSubcategories(); keepFilters(); fillViews(view.value); updatePlay(); });
    sub.addEventListener('change', () => { keepFilters(); fillViews(view.value); updatePlay(); });
    view.addEventListener('change', () => {
        updatePlay();   // the play button runs it
        if (view.value) play.focus();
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
        updatePrint();
    }
    function setLayout(choice) {
        localStorage.setItem(layoutKey, choice);
        content.classList.toggle('phone', choice === 'mobile');
        control?.option('extensions.mobileLayout.mobileLayoutEnabled', choice === 'mobile' ? 'Always' : 'Never');
        setTimeout(() => { window.dispatchEvent(new Event('resize')); showLayout(); }, 50);
    }
    btnDesktop.addEventListener('click', () => setLayout('desktop'));
    btnMobile.addEventListener('click', () => setLayout('mobile'));

    // Print: always the whole dashboard, as a PDF in its own tab (each element has its own Export To menu).
    const btnPrint = $('printButton');
    let printing = false;
    // DevExpress can't lay out the Mobile layout on a page: only the title would print.
    const printTitle = btnPrint.title;
    function updatePrint() {
        const mobile = isMobile();
        btnPrint.disabled = printing || !loaded || !control || mobile;
        btnPrint.title = mobile ? imT('Switch to Desktop to print this dashboard') : printTitle;
    }
    btnPrint.addEventListener('click', () => {
        printing = true; updatePrint();
        const v = views.find(x => x.code === loaded);
        window.intuiMetraPdf.print(control, v ? v.name : loaded, () => { printing = false; updatePrint(); });
    });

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
            fact(imT('Version'), info.version);
            fact(imT('Server'), info.server);
            fact(imT('Database'), info.database);
            fact(imT('Dashboards'), 'DevExpress ' + info.devExpress);
            fact(imT('Licence Server'), info.licenceServer);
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
            note.textContent = imT('Report only: IntuiMetra shows the licence state but doesn\'t refuse anyone (IntuiMetra:Licensing:Mode).');
            // IntuiMetra Central adds its own actions here (Apply licence…); a browser has none.
            window.intuiMetraAboutExtras?.(actions, info);
        } catch (e) {
            lic.textContent = imT('Could not read the details from the server.');
        }
    });

    // The open-source libraries IntuiMetra uses, with their licences, in a window of their own over About.
    const openSource = $('openSource');
    $('openSourceButton')?.addEventListener('click', async () => {
        const list = $('openSourceList');
        openSource.showModal();
        if (list.childElementCount) return;
        try {
            const index = await (await fetch('/licences/open-source.json')).json();
            for (const x of index) {
                const item = document.createElement('details'), head = document.createElement('summary'), name = document.createElement('strong'), text = document.createElement('pre');
                name.textContent = x.name;
                head.append(name, ` ${x.version ?? ''} `, Object.assign(document.createElement('small'), { textContent: `${x.licence}. ${x.use}` }));
                item.append(head, text);
                item.addEventListener('toggle', async () => {
                    if (!item.open || text.textContent) return;
                    text.textContent = imT('Loading…');
                    try { const r = await fetch('/licences/' + x.file); if (!r.ok) throw 0; text.textContent = await r.text(); } catch { text.textContent = ''; item.open = false; }
                });
                list.append(item);
            }
        } catch { list.textContent = imT('Could not read the list from the server.'); }
    });

    restoreFilters();
    select(window.intuiMetraCurrent);
    loaded = window.intuiMetraCurrent;   // a direct link opens running
    updatePlay();
    if (loaded) startAuto();
    return {
        onBeforeRender: dashboardControl => {
            control = dashboardControl;
            window.intuiMetraPdf.attach(control);
            // Dates chosen before running it: set as it loads, so its data is read once.
            control.on('dashboardInitializing', e => {
                const p = chosen[e.dashboardId];
                if (p) e.dashboard.stateString = JSON.stringify({ Parameters: dates.state(p) });
                delete chosen[e.dashboardId];
            });
            control.on('dashboardInitialized', () => setTimeout(showDates));
            updatePrint();
            const choice = localStorage.getItem(layoutKey);
            if (choice) control.option('extensions.mobileLayout.mobileLayoutEnabled', choice === 'mobile' ? 'Always' : 'Never');
            setTimeout(showLayout, 0);
        },
        /** The Custom View shown now, or null (IntuiMetra Central asks this for Design). */
        current: () => loaded,
        /** Reloads the dashboard (after a seat is granted in Enforce mode). */
        reload: () => control?.refresh(),
    };
})();
