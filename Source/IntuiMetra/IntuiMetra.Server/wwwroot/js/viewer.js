// IntuiMetra viewer shell: Category -> Subcategory -> View. Each list narrows the next;
// choosing a view selects it and the play button runs it in the one viewer-only dashboard
// control, at /view/{code}. Play again on the running view refreshes its data.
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
        if (!control) return;
        if (loaded === code) control.reloadData();
        else control.loadDashboard(code);
        loaded = code;
        play.classList.remove('ready', 'pulse');
    }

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

    select(window.intuiMetraCurrent);
    loaded = window.intuiMetraCurrent;   // a direct link opens running
    updatePlay();
    return { onBeforeRender: dashboardControl => { control = dashboardControl; } };
})();
