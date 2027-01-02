// IntuiMetra: a small modal dialog for the designer's file commands.
// imDialog({ title, body, buttons, onOpen, validate, beforeClose }) resolves with the pressed
// button's value, or null when cancelled (Esc, Cancel or the close button).
//   validate(value): a message keeps the dialog open and shows it; false keeps it open quietly.
//   beforeClose(): called when cancelled; false keeps the dialog open (to ask about lost changes).
// Dialogs can open over each other: only the top one takes the keyboard (imDialog.isTop(element)).
window.imDialog = function ({ title, body, buttons, onOpen, validate, beforeClose, wide, picker }) {
    return new Promise(resolve => {
        const back = document.createElement('div');
        back.className = 'im-dlg-back';
        const box = document.createElement('div');
        box.className = 'im-dlg' + (wide ? ' im-dlg-wide' : '') + (picker ? ' im-dlg-picker' : '');
        box.tabIndex = -1;
        box.setAttribute('role', 'dialog');
        box.setAttribute('aria-modal', 'true');
        box.setAttribute('aria-label', title);
        box.innerHTML = `<div class="im-dlg-head"><strong></strong><button type="button" class="im-dlg-x" >×</button></div>
                         <div class="im-dlg-body"></div><div class="im-dlg-error" role="alert"></div><div class="im-dlg-foot"></div>`;
        box.querySelector('strong').textContent = title;
        box.querySelector('.im-dlg-x').setAttribute('aria-label', imT('Close'));
        const content = box.querySelector('.im-dlg-body');
        if (typeof body === 'string') content.innerHTML = body; else content.appendChild(body);
        const error = box.querySelector('.im-dlg-error');
        const foot = box.querySelector('.im-dlg-foot');

        const finish = value => {
            document.removeEventListener('keydown', onKey, true);
            imDialog.stack.splice(imDialog.stack.indexOf(box), 1);
            back.remove();
            // Back to where the keyboard was, or at least to the dialog underneath.
            if (before?.isConnected && before !== document.body) before.focus();
            else imDialog.stack[imDialog.stack.length - 1]?.focus();
            resolve(value);
        };
        let busy = false;   // a second press while the first is still being checked or asked about
        const press = async b => {
            if (busy) return;
            busy = true;
            try {
                error.textContent = '';
                if (b.value === null) { if (beforeClose && await beforeClose() === false) return; }
                else if (validate) {
                    const problem = await validate(b.value, content);
                    if (problem === false) return;
                    if (problem) { error.textContent = problem; return; }
                }
                finish(b.value);
            }
            finally { busy = false; }
        };
        const cancel = () => press({ value: null });
        (buttons || [{ text: imT('OK'), value: true, primary: true }]).forEach(b => {
            const el = document.createElement('button');
            el.type = 'button';
            el.textContent = b.text;
            el.className = (b.primary ? 'im-primary' : '') + (b.danger ? ' im-danger' : '');
            el.addEventListener('click', () => press(b));
            foot.appendChild(el);
        });
        const onKey = e => {
            if (!imDialog.isTop(box)) return;
            if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); cancel(); }
            if (e.key === 'Enter' && e.target.tagName !== 'TEXTAREA' && e.target.tagName !== 'BUTTON'
                && !e.target.closest('.im-dlg-list')) {
                const primary = (buttons || []).find(b => b.primary);
                if (primary) { e.preventDefault(); press(primary); }
            }
        };
        box.querySelector('.im-dlg-x').addEventListener('click', cancel);
        document.addEventListener('keydown', onKey, true);
        back.appendChild(box);
        // Typing in a dialog stays there: DevExpress deletes the focused element on the Delete key.
        back.addEventListener('keydown', e => e.stopPropagation());
        const before = document.activeElement;
        document.body.appendChild(back);
        imDialog.stack.push(box);
        box.showError = text => { error.textContent = text || ''; };
        box.close = finish;
        if (onOpen) onOpen(content, box);
        (content.querySelector('[autofocus]') || content.querySelector('input, select, button') || foot.querySelector('.im-primary'))?.focus();
    });
};
imDialog.stack = [];
imDialog.isTop = el => { const top = imDialog.stack[imDialog.stack.length - 1]; return !!top && (top === el || top.contains(el)); };
