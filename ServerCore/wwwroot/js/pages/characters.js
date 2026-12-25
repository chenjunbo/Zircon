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
    const [prev, next] = Ui.pageButtons();
    const pageInfo = el('span', 'muted');
    pager.append(prev, pageInfo, next);
    listPanel.append(summary, wrap, pager);
    root.appendChild(listPanel);

    const detail = el('section', 'panel detail');
    detail.hidden = true;
    root.appendChild(detail);

    let page = 1;
    let selected = Number((location.hash.match(/^#\/characters\/(\d+)/) || [])[1]) || null;

    // Online state as a dot and a word (the same in every list); deleted characters say so.
    function status(c) {
      const span = el('span', 'presence' + (c.online ? ' on' : ''));
      span.appendChild(el('span', 'presence-dot'));
      span.appendChild(document.createTextNode(c.deleted ? t('acc.deleted') : c.online ? t('acc.online') : t('cp.offline')));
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
            el('td', null, c.account || '–'), c.map ? (() => { const td = el('td'); td.appendChild(Ui.dataName('map', c.map)); return td; })() : el('td', null, '–'),
            el('td', 'muted', dateTime(c.lastLogin)));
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

    // Item editor (P1-25) in a pop-up window; it stays open across detail reloads.
    const itemPanel = el('section', 'panel ie-panel');
    itemPanel.hidden = true;
    root.appendChild(Ui.asDialog(itemPanel));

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
        const edit = Ui.dataName('item', i.name, 'a'); edit.href = '#'; edit.title = (edit.title ? edit.title + ' · ' : '') + t('ie.edit');
        edit.addEventListener('click', e => { e.preventDefault(); ItemEditor.open(itemPanel, i.index, () => loadDetail()); });
        nameCell.appendChild(edit);
        tr.append(el('td', 'muted', slot), nameCell, el('td', 'num', number(i.count)), el('td', 'num', number(i.level)),
          el('td', 'mono', i.durability || '–'));
        const f = el('td'); const b = el('span', 'badges');
        if (i.bound) b.appendChild(el('span', 'badge', t('chr.bound')));
        if (i.addedStats) b.appendChild(el('span', 'badge accent', t('chr.addedStats', { n: i.addedStats })));
        f.appendChild(b); tr.appendChild(f);
        body.appendChild(tr);
      }
      if (!items.length) return el('p', 'empty-line', t('chr.noItems'));
      tb.append(th, body);
      tw.appendChild(tb);
      return tw;
    }

    // The equipment as the character wears it: one cell per slot, in a fixed order; fishing gear only when worn.
    const SLOTS = ['Weapon', 'Armour', 'Helmet', 'Necklace', 'BraceletL', 'BraceletR', 'RingL', 'RingR', 'Shoes', 'Amulet', 'Poison', 'Torch',
      'Shield', 'Costume', 'Emblem', 'Flower', 'HorseArmour', 'Hook', 'Float', 'Bait', 'Finder', 'Reel'];
    const FISHING = new Set(['Hook', 'Float', 'Bait', 'Finder', 'Reel']);
    function equipmentGrid(items) {
      const bySlot = new Map(items.map(i => [i.slot, i]));
      const grid = el('div', 'equip-grid');
      const slots = SLOTS.filter(s => !FISHING.has(s) || bySlot.has(s)).concat(items.map(i => i.slot).filter(s => !SLOTS.includes(s)));
      for (const s of slots) {
        const i = bySlot.get(s);
        const cell = el('div', 'equip-cell' + (i ? '' : ' empty'));
        cell.appendChild(el('span', 'equip-slot', t('slot.' + s) === 'slot.' + s ? s : t('slot.' + s)));
        if (i) {
          const a = Ui.dataName('item', i.name, 'a', 'equip-name'); a.href = '#';
          // the whole cell opens the editor (the link keeps it reachable by keyboard)
          a.addEventListener('click', e => e.preventDefault());
          cell.classList.add('clickable');
          cell.addEventListener('click', () => ItemEditor.open(itemPanel, i.index, () => loadDetail()));
          cell.appendChild(a);
          const meta = [t('chr.itemLevel') + ' ' + number(i.level)];
          if (i.durability) meta.push(t('chr.durability') + ' ' + i.durability);
          if (i.bound) meta.push(t('chr.bound'));
          if (i.addedStats) meta.push(t('chr.addedStats', { n: i.addedStats }));
          const m = el('span', 'equip-meta', meta.join(' · ')); m.title = m.textContent; cell.appendChild(m);
        } else cell.appendChild(el('span', 'equip-name', '–'));
        grid.appendChild(cell);
      }
      return grid;
    }

    let tab = 'overview';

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

      // Character card: who, where, and the figures an admin checks first.
      const head = el('header', 'char-head');
      const id = el('div', 'char-id');
      id.append(el('h2', null, c.name), status(c));
      head.appendChild(id);
      const where = el('p', 'char-sub');
      where.append(document.createTextNode(cls(c.class) + ' · ' + t('gender.' + c.gender) + ' · ' + t('acc.level') + ' ' + number(c.level) + ' / ' + number(d.maxLevel) + ' · '));
      where.appendChild(c.map ? Ui.dataName('map', c.map) : document.createTextNode('–'));
      if (d.location) where.appendChild(el('span', 'muted', ' (' + d.location + ')'));
      head.appendChild(where);
      const facts = el('dl', 'facts');
      const fact = (k, v) => { const w = el('div'); w.append(el('dt', null, t(k))); const dd = el('dd'); if (v instanceof Node) dd.appendChild(v); else dd.textContent = v == null || v === '' ? '–' : String(v); w.appendChild(dd); facts.appendChild(w); };
      const accLink = el('a', null, c.account || '–'); accLink.href = '#/accounts';
      fact('chr.experience', number(d.experience));
      fact('chr.hpmp', number(d.hp) + ' / ' + number(d.mp));
      fact('chr.rebirth', number(d.rebirth));
      fact('chr.account', accLink);
      fact('chr.guild', d.guild);
      fact('chr.partner', d.partner);
      fact('acc.created', dateTime(d.created));
      fact('acc.lastLogin', dateTime(c.lastLogin));
      head.appendChild(facts);
      detail.appendChild(head);

      // Tabs keep the page short; the open tab survives a reload of the character.
      const TABS = [['overview', 'chr.tab.overview'], ['items', 'chr.tab.items'], ['skills', 'chr.tab.skills'], ['progress', 'chr.progress'], ['actions', 'acc.actions']];
      const bar = el('div', 'tabs subtabs'); bar.setAttribute('role', 'tablist');
      const panes = {};
      for (const [key, label] of TABS) {
        const b = el('button', 'tab', t(label)); b.type = 'button'; b.setAttribute('role', 'tab');
        b.setAttribute('aria-selected', String(key === tab));
        b.addEventListener('click', () => { tab = key; for (const x of bar.children) x.setAttribute('aria-selected', String(x === b)); for (const k in panes) panes[k].hidden = k !== key; if (key === 'progress' && !panes.progress.dataset.loaded) { panes.progress.dataset.loaded = '1'; CharProgress.load(progressBox, c.index); } });
        bar.appendChild(b);
        panes[key] = el('div', 'tab-pane'); panes[key].hidden = key !== tab;
      }
      detail.appendChild(bar);
      for (const [key] of TABS) detail.appendChild(panes[key]);

      panes.overview.appendChild(el('h3', null, t('chr.equipment')));
      panes.overview.appendChild(equipmentGrid(d.equipment));
      panes.overview.appendChild(el('p', 'hint', t('ie.hint')));

      panes.items.appendChild(el('h3', null, t('chr.inventory') + ' · ' + number(d.inventory.length)));
      panes.items.appendChild(itemTable(d.inventory, 'chr.slot'));
      panes.items.appendChild(el('h3', null, t('chr.storage') + ' · ' + number(d.storage.length)));
      panes.items.appendChild(itemTable(d.storage, 'chr.slot'));
      panes.items.appendChild(el('p', 'hint', t('ie.hint')));

      // Skills: change the level, forget, learn (online or offline; forgetting needs the account offline).
      const skillSay = (text, error) => { let r = panes.skills.querySelector('.skill-result'); if (!r) { r = el('p', 'action-result skill-result'); panes.skills.prepend(r); } r.classList.toggle('error', !!error); r.textContent = text; };
      const skillPane = el('div'); panes.skills.appendChild(skillPane);
      CharAdvanced.skills(skillPane, c.index, skillSay);

      const progressBox = el('div', 'char-progress');
      panes.progress.appendChild(progressBox);
      if (tab === 'progress') { panes.progress.dataset.loaded = '1'; CharProgress.load(progressBox, c.index); }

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

        // profile (offline): name, class, gender, hair, caption, experience, account — the old manager's editable columns
        const pBox = el('div', 'action-box wide');
        pBox.appendChild(el('h3', null, t('chr.profile')));
        const pf = el('div', 'db-form');
        const fld = (label, node) => { const w = el('div', 'db-field'); w.append(el('label', null, t(label)), node); pf.appendChild(w); return node; };
        const pName = fld('chr.name', el('input', 'filter')); pName.value = c.name;
        const sel = (vals, cur, prefix) => { const s = el('select', 'select'); for (const v of vals) { const o = el('option', null, t(prefix + v)); o.value = v; if (v === cur) o.selected = true; s.appendChild(o); } return s; };
        const pClass = fld('acc.class', sel(['Warrior', 'Wizard', 'Taoist', 'Assassin'], c.class, 'class.'));
        const pGender = fld('chr.gender', sel(['Male', 'Female'], c.gender, 'gender.'));
        const pHair = fld('chr.hairType', el('input', 'filter short')); pHair.type = 'number'; pHair.min = '0'; pHair.value = String(d.hairType);
        const pColour = fld('chr.hairColour', el('input')); pColour.type = 'color'; pColour.value = d.hairColour || '#000000';
        const pCaption = fld('chr.caption', el('input', 'filter')); pCaption.value = d.caption || ''; pCaption.maxLength = 25;
        const pExp = fld('chr.experience', el('input', 'filter')); pExp.type = 'number'; pExp.min = '0'; pExp.value = String(d.experience);
        const pAcc = fld('chr.ownerAccount', el('input', 'filter')); pAcc.value = c.account || '';
        const pSave = button(t('ud.save'), 'btn btn-primary');
        pSave.disabled = c.online;
        pSave.addEventListener('click', async () => {
          result.classList.remove('error');
          try {
            if (pName.value.trim() !== c.name) await Api.post('api/characters/' + c.index + '/rename', { name: pName.value.trim() });
            const body = {};
            if (pClass.value !== c.class) body.class = pClass.value;
            if (pGender.value !== c.gender) body.gender = pGender.value;
            if (Number(pHair.value) !== d.hairType || pColour.value.toUpperCase() !== (d.hairColour || '').toUpperCase()) { body.hairType = Number(pHair.value); body.hairColour = pColour.value; }
            if (pCaption.value !== (d.caption || '')) body.caption = pCaption.value;
            if (String(pExp.value) !== String(d.experience)) body.experience = Number(pExp.value);
            if (pAcc.value.trim() && pAcc.value.trim() !== (c.account || '')) body.account = pAcc.value.trim();
            if (Object.keys(body).length) await Api.put('api/characters/' + c.index + '/profile', body);
            await loadDetail(t('ie.saved')); load();
          } catch (err) { result.classList.add('error'); result.textContent = Api.errorText(err); }
        });
        pBox.append(pf, pSave);
        if (c.online) pBox.appendChild(el('p', 'muted small', t('chr.profileOnline')));
        actions.appendChild(pBox);

        // Currencies (the account's, shared by its characters) and items by mail: online or offline.
        const say = (text, error) => { result.classList.toggle('error', !!error); result.textContent = text; };
        if (d.wallet && d.wallet.length && c.account) actions.appendChild(Ui.walletBox(d.wallet, 'api/characters/' + c.index + '/currency',
          async text => { await loadDetail(text); }, text => say(text, true)));
        actions.appendChild(Ui.giftBox(c.name, text => say(text), text => say(text, true)));
        // Where it stands, rebirth / fame / crafting / HP-MP, marriage, hermit points, cooldowns.
        CharAdvanced.actions(actions, c.index, say, async text => { await loadDetail(text); load(); });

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
      panes.actions.append(actions, result);
      if (message && tab !== 'actions') detail.insertBefore(el('p', 'action-result', message), bar);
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
