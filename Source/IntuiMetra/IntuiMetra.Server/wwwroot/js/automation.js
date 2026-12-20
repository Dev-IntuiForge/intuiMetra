// Automation (M40): plan jobs on DevExtreme's Scheduler; watch runners and runs.
// Times are local wall-clock times end to end: the Scheduler posts them without a time zone
// (dateSerializationFormat) and the server keeps them as they are, so a 07:00 job stays at
// 07:00 across daylight saving.
(function () {
    'use strict';
    // The PC's own date format (NZ: day first) and the calendar's words for jobs.
    DevExpress.localization.locale(navigator.language);
    const words = {
        'dxScheduler-newPopupTitle': 'New job', 'dxScheduler-editPopupTitle': 'Job', 'dxScheduler-openAppointment': 'Open job',
        'dxScheduler-confirmRecurrenceEditTitle': 'Change a repeating job',
        'dxScheduler-confirmRecurrenceEditMessage': 'Change only this run, or every run of the job?',
        'dxScheduler-confirmRecurrenceEditOccurrence': 'This run', 'dxScheduler-confirmRecurrenceEditSeries': 'Every run',
        'dxScheduler-confirmRecurrenceDeleteTitle': 'Delete a repeating job',
        'dxScheduler-confirmRecurrenceDeleteMessage': 'Skip only this run, or delete the job?',
        'dxScheduler-confirmRecurrenceDeleteOccurrence': 'Skip this run', 'dxScheduler-confirmRecurrenceDeleteSeries': 'Delete the job',
    };
    DevExpress.localization.loadMessages({ en: words, [navigator.language]: words });
    const api = '/api/manage/automation';
    const thisPc = window.intuiMetraAutomationPc || '';
    const formats = [{ id: 'pdf', text: 'PDF' }, { id: 'xlsx', text: 'Excel (xlsx)' }, { id: 'png', text: 'Image (PNG)' }];
    const palette = ['#1e88e5', '#43a047', '#8e24aa', '#f4511e', '#00897b', '#6d4c41', '#3949ab', '#c0ca33'];

    async function call(method, url, body) {
        const r = await fetch(url, { method, headers: body ? { 'Content-Type': 'application/json' } : {}, body: body ? JSON.stringify(body) : undefined });
        if (!r.ok) {
            let msg = r.status + ' ' + r.statusText;
            try { msg = (await r.json()).error || msg; } catch { /* not JSON */ }
            throw new Error(msg);
        }
        return r.status === 204 ? null : r.json();
    }
    const say = (text, type) => DevExpress.ui.notify({ message: text, type: type || 'info', displayTime: type === 'error' ? 6000 : 2500, position: 'bottom center' });

    // ---- runner PCs: the calendar's resource ----
    let pcs = [];
    function setPcs(names) {
        const all = [...new Set([...names, thisPc].filter(Boolean).map(n => n.toUpperCase()))].sort();
        if (all.join() === pcs.map(p => p.id).join()) return;
        pcs = all.map((id, i) => ({ id, text: id, color: palette[i % palette.length] }));
        scheduler.option('resources[0].dataSource', pcs);
    }

    let views = [];
    call('GET', '/api/manage/views').then(list => { views = list.filter(v => v.kind !== 'explore').map(v => ({ code: v.code, text: v.name + (v.isPublished ? '' : ' (not published)') })); });

    // ---- the jobs, as Scheduler appointments ----
    const toRequest = a => ({
        name: a.name, runnerPc: a.runnerPc, startLocal: a.startLocal, endLocal: a.endLocal,
        rrule: a.rrule || null, recurrenceException: a.recurrenceException || null,
        enabled: a.enabled !== false, views: a.views || [], format: a.format || 'pdf', outputFolder: a.outputFolder || null,
    });
    const store = new DevExpress.data.CustomStore({
        key: 'id',
        load: async () => {
            const jobs = await call('GET', api + '/jobs');
            setPcs(jobs.map(j => j.job.runnerPc));
            return jobs.map(j => Object.assign({}, j.job, { next: j.next, disabled: false }));
        },
        insert: a => call('POST', api + '/jobs', toRequest(a)).then(j => { say('Job added'); return j; }),
        update: (id, a) => call('PUT', api + '/jobs/' + id, toRequest(a)).then(j => { say('Job saved'); return j; }),
        remove: id => call('DELETE', api + '/jobs/' + id).then(() => say('Job deleted')),
        onModifying: () => {},
    });
    store.on('modified', () => setTimeout(refreshSide, 300));

    let scrolled = false;
    const scheduler = new DevExpress.ui.dxScheduler(document.getElementById('scheduler'), {
        dataSource: store,
        textExpr: 'name',
        startDateExpr: 'startLocal',
        endDateExpr: 'endLocal',
        recurrenceRuleExpr: 'rrule',
        recurrenceExceptionExpr: 'recurrenceException',
        dateSerializationFormat: 'yyyy-MM-ddTHH:mm:ss',
        views: ['day', 'week', 'month', { type: 'timelineWeek', name: 'Timeline by PC', groups: ['runnerPc'], cellDuration: 120 }],
        currentView: 'week',
        firstDayOfWeek: 1,
        cellDuration: 30,
        showAllDayPanel: false,
        height: '100%',
        resources: [{ fieldExpr: 'runnerPc', dataSource: [], label: 'Runner PC', useColorAsDefault: true }],
        editing: { allowAdding: true, allowUpdating: true, allowDeleting: true, allowDragging: true, allowResizing: true },
        appointmentTooltipTemplate: (model) => {
            const a = model.appointmentData;
            const el = document.createElement('div');
            el.className = 'au-tip';
            el.style.textAlign = 'left';
            el.innerHTML = '<b></b><div class="v"></div><div class="o"></div>';
            el.querySelector('b').textContent = a.name + (a.enabled === false ? ' (off)' : '');
            el.querySelector('.v').textContent = (a.views || []).join(', ') + ' → ' + (a.format || 'pdf').toUpperCase();
            el.querySelector('.o').textContent = (a.outputFolder || 'no folder set') + ' · ' + a.runnerPc;
            return el;
        },
        // Open at the current time of day, not midnight.
        onContentReady: e => {
            if (scrolled || !e.component.getDataSource()?.isLoaded()) return;
            scrolled = true;
            const at = new Date();
            at.setHours(Math.max(0, at.getHours() - 1), 0, 0, 0);
            setTimeout(() => e.component.scrollTo(at), 50);
        },
        onAppointmentRendered: e => { if (e.appointmentData.enabled === false) e.appointmentElement.classList.add('au-disabled'); },
        onAppointmentFormOpening: e => {
            const form = e.form;
            const data = e.appointmentData;
            if (!data.runnerPc && (thisPc || pcs[0])) data.runnerPc = thisPc || pcs[0].id;
            if (!data.format) data.format = 'pdf';
            if (data.enabled === undefined) data.enabled = true;
            if (!data.name) data.name = '';
            const items = form.option('items');
            const main = items.find(i => i.name === 'mainGroup');
            if (!main || main.items.some(i => i.name === 'imJob')) return;
            // A job is an appointment with no "all day" and no description; its subject is its name.
            const walk = list => list.forEach(i => {
                if (i.name === 'subjectEditor') { i.label = Object.assign({}, i.label, { text: 'Job name' }); i.validationRules = [{ type: 'required', message: 'Give the job a name' }]; }
                if (i.items) { i.items = i.items.filter(x => x.name !== 'allDayEditor' && x.name !== 'descriptionGroup'); walk(i.items); }
            });
            walk(items);
            // The job's own settings, under DevExtreme's name, dates, repeat and runner PC.
            main.items.push({
                itemType: 'group', name: 'imJob', colCount: 2,
                items: [
                    { dataField: 'views', label: { text: 'Custom Views (run in this order)' }, colSpan: 2, editorType: 'dxTagBox',
                      editorOptions: { dataSource: views, valueExpr: 'code', displayExpr: 'text', searchEnabled: true, showSelectionControls: true, applyValueMode: 'useButtons' },
                      validationRules: [{ type: 'required', message: 'Choose at least one Custom View' }] },
                    { dataField: 'format', label: { text: 'Export as' }, editorType: 'dxSelectBox', editorOptions: { dataSource: formats, valueExpr: 'id', displayExpr: 'text' } },
                    { dataField: 'enabled', label: { text: 'On' }, editorType: 'dxSwitch' },
                    { dataField: 'outputFolder', label: { text: 'Save files in (a folder on the runner PC, or a share)' }, colSpan: 2, editorType: 'dxTextBox',
                      editorOptions: { placeholder: 'e.g. \\\\server\\reports\\daily' } },
                ],
            });
            form.option('items', items);
        },
    });

    document.getElementById('newJob').addEventListener('click', () => {
        const start = new Date();
        start.setMinutes(start.getMinutes() < 30 ? 30 : 60, 0, 0);
        scheduler.showAppointmentPopup({ name: '', startLocal: start, endLocal: new Date(start.getTime() + 30 * 60000), runnerPc: thisPc || (pcs[0] && pcs[0].id), format: 'pdf', enabled: true }, true);
    });
    document.getElementById('close').addEventListener('click', () => {
        if (window.chrome && window.chrome.webview) window.chrome.webview.postMessage({ command: 'close' });
        else history.back();
    });

    // ---- runners and runs ----
    const fmt = t => {
        if (!t) return '';
        const d = new Date(t);
        const today = new Date();
        const time = d.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });
        return d.toDateString() === today.toDateString() ? time : d.toLocaleDateString([], { day: 'numeric', month: 'short' }) + ' ' + time;
    };
    const el = (tag, cls, text) => { const e = document.createElement(tag); if (cls) e.className = cls; if (text != null) e.textContent = text; return e; };

    async function refreshSide() {
        try {
            const [runners, runs] = await Promise.all([call('GET', api + '/runners'), call('GET', api + '/runs?limit=40')]);
            setPcs(runners.map(r => r.runner.pc));
            const box = document.getElementById('runners');
            box.replaceChildren();
            if (!runners.length) box.append(el('div', 'au-empty', 'No automation runner has registered yet. It starts with Windows on each PC that runs jobs.'));
            for (const r of runners) {
                const card = el('div', 'au-runner');
                const head = el('div', 'au-runner-head');
                head.append(el('span', 'au-dot' + (r.online ? (r.runner.paused ? ' paused' : ' on') : '')), el('span', null, r.runner.pc),
                    el('span', 'au-state', r.online ? (r.runningJob ? 'running ' + r.runningJob : r.runner.paused ? 'paused' : 'online') : 'offline'));
                const dl = el('dl');
                const row = (k, v, cls) => { if (v) dl.append(el('dt', null, k), el('dd', cls, v)); };
                row('User', r.runner.userName);
                row('Heartbeat', fmt(r.runner.lastHeartbeatLocal));
                row('Next', r.nextJob ? r.nextJob + ' at ' + fmt(r.nextTime) : 'nothing planned');
                row('Licence', r.runner.licenceStatus);
                row('Version', r.runner.version);
                row('Last failure', r.runner.lastFailure ? fmt(r.runner.lastFailureLocal) + ' ' + r.runner.lastFailure : null, 'au-failure');
                card.append(head, dl);
                box.append(card);
            }
            const list = document.getElementById('runs');
            list.replaceChildren();
            if (!runs.length) list.append(el('div', 'au-empty', 'No runs yet.'));
            for (const run of runs) {
                const row = el('div', 'au-run');
                row.append(el('span', 'au-chip ' + run.status, run.status), el('span', 'au-run-job', run.jobName),
                    el('span', 'au-run-time', fmt(run.startedLocal || run.occurrenceLocal) + (run.trigger === 'manual' ? ' · run now' : '') + (run.runnerPc ? ' · ' + run.runnerPc : '') + (run.userName ? ' · ' + run.userName : '')));
                const msg = run.message || (run.files && run.files.join(', '));
                if (msg) row.append(el('span', 'au-run-msg', msg));
                list.append(row);
            }
        } catch (err) {
            say('Could not read runners: ' + err.message, 'error');
        }
    }
    refreshSide();
    setInterval(refreshSide, 15000);
    window.intuiMetraAutomation = { scheduler, refreshSide };
})();
