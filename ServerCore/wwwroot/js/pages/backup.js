// Database backups (P5-13 item 9): make, list, download, upload and restore System.db / Users.db backups.
(function () {
  const { el, button } = Ui;
  const t = (k, v) => I18n.t(k, v);
  const when = d => d ? new Date(d).toLocaleString() : '';

  // Two clicks, no browser dialog: the first arms the button for 4 seconds.
  function armed(btn, label, confirmLabel, action) {
    let on = false;
    btn.addEventListener('click', async () => {
      if (!on) {
        on = true; btn.textContent = confirmLabel; btn.classList.add('btn-danger');
        setTimeout(() => { on = false; btn.textContent = label; btn.classList.remove('btn-danger'); }, 4000);
        return;
      }
      on = false; btn.textContent = label; btn.classList.remove('btn-danger');
      await action();
    });
  }

  Ui.page('backup', function (root, ctx) {
    root.appendChild(el('h1', null, t('nav.backup')));
    root.appendChild(el('p', 'muted', t('bak.intro')));
    const result = el('p', 'action-result');
    function say(text, cls) { result.textContent = text || ''; result.className = 'action-result' + (cls ? ' ' + cls : ''); }

    // ---------- current files + make / upload ----------
    const top = el('section', 'panel');
    top.appendChild(el('h2', null, t('bak.current')));
    const facts = el('dl', 'kv');
    const bar = el('div', 'toolbar');
    const note = el('input', 'filter grow'); note.placeholder = t('bak.note'); note.setAttribute('aria-label', t('bak.note')); note.maxLength = 200;
    const make = button(t('bak.make'), 'btn btn-primary');
    const pick = el('input'); pick.type = 'file'; pick.accept = '.zip'; pick.setAttribute('aria-label', t('bak.uploadPick'));
    const up = button(t('bak.upload'), 'btn');
    bar.append(note, make, el('span', 'muted', t('bak.uploadPick')), pick, up);
    top.append(facts, bar, result);
    root.appendChild(top);

    // ---------- manual backups ----------
    const manualPanel = el('section', 'panel');
    manualPanel.appendChild(el('h2', null, t('bak.manual')));
    manualPanel.appendChild(el('p', 'muted', t('bak.restoreHint')));
    const manualBody = el('tbody');
    manualPanel.appendChild(table(['bak.name', 'bak.created', 'bak.noteCol', 'System.db', 'Users.db', ''], manualBody));
    root.appendChild(manualPanel);

    // ---------- automatic backups ----------
    const autoPanel = el('section', 'panel');
    autoPanel.appendChild(el('h2', null, t('bak.automatic')));
    autoPanel.appendChild(el('p', 'muted', t('bak.autoHint')));
    const autoInfo = el('p', 'log-info');
    const autoBody = el('tbody');
    autoPanel.append(autoInfo, table(['bak.file', 'bak.part', 'bak.time', 'bak.size', ''], autoBody));
    root.appendChild(autoPanel);

    function table(heads, body) {
      const wrap = el('div', 'table-wrap');
      const tb = el('table', 'grid');
      const hr = el('tr');
      for (const h of heads) hr.appendChild(el('th', null, h.startsWith('bak.') ? t(h) : h));
      const thead = el('thead'); thead.appendChild(hr);
      tb.append(thead, body); wrap.appendChild(tb);
      return wrap;
    }
    function size(f) { return f ? Ui.bytes(f.size) : '—'; }

    async function download(kind, name) {
      say(t('bak.downloading', { name }));
      try {
        const b = await Api.blob('api/backup/download?kind=' + encodeURIComponent(kind) + '&name=' + encodeURIComponent(name));
        const a = el('a'); a.href = URL.createObjectURL(b);
        a.download = kind === 'manual' ? 'Zircon-backup-' + name + '.zip' : name;
        document.body.appendChild(a); a.click(); a.remove();
        setTimeout(() => URL.revokeObjectURL(a.href), 60000);
        say(null);
      } catch (err) { say(Api.errorText(err), 'error'); }
    }
    async function restore(kind, name, system, users) {
      say(t('bak.restoring', { name }));
      try {
        const r = await Api.post('api/backup/restore', { kind, name, system, users });
        say(t('bak.restored', { parts: r.restored.join(', '), before: r.before }));
        await load();
      } catch (err) { say(Api.errorText(err), 'error'); }
    }

    let state = '';
    function paint(s) {
      state = s.state;
      facts.textContent = '';
      const fact = (k, v) => facts.append(el('dt', null, t(k)), el('dd', null, v));
      fact('bak.world', t('bak.state.' + s.state));
      fact('bak.folder', s.database.folder);
      fact('bak.systemFile', s.database.system ? size(s.database.system) + ' · ' + when(s.database.system.modified) : t('bak.missing'));
      fact('bak.usersFile', s.database.users ? size(s.database.users) + ' · ' + when(s.database.users.modified) : t('bak.missing'));
      fact('bak.backupFolder', s.backupFolder);
      const stopped = s.state === 'stopped';

      manualBody.textContent = '';
      if (!s.manual.length) { const tr = el('tr'); const td = el('td', 'empty', t('bak.none')); td.colSpan = 6; tr.appendChild(td); manualBody.appendChild(tr); }
      for (const m of s.manual) {
        const tr = el('tr');
        const acts = el('td');
        const dl = button(t('bak.download'), 'btn btn-small');
        dl.addEventListener('click', () => download('manual', m.name));
        acts.appendChild(dl);
        for (const [label, sys, usr, ok] of [['bak.restoreBoth', true, true, m.system && m.users], ['bak.restoreSystem', true, false, m.system], ['bak.restoreUsers', false, true, m.users]]) {
          if (!ok) continue;
          const b = button(t(label), 'btn btn-small');
          b.disabled = !stopped; if (!stopped) b.title = t('bak.stopFirst');
          armed(b, t(label), t('bak.confirmRestore'), () => restore('manual', m.name, sys, usr));
          acts.appendChild(b);
        }
        const del = button(t('bak.delete'), 'btn btn-small');
        armed(del, t('bak.delete'), t('bak.confirmDelete'), async () => {
          try { await Api.post('api/backup/delete', { name: m.name }); say(t('bak.deleted', { name: m.name })); await load(); }
          catch (err) { say(Api.errorText(err), 'error'); }
        });
        acts.appendChild(del);
        tr.append(el('td', 'mono', m.name), el('td', null, when(m.created)), el('td', null, (m.note || '') + (m.by ? ' — ' + m.by : '')),
          el('td', null, size(m.system)), el('td', null, size(m.users)), acts);
        manualBody.appendChild(tr);
      }

      autoBody.textContent = '';
      const sys = s.automatic.system, usr = s.automatic.users;
      autoInfo.textContent = t('bak.autoInfo', { s: sys.total, sb: Ui.bytes(sys.totalBytes), u: usr.total, ub: Ui.bytes(usr.totalBytes) });
      const rows = sys.items.map(f => ({ ...f, kind: 'system' })).concat(usr.items.map(f => ({ ...f, kind: 'users' })))
        .sort((a, b) => new Date(b.time) - new Date(a.time)).slice(0, 200);
      if (!rows.length) { const tr = el('tr'); const td = el('td', 'empty', t('bak.none')); td.colSpan = 5; tr.appendChild(td); autoBody.appendChild(tr); }
      for (const f of rows) {
        const tr = el('tr');
        const acts = el('td');
        const dl = button(t('bak.download'), 'btn btn-small');
        dl.addEventListener('click', () => download(f.kind, f.name));
        const rs = button(t('bak.restore'), 'btn btn-small');
        rs.disabled = !stopped; if (!stopped) rs.title = t('bak.stopFirst');
        armed(rs, t('bak.restore'), t('bak.confirmRestore'), () => restore(f.kind, f.name, f.kind === 'system', f.kind === 'users'));
        acts.append(dl, rs);
        tr.append(el('td', 'mono', f.name), el('td', null, f.kind === 'system' ? 'System.db' : 'Users.db'), el('td', null, when(f.time)), el('td', null, Ui.bytes(f.size)), acts);
        autoBody.appendChild(tr);
      }
    }

    async function load() {
      try { paint(await Api.get('api/backup')); }
      catch (err) { say(Api.errorText(err), 'error'); }
    }

    make.addEventListener('click', async () => {
      make.disabled = true; say(t('bak.making'));
      try { const r = await Api.post('api/backup/create', { note: note.value }); note.value = ''; say(t('bak.made', { name: r.name })); await load(); }
      catch (err) { say(Api.errorText(err), 'error'); }
      make.disabled = false;
    });
    up.addEventListener('click', async () => {
      const file = pick.files && pick.files[0];
      if (!file) { say(t('bak.pickFirst'), 'error'); return; }
      up.disabled = true; say(t('bak.uploading', { name: file.name }));
      try { const r = await Api.upload('api/backup/upload', file); pick.value = ''; say(t('bak.uploaded', { name: r.name })); await load(); }
      catch (err) { say(Api.errorText(err), 'error'); }
      up.disabled = false;
    });

    // The restore buttons follow the world's state (stop it on the dashboard).
    ctx.every(async () => { try { const s = await Api.get('api/backup'); if (s.state !== state) paint(s); } catch { } }, 5000);
    load();
  });
})();
