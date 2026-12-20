// Options → Users and Groups (M46): administrators manage users, groups, members and passwords.
// Each change saves straight away (not with the page's Save). The server keeps the rules: always an
// active administrator, no locking yourself out, and owner names unique across users, groups and
// locations.
(function () {
    const $ = id => document.getElementById(id);
    if (!$('userList')) return;
    const api = '/api/manage/directory';
    let dir = null, editing = null, loading = null;

    const levelName = l => ({ ADMIN: 'Administrator', DESIGNER: 'Designer', VIEWER: 'Viewer' })[l] || l;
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
            cell(tr, u.siteId ? sites[u.siteId]?.code ?? '?' : '');
            cell(tr, u.groups.map(g => groups[g]?.code).filter(Boolean).join(', '));
            cell(tr, u.hasPassword ? 'Set' : 'None', u.hasPassword ? '' : 'opt-warn');
            tr.addEventListener('click', () => openUser(u));
            tr.addEventListener('keydown', e => { if (e.key === 'Enter') openUser(u); });
            return tr;
        }));
        const inactive = ofKind.filter(u => !u.active).length;
        const kindName = { central: ' IntuiMetra Central', standard: ' standard' }[kind] || '';
        $('usersMessage').textContent = `${ofKind.length}${kindName} user${ofKind.length === 1 ? '' : 's'}` +
            (inactive ? `, ${inactive} inactive${all ? '' : ' (hidden)'}` : '') + '. Click a user to change it.';

        $('groupList').replaceChildren(...dir.groups.map(g => {
            const tr = document.createElement('tr');
            tr.tabIndex = 0;
            tr.classList.toggle('opt-inactive', !g.active);
            cell(tr, g.code);
            cell(tr, g.name + (g.active ? '' : ' (inactive)'));
            cell(tr, String(g.members.length));
            cell(tr, String(g.ownsViews));
            tr.addEventListener('click', () => openGroup(g));
            tr.addEventListener('keydown', e => { if (e.key === 'Enter') openGroup(g); });
            return tr;
        }));
        $('groupsMessage').textContent = dir.groups.length ? 'Click a group to change it or its members.' : 'No groups yet.';
    }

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
        options($('uSite'), dir.sites, u?.siteId, '(none)');
        options($('uBrand'), dir.brands, u?.brandId != null ? String(u.brandId) : '', '(any)');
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
            login: $('uLogin').value, displayName: $('uName').value, accessLevel: $('uLevel').value,
            siteId: $('uSite').value || null, brandId: $('uBrand').value ? Number($('uBrand').value) : null,
            active: $('uActive').checked, groups: checked($('uGroups')),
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
        $('groupDelete').hidden = !g;
        $('groupError').textContent = '';
        $('groupDialog').showModal();
        $(g ? 'gName' : 'gCode').focus();
    }
    $('groupForm').addEventListener('submit', async e => {
        e.preventDefault();
        const body = { code: $('gCode').value, name: $('gName').value, description: $('gDesc').value || null, active: $('gActive').checked, members: checked($('gMembers')) };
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
