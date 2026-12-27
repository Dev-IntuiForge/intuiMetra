// The automation schedule (M65): when each Custom View's tasks run, on DevExtreme's Scheduler, and what ran.
// Times are local wall-clock times end to end: the Scheduler posts them without a time zone
// (dateSerializationFormat) and the server keeps them as they are, so 07:00 stays 07:00 across daylight saving.
(function () {
    'use strict';
    const words = {
        'dxScheduler-newPopupTitle': 'Add to the schedule', 'dxScheduler-editPopupTitle': 'Scheduled tasks', 'dxScheduler-openAppointment': 'Open',
        'dxScheduler-confirmRecurrenceEditTitle': 'Change a repeating run',
        'dxScheduler-confirmRecurrenceEditMessage': 'Change only this run, or every run?',
        'dxScheduler-confirmRecurrenceEditOccurrence': 'This run', 'dxScheduler-confirmRecurrenceEditSeries': 'Every run',
        'dxScheduler-confirmRecurrenceDeleteTitle': 'Take off the schedule',
        'dxScheduler-confirmRecurrenceDeleteMessage': 'Skip only this run, or take every run off the schedule?',
        'dxScheduler-confirmRecurrenceDeleteOccurrence': 'Skip this run', 'dxScheduler-confirmRecurrenceDeleteSeries': 'Every run',
        'dxScheduler-editorLabelStartDate': 'First run', 'dxScheduler-noSubject': '(nothing chosen)',
    };
    DevExpress.localization.loadMessages({ en: words, [navigator.language]: words });
    const api = '/api/tasks';

    async function call(method, path, body) {
        const r = await fetch(api + path, { method, headers: body ? { 'Content-Type': 'application/json' } : {}, body: body ? JSON.stringify(body) : undefined });
        if (r.status === 401) { location.reload(); throw new Error('Sign in again.'); }
        if (!r.ok) throw new Error((await r.json().catch(() => ({}))).error || r.status + ' ' + r.statusText);
        return r.status === 204 ? null : r.json();
    }
    // Moving one run saves twice, so "Added" mustn't hide a warning still on screen.
    let warned = 0;
    const say = (text, type) => {
        if (!type && Date.now() < warned) return;
        warned = type ? Date.now() + 8000 : 0;
        DevExpress.ui.hideToasts(); DevExpress.ui.notify({ message: text, type: type || 'info', displayTime: type ? 8000 : 2500, position: 'bottom center' });
    };
    const el = (tag, cls, text) => { const e = document.createElement(tag); if (cls) e.className = cls; if (text != null) e.textContent = text; return e; };
    const fmt = t => {
        if (!t) return '';
        const d = new Date(t), time = d.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit', hourCycle: 'h23' });
        return d.toDateString() === new Date().toDateString() ? time : d.toLocaleDateString([], { day: 'numeric', month: 'short' }) + ' ' + time;
    };

    // ---- the views that have tasks ----
    let views = [];
    const loadViews = () => call('GET', '/views').then(v => { views = v; });
    const tasksOf = code => (views.find(v => v.code === code) || { tasks: [] }).tasks;

    // ---- the schedule, as Scheduler appointments ----
    const toRequest = a => ({
        viewCode: a.viewCode, taskIds: a.taskIds || [], startLocal: a.startLocal,
        rrule: a.rrule || null, recurrenceException: a.recurrenceException || null, enabled: a.enabled !== false,
    });
    let owners = new Map();
    const store = new DevExpress.data.CustomStore({
        key: 'id',
        load: async () => {
            const all = await call('GET', '/schedules');
            drawOff(all);
            owners = new Map(all.map(s => [s.id, s.runsAs]));
            // DevExtreme keeps "disabled" for itself: a run that can't be opened.
            return all.map(s => Object.assign({ disabled: false }, s));
        },
        insert: a => call('POST', '/schedules', toRequest(a)).then(s => { say('Added to the schedule'); return s; }),
        update: (id, a, was = owners.get(id)) => call('PUT', '/schedules/' + id, toRequest(a)).then(s => {
            // A drag or a skip saves it too, and doesn't show the form's note about whose data it uses.
            if (was && was !== s.runsAs) say(`Saved. It now runs with ${s.runsAs}’s data and printers, not ${was}’s.`, 'warning');
            else say('Saved');
            return s;
        }),
        remove: id => call('DELETE', '/schedules/' + id).then(() => say('Taken off the schedule')),
        errorHandler: e => say(e.message, 'error'),
    });
    store.on('modified', () => setTimeout(refresh, 300));

    // DevExtreme's form asks about meetings. This one asks which view, which tasks and when.
    let form = null;
    const fill = code => form?.getEditor('taskIds')?.option('dataSource', tasksOf(code));
    const formItems = [
        { name: 'mainGroup', items: [
            { dataField: 'viewCode', label: { text: 'Custom View' }, editorType: 'dxSelectBox', validationRules: [{ type: 'required', message: 'Choose a Custom View' }],
              editorOptions: { valueExpr: 'code', displayExpr: 'name', searchEnabled: true, noDataText: 'No Custom View has tasks yet. Add them in IntuiMetra Central.',
                  onValueChanged: v => { if (v.event) form.updateData('taskIds', []); fill(v.value); } } },
            { dataField: 'taskIds', label: { text: 'Tasks' }, editorType: 'dxTagBox',
              editorOptions: { valueExpr: 'id', displayExpr: 'name', placeholder: 'Every task in the view', showSelectionControls: true, showClearButton: true } },
            { name: 'dateGroup', items: ['dateIcon', { name: 'dateOptionsGroup', items: ['startDateGroup'] }] },
            'repeatGroup',
            { dataField: 'enabled', label: { text: 'On' }, editorType: 'dxSwitch' },
            { itemType: 'simple', template: () => el('p', 'au-note', `It will run with the data ${window.intuiMetraScheduleUser} may see, and print on their printers, because a run uses those of whoever last saved it.`) },
        ] },
        'recurrenceGroup',
    ];

    // Our tooltip replaces DevExtreme's, and its bin with it. A repeating one asks: this run, or every run?
    function remover(a, at) {
        const b = el('button', 'au-remove', a.rrule && at ? 'Skip or remove' : 'Remove');
        b.type = 'button';
        const go = async e => {
            e.stopPropagation();
            scheduler.hideAppointmentTooltip();
            if (a.rrule && at) scheduler.deleteRecurrence(a, new Date(at), 'dialog');
            else if (await DevExpress.ui.dialog.confirm(el('div', null, `Take “${a.text}” off the schedule?`).outerHTML, 'Take off the schedule')) scheduler.deleteAppointment(a);
        };
        b.addEventListener('click', go);
        return b;
    }

    let dragged = false;
    const two = n => String(n).padStart(2, '0');
    const stamp = d => `${d.getFullYear()}-${two(d.getMonth() + 1)}-${two(d.getDate())}T${two(d.getHours())}:${two(d.getMinutes())}:00`;

    let scrolled = false;
    const scheduler = new DevExpress.ui.dxScheduler(document.getElementById('scheduler'), {
        dataSource: { store, reshapeOnPush: true },
        textExpr: 'text',
        startDateExpr: 'startLocal',
        endDateExpr: 'endLocal',
        recurrenceRuleExpr: 'rrule',
        recurrenceExceptionExpr: 'recurrenceException',
        dateSerializationFormat: 'yyyy-MM-ddTHH:mm:ss',
        views: ['day', 'week', 'month', { type: 'agenda', name: 'List', agendaDuration: 14 }],
        currentView: 'week',
        firstDayOfWeek: 1,
        cellDuration: 30,
        showAllDayPanel: false,
        height: '100%',
        editing: { allowAdding: true, allowUpdating: true, allowDeleting: true, allowDragging: true, allowResizing: false, form: { items: formItems } },
        appointmentDragging: { onDragStart: () => { dragged = false; }, onDragEnd: () => { dragged = true; } },
        // Dragging every run of a repeating one: DevExtreme makes the dropped run the first, which would drop all
        // those before it. The first run keeps its date, and only the time of day changes.
        onAppointmentUpdating: e => {
            const was = dragged;
            dragged = false;
            if (!was || !e.oldData.rrule || !e.newData.rrule) return;
            const first = new Date(e.oldData.startLocal), to = new Date(e.newData.startLocal);
            if (first.getTime() === to.getTime()) return;
            first.setHours(to.getHours(), to.getMinutes(), 0, 0);
            e.newData.startLocal = stamp(first);
            e.newData.endLocal = stamp(new Date(first.getTime() + 30 * 60000));
        },
        appointmentTooltipTemplate: model => {
            const a = model.appointmentData, box = el('div', 'au-tip');
            const at = new Date((model.targetedAppointmentData || a).startLocal);
            box.append(el('b', null, a.text + (a.enabled === false ? ' (off)' : '')),
                el('div', null, at.toLocaleString([], { weekday: 'long', day: 'numeric', month: 'long', hour: '2-digit', minute: '2-digit', hourCycle: 'h23' })),
                el('div', null, 'With ' + a.runsAs + '’s data and printers'), remover(a, (model.targetedAppointmentData || a).startLocal));
            return box;
        },
        // Open at the current time of day, not midnight.
        onContentReady: e => {
            if (scrolled || !e.component.getDataSource()?.isLoaded()) return;
            scrolled = true;
            const at = new Date();
            at.setHours(Math.max(0, at.getHours() - 1), 0, 0, 0);
            setTimeout(() => e.component.scrollTo(at), 50);
        },
        onAppointmentRendered: e => {
            const box = e.appointmentElement[0] || e.appointmentElement, time = box.querySelector('.dx-scheduler-appointment-content-date');
            if (e.appointmentData.enabled === false) box.classList.add('au-disabled');
            // A run has a start only. The calendar needs an end to draw it, but it means nothing here.
            if (time) time.textContent = time.textContent.split(' - ')[0];
        },
        onAppointmentFormOpening: opening,
    });

    // As it opens: what this server has now, and a new one is on.
    function opening(e) {
        form = e.form;
        dragged = false;
        form.getEditor('viewCode')?.option('dataSource', views);
        fill(form.option('formData.viewCode'));
        if (form.option('formData.enabled') === undefined) form.updateData('enabled', true);
        loadViews().then(() => { form.getEditor('viewCode')?.option('dataSource', views); fill(form.option('formData.viewCode')); }).catch(() => {});
    }

    const open = a => scheduler.showAppointmentPopup(a, !a.id);
    document.getElementById('add').addEventListener('click', () => {
        const start = new Date();
        start.setMinutes(start.getMinutes() < 30 ? 30 : 60, 0, 0);
        open({ startLocal: start, endLocal: new Date(start.getTime() + 30 * 60000) });
    });
    document.getElementById('signout').addEventListener('click', async () => { await fetch('/api/session/signout', { method: 'POST' }); location.reload(); });
    document.getElementById('close').addEventListener('click', () => {
        if (window.chrome && window.chrome.webview) window.chrome.webview.postMessage({ command: 'close' });
        else history.back();
    });

    // ---- beside the calendar ----
    const show = (id, rows) => {
        const box = document.getElementById(id);
        box.hidden = rows.length === 0;
        box.querySelector('.au-list').replaceChildren(...rows);
    };
    // One that is off may have no day on the calendar any more, so it is always listed here.
    function drawOff(all) {
        show('off', all.filter(s => !s.enabled).map(s => {
            const b = el('button', 'au-link', s.text);
            b.type = 'button';
            b.addEventListener('click', () => open(Object.assign({}, s)));
            const row = el('div', 'au-off');
            row.append(b, remover(s));
            return row;
        }));
    }
    const states = { queued: 'waiting', running: 'running', parked: 'waiting to print', success: 'done', failed: 'failed', nothing: 'nothing to send', missed: 'missed' };
    async function refresh() {
        try {
            const [runs, alerts] = await Promise.all([call('GET', '/runs?limit=40'), call('GET', '/events?open=true&limit=20')]);
            show('alerts', alerts.map(a => { const p = el('p'); p.append(el('span', 'au-run-time', fmt(a.atLocal)), ' ', a.message); return p; }));
            const list = document.getElementById('runs');
            const rows = runs.map(r => {
                const row = el('div', 'au-run');
                row.append(el('span', 'au-chip ' + r.status, states[r.status] || r.status), el('span', 'au-run-job', r.viewName + ': ' + r.taskName),
                    el('span', 'au-run-time', fmt(r.occurrenceLocal || r.startedLocal || r.queuedLocal) + (r.trigger === 'manual' ? ' · Run now' + (r.userName ? ', ' + r.userName : '') : '')));
                const msg = r.status === 'success' ? r.files.join(', ') : r.message;
                if (msg) row.append(el('span', 'au-run-msg', msg));
                return row;
            });
            list.replaceChildren(...(rows.length ? rows : [el('div', 'au-empty', 'Nothing has run yet.')]));
        } catch (err) { say(err instanceof TypeError ? 'IntuiMetra’s server isn’t answering. Trying again…' : 'The latest runs couldn’t be read: ' + err.message, 'error'); }
    }
    loadViews().catch(e => say(e.message, 'error'));
    refresh();
    setInterval(refresh, 15000);
    window.intuiMetraSchedule = { scheduler, refresh };
})();
