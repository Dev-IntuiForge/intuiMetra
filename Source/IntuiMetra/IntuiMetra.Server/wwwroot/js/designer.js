// IntuiMetra designer: the toolbox moves into the top toolbar so the dashboard gets the
// full width. Each group (Common, Maps, Filter, Layout) becomes a run of icon buttons
// after a menu button; clicking one triggers the (hidden) original toolbox item, so
// DevExpress adds the item exactly as before. File commands (Save, Save As, Open, Delete,
// Settings) come first, then undo/redo and Edit XML; sizing drops into the overflow menu.
window.intuiMetraDesigner = (function () {
    const toolboxItem = type => document.querySelector(`.dx-dashboard-toolbox-item[data-item-type="${type}"]`);
    const readable = name => name.replace(/([a-z])([A-Z])/g, '$1 $2');

    // Toolbar buttons are drawn before the hidden toolbox may exist: copy its icon in when it does.
    function fillIcon(button, type, tries = 0) {
        const svg = toolboxItem(type)?.querySelector('svg');
        if (svg) {
            button.appendChild(svg.cloneNode(true));
            button.title = toolboxItem(type).getAttribute('title') || button.title;
        } else if (tries < 50) {
            setTimeout(() => fillIcon(button, type, tries + 1), 100);
        }
    }

    function itemButton(type, name) {
        return {
            location: 'before',
            name: 'im-item-' + type,
            template: (data, index, element) => {
                const host = element.jquery ? element[0] : element;
                const b = document.createElement('button');
                b.type = 'button';
                b.className = 'im-rb';
                b.title = readable(name);
                b.setAttribute('aria-label', readable(name));
                b.addEventListener('click', () => toolboxItem(type)?.click());
                fillIcon(b, type);
                host.appendChild(b);
            }
        };
    }

    function separator(name, label) {
        return {
            location: 'before',
            name: 'im-sep-' + name,
            template: (data, index, element) => {
                const host = element.jquery ? element[0] : element;
                const s = document.createElement('span');
                s.className = 'im-sep';
                if (label) s.title = label;
                host.appendChild(s);
            }
        };
    }

    function menuButton(toolbox) {
        return {
            location: 'before',
            name: 'im-menu',
            template: (data, index, element) => {
                const host = element.jquery ? element[0] : element;
                const b = document.createElement('button');
                b.type = 'button';
                b.className = 'im-rb im-menu';
                b.title = 'Dashboard menu: data sources, title, currency, parameters, colours';
                b.setAttribute('aria-label', 'Dashboard menu');
                b.innerHTML = '<svg viewBox="0 0 24 24" width="20" height="20"><path d="M4 6h16M4 12h16M4 18h16" stroke="currentColor" stroke-width="2" stroke-linecap="round"/></svg>';
                b.addEventListener('click', () => toolbox.menuVisible() ? toolbox.closeMenu() : toolbox.openMenu());
                host.appendChild(b);
            }
        };
    }

    const icons = {
        save: '<path d="M5 4h11l3 3v13H5z M8 4v5h7V4 M8 20v-6h8v6" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linejoin="round"/>',
        saveAs: '<path d="M4 4h10l3 3v5 M4 4v15h8 M7 4v4h6V4" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linejoin="round"/><path d="M18 14v7M14.5 17.5h7" stroke="currentColor" stroke-width="1.8" stroke-linecap="round"/>',
        open: '<path d="M3 7V5h6l2 2h9v3 M3 7v12h15l3-9H6z" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linejoin="round"/>',
        remove: '<path d="M5 7h14M10 4h4M7 7l1 13h8l1-13M10.5 10.5v6M13.5 10.5v6" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round"/>',
        settings: '<path d="M4 7h9M17 7h3M4 17h3M11 17h9" stroke="currentColor" stroke-width="1.6" stroke-linecap="round"/><circle cx="15" cy="7" r="2" fill="none" stroke="currentColor" stroke-width="1.6"/><circle cx="9" cy="17" r="2" fill="none" stroke="currentColor" stroke-width="1.6"/>'
    };

    function commandButton(name, label, icon, action, text) {
        return {
            location: 'before',
            name: 'im-cmd-' + name,
            template: (data, index, element) => {
                const host = element.jquery ? element[0] : element;
                const b = document.createElement('button');
                b.type = 'button';
                b.className = 'im-rb im-cmd' + (text ? ' im-labelled' : '');
                b.title = label;
                b.setAttribute('aria-label', label);
                b.innerHTML = (icon ? `<svg viewBox="0 0 24 24" width="20" height="20" aria-hidden="true">${icon}</svg>` : '') + (text ? `<span>${text}</span>` : '');
                b.addEventListener('click', action);
                host.appendChild(b);
            }
        };
    }

    function fileButtons() {
        const f = window.intuiMetraFile;
        // IntuiMetra's own and read-only views (M49): Save as only; no Save or Delete.
        if (!f.editable()) {
            const mine = window.intuiMetraView?.isUserDefined;
            return [
                commandButton('saveas', mine ? 'Save as: this view is set read-only, so save a copy to change it' : 'Save as: this view comes with IntuiMetra, so save your own copy to change it', icons.saveAs, f.saveAs, 'Save as…'),
                commandButton('open', 'Open another Custom View', icons.open, f.open),
                commandButton('settings', mine ? 'Settings: Read-only, owners and refresh' : 'Settings: owners and refresh (the name and category come with IntuiMetra)', icons.settings, f.settings, mine ? 'Read-only' : '')
            ];
        }
        return [
            commandButton('save', 'Save (Ctrl+S): users of this view see the change', icons.save, f.save, 'Save'),
            commandButton('saveas', 'Save as: a new Custom View from this design', icons.saveAs, f.saveAs, 'Save as…'),
            commandButton('open', 'Open another Custom View', icons.open, f.open),
            commandButton('delete', 'Delete this Custom View', icons.remove, f.remove),
            commandButton('settings', 'Settings: name, category and owners', icons.settings, f.settings)
        ];
    }

    function xmlButton(control) {
        return {
            location: 'before',
            name: 'im-xml',
            template: (data, index, element) => {
                const host = element.jquery ? element[0] : element;
                const b = document.createElement('button');
                b.type = 'button';
                b.className = 'im-rb im-xml-btn';
                b.title = 'Edit XML (specialist): the saved dashboard definition as text';
                b.setAttribute('aria-label', 'Edit XML');
                b.textContent = '</>';
                b.addEventListener('click', () => window.intuiMetraXml.open(control));
                host.appendChild(b);
            }
        };
    }

    // Back to the viewer: first on the bar, so a narrow window never hides it. In Central it
    // closes the designer window and shows the view in the main window.
    function closeButton() {
        return commandButton('close', 'Close the designer and go back to the viewer (offers to save changes first)',
            '<path d="M15 5l-7 7 7 7" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"/>', () => window.intuiMetraFile.close(), 'Viewer');
    }

    // The field picker (M54): a ready-made query and a few fields, straight to a grid.
    function pickerButton(control) {
        return commandButton('picker', 'Build your own: choose a ready-made query and the fields to show',
            '<path d="M4 5h9M4 10h9M4 15h6" stroke="currentColor" stroke-width="1.6" stroke-linecap="round"/><path d="M17 12v8M13 16h8" stroke="currentColor" stroke-width="1.8" stroke-linecap="round"/>', () => window.intuiMetraPickerGrid.open(control), 'Build your own…');
    }

    const groupLabels = { common: 'Items', maps: 'Maps', filter: 'Filters', layout: 'Layout' };
    // Group names show as tooltips on the separators, to keep the bar short.


    return {
        onBeforeRender: function (control) {
            const toolbox = control.findExtension('toolbox');
            const bar = control.findExtension('designerToolbar');
            if (!toolbox || !bar) return;
            // Our Open and Save As keep the page on the view being designed; DevExpress's own
            // New and Open would load another dashboard without changing the page.
            control.unregisterExtension('createDashboard', 'openDashboard');
            window.intuiMetraFile.attach(control);
            document.documentElement.classList.add('im-ribbon');
            bar.on('preparing', e => {
                const items = [menuButton(toolbox)];
                toolbox.toolboxGroups().forEach(g => {
                    items.push(separator(g.name, groupLabels[g.name] || ''));
                    g.items().forEach(i => items.push(itemButton(i.type || i.name, i.name)));
                });
                items.push(separator('end', ''));
                // Undo/redo sit beside the menu; item sizing drops into the overflow menu
                // (…) when the window is too narrow for everything.
                const named = n => e.items.find(i => i && i.name === n);
                const undo = ['undoButton', 'redoButton'].map(named).filter(Boolean);
                e.items.forEach(i => { if (i && /^(width|height)/.test(i.name)) i.locateInMenu = 'auto'; });
                const rest = e.items.filter(i => !undo.includes(i) && !(i && i.name === 'undoRedoSeparator'));
                // File commands and Edit XML sit at the left so a crowded bar never hides them.
                e.items.splice(0, e.items.length, closeButton(), separator('back', ''), items[0], ...fileButtons(), separator('file', ''),
                    ...undo, ...(window.intuiMetraFile.editable() ? [xmlButton(control)] : []), pickerButton(control), ...items.slice(1), ...rest);
            });
        }
    };
})();
