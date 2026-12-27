// Options → Printers (M66): what Printer 1, 2 and 3 in a task mean for each user. A Custom View says only
// "Printer 1"; a run uses the printers of the user it runs as. The printers offered are those of the server's PC,
// as the automation app beside its clock sees them, because that app does the printing.
(function () {
    const send = (...a) => window.intuiMetraDestinations.send(...a), esc = s => window.intuiMetraDestinations.esc(s);
    const box = document.getElementById('printers');
    if (!box) return;
    const same = (a, b) => (a || '').toLowerCase() === (b || '').toLowerCase();

    async function show(user) {
        const url = '/api/tasks/printers' + (user ? '?user=' + encodeURIComponent(user) : '');
        let info;
        try { info = await send('GET', url); }
        catch (e) { box.textContent = e.message; return; }
        const usual = info.available.find(p => p.default);
        const rows = [1, 2, 3].map(n => ({ number: n, printer: '', tray: '', paper: '', ...info.printers.find(p => p.number === n) }));
        box.innerHTML = `${info.app.running ? '' : `<p class="opt-warn">The automation app isn’t running on ${esc(info.pc)}, the server’s PC, so its printers can’t be listed and nothing prints. Start it there: it’s the IntuiMetra icon beside the clock.</p>`}
            <label class="opt-field">Printers of<select name="user"${info.users.length > 1 ? '' : ' disabled'}>${info.users.map(u => `<option value="${esc(u.id)}">${esc(u.name)}</option>`).join('')}</select></label>
            <table class="opt-users"><thead><tr><th>In a task</th><th>Printer</th><th>Tray</th><th>Paper</th></tr></thead><tbody></tbody></table>
            <p class="opt-hint im-printer-note"></p>
            <button type="button" class="opt-button opt-primary">Save printers</button> <span class="opt-hint" role="status"></span>`;
        const who = box.querySelector('[name=user]'), body = box.querySelector('tbody'), said = box.querySelector('[role=status]'), note = box.querySelector('.im-printer-note');
        who.value = info.user.id;
        const list = (label, value, none, choices, titles = {}) => `<select aria-label="${label}"><option value="">${esc(none)}</option>${choices.map(c => `<option value="${esc(c)}">${esc(titles[c] || c)}</option>`).join('')}${value && !choices.some(c => same(c, value)) ? `<option value="${esc(value)}">${esc(value)} (not there now)</option>` : ''}</select>`;
        function draw() {
            body.replaceChildren(...rows.map(r => {
                const tr = document.createElement('tr'), is = info.available.find(p => same(p.name, r.printer));
                const can = info.available.filter(p => !p.asks || same(p.name, r.printer));
                const titles = Object.fromEntries(can.filter(p => p.remote || p.asks).map(p => [p.name, `${p.name} ${p.asks ? '(asks for a file name, so it can’t be used)' : '– only while that computer is connected'}`]));
                tr.innerHTML = `<td>Printer ${r.number}</td><td>${list(`Printer ${r.number}`, r.printer, r.number === 1 ? `The PC’s default printer${usual ? ` (now ${usual.name})` : ''}` : 'Not chosen', can.map(p => p.name), titles)}</td>
                    <td>${list(`Tray for printer ${r.number}`, r.tray, 'As the printer is set up', is?.trays || [])}</td><td>${list(`Paper for printer ${r.number}`, r.paper, 'The file’s own size', is?.papers || [])}</td>`;
                const [printer, tray, paper] = tr.querySelectorAll('select');
                for (const [s, value] of [[printer, r.printer], [tray, r.tray], [paper, r.paper]]) s.value = [...s.options].find(o => same(o.value, value))?.value ?? '';
                tray.disabled = paper.disabled = !r.printer;
                printer.addEventListener('change', () => { Object.assign(r, { printer: printer.value, tray: '', paper: '' }); draw(); body.children[r.number - 1].querySelector('select').focus(); });
                tray.addEventListener('change', () => { r.tray = tray.value; });
                paper.addEventListener('change', () => { r.paper = paper.value; });
                return tr;
            }));
            const wrong = !rows[0].printer && usual && (usual.asks ? 'asks for a file name each time' : usual.remote ? 'belongs to a computer connected by remote desktop' : '');
            note.className = wrong ? 'opt-warn im-printer-note' : 'opt-hint im-printer-note';
            note.textContent = wrong ? `Printer 1 can’t print as it is: the PC’s default printer now, ${usual.name}, ${wrong}. Choose a printer for it.` : '';
        }
        draw();
        who.addEventListener('change', () => show(who.value));
        box.querySelector('button').addEventListener('click', async () => {
            said.className = 'opt-hint'; said.textContent = '';
            try { await send('PUT', url, rows); said.textContent = 'Saved.'; }
            catch (e) { said.className = 'opt-error'; said.textContent = e.message; }
        });
    }
    window.addEventListener('options-section', e => { if (e.detail === 'printers') show(); });
})();
