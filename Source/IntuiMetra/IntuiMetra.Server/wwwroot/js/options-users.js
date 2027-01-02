// Options → Users and Groups (M46): administrators manage users, groups, members and passwords.
// Each change saves straight away (not with the page's Save). The server keeps the rules: always an
// active administrator, no locking yourself out, and owner names unique across users, groups and
// locations.
(function () {
    const $ = id => document.getElementById(id);
    if (!$('userList')) return;
    const api = '/api/manage/directory';
    let dir = null, editing = null, loading = null;

    const levelName = l => ({ ADMIN: 'Administrator', DESIGNER: 'Designer', VIEWER: imTIn('access', 'Viewer') })[l] || l;
    const say = (text, error) => window.intuiMetraOptions?.say(text, error);

    async function send(method, url, body) {
        const r = await fetch(url, { method, headers: body ? { 'Content-Type': 'application/json' } : {}, body: body ? JSON.stringify(body) : undefined });
        if (!r.ok) throw new Error((await r.json().catch(() => ({}))).error || r.statusText);
        return r.status === 204 ? null : r.json();
    }

    async function load() {
        const r = await fetch(api);
        if (r.status === 403) {
            dir = null;
            const why = (await r.json()).error;
            $('usersMessage').textContent = why; $('groupsMessage').textContent = why;
            $('addUser').disabled = true; $('addGroup').disabled = true;
            $('userList').replaceChildren(); $('groupList').replaceChildren();
            return;
        }
        if (!r.ok) throw new Error(r.statusText);
        dir = await r.json();
        draw();
    }
    const ensure = () => loading ??= load().catch(e => { loading = null; say('Could not load users: ' + e.message, true); });

    function cell(tr, text, cls) {
        const td = document.createElement('td');
        td.textContent = text ?? '';
        if (cls) td.className = cls;
        tr.append(td);
        return td;
    }

    function draw() {
        const sites = Object.fromEntries(dir.sites.map(s => [s.id, s]));
        const groups = Object.fromEntries(dir.groups.map(g => [g.id, g]));
        const all = $('showInactiveUsers').checked;
        const kind = $('userKind').value;   // central (Administrator, Designer) or standard (Viewer), from metra.v_app_user
        const ofKind = dir.users.filter(u => !kind || u.userKind === kind);
        $('userList').replaceChildren(...ofKind.filter(u => all || u.active).map(u => {
            const tr = document.createElement('tr');
            tr.tabIndex = 0;
            tr.classList.toggle('opt-inactive', !u.active);
            cell(tr, u.login + (u.id === dir.me ? ' (you)' : ''));
            cell(tr, u.displayName);
            cell(tr, levelName(u.accessLevel) + (u.active ? '' : ' (inactive)'));
            // The data the user sees (M50): their own and their groups' scopes. Everything is a
            // mistake for an operational user, so it's flagged, not refused.
            if (u.scopeSites == null) cell(tr, 'All locations', u.active && u.accessLevel !== 'ADMIN' ? 'opt-warn' : '').title =
                u.accessLevel === 'ADMIN' ? 'Administrators see everything in Central only when they switch All data on.' : 'No data scope: this user sees every location. Usually a mistake for a store or area user.';
            else cell(tr, !u.scopeSites.length ? 'Nothing' : u.scopeSites.length <= 3 ? siteCodes(u.scopeSites).join(', ') : `${u.scopeSites.length} locations`, u.scopeSites.length ? '' : 'opt-warn').title = siteCodes(u.scopeSites).join(', ');
            cell(tr, u.groups.map(g => groups[g]?.code).filter(Boolean).join(', '));
            cell(tr, u.hasPassword ? 'Set' : 'None', u.hasPassword ? '' : 'opt-warn');
            tr.addEventListener('click', () => openUser(u));
            tr.addEventListener('keydown', e => { if (e.key === 'Enter') openUser(u); });
            return tr;
        }));
        const inactive = ofKind.filter(u => !u.active).length;
        $('usersMessage').textContent = (kind === 'central' ? `IntuiMetra Central users: ${ofKind.length}.` : kind === 'standard' ? `Standard users: ${ofKind.length}.` : `Users: ${ofKind.length}.`)
            + (!inactive ? '' : all ? ` Inactive: ${inactive}.` : ` Inactive: ${inactive} (hidden).`) + ' Click a user to change it.';

        $('groupList').replaceChildren(...dir.groups.map(g => {
            const tr = document.createElement('tr');
            tr.tabIndex = 0;
            tr.classList.toggle('opt-inactive', !g.active);
            cell(tr, g.code);
            cell(tr, g.name + (g.active ? '' : ' (inactive)'));
            cell(tr, String(g.members.length));
            cell(tr, String(g.ownsViews));
            cell(tr, Object.keys(g.scope).length ? describe(sitesOf(Object.fromEntries(Object.entries(g.scope).map(([k, v]) => [k, new Set(v)]))), true) : '');
            tr.addEventListener('click', () => openGroup(g));
            tr.addEventListener('keydown', e => { if (e.key === 'Enter') openGroup(g); });
            return tr;
        }));
        $('groupsMessage').textContent = dir.groups.length ? 'Click a group to change it or its members.' : 'No groups yet.';
    }

    // ---- data scope (M50): one inline drop-down per identifier, the list with check marks ----
    // Relations a location brings with it when checked (the hierarchy, D68).
    const RELATED = ['corporation', 'subsidiary', 'country', 'brand', 'region', 'sector'];

    function scopeEditor(box, scope, summary) {
        const state = Object.fromEntries(dir.identifiers.map(i => [i.key, new Set(scope?.[i.key] ?? [])]));
        const boxes = {};
        const label = i => {
            const picked = i.values.filter(v => state[i.key].has(v.id));
            boxes[i.key].textContent = picked.length ? picked.map(v => v.code).join(', ') : 'Any';
            boxes[i.key].classList.toggle('empty', !picked.length);
            boxes[i.key].title = picked.map(v => `${v.code}: ${v.name}`).join('\n');
        };
        const refresh = () => { dir.identifiers.forEach(label); summary.textContent = describe(sitesOf(state)); };
        box.replaceChildren(...dir.identifiers.map(i => {
            const row = document.createElement('div');
            row.className = 'opt-scope-row';
            const name = document.createElement('span');
            name.textContent = i.caption;
            const dd = document.createElement('div');
            dd.className = 'opt-dd';
            const b = document.createElement('button');
            b.type = 'button'; b.className = 'opt-dd-box'; b.setAttribute('aria-haspopup', 'listbox'); b.setAttribute('aria-label', i.caption);
            boxes[i.key] = b;
            const panel = document.createElement('div');
            panel.className = 'opt-dd-panel'; panel.hidden = true;
            const filter = document.createElement('input');
            filter.type = 'search'; filter.placeholder = 'Filter'; filter.className = 'opt-dd-filter';
            panel.append(...(i.values.length > 8 ? [filter] : []), ...i.values.map(v => {
                const l = document.createElement('label');
                const c = document.createElement('input');
                c.type = 'checkbox'; c.value = v.id; c.checked = state[i.key].has(v.id);
                c.addEventListener('change', () => {
                    if (c.checked) state[i.key].add(v.id); else state[i.key].delete(v.id);
                    // Checking a location checks its related identifiers (Jeff: the default), and those of
                    // every location already checked: across identifiers all must match, so one location's
                    // sector alone would drop the others.
                    if (i.key === 'site' && c.checked) state.site.forEach(relate);
                    refresh();
                });
                l.dataset.text = `${v.code} ${v.name}`.toLowerCase();
                l.append(c, `${v.code}: ${v.name}`);
                return l;
            }));
            if (!i.values.length) panel.append('None in the datastore.');
            filter.addEventListener('input', () => panel.querySelectorAll('label').forEach(l => { l.hidden = !l.dataset.text.includes(filter.value.toLowerCase()); }));
            b.addEventListener('click', () => {
                const open = panel.hidden;
                box.querySelectorAll('.opt-dd-panel').forEach(p => { p.hidden = true; });
                panel.hidden = !open;
                if (open) panel.querySelectorAll('input').forEach(x => { x.checked = x.type === 'checkbox' ? state[i.key].has(x.value) : x.checked; });
                if (open && i.values.length > 8) filter.focus();
            });
            dd.append(b, panel);
            row.append(name, dd);
            return row;
        }));
        function relate(siteId) {
            const s = dir.scopeSites.find(x => x.id === siteId);
            for (const k of RELATED) if (s?.related[k] != null && state[k]) state[k].add(s.related[k]);
        }
        refresh();
        return {
            value: () => Object.fromEntries(Object.entries(state).filter(([, v]) => v.size).map(([k, v]) => [k, [...v]])),
            seed: siteId => { state.site.add(siteId); relate(siteId); refresh(); },
        };
    }
    // Close an open drop-down on a click elsewhere or Escape (Escape would otherwise close the dialog).
    document.addEventListener('click', e => { if (!e.target.closest('.opt-dd')) document.querySelectorAll('.opt-dd-panel').forEach(p => { p.hidden = true; }); });
    document.addEventListener('keydown', e => {
        const open = [...document.querySelectorAll('.opt-dd-panel')].find(p => !p.hidden);
        if (e.key === 'Escape' && open) { e.preventDefault(); e.stopPropagation(); open.hidden = true; open.previousSibling.focus(); }
    }, true);

    // The sites one scope covers (as metra.principal_sites): any checked value within an identifier,
    // every identifier given. null = no scope.
    function sitesOf(state) {
        const keys = Object.keys(state).filter(k => state[k].size);
        if (!keys.length) return null;
        return dir.scopeSites.filter(s => keys.every(k => k === 'site' ? state.site.has(s.id) : state[k].has(s.related[k]))).map(s => s.id);
    }
    function siteCodes(ids) {
        const code = Object.fromEntries(dir.sites.map(s => [s.id, s.code]));
        return ids.map(id => code[id] ?? '?');
    }
    function describe(ids, short) {
        if (ids == null) return 'No scope of its own.';
        if (!ids.length) return 'Matches no location: nothing to see.';
        if (short) return ids.length === 1 ? `1 location: ${siteCodes(ids)[0]}` : `${ids.length} locations: ${siteCodes(ids).join(', ')}`;
        return ids.length === 1 ? `Covers 1 location: ${siteCodes(ids)[0]}.` : `Covers ${ids.length} locations: ${siteCodes(ids).join(', ')}.`;
    }
    let userScope = null, groupScope = null;

    function checks(box, items, chosen) {
        box.replaceChildren(...items.map(i => {
            const l = document.createElement('label');
            l.className = 'opt-check';
            const c = document.createElement('input');
            c.type = 'checkbox'; c.value = i.id; c.checked = chosen.includes(i.id);
            l.append(c, ' ' + i.label);
            return l;
        }));
        if (!items.length) box.textContent = 'None yet.';
    }
    const checked = box => [...box.querySelectorAll('input:checked')].map(c => c.value);

    function options(select, items, value, blank) {
        select.replaceChildren(new Option(blank, ''), ...items.map(i => new Option(`${i.code}: ${i.name}`, i.id)));
        select.value = value ?? '';
    }

    // ---- a user ----
    function openUser(u) {
        editing = u;
        const isNew = !u, me = u && u.id === dir.me;
        $('userTitle').textContent = isNew ? 'Add user' : `User ${u.login}`;
        $('uLogin').value = u?.login ?? '';
        $('uName').value = u?.displayName ?? '';
        $('uLevel').value = u?.accessLevel ?? 'VIEWER';
        $('uLevel').disabled = me;
        $('uLanguage').replaceChildren(new Option('The site’s', ''), ...dir.languages.map(l => new Option(l.name, l.code)));
        $('uLanguage').value = u?.language ?? '';
        userScope = scopeEditor($('uScope'), u?.scope, $('uScopeSummary'));
        // A new user starts at this PC's location with its related identifiers checked (Jeff).
        if (isNew && dir.hereSiteId) userScope.seed(dir.hereSiteId);
        $('uActive').checked = u?.active ?? true;
        $('uActive').disabled = me;
        checks($('uGroups'), dir.groups.map(g => ({ id: g.id, label: `${g.code} (${g.name})` })), u?.groups ?? []);
        $('uPasswordNew').hidden = !isNew;
        $('uPasswordEdit').hidden = isNew;
        $('uPassword').value = ''; $('uPassword2').value = '';
        $('uPasswordState').textContent = u?.hasPassword ? 'set' : 'none: this user can\'t sign in until one is set';
        $('uClearPassword').hidden = !u?.hasPassword || me;
        $('userDelete').hidden = isNew || me;
        $('userError').textContent = me ? 'This is you: another administrator can change your access or make you inactive.' : '';
        $('userDialog').showModal();
        $(isNew ? 'uLogin' : 'uName').focus();
    }

    $('userForm').addEventListener('submit', async e => {
        e.preventDefault();
        const body = {
            login: $('uLogin').value, displayName: $('uName').value, accessLevel: $('uLevel').value, language: $('uLanguage').value || null,
            active: $('uActive').checked, groups: checked($('uGroups')), scope: userScope.value(),
            password: editing ? null : $('uPassword').value || null,
        };
        try {
            await send(editing ? 'PUT' : 'POST', editing ? `${api}/users/${encodeURIComponent(editing.id)}` : `${api}/users`, body);
            $('uPassword').value = '';
            $('userDialog').close();
            say(editing ? `Saved ${body.login.trim()}.` : `Added ${body.login.trim()}.`);
            await load();
        } catch (err) { $('userError').textContent = err.message; }
    });
    $('userCancel').addEventListener('click', () => $('userDialog').close());
    $('uSetPassword').addEventListener('click', async () => {
        try {
            await send('PUT', `${api}/users/${encodeURIComponent(editing.id)}/password`, { password: $('uPassword2').value });
            $('uPassword2').value = '';
            $('uPasswordState').textContent = 'set just now';
            $('uClearPassword').hidden = editing.id === dir.me;
            $('userError').textContent = '';
            say(`Password set for ${editing.login}.`);
            await load();
            editing = dir.users.find(x => x.id === editing.id) ?? editing;
        } catch (err) { $('userError').textContent = err.message; }
    });
    $('uPassword2').addEventListener('keydown', e => { if (e.key === 'Enter') { e.preventDefault(); $('uSetPassword').click(); } });
    $('uClearPassword').addEventListener('click', async () => {
        if (!confirm(`Remove ${editing.login}'s password? They can't sign in until a new one is set.`)) return;
        try {
            await send('DELETE', `${api}/users/${encodeURIComponent(editing.id)}/password`);
            $('uPasswordState').textContent = 'none: this user can\'t sign in until one is set';
            $('uClearPassword').hidden = true;
            say(`Password removed for ${editing.login}.`);
            await load();
        } catch (err) { $('userError').textContent = err.message; }
    });
    $('userDelete').addEventListener('click', async () => {
        if (!confirm(`Delete ${editing.login}? This can't be undone. (Making the user inactive keeps their history.)`)) return;
        try {
            await send('DELETE', `${api}/users/${encodeURIComponent(editing.id)}`);
            $('userDialog').close();
            say(`Deleted ${editing.login}.`);
            await load();
        } catch (err) { $('userError').textContent = err.message; }
    });

    // ---- a group ----
    function openGroup(g) {
        editing = g;
        $('groupTitle').textContent = g ? `Group ${g.code}` : 'Add group';
        $('gCode').value = g?.code ?? '';
        $('gName').value = g?.name ?? '';
        $('gDesc').value = g?.description ?? '';
        $('gActive').checked = g?.active ?? true;
        checks($('gMembers'), dir.users.filter(u => u.active || g?.members.includes(u.id))
            .map(u => ({ id: u.id, label: `${u.login} (${u.displayName})` })), g?.members ?? []);
        groupScope = scopeEditor($('gScope'), g?.scope, $('gScopeSummary'));
        $('groupDelete').hidden = !g;
        $('groupError').textContent = '';
        $('groupDialog').showModal();
        $(g ? 'gName' : 'gCode').focus();
    }
    $('groupForm').addEventListener('submit', async e => {
        e.preventDefault();
        const body = { code: $('gCode').value, name: $('gName').value, description: $('gDesc').value || null, active: $('gActive').checked, members: checked($('gMembers')), scope: groupScope.value() };
        try {
            await send(editing ? 'PUT' : 'POST', editing ? `${api}/groups/${encodeURIComponent(editing.id)}` : `${api}/groups`, body);
            $('groupDialog').close();
            say(editing ? `Saved ${body.code.trim()}.` : `Added ${body.code.trim()}.`);
            await load();
        } catch (err) { $('groupError').textContent = err.message; }
    });
    $('groupCancel').addEventListener('click', () => $('groupDialog').close());
    $('groupDelete').addEventListener('click', async () => {
        if (!confirm(`Delete group ${editing.code}? This can't be undone. Its members stay; they just leave the group.`)) return;
        try {
            await send('DELETE', `${api}/groups/${encodeURIComponent(editing.id)}`);
            $('groupDialog').close();
            say(`Deleted ${editing.code}.`);
            await load();
        } catch (err) { $('groupError').textContent = err.message; }
    });

    $('addUser').addEventListener('click', () => dir && openUser(null));
    $('addGroup').addEventListener('click', () => dir && openGroup(null));
    $('showInactiveUsers').addEventListener('change', () => dir && draw());
    $('userKind').addEventListener('change', () => dir && draw());
    window.addEventListener('options-section', e => { if (e.detail === 'users' || e.detail === 'groups') ensure(); });
    if (['users', 'groups'].includes(new URLSearchParams(location.search).get('section'))) ensure();
})();
