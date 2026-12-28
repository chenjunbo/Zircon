// Client patch (decision 17 ②): the clean client on the server, uploading files into it, building the Launcher's patch.
(function () {
  const { el, button, number } = Ui;
  const t = (k, v) => I18n.t(k, v);

  Ui.page('patch', function (root, ctx) {
    root.appendChild(el('h1', null, t('nav.patch')));
    root.appendChild(el('p', 'muted', t('patch.intro')));
    const message = el('div', 'notice');
    message.hidden = true;
    root.appendChild(message);
    function say(text, kind) {
      message.hidden = !text;
      message.className = 'notice ' + (kind === 'error' ? 'notice-error' : 'notice-info');
      message.textContent = text || '';
    }

    // ---------- status and build ----------
    const status = el('section', 'panel');
    status.appendChild(el('h2', null, t('patch.status')));
    const facts = el('dl', 'kv');
    const bar = el('div', 'toolbar');
    const btnBuild = button(t('patch.build'), 'btn btn-primary');
    const btnTell = button(t('patch.tell'), 'btn');
    bar.append(btnBuild, btnTell);
    Ui.confirmClick(btnTell, async () => { // P9-13
      try { const r = await Api.post('api/patch/notify', {}); say(t('patch.told', { n: number(r.told), m: number(r.outdated) })); }
      catch (err) { say(Api.errorText(err), 'error'); }
    });
    const progress = el('p', 'log-info');
    const lastBox = el('div');
    status.append(facts, bar, progress, lastBox);
    root.appendChild(status);

    function fact(label, value) { facts.append(el('dt', null, label.startsWith('patch.') ? t(label) : label), el('dd', null, value)); }
    let running = false;

    function paint(s) {
      facts.textContent = '';
      fact('patch.client', s.clientFolder ? s.clientFolder + (s.clientExists ? ' (' + t('patch.nFiles', { n: number(s.clientFiles) }) + ')' : ' — ' + t('patch.missing')) : t('patch.notSet'));
      fact('patch.output', s.outputFolder);
      fact('patch.list', s.list ? t('patch.listInfo', { n: number(s.list.files), size: Ui.bytes(s.list.compressedBytes), when: Ui.dateTime(s.list.written) }) : t('patch.noList'));
      fact('patch.serve', s.serveHttp ? t('patch.serveOn', { url: location.origin + '/patch/' }) : t('patch.serveOff'));
      if (s.serveHttp && s.httpPort > 0) fact('patch.port', t('patch.portInfo', { url: 'http://' + t('patch.serverAddress') + ':' + s.httpPort + '/patch/' }));
      (s.platforms || []).forEach(p => fact(t('patch.platform', { name: p.name }),
        p.folder + (p.exists ? '' : ' — ' + t('patch.missing')) + ' · '
        + (p.files == null ? t('patch.noList') : t('patch.platformInfo', { n: number(p.files), size: Ui.bytes(p.compressedBytes), url: p.url }))));
      running = !!s.running;
      btnBuild.disabled = running || !s.clientExists;
      progress.textContent = running ? t('patch.running', { step: s.running.step }) : '';
      lastBox.textContent = '';
      if (s.last) {
        const l = s.last;
        lastBox.appendChild(el('p', l.error ? 'action-result error' : 'action-result',
          l.error ? t('patch.failed', { msg: l.error }) : t('patch.done', { n: number(l.files), c: number(l.changed.length), r: number(l.removed.length), size: Ui.bytes(l.changedBytes), s: l.seconds, when: Ui.dateTime(l.finished) })));
        (l.platforms || []).forEach(p => lastBox.appendChild(el('p', 'action-result',
          t('patch.platformDone', { name: p.name, n: number(p.files), c: number(p.changed), r: number(p.removed), size: Ui.bytes(p.changedBytes) }))));
        if (l.told !== null && l.told !== undefined) lastBox.appendChild(el('p', 'action-result', t('patch.toldAuto', { n: number(l.told) })));
        if (!l.error && (l.changed.length || l.removed.length)) {
          const d = el('details');
          d.appendChild(el('summary', null, t('patch.changedFiles')));
          const pre = el('pre', 'mail-body');
          pre.textContent = l.changed.map(n => '+ ' + n).concat(l.removed.map(n => '- ' + n)).join('\n');
          d.appendChild(pre);
          lastBox.appendChild(d);
        }
        if (!l.error && l.ignored && l.ignored.length) {
          const d = el('details');
          d.appendChild(el('summary', null, t('patch.ignoredFiles', { n: number(l.ignored.length) })));
          d.appendChild(el('p', 'hint', t('patch.ignoreHint')));
          const pre = el('pre', 'mail-body');
          pre.textContent = l.ignored.join('\n');
          d.appendChild(pre);
          lastBox.appendChild(d);
        }
      }
    }
    async function load() {
      try { paint(await Api.get('api/patch')); }
      catch (err) { say(Api.errorText(err), 'error'); }
    }
    btnBuild.addEventListener('click', async () => {
      btnBuild.disabled = true;
      try { await Api.post('api/patch/build'); say(null); await load(); }
      catch (err) { say(Api.errorText(err), 'error'); btnBuild.disabled = false; }
    });
    ctx.every(() => { if (running) load(); }, 1500);

    // ---------- client files ----------
    const files = el('section', 'panel');
    files.appendChild(el('h2', null, t('patch.files')));
    files.appendChild(el('p', 'muted', t('patch.filesHint')));
    const ubar = el('div', 'toolbar');
    const picker = el('input'); picker.type = 'file'; picker.setAttribute('aria-label', t('patch.pick'));
    const target = el('input', 'filter'); target.placeholder = t('patch.target'); target.setAttribute('aria-label', t('patch.target'));
    const btnUpload = button(t('patch.upload'), 'btn');
    ubar.append(picker, target, btnUpload);
    const fbar = el('div', 'toolbar');
    const filter = el('input', 'filter'); filter.type = 'search'; filter.placeholder = t('diag.filter'); filter.setAttribute('aria-label', t('diag.filter'));
    fbar.appendChild(filter);
    const fsummary = el('p', 'log-info');
    const wrap = el('div', 'table-wrap');
    const table = el('table', 'grid compact');
    wrap.appendChild(table);
    files.append(ubar, fbar, fsummary, wrap);
    root.appendChild(files);

    picker.addEventListener('change', () => { if (picker.files[0] && !target.value) target.value = picker.files[0].name; });
    btnUpload.addEventListener('click', async () => {
      const f = picker.files[0];
      if (!f) { say(t('patch.pickFirst'), 'error'); return; }
      const path = (target.value || f.name).trim();
      btnUpload.disabled = true;
      say(t('patch.uploading', { name: path }));
      try {
        const r = await Api.upload('api/patch/files?path=' + encodeURIComponent(path), f);
        say(t('patch.uploaded', { name: r.name, size: Ui.bytes(r.size) }));
        picker.value = ''; target.value = '';
        loadFiles(); load();
      } catch (err) { say(Api.errorText(err), 'error'); }
      finally { btnUpload.disabled = false; }
    });

    async function loadFiles() {
      let r;
      try { r = await Api.get('api/patch/files?q=' + encodeURIComponent(filter.value.trim())); }
      catch (err) { table.textContent = ''; fsummary.textContent = Api.errorText(err); return; }
      fsummary.textContent = t('patch.fileCount', { n: number(r.total), shown: number(r.items.length) });
      table.textContent = '';
      const hr = el('tr');
      for (const [k, num] of [['patch.c.name', false], ['patch.c.size', true], ['patch.c.modified', false], ['patch.c.action', false]]) hr.appendChild(el('th', num ? 'num' : null, t(k)));
      const thead = el('thead'); thead.appendChild(hr);
      const tbody = el('tbody');
      for (const f of r.items) {
        const tr = el('tr');
        tr.appendChild(el('td', 'mono', f.name));
        tr.appendChild(el('td', 'num', Ui.bytes(f.size)));
        tr.appendChild(el('td', null, Ui.dateTime(f.modified)));
        const td = el('td');
        const del = button(t('patch.delete'), 'btn btn-small');
        let armed = false;
        del.addEventListener('click', async () => {
          if (!armed) { armed = true; del.textContent = t('patch.confirmDelete'); del.classList.add('btn-danger'); setTimeout(() => { armed = false; del.textContent = t('patch.delete'); del.classList.remove('btn-danger'); }, 4000); return; }
          try { await Api.post('api/patch/files/delete', { path: f.name }); say(t('patch.deleted', { name: f.name })); loadFiles(); load(); }
          catch (err) { say(Api.errorText(err), 'error'); }
        });
        td.appendChild(del);
        tr.appendChild(td);
        tbody.appendChild(tr);
      }
      table.append(thead, tbody);
    }
    let timer = null;
    filter.addEventListener('input', () => { clearTimeout(timer); timer = setTimeout(loadFiles, 300); });

    load();
    loadFiles();
  });
})();
