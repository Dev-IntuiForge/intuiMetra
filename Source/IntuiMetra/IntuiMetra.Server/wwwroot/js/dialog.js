// IntuiMetra: a small modal dialog for the designer's file commands.
// imDialog({ title, body, buttons, onOpen, validate }) resolves with the pressed button's
// value, or null when cancelled (Esc, Cancel or the close button).
window.imDialog = function ({ title, body, buttons, onOpen, validate, wide, picker }) {
    return new Promise(resolve => {
        const back = document.createElement('div');
        back.className = 'im-dlg-back';
        const box = document.createElement('div');
        box.className = 'im-dlg' + (wide ? ' im-dlg-wide' : '') + (picker ? ' im-dlg-picker' : '');
        box.setAttribute('role', 'dialog');
        box.setAttribute('aria-modal', 'true');
        box.setAttribute('aria-label', title);
        box.innerHTML = `<div class="im-dlg-head"><strong></strong><button type="button" class="im-dlg-x" aria-label="Close">×</button></div>
                         <div class="im-dlg-body"></div><div class="im-dlg-error" role="alert"></div><div class="im-dlg-foot"></div>`;
        box.querySelector('strong').textContent = title;
        const content = box.querySelector('.im-dlg-body');
        if (typeof body === 'string') content.innerHTML = body; else content.appendChild(body);
        const error = box.querySelector('.im-dlg-error');
        const foot = box.querySelector('.im-dlg-foot');

        const finish = value => {
            document.removeEventListener('keydown', onKey, true);
            back.remove();
            resolve(value);
        };
        const press = async b => {
            if (b.value !== null && validate) {
                error.textContent = '';
                const problem = await validate(b.value, content);
                if (problem) { error.textContent = problem; return; }
            }
            finish(b.value);
        };
        (buttons || [{ text: 'OK', value: true, primary: true }]).forEach(b => {
            const el = document.createElement('button');
            el.type = 'button';
            el.textContent = b.text;
            el.className = (b.primary ? 'im-primary' : '') + (b.danger ? ' im-danger' : '');
            el.addEventListener('click', () => press(b));
            foot.appendChild(el);
        });
        const onKey = e => {
            if (e.key === 'Escape') { e.stopPropagation(); finish(null); }
            if (e.key === 'Enter' && e.target.tagName !== 'TEXTAREA' && e.target.tagName !== 'BUTTON'
                && !e.target.closest('.im-dlg-list')) {
                const primary = (buttons || []).find(b => b.primary);
                if (primary) { e.preventDefault(); press(primary); }
            }
        };
        box.querySelector('.im-dlg-x').addEventListener('click', () => finish(null));
        document.addEventListener('keydown', onKey, true);
        back.appendChild(box);
        document.body.appendChild(back);
        box.showError = text => { error.textContent = text || ''; };
        box.close = finish;
        if (onOpen) onOpen(content, box);
        (content.querySelector('[autofocus]') || content.querySelector('input, select, button') || foot.querySelector('.im-primary'))?.focus();
    });
};
