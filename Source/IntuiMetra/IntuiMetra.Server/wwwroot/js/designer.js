// IntuiMetra designer: the toolbox moves into the top toolbar so the dashboard gets the
// full width. Each group (Common, Maps, Filter, Layout) becomes a run of icon buttons
// after a menu button; clicking one triggers the (hidden) original toolbox item, so
// DevExpress adds the item exactly as before. Undo/redo and sizing stay where they were.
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
                b.title = 'Dashboard menu: save, data sources, title, parameters';
                b.setAttribute('aria-label', 'Dashboard menu');
                b.innerHTML = '<svg viewBox="0 0 24 24" width="20" height="20"><path d="M4 6h16M4 12h16M4 18h16" stroke="currentColor" stroke-width="2" stroke-linecap="round"/></svg>';
                b.addEventListener('click', () => toolbox.menuVisible() ? toolbox.closeMenu() : toolbox.openMenu());
                host.appendChild(b);
            }
        };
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

    const groupLabels = { common: 'Items', maps: 'Maps', filter: 'Filters', layout: 'Layout' };
    // Group names show as tooltips on the separators, to keep the bar short.


    return {
        onBeforeRender: function (control) {
            const toolbox = control.findExtension('toolbox');
            const bar = control.findExtension('designerToolbar');
            if (!toolbox || !bar) return;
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
                // Edit XML sits after undo/redo so a crowded bar never hides it.
                e.items.splice(0, e.items.length, items[0], ...undo, xmlButton(control), ...items.slice(1), ...rest);
            });
        }
    };
})();
