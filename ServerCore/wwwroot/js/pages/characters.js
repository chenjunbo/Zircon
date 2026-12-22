// Character management (replaces CharacterView): search, equipment / bag / storage / skills, level, delete, restore.
// #/characters/<index> opens a character directly (linked from the account page).
(function () {
  const { el, button, number, dateTime } = Ui;
  const t = (k, v) => I18n.t(k, v);

  function cls(c) { const k = 'class.' + c; const v = t(k); return v === k ? c : v; }

  Ui.page('characters', function (root, ctx) {
    root.appendChild(el('h1', null, t('nav.characters')));

    const bar = el('form', 'toolbar search-bar');
    const q = el('input', 'filter');
    q.type = 'search';
    q.placeholder = t('chr.search');
    q.setAttribute('aria-label', t('chr.search'));
    const filter = el('select', 'select');
    filter.setAttribute('aria-label', t('acc.filter'));
    for (const f of ['all', 'active', 'online', 'deleted']) {
      const o = el('option', null, t('chr.f.' + f)); o.value = f; filter.appendChild(o);
    }
    const go = el('button', 'btn btn-primary', t('acc.searchBtn'));
    go.type = 'submit';
    bar.append(q, filter, go);
    root.appendChild(bar);

    const listPanel = el('section', 'panel');
    const summary = el('p', 'log-info');
    const wrap = el('div', 'table-wrap');
    const table = el('table', 'grid');
    const hr = el('tr');
    for (const [h, num] of [['acc.cName'], ['acc.cClass'], ['acc.level', 1], ['chr.account'], ['acc.cMap'], ['acc.lastLogin'], ['acc.status']])
      hr.appendChild(el('th', num ? 'num' : null, t(h)));
    const thead = el('thead'); thead.appendChild(hr);
    const tbody = el('tbody');
    table.append(thead, tbody);
    wrap.appendChild(table);
    const pager = el('div', 'toolbar pager');
    const prev = button(t('acc.prev')), next = button(t('acc.next'));
    const pageInfo = el('span', 'muted');
    pager.append(prev, pageInfo, next);
    listPanel.append(summary, wrap, pager);
    root.appendChild(listPanel);

    const detail = el('section', 'panel detail');
    detail.hidden = true;
    root.appendChild(detail);

    let page = 1;
    let selected = Number((location.hash.match(/^#\/characters\/(\d+)/) || [])[1]) || null;

    function status(c) {
      const span = el('span', 'badges');
      if (c.online) span.appendChild(el('span', 'badge ok', t('acc.online')));
      if (c.deleted) span.appendChild(el('span', 'badge', t('acc.deleted')));
      return span;
    }

    async function load() {
      const params = new URLSearchParams({ q: q.value.trim(), filter: filter.value, page: String(page), pageSize: '50' });
      try {
        const r = await Api.get('api/characters?' + params);
        tbody.textContent = '';
        for (const c of r.items) {
          const tr = el('tr');
          tr.tabIndex = 0;
          tr.classList.toggle('selected', selected === c.index);
          tr.classList.toggle('deleted', c.deleted);
          tr.append(el('td', 'strong', c.name), el('td', null, cls(c.class)), el('td', 'num', number(c.level)),
            el('td', null, c.account || '–'), el('td', null, c.map || '–'), el('td', null, dateTime(c.lastLogin)));
          const st = el('td'); st.appendChild(status(c)); tr.appendChild(st);
          const open = () => { selected = c.index; itemPanel.hidden = true; for (const x of tbody.children) x.classList.remove('selected'); tr.classList.add('selected'); history.replaceState(null, '', '#/characters/' + c.index); loadDetail(); };
          tr.addEventListener('click', open);
          tr.addEventListener('keydown', e => { if (e.key === 'Enter') open(); });
          tbody.appendChild(tr);
        }
        if (!r.items.length) { const tr = el('tr'); const td = el('td', 'empty', t('chr.none')); td.colSpan = 7; tr.appendChild(td); tbody.appendChild(tr); }
        const pages = Math.max(1, Math.ceil(r.total / r.pageSize));
        summary.textContent = t('chr.total', { n: number(r.total) });
        pageInfo.textContent = t('acc.page', { p: r.page, n: pages });
        prev.disabled = r.page <= 1;
        next.disabled = r.page >= pages;
      } catch (err) {
        summary.textContent = Api.errorText(err);
        tbody.textContent = '';
      }
    }

    function kvList(rows) {
      const dl = el('dl', 'kv');
      for (const [k, v] of rows) { dl.appendChild(el('dt', null, t(k))); dl.appendChild(el('dd', null, v == null || v === '' ? '–' : String(v))); }
      return dl;
    }

    // Item editor panel (P1-25): kept across detail reloads so an open editor stays open.
    const itemPanel = el('section', 'panel ie-panel');
    itemPanel.hidden = true;

    function itemTable(items, slotLabel) {
      const tw = el('div', 'table-wrap');
      const tb = el('table', 'grid compact');
      const r = el('tr');
      for (const [h, num] of [[slotLabel], ['chr.item'], ['chr.count', 1], ['chr.itemLevel', 1], ['chr.durability'], ['chr.flags']])
        r.appendChild(el('th', num ? 'num' : null, t(h)));
      const th = el('thead'); th.appendChild(r);
      const body = el('tbody');
      for (const i of items) {
        const tr = el('tr');
        const slot = slotLabel === 'chr.slotEquip' ? (t('slot.' + i.slot) === 'slot.' + i.slot ? i.slot : t('slot.' + i.slot)) : i.slot;
        const nameCell = el('td', 'strong');
        const edit = el('a', null, i.name); edit.href = '#'; edit.title = t('ie.edit');
        edit.addEventListener('click', e => { e.preventDefault(); itemPanel.scrollIntoView({ block: 'nearest' }); ItemEditor.open(itemPanel, i.index, () => loadDetail()); });
        nameCell.appendChild(edit);
        tr.append(el('td', 'muted', slot), nameCell, el('td', 'num', number(i.count)), el('td', 'num', number(i.level)),
          el('td', 'mono', i.durability || '–'));
        const f = el('td'); const b = el('span', 'badges');
        if (i.bound) b.appendChild(el('span', 'badge', t('chr.bound')));
        if (i.addedStats) b.appendChild(el('span', 'badge accent', t('chr.addedStats', { n: i.addedStats })));
        f.appendChild(b); tr.appendChild(f);
        body.appendChild(tr);
      }
      if (!items.length) { const tr = el('tr'); const td = el('td', 'empty', t('chr.noItems')); td.colSpan = 6; tr.appendChild(td); body.appendChild(tr); }
      tb.append(th, body);
      tw.appendChild(tb);
      return tw;
    }

    async function loadDetail(message) {
      if (selected == null) { detail.hidden = true; return; }
      let d;
      try { d = await Api.get('api/characters/' + selected); }
      catch (err) { detail.hidden = false; detail.textContent = ''; detail.appendChild(el('p', 'action-result error', Api.errorText(err))); return; }
      render(d, message);
    }

    function render(d, message) {
      const c = d.character;
      detail.hidden = false;
      detail.textContent = '';
      const title = el('h2');
      title.appendChild(document.createTextNode(c.name + ' '));
      title.appendChild(status(c));
      detail.appendChild(title);

      const accLink = el('a', null, c.account || '–');
      accLink.href = '#/accounts';
      const cols = el('div', 'detail-cols');
      cols.appendChild(kvList([
        ['acc.cClass', cls(c.class) + ' · ' + t('gender.' + c.gender)], ['acc.level', number(c.level) + ' / ' + number(d.maxLevel)],
        ['chr.experience', number(d.experience)], ['acc.cMap', c.map], ['chr.location', d.location],
        ['chr.hpmp', number(d.hp) + ' / ' + number(d.mp)],
      ]));
      cols.appendChild(kvList([
        ['chr.account', c.account], ['chr.guild', d.guild], ['chr.partner', d.partner], ['chr.rebirth', number(d.rebirth)],
        ['acc.created', dateTime(d.created)], ['acc.lastLogin', dateTime(c.lastLogin)],
      ]));
      detail.appendChild(cols);

      detail.appendChild(el('h3', null, t('chr.equipment')));
      detail.appendChild(itemTable(d.equipment, 'chr.slotEquip'));
      detail.appendChild(el('h3', null, t('chr.inventory')));
      detail.appendChild(itemTable(d.inventory, 'chr.slot'));
      detail.appendChild(el('h3', null, t('chr.storage')));
      detail.appendChild(itemTable(d.storage, 'chr.slot'));

      detail.appendChild(el('p', 'muted', t('ie.hint')));
      detail.appendChild(itemPanel);

      detail.appendChild(el('h3', null, t('chr.magics')));
      const mags = el('p', 'badges');
      for (const m of d.magics) mags.appendChild(el('span', 'badge', m.name + ' Lv' + m.level));
      if (!d.magics.length) mags.appendChild(el('span', 'muted', t('chr.noMagics')));
      detail.appendChild(mags);

      detail.appendChild(el('h3', null, t('acc.actions')));
      const result = el('p', 'action-result', message || '');
      const actions = el('div', 'actions');

      async function act(path, payload, okText) {
        try {
          await Api.post('api/characters/' + c.index + '/' + path, payload);
          await loadDetail(okText);
          load();
        } catch (err) {
          result.classList.add('error');
          result.textContent = Api.errorText(err);
        }
      }

      if (!c.deleted) {
        const lvBox = el('div', 'action-box');
        lvBox.appendChild(el('h3', null, t('chr.setLevel')));
        const lv = el('input', 'filter');
        lv.type = 'number'; lv.min = '1'; lv.max = String(d.maxLevel); lv.value = String(c.level);
        lv.setAttribute('aria-label', t('acc.level'));
        const doLv = button(t('acc.apply'));
        doLv.addEventListener('click', () => act('level', { level: Number(lv.value) }, t('chr.levelOk')));
        lvBox.append(lv, doLv);
        if (c.online) lvBox.appendChild(el('p', 'muted small', t('chr.levelOnline')));
        actions.appendChild(lvBox);

        const delBox = el('div', 'action-box');
        delBox.appendChild(el('h3', null, t('chr.delete')));
        const doDel = button(t('chr.deleteBtn'), 'btn btn-danger');
        let armed = false, timer = null;
        doDel.disabled = c.online;
        doDel.addEventListener('click', () => {
          if (!armed) {
            armed = true; doDel.textContent = t('acc.confirm2');
            result.classList.add('error'); result.textContent = t('chr.deleteWarning');
            timer = setTimeout(() => { armed = false; doDel.textContent = t('chr.deleteBtn'); result.textContent = ''; }, 5000);
            return;
          }
          clearTimeout(timer);
          act('delete', {}, t('chr.deleted'));
        });
        delBox.appendChild(doDel);
        if (c.online) delBox.appendChild(el('p', 'muted small', t('chr.deleteOnline')));
        actions.appendChild(delBox);

        if (c.online) {
          const kBox = el('div', 'action-box');
          kBox.appendChild(el('h3', null, t('acc.kick')));
          const doKick = button(t('acc.kickBtn'), 'btn btn-danger');
          doKick.addEventListener('click', () => act('kick', {}, t('acc.kickOk')));
          kBox.appendChild(doKick);
          actions.appendChild(kBox);
        }
      } else {
        const rBox = el('div', 'action-box');
        rBox.appendChild(el('h3', null, t('chr.restore')));
        const doR = button(t('chr.restoreBtn'), 'btn btn-primary');
        doR.addEventListener('click', () => act('restore', {}, t('chr.restored')));
        rBox.appendChild(doR);
        actions.appendChild(rBox);
      }
      detail.append(actions, result);
    }

    bar.addEventListener('submit', e => { e.preventDefault(); page = 1; load(); });
    filter.addEventListener('change', () => { page = 1; load(); });
    prev.addEventListener('click', () => { page--; load(); });
    next.addEventListener('click', () => { page++; load(); });

    load();
    loadDetail();
    ctx.every(load, 15000);
  });
})();
