// IntuiMetra designer: Edit XML (design note §4.7). A specialist tool on the designer's top
// bar, not an end-user feature. Opens the Custom View's saved dashboard as text; Validate
// runs the server's checks; Save stores it (its users see the change) and reloads the designer.
window.intuiMetraXml = (function () {
    const code = () => window.intuiMetraDesignCode;
    const url = suffix => `/api/manage/views/${encodeURIComponent(code())}/xml${suffix || ''}`;
    let overlay, text, status, saved = '', control = null;

    function build() {
        overlay = document.createElement('div');
        overlay.className = 'im-xml';
        overlay.innerHTML = `
            <div class="im-xml-panel" role="dialog" aria-modal="true" aria-label="Edit dashboard XML">
                <div class="im-xml-bar">
                    <strong>Edit XML</strong>
                    <span class="im-xml-note">The saved dashboard of this Custom View. Save updates it for the view's users and reloads the designer.</span>
                    <span class="im-xml-spacer"></span>
                    <button type="button" data-act="format">Format</button>
                    <button type="button" data-act="validate">Validate</button>
                    <button type="button" data-act="save" class="im-primary">Save</button>
                    <button type="button" data-act="close" aria-label="Close">Close</button>
                </div>
                <textarea spellcheck="false" wrap="off" aria-label="Dashboard XML"></textarea>
                <div class="im-xml-status"><span class="im-xml-msg"></span><span class="im-xml-pos"></span></div>
            </div>`;
        document.body.appendChild(overlay);
        text = overlay.querySelector('textarea');
        status = overlay.querySelector('.im-xml-msg');
        overlay.addEventListener('click', e => {
            const act = e.target.closest('button')?.dataset.act;
            if (act === 'format') format();
            if (act === 'validate') send('POST', url('/validate'), 'Valid: the server would accept this dashboard.');
            if (act === 'save') save();
            if (act === 'close') close();
        });
        text.addEventListener('keydown', e => {
            if (e.key === 'Tab') {   // indent instead of leaving the box
                e.preventDefault();
                text.setRangeText('  ', text.selectionStart, text.selectionEnd, 'end');
            }
            if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 's') { e.preventDefault(); save(); }
            if (e.key === 'Escape') close();
        });
        ['keyup', 'click'].forEach(ev => text.addEventListener(ev, showPos));
    }

    function setStatus(msg, kind) {
        status.textContent = msg;
        status.className = 'im-xml-msg' + (kind ? ' im-' + kind : '');
    }

    function showPos() {
        const before = text.value.slice(0, text.selectionStart).split('\n');
        overlay.querySelector('.im-xml-pos').textContent = `Ln ${before.length}, Col ${before[before.length - 1].length + 1}`;
    }

    function goTo(line, col) {
        if (!line) return;
        const lines = text.value.split('\n');
        let pos = 0;
        for (let i = 0; i < Math.min(line - 1, lines.length); i++) pos += lines[i].length + 1;
        pos += Math.max(0, (col || 1) - 1);
        text.focus();
        text.setSelectionRange(pos, pos);
        const lineHeight = parseFloat(getComputedStyle(text).lineHeight) || 18;
        text.scrollTop = Math.max(0, (line - 5) * lineHeight);
        showPos();
    }

    async function send(method, target, okText) {
        setStatus('Checking…');
        const r = await fetch(target, { method, headers: { 'Content-Type': 'application/xml' }, body: text.value });
        if (r.ok) { setStatus(okText, 'ok'); return true; }
        let p = { message: `The server answered ${r.status}.` };
        try { p = await r.json(); } catch { /* not JSON */ }
        setStatus(p.message, 'error');
        goTo(p.line, p.column);
        return false;
    }

    async function save() {
        if (await send('PUT', url(), 'Saved.')) {
            saved = text.value;
            overlay.hidden = true;
            if (control) control.loadDashboard(code());   // show the saved draft in the designer
        }
    }

    function format() {
        const doc = new DOMParser().parseFromString(text.value, 'application/xml');
        const err = doc.querySelector('parsererror');
        if (err) { setStatus('Not valid XML: ' + err.textContent.split('\n')[0], 'error'); return; }
        const pad = n => '  '.repeat(n);
        const out = [];
        (function walk(node, depth) {
            for (const n of node.childNodes) {
                if (n.nodeType === 1) {
                    const attrs = [...n.attributes].map(a => ` ${a.name}="${a.value.replace(/&/g, '&amp;').replace(/"/g, '&quot;').replace(/</g, '&lt;')}"`).join('');
                    const kids = [...n.childNodes].filter(c => c.nodeType === 1 || (c.nodeType === 3 && c.textContent.trim()) || c.nodeType === 4);
                    if (!kids.length) out.push(`${pad(depth)}<${n.nodeName}${attrs} />`);
                    else if (kids.every(c => c.nodeType !== 1)) {
                        const body = kids.map(c => c.nodeType === 4 ? `<![CDATA[${c.textContent}]]>` : c.textContent.trim().replace(/&/g, '&amp;').replace(/</g, '&lt;')).join('');
                        out.push(`${pad(depth)}<${n.nodeName}${attrs}>${body}</${n.nodeName}>`);
                    } else {
                        out.push(`${pad(depth)}<${n.nodeName}${attrs}>`);
                        walk(n, depth + 1);
                        out.push(`${pad(depth)}</${n.nodeName}>`);
                    }
                }
            }
        })(doc, 0);
        text.value = out.join('\n');
        setStatus('Formatted.');
    }

    function close() {
        if (text.value !== saved && !confirm('Discard your XML changes?')) return;
        overlay.hidden = true;
    }

    async function load() {
        if (!overlay) build();
        overlay.hidden = false;
        text.value = '';
        setStatus('Loading…');
        const r = await fetch(url());
        if (!r.ok) { setStatus(await r.text(), 'error'); return; }
        saved = text.value = (await r.text()).replace(/\r\n/g, '\n');
        setStatus('Saved dashboard loaded.');
        text.focus();
        text.setSelectionRange(0, 0);
        text.scrollTop = 0;
        showPos();
    }

    return {
        open: function (dashboardControl) {
            control = dashboardControl;
            // Offer to save design changes first, so the XML is the current design.
            const saver = control.findExtension('saveDashboard');
            if (saver && saver.ensureDashboardSaved) saver.ensureDashboardSaved(load);
            else load();
        }
    };
})();
