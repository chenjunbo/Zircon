// Guild management (P5-1): list, details, settings, members (rank, permissions, leader, remove), add member,
// create and disband. #/guilds/<index> opens a guild directly.
(function () {
  const { el, button, number, dateTime } = Ui;
  const t = (k, v) => I18n.t(k, v);

  function cls(c) { const k = 'class.' + c; const v = t(k); return v === k ? c : v; }
  function perm(p) { const k = 'gld.perm.' + p; const v = t(k); return v === k ? p : v; }

  Ui.page('guilds', function (root, ctx) {
    root.appendChild(el('h1', null, t('nav.guilds')));

    const bar = el('form', 'toolbar search-bar');
    const q = el('input', 'filter');
    q.type = 'search'; q.placeholder = t('gld.search'); q.setAttribute('aria-label', t('gld.search'));
    const go = el('button', 'btn btn-primary', t('acc.searchBtn')); go.type = 'submit';
    bar.append(q, go);
    root.appendChild(bar);

    const listPanel = el('section', 'panel');
    const summary = el('p', 'log-info');
    const wrap = el('div', 'table-wrap');
    const table = el('table', 'grid');
    const hr = el('tr');
    for (const [h, num] of [['gld.name'], ['gld.level', 1], ['gld.members', 1], ['gld.online', 1], ['gld.funds', 1], ['gld.leader'], ['gld.castle']])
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

    // Create a guild
    const createPanel = el('section', 'panel');
    createPanel.appendChild(el('h2', null, t('gld.create')));
    const cForm = el('form', 'toolbar');
    const cName = el('input', 'filter'); cName.placeholder = t('gld.name'); cName.setAttribute('aria-label', t('gld.name'));
    const cLeader = el('input', 'filter'); cLeader.placeholder = t('gld.leaderChar'); cLeader.setAttribute('aria-label', t('gld.leaderChar'));
    const cBtn = el('button', 'btn', t('gld.createBtn')); cBtn.type = 'submit';
    const cResult = el('p', 'action-result');
    cForm.append(cName, cLeader, cBtn);
    createPanel.append(cForm, cResult);
    root.appendChild(createPanel);
    cForm.addEventListener('submit', async e => {
      e.preventDefault();
      cResult.classList.remove('error');
      try {
        const r = await Api.post('api/guilds', { name: cName.value.trim(), leader: cLeader.value.trim() });
        cResult.textContent = t('gld.created', { name: r.name });
        selected = r.index; history.replaceState(null, '', '#/guilds/' + r.index);
        cName.value = ''; cLeader.value = '';
        load(); loadDetail();
      } catch (err) { cResult.classList.add('error'); cResult.textContent = Api.errorText(err); }
    });

    const detail = el('section', 'panel detail');
    detail.hidden = true;
    root.appendChild(Ui.asDialog(detail, () => {
      selected = null; history.replaceState(null, '', '#/guilds');
      root.querySelectorAll('tr.selected').forEach(r => r.classList.remove('selected'));
    }));

    let page = 1;
    let selected = Number((location.hash.match(/^#\/guilds\/(\d+)/) || [])[1]) || null;

    async function load() {
      const params = new URLSearchParams({ q: q.value.trim(), page: String(page), pageSize: '50' });
      try {
        const r = await Api.get('api/guilds?' + params);
        tbody.textContent = '';
        for (const g of r.items) {
          const tr = el('tr');
          tr.tabIndex = 0;
          tr.classList.toggle('selected', selected === g.index);
          tr.append(el('td', 'strong', g.name), el('td', 'num', number(g.level)), el('td', 'num', number(g.members) + ' / ' + number(g.memberLimit)),
            el('td', 'num', number(g.online)), el('td', 'num', number(g.funds)), el('td', null, g.leader || '–'), el('td', null, g.castle ? Names.castle(g.castle) : '–'));
          const open = () => { selected = g.index; for (const x of tbody.children) x.classList.remove('selected'); tr.classList.add('selected'); history.replaceState(null, '', '#/guilds/' + g.index); loadDetail(); };
          tr.addEventListener('click', open);
          tr.addEventListener('keydown', e => { if (e.key === 'Enter') open(); });
          tbody.appendChild(tr);
        }
        if (!r.items.length) { const tr = el('tr'); const td = el('td', 'empty', t('gld.none')); td.colSpan = 7; tr.appendChild(td); tbody.appendChild(tr); }
        const pages = Math.max(1, Math.ceil(r.total / r.pageSize));
        summary.textContent = t('gld.total', { n: number(r.total) });
        pageInfo.textContent = t('acc.page', { p: r.page, n: pages });
        prev.disabled = r.page <= 1;
        next.disabled = r.page >= pages;
      } catch (err) { summary.textContent = Api.errorText(err); tbody.textContent = ''; }
    }

    async function loadDetail(message) {
      if (selected == null) { detail.hidden = true; return; }
      let d;
      try { d = await Api.get('api/guilds/' + selected); }
      catch (err) { detail.hidden = false; detail.textContent = ''; detail.appendChild(el('p', 'action-result error', Api.errorText(err))); return; }
      render(d, message);
    }

    function numberInput(value, min, max, label) {
      const i = el('input', 'filter short'); i.type = 'number'; i.min = String(min); if (max != null) i.max = String(max);
      i.value = String(value); i.setAttribute('aria-label', label); i.title = label;
      return i;
    }

    function render(d, message) {
      const g = d.guild;
      detail.hidden = false;
      detail.textContent = '';
      detail.appendChild(el('h2', null, g.name + (g.castle ? ' · ' + Names.castle(g.castle) : '')));
      const result = el('p', 'action-result', message || '');

      async function call(method, path, payload, okText) {
        result.classList.remove('error');
        try {
          await (method === 'PUT' ? Api.put : Api.post)('api/guilds/' + g.index + path, payload);
          await loadDetail(okText);
          load();
        } catch (err) { result.classList.add('error'); result.textContent = Api.errorText(err); }
      }

      // Settings
      const settings = el('div', 'action-box');
      settings.appendChild(el('h3', null, t('gld.settings')));
      const grid = el('div', 'db-form');
      const field = (label, node) => { const c = el('div', 'db-field'); const l = el('label', null, t(label)); c.append(l, node); grid.appendChild(c); return node; };
      const level = field('gld.level', numberInput(g.level, 1, 1000, t('gld.level')));
      const funds = field('gld.funds', numberInput(g.funds, 0, null, t('gld.funds')));
      const limit = field('gld.memberLimit', numberInput(g.memberLimit, 1, 1000, t('gld.memberLimit')));
      const storage = field('gld.storage', numberInput(d.storageSize, 1, 1000, t('gld.storage')));
      const tax = field('gld.tax', numberInput(d.tax, 0, 100, t('gld.tax')));
      const defRank = field('gld.defaultRank', el('input', 'filter')); defRank.value = d.defaultRank || '';
      const notice = el('textarea', 'filter'); notice.rows = 4; notice.value = d.notice || ''; notice.setAttribute('aria-label', t('gld.notice'));
      const nc = el('div', 'db-field wide'); nc.append(el('label', null, t('gld.notice')), notice); grid.appendChild(nc);
      const save = button(t('gld.save'), 'btn btn-primary');
      save.addEventListener('click', () => call('PUT', '', {
        level: Number(level.value), funds: Number(funds.value), memberLimit: Number(limit.value), storageSize: Number(storage.value),
        tax: Number(tax.value), defaultRank: defRank.value, notice: notice.value,
      }, t('gld.saved')));
      settings.append(grid, save);
      const facts = el('p', 'muted small', t('gld.facts', { total: number(d.totalContribution), daily: number(d.dailyContribution), growth: number(d.dailyGrowth) }));
      settings.appendChild(facts);
      if (g.online) settings.appendChild(el('p', 'muted small', t('gld.onlineHint')));
      detail.appendChild(settings);

      // Members
      detail.appendChild(el('h3', null, t('gld.memberList', { n: d.members.length, m: g.memberLimit })));
      const mw = el('div', 'table-wrap');
      const mt = el('table', 'grid compact');
      const mh = el('tr');
      for (const [h, num] of [['gld.character'], ['acc.cClass'], ['acc.level', 1], ['gld.rank'], ['gld.permissions'], ['gld.contribution', 1], ['gld.joined'], ['acc.status'], ['acc.actions']])
        mh.appendChild(el('th', num ? 'num' : null, t(h)));
      const mhead = el('thead'); mhead.appendChild(mh);
      const mbody = el('tbody');
      for (const m of d.members) {
        const tr = el('tr');
        const nameCell = el('td', 'strong');
        if (m.character) { const a = el('a', null, m.character.name); a.href = '#/characters/' + m.character.index; nameCell.appendChild(a); }
        else nameCell.textContent = m.account || '–';
        const rank = el('input', 'filter short'); rank.value = m.rank || ''; rank.setAttribute('aria-label', t('gld.rank'));
        const permCell = el('td');
        const boxes = [];
        if (m.forced) permCell.appendChild(el('span', 'badge', t('gld.forced')));
        if (m.leader) permCell.appendChild(el('span', 'badge accent', t('gld.perm.Leader')));
        else for (const p of d.permissionNames) {
          const lab = el('label', 'check small');
          const cb = el('input'); cb.type = 'checkbox'; cb.checked = m.permissions.includes(p); cb.value = p;
          boxes.push(cb);
          lab.append(cb, ' ', perm(p));
          permCell.appendChild(lab);
        }
        const st = el('td'); const sb = el('span', 'badges'); if (m.online) sb.appendChild(el('span', 'badge ok', t('acc.online'))); st.appendChild(sb);
        const acts = el('td', 'actions-cell');
        const saveM = button(t('gld.saveMember'), 'btn btn-small');
        saveM.addEventListener('click', () => call('PUT', '/members/' + m.index,
          m.leader ? { rank: rank.value } : { rank: rank.value, permissions: boxes.filter(b => b.checked).map(b => b.value) }, t('gld.memberSaved')));
        acts.appendChild(saveM);
        if (!m.leader) {
          const lead = button(t('gld.makeLeader'), 'btn btn-small');
          Ui.confirmClick(lead, () => call('POST', '/members/' + m.index + '/leader', {}, t('gld.leaderSet')));
          acts.appendChild(lead);
        }
        const rm = button(t('gld.remove'), 'btn btn-small btn-danger');
        Ui.confirmClick(rm, () => call('POST', '/members/' + m.index + '/remove', {}, t('gld.removed')));
        acts.appendChild(rm);
        const rc = el('td'); rc.appendChild(rank);
        tr.append(nameCell, el('td', null, m.character ? cls(m.character.class) : '–'), el('td', 'num', m.character ? number(m.character.level) : '–'),
          rc, permCell, el('td', 'num', number(m.totalContribution)), el('td', null, dateTime(m.joined)), st, acts);
        mbody.appendChild(tr);
      }
      mt.append(mhead, mbody);
      mw.appendChild(mt);
      detail.appendChild(mw);

      const addBox = el('div', 'toolbar');
      const addName = el('input', 'filter'); addName.placeholder = t('gld.addPlaceholder'); addName.setAttribute('aria-label', t('gld.addPlaceholder'));
      const addBtn = button(t('gld.add'));
      // P2-17 ⑥: a forced member cannot leave by themselves (the fork's 强行邀请入会).
      const forced = el('input'); forced.type = 'checkbox';
      const forcedLab = el('label', 'check small'); forcedLab.append(forced, document.createTextNode(t('gld.addForced')));
      forcedLab.title = t('gld.addForcedHint');
      addBtn.addEventListener('click', () => call('POST', '/members', { character: addName.value.trim(), forced: forced.checked }, t('gld.added')));
      addBox.append(addName, forcedLab, addBtn);
      detail.appendChild(addBox);

      // Storage and wars
      detail.appendChild(el('h3', null, t('gld.items', { n: d.items.length, m: d.storageSize })));
      const items = el('p', 'badges');
      for (const i of d.items) items.appendChild(el('span', 'badge', Names.item(i.name) + (i.count > 1 ? ' ×' + number(i.count) : '')));
      if (!d.items.length) items.appendChild(el('span', 'muted', t('gld.noItems')));
      detail.appendChild(items);
      detail.appendChild(el('h3', null, t('gld.wars')));
      const wars = el('p', 'badges');
      for (const w of d.wars) wars.appendChild(el('span', 'badge', w.against + ' · ' + t('gld.remaining', { m: Math.ceil(w.remaining / 60) })));
      if (!d.wars.length) wars.appendChild(el('span', 'muted', t('gld.noWars')));
      detail.appendChild(wars);

      // Disband
      const dBox = el('div', 'action-box');
      dBox.appendChild(el('h3', null, t('gld.disband')));
      const doD = button(t('gld.disbandBtn'), 'btn btn-danger');
      let armed = false, timer = null;
      doD.addEventListener('click', async () => {
        if (!armed) {
          armed = true; doD.textContent = t('acc.confirm2');
          result.classList.add('error'); result.textContent = t('gld.disbandWarning');
          timer = setTimeout(() => { armed = false; doD.textContent = t('gld.disbandBtn'); result.textContent = ''; }, 5000);
          return;
        }
        clearTimeout(timer);
        try {
          await Api.post('api/guilds/' + g.index + '/disband', {});
          selected = null; history.replaceState(null, '', '#/guilds');
          detail.hidden = true; cResult.classList.remove('error'); cResult.textContent = t('gld.disbanded', { name: g.name });
          load();
        } catch (err) { result.classList.add('error'); result.textContent = Api.errorText(err); }
      });
      dBox.append(doD, el('p', 'muted small', t('gld.disbandHint')));
      detail.append(dBox, result);
    }

    bar.addEventListener('submit', e => { e.preventDefault(); page = 1; load(); });
    prev.addEventListener('click', () => { page--; load(); });
    next.addEventListener('click', () => { page++; load(); });

    load();
    loadDetail();
    ctx.every(load, 15000);
  });
})();
