// IntuiMetra Central's additions to the viewer page (M39). Central injects this script; the
// viewer page itself has no Central options, so a browser never shows them. It adds Central's
// options to the page's status bar and passes clicks to Central, which does the work.
(function () {
    window.intuiMetraCentral = true;   // automatic refresh (M36) runs only in Central
    const send = (command, extra) => window.chrome.webview.postMessage(Object.assign({ command }, extra));

    // About: Central can apply licences (shown in Central only; not connected in the spike yet).
    window.intuiMetraAboutExtras = (actions) => {
        const b = document.createElement('button');
        b.type = 'button';
        b.textContent = 'Apply licence…';
        b.title = 'Apply the IntuiMetra or IntuiMetra Central licence in the Licence Server';
        b.addEventListener('click', () => send('applyLicence'));
        actions.append(b);
    };

    function addOptions() {
        const right = document.getElementById('sbRight');
        if (!right || right.querySelector('.sb-central')) return;
        const icon = path => `<svg viewBox="0 0 24 24" width="13" height="13" aria-hidden="true"><path d="${path}" fill="currentColor"/></svg>`;
        const items = [
            ['design', 'Design', 'Design the view shown (IntuiMetra Central)', 'M3 17.3V21h3.7l11-11-3.7-3.7-11 11ZM20.7 7a1 1 0 0 0 0-1.4l-2.3-2.3a1 1 0 0 0-1.4 0l-1.8 1.8 3.7 3.7L20.7 7Z'],
            ['manage', 'Manage views', 'New, delete and review Custom Views', 'M4 5h16v2H4V5Zm0 6h16v2H4v-2Zm0 6h16v2H4v-2Z'],
            ['automation', 'Automation', 'Plan jobs and watch the automation runners', 'M12 2a10 10 0 1 0 0 20 10 10 0 0 0 0-20Zm0 18a8 8 0 1 1 0-16 8 8 0 0 1 0 16Zm.5-13H11v6l5.2 3.2.8-1.3-4.5-2.7V7Z'],
            ['options', 'Options', 'Themes, custom CSS and the loading image', 'M19.4 13a7.5 7.5 0 0 0 0-2l2.1-1.6-2-3.5-2.5 1a7.3 7.3 0 0 0-1.7-1L15 3h-4l-.3 2.9a7.3 7.3 0 0 0-1.7 1l-2.5-1-2 3.5L6.6 11a7.5 7.5 0 0 0 0 2l-2.1 1.6 2 3.5 2.5-1a7.3 7.3 0 0 0 1.7 1L11 21h4l.3-2.9a7.3 7.3 0 0 0 1.7-1l2.5 1 2-3.5-2.1-1.6ZM13 15.5a3.5 3.5 0 1 1 0-7 3.5 3.5 0 0 1 0 7Z'],
        ];
        const group = document.createElement('span');
        group.className = 'sb-central';
        group.style.display = 'inline-flex';
        group.style.alignItems = 'center';
        group.style.gap = '2px';
        for (const [command, text, title, path] of items) {
            const b = document.createElement('button');
            b.type = 'button';
            b.className = 'sb-cmd';
            b.title = title;
            b.innerHTML = icon(path) + '<span></span>';
            b.querySelector('span').textContent = text;
            b.addEventListener('click', () => send(command, { code: window.intuiMetra?.current?.() ?? null }));
            group.append(b);
        }
        const sep = document.createElement('span');
        sep.className = 'sb-sep';
        group.append(sep);
        right.prepend(group);
    }
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', addOptions);
    else addOptions();
})();
