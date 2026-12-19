// IntuiMetra viewer shell: Category -> Subcategory -> View. Each list narrows the next;
// choosing a view loads it into the one viewer-only dashboard control, at /view/{code}.
window.intuiMetra = (function () {
    const views = window.intuiMetraViews || [];
    const $ = id => document.getElementById(id);
    const cat = $('category'), sub = $('subcategory'), view = $('view');
    let control = null;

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
        if (control) control.loadDashboard(code);
    }

    // Set all three lists to match a view (direct link, Back/Forward).
    function select(code) {
        const v = views.find(x => x.code === code);
        fillCategories(v?.category);
        fillSubcategories(v?.subcategory);
        fillViews(v?.code);
    }

    cat.addEventListener('change', () => { fillSubcategories(); fillViews(view.value); });
    sub.addEventListener('change', () => fillViews(view.value));
    view.addEventListener('change', () => {
        if (!view.value) return;
        // Choosing a view also settles the lists above it.
        const v = views.find(x => x.code === view.value);
        if (v && !cat.value) { cat.value = v.category; fillSubcategories(v.subcategory); fillViews(v.code); }
        load(view.value, true);
    });
    window.addEventListener('popstate', () => {
        const code = decodeURIComponent(location.pathname.replace(/^\/view\//, ''));
        select(code);
        load(code, false);
    });

    select(window.intuiMetraCurrent);
    return { onBeforeRender: dashboardControl => { control = dashboardControl; } };
})();
