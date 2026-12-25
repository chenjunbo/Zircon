// Diagnostics: per-packet network statistics (on/off, reset) and the user database orphan scan / clean.
(function () {
  const { el, button, number } = Ui;
  const t = (k, v) => I18n.t(k, v);

  Ui.page('diagnostics', function (root, ctx) {
    root.appendChild(el('h1', null, t('nav.diagnostics')));
    const message = el('div', 'notice');
    message.hidden = true;
    root.appendChild(message);
    function say(text, kind) {
      message.hidden = !text;
      message.className = 'notice ' + (kind === 'error' ? 'notice-error' : 'notice-info');
      message.textContent = text || '';
    }

    // ---------- packets ----------
    const packets = el('section', 'panel');
    packets.appendChild(el('h2', null, t('diag.packets')));
    packets.appendChild(el('p', 'muted', t('diag.packetsHint')));
    const bar = el('div', 'toolbar');
    const btnMonitor = button('', 'btn');
    const btnReset = button(t('diag.reset'), 'btn');
    const filter = el('input', 'filter');
    filter.type = 'search'; filter.placeholder = t('diag.filter'); filter.setAttribute('aria-label', t('diag.filter'));
    bar.append(btnMonitor, btnReset, filter);
    const wrap = el('div', 'table-wrap');
    const table = el('table', 'grid compact');
    wrap.appendChild(table);
    packets.append(bar, wrap);
    root.appendChild(packets);

    const COLS = [
      ['name', 'diag.c.name', false], ['count', 'diag.c.count', true], ['totalMs', 'diag.c.totalMs', true], ['averageMs', 'diag.c.averageMs', true],
      ['largestMs', 'diag.c.largestMs', true], ['totalSize', 'diag.c.totalSize', true], ['averageSize', 'diag.c.averageSize', true], ['largestSize', 'diag.c.largestSize', true],
    ];
    let sortKey = 'totalMs', sortDesc = true, last = null, monitor = false;

    function paintPackets() {
      if (!last) return;
      monitor = last.monitor;
      btnMonitor.textContent = monitor ? t('diag.stop') : t('diag.start');
      btnMonitor.className = 'btn' + (monitor ? ' btn-danger' : ' btn-primary');
      const needle = filter.value.trim().toLowerCase();
      const items = last.items.filter(i => !needle || i.name.toLowerCase().includes(needle))
        .sort((a, b) => { const x = a[sortKey], y = b[sortKey]; const r = typeof x === 'string' ? x.localeCompare(y) : x - y; return sortDesc ? -r : r; });
      table.textContent = '';
      const hr = el('tr');
      for (const [key, label, num] of COLS) {
        const th = el('th', num ? 'num' : null);
        const b = button(t(label) + (sortKey === key ? (sortDesc ? ' ↓' : ' ↑') : ''), 'th-sort');
        b.addEventListener('click', () => { if (sortKey === key) sortDesc = !sortDesc; else { sortKey = key; sortDesc = num; } paintPackets(); });
        th.setAttribute('aria-sort', sortKey === key ? (sortDesc ? 'descending' : 'ascending') : 'none');
        th.appendChild(b); hr.appendChild(th);
      }
      const thead = el('thead'); thead.appendChild(hr);
      const tbody = el('tbody');
      for (const i of items) {
        const tr = el('tr');
        tr.title = i.fullName;
        tr.appendChild(el('td', 'mono', i.name));
        tr.appendChild(el('td', 'num', number(i.count)));
        for (const k of ['totalMs', 'averageMs', 'largestMs']) tr.appendChild(el('td', 'num', i[k].toLocaleString(undefined, { maximumFractionDigits: 3 })));
        for (const k of ['totalSize', 'averageSize', 'largestSize']) tr.appendChild(el('td', 'num', Ui.bytes(i[k])));
        tbody.appendChild(tr);
      }
      if (!items.length) {
        const tr = el('tr'); const td = el('td', 'empty', monitor ? t('diag.noPackets') : t('diag.off'));
        td.colSpan = COLS.length; tr.appendChild(td); tbody.appendChild(tr);
      }
      table.append(thead, tbody);
    }

    async function loadPackets() {
      try { last = await Api.get('api/diagnostics/packets'); paintPackets(); }
      catch (err) { table.textContent = ''; say(Api.errorText(err), 'error'); }
    }
    btnMonitor.addEventListener('click', async () => {
      try { last = await Api.post('api/diagnostics/packets/monitor', { enabled: !monitor }); paintPackets(); say(null); }
      catch (err) { say(Api.errorText(err), 'error'); }
    });
    btnReset.addEventListener('click', async () => {
      try { last = await Api.post('api/diagnostics/packets/reset'); paintPackets(); say(t('diag.resetDone')); }
      catch (err) { say(Api.errorText(err), 'error'); }
    });
    filter.addEventListener('input', paintPackets);
    ctx.every(() => { if (monitor) loadPackets(); }, 3000);

    // ---------- maps (decision 10 ④) ----------
    const maps = el('section', 'panel');
    maps.appendChild(el('h2', null, t('diag.maps')));
    maps.appendChild(el('p', 'muted', t('diag.mapsHint')));
    const mbar = el('div', 'toolbar');
    const btnMaps = button(t('diag.refresh'), 'btn');
    const loadedOnly = el('input'); loadedOnly.type = 'checkbox'; loadedOnly.checked = true; loadedOnly.id = 'diag-loaded-only';
    const loadedLabel = el('label', null, t('diag.loadedOnly')); loadedLabel.htmlFor = loadedOnly.id;
    const mfilter = el('input', 'filter');
    mfilter.type = 'search'; mfilter.placeholder = t('diag.filter'); mfilter.setAttribute('aria-label', t('diag.filter'));
    mbar.append(btnMaps, loadedOnly, loadedLabel, mfilter);
    const msummary = el('p', 'log-info');
    const mwrap = el('div', 'table-wrap');
    const mtable = el('table', 'grid compact');
    mwrap.appendChild(mtable);
    maps.append(mbar, msummary, mwrap);
    root.appendChild(maps);
    let lastMaps = null;

    function paintMaps() {
      const r = lastMaps;
      if (!r) return;
      msummary.textContent = t('diag.mapsSummary', {
        loaded: number(r.loadedMaps), total: number(r.totalMaps), copies: number(r.loadedCopies), est: Ui.bytes(r.estimatedBytes),
        managed: Ui.bytes(r.managedBytes), ws: Ui.bytes(r.workingSetBytes), lazy: t(r.lazyLoad ? 'diag.lazyOn' : 'diag.lazyOff'),
      }) + ' ' + (r.lazyLoad && r.unloadIdleMinutes > 0 ? t('diag.autoUnload', { n: r.unloadIdleMinutes }) : t('diag.noAutoUnload'));
      const needle = mfilter.value.trim().toLowerCase();
      const rows = [];
      for (const m of r.items) {
        if (loadedOnly.checked && !m.loaded) continue;
        if (needle && !(m.fileName + ' ' + m.description + ' ' + Names.map(m.description)).toLowerCase().includes(needle)) continue;
        if (!m.copies.length) rows.push({ m, c: null });
        for (const c of m.copies) rows.push({ m, c });
      }
      rows.sort((a, b) => (b.c ? b.c.bytes : -1) - (a.c ? a.c.bytes : -1));
      mtable.textContent = '';
      const hr = el('tr');
      for (const [label, num] of [['diag.m.map', false], ['diag.m.copy', false], ['diag.m.size', true], ['diag.m.cells', true], ['diag.m.players', true],
        ['diag.m.monsters', true], ['diag.m.idle', true], ['diag.m.bytes', true], ['diag.m.unload', false]]) hr.appendChild(el('th', num ? 'num' : null, t(label)));
      const thead = el('thead'); thead.appendChild(hr);
      const tbody = el('tbody');
      for (const { m, c } of rows) {
        const tr = el('tr');
        const mapCell = el('td', null, Names.map(m.description) + ' [' + m.fileName + ']');
        if (Names.original('map', m.description)) mapCell.title = m.description;
        tr.appendChild(mapCell);
        tr.appendChild(el('td', 'mono', c ? (c.instance || t('diag.m.world')) : t('diag.m.notLoaded')));
        tr.appendChild(el('td', 'num', c ? c.width + '×' + c.height : ''));
        tr.appendChild(el('td', 'num', c ? number(c.cells) : ''));
        tr.appendChild(el('td', 'num', c ? number(c.players) : ''));
        tr.appendChild(el('td', 'num', c ? number(c.monsters) : ''));
        tr.appendChild(el('td', 'num', c ? (c.players ? '' : c.idleMinutes.toLocaleString()) : ''));
        tr.appendChild(el('td', 'num', c ? Ui.bytes(c.bytes) : ''));
        const act = el('td');
        if (c && !c.instance) {
          if (c.unloadBlocker) act.appendChild(el('span', 'muted', t('diag.m.keep', { why: (t('diag.why.' + c.unloadBlocker) !== 'diag.why.' + c.unloadBlocker ? t('diag.why.' + c.unloadBlocker) : c.unloadBlocker) })));
          else {
            const b = button(t('diag.m.unloadNow'), 'btn btn-small');
            b.addEventListener('click', async () => {
              b.disabled = true;
              try { lastMaps = await Api.post('api/diagnostics/maps/' + m.index + '/unload'); paintMaps(); say(t('diag.unloaded', { map: Names.map(m.description) })); }
              catch (err) { say(Api.errorText(err), 'error'); b.disabled = false; }
            });
            act.appendChild(b);
          }
        }
        tr.appendChild(act);
        tbody.appendChild(tr);
      }
      if (!rows.length) {
        const tr = el('tr'); const td = el('td', 'empty', t('diag.noMaps'));
        td.colSpan = 9; tr.appendChild(td); tbody.appendChild(tr);
      }
      mtable.append(thead, tbody);
    }
    async function loadMaps() {
      try { lastMaps = await Api.get('api/diagnostics/maps'); paintMaps(); }
      catch (err) { say(Api.errorText(err), 'error'); }
    }
    btnMaps.addEventListener('click', loadMaps);
    loadedOnly.addEventListener('change', paintMaps);
    mfilter.addEventListener('input', paintMaps);

    // ---------- orphans ----------
    const orphans = el('section', 'panel');
    orphans.appendChild(el('h2', null, t('diag.orphans')));
    orphans.appendChild(el('p', 'muted', t('diag.orphansHint')));
    const obar = el('div', 'toolbar');
    const btnScan = button(t('diag.scan'), 'btn btn-primary');
    const btnClean = button(t('diag.clean'), 'btn btn-danger');
    const confirmBox = el('span', 'db-confirm');
    obar.append(btnScan, btnClean, confirmBox);
    const osummary = el('p', 'log-info');
    const owrap = el('div', 'table-wrap');
    const otable = el('table', 'grid compact');
    owrap.appendChild(otable);
    const details = el('details');
    details.appendChild(el('summary', null, t('diag.log')));
    const logPre = el('pre', 'mail-body');
    details.appendChild(logPre);
    orphans.append(obar, osummary, owrap, details);
    root.appendChild(orphans);

    const OCOLS = [['type', 'diag.o.type'], ['parent', 'diag.o.parent'], ['total', 'diag.o.total'], ['linked', 'diag.o.linked'], ['cleanable', 'diag.o.cleanable'],
      ['alreadyTemporary', 'diag.o.alreadyTemporary'], ['missingParent', 'diag.o.missingParent'], ['deletedParent', 'diag.o.deletedParent'],
      ['missingLink', 'diag.o.missingLink'], ['marked', 'diag.o.marked'], ['samples', 'diag.o.samples']];

    function paintOrphans(r) {
      osummary.textContent = t(r.clean ? 'diag.cleanSummary' : 'diag.scanSummary', { rows: number(r.totalRows), n: number(r.cleanable), m: number(r.marked) });
      otable.textContent = '';
      const hr = el('tr');
      for (const [key, label] of OCOLS) hr.appendChild(el('th', key === 'type' || key === 'parent' || key === 'samples' ? null : 'num', t(label)));
      const thead = el('thead'); thead.appendChild(hr);
      const tbody = el('tbody');
      for (const i of r.items) {
        const tr = el('tr');
        if (i.cleanable > 0) tr.classList.add('selected');
        for (const [key] of OCOLS) {
          const text = key === 'parent' ? i.parent + '.' + i.link : key === 'type' || key === 'samples' ? (i[key] || '') : number(i[key]);
          tr.appendChild(el('td', key === 'type' || key === 'parent' ? 'mono' : key === 'samples' ? 'mono' : 'num', text));
        }
        tbody.appendChild(tr);
      }
      otable.append(thead, tbody);
      logPre.textContent = r.log;
    }

    btnScan.addEventListener('click', async () => {
      btnScan.disabled = true;
      try { paintOrphans(await Api.post('api/diagnostics/orphans/scan')); say(null); }
      catch (err) { say(Api.errorText(err), 'error'); }
      finally { btnScan.disabled = false; }
    });
    btnClean.addEventListener('click', () => {
      confirmBox.textContent = '';
      confirmBox.appendChild(document.createTextNode(t('diag.cleanConfirm') + ' '));
      const yes = button(t('diag.clean'), 'btn btn-danger btn-small');
      const no = button(t('db.cancel'), 'btn btn-small');
      no.addEventListener('click', () => { confirmBox.textContent = ''; });
      yes.addEventListener('click', async () => {
        confirmBox.textContent = '';
        try { const r = await Api.post('api/diagnostics/orphans/clean', { confirm: true }); paintOrphans(r); say(t('diag.cleanDone', { n: number(r.marked) })); }
        catch (err) { say(Api.errorText(err), 'error'); }
      });
      confirmBox.append(yes, no);
      yes.focus();
    });

    loadPackets();
    loadMaps();
  });
})();
