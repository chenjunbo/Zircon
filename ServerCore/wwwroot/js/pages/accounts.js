// Account management (replaces AccountView): search, details, ban, chat ban, flags, password reset, kick.
(function () {
  const { el, button, number, dateTime } = Ui;
  const t = (k, v) => I18n.t(k, v);

  Ui.page('accounts', function (root, ctx) {
    root.appendChild(el('h1', null, t('nav.accounts')));

    // ---- search bar ----
    const bar = el('form', 'toolbar search-bar');
    const q = el('input', 'filter');
    q.type = 'search';
    q.placeholder = t('acc.search');
    q.setAttribute('aria-label', t('acc.search'));
    const filter = el('select', 'select');
    filter.setAttribute('aria-label', t('acc.filter'));
    for (const f of ['all', 'online', 'admin', 'banned', 'chat-banned', 'inactive']) {
      const o = el('option', null, t('acc.f.' + f));
      o.value = f;
      filter.appendChild(o);
    }
    const go = el('button', 'btn btn-primary', t('acc.searchBtn'));
    go.type = 'submit';
    bar.append(q, filter, go);
    root.appendChild(bar);

    // ---- list ----
    const listPanel = el('section', 'panel');
    const summary = el('p', 'log-info');
    const tableWrap = el('div', 'table-wrap');
    const table = el('table', 'grid');
    const head = el('thead');
    const hr = el('tr');
    for (const h of ['acc.email', 'acc.status', 'acc.chars', 'acc.level', 'acc.lastLogin', 'acc.lastIP'])
      hr.appendChild(el('th', h === 'acc.chars' || h === 'acc.level' ? 'num' : null, t(h)));
    head.appendChild(hr);
    const body = el('tbody');
    table.append(head, body);
    tableWrap.appendChild(table);
    const pager = el('div', 'toolbar pager');
    const prev = button(t('acc.prev'));
    const next = button(t('acc.next'));
    const pageInfo = el('span', 'muted');
    pager.append(prev, pageInfo, next);
    listPanel.append(summary, tableWrap, pager);
    root.appendChild(listPanel);

    // ---- details ----
    const detail = el('section', 'panel detail');
    detail.hidden = true;
    root.appendChild(detail);

    let page = 1, selected = Number((location.hash.match(/^#\/accounts\/(\d+)/) || [])[1]) || null, lastList = null;

    function badges(a) {
      const span = el('span', 'badges');
      if (a.online) span.appendChild(el('span', 'badge ok', t('acc.online')));
      if (a.admin) span.appendChild(el('span', 'badge accent', t('acc.admin')));
      if (a.observer) span.appendChild(el('span', 'badge', t('acc.observer')));
      if (a.gmLevel) span.appendChild(el('span', 'badge', t('acc.gm.' + a.gmLevel)));
      if (a.banned) span.appendChild(el('span', 'badge bad', t('acc.banned')));
      if (a.chatBanned) span.appendChild(el('span', 'badge warn', t('acc.chatBanned')));
      if (!a.activated) span.appendChild(el('span', 'badge warn', t('acc.inactive')));
      return span;
    }

    async function load() {
      const params = new URLSearchParams({ q: q.value.trim(), filter: filter.value, page: String(page), pageSize: '50' });
      try {
        const r = await Api.get('api/accounts?' + params);
        lastList = r;
        body.textContent = '';
        for (const a of r.items) {
          const tr = el('tr');
          tr.tabIndex = 0;
          tr.classList.toggle('selected', selected === a.index);
          const email = el('td');
          email.appendChild(el('span', 'strong', a.email));
          tr.appendChild(email);
          const st = el('td');
          st.appendChild(badges(a));
          tr.appendChild(st);
          tr.appendChild(el('td', 'num', number(a.characters)));
          tr.appendChild(el('td', 'num', a.highestLevel ? number(a.highestLevel) : '–'));
          tr.appendChild(el('td', null, dateTime(a.lastLogin)));
          tr.appendChild(el('td', 'mono', a.lastIP || '–'));
          const open = () => { selected = a.index; for (const r2 of body.children) r2.classList.remove('selected'); tr.classList.add('selected'); history.replaceState(null, '', '#/accounts/' + a.index); loadDetail(); };
          tr.addEventListener('click', open);
          tr.addEventListener('keydown', e => { if (e.key === 'Enter') open(); });
          body.appendChild(tr);
        }
        if (!r.items.length) {
          const tr = el('tr');
          const td = el('td', 'empty', t('acc.none'));
          td.colSpan = 6;
          tr.appendChild(td);
          body.appendChild(tr);
        }
        const pages = Math.max(1, Math.ceil(r.total / r.pageSize));
        summary.textContent = t('acc.total', { n: number(r.total) });
        pageInfo.textContent = t('acc.page', { p: r.page, n: pages });
        prev.disabled = r.page <= 1;
        next.disabled = r.page >= pages;
      } catch (err) {
        summary.textContent = Api.errorText(err);
        body.textContent = '';
      }
    }

    function kvList(rows) {
      const dl = el('dl', 'kv');
      for (const [k, v] of rows) { dl.appendChild(el('dt', null, t(k))); dl.appendChild(el('dd', null, v == null || v === '' ? '–' : String(v))); }
      return dl;
    }

    function actionBlock(title) {
      const box = el('div', 'action-box');
      box.appendChild(el('h3', null, t(title)));
      return box;
    }

    async function loadDetail() {
      if (selected == null) { detail.hidden = true; return; }
      let d;
      try { d = await Api.get('api/accounts/' + selected); }
      catch (err) { detail.hidden = false; detail.textContent = ''; detail.appendChild(el('p', 'action-result error', Api.errorText(err))); return; }
      renderDetail(d);
    }

    function renderDetail(d) {
      const a = d.account;
      detail.hidden = false;
      detail.textContent = '';
      const title = el('h2');
      title.appendChild(document.createTextNode(a.email + ' '));
      title.appendChild(badges(a));
      detail.appendChild(title);

      const cols = el('div', 'detail-cols');
      cols.appendChild(kvList([
        ['acc.index', a.index], ['acc.realName', d.realName], ['acc.created', dateTime(a.created)],
        ['acc.creationIP', d.creationIP], ['acc.lastLogin', dateTime(a.lastLogin)], ['acc.lastIP', a.lastIP],
        ['acc.referral', d.referral],
      ]));
      cols.appendChild(kvList([
        ['acc.gold', number(d.gold)], ['acc.gameGold', number(d.gameGold)], ['acc.huntGold', number(d.huntGold)],
        ['acc.storage', number(d.storageSize)],
        ['acc.banUntil', a.banned ? dateTime(a.banExpiry) : null], ['acc.banReason', d.banReason],
        ['acc.chatBanUntil', d.chatBanExpiry ? dateTime(d.chatBanExpiry) : null],
      ]));
      detail.appendChild(cols);

      // characters
      detail.appendChild(el('h3', null, t('acc.characters')));
      const ct = el('table', 'grid compact');
      const chr = el('tr');
      for (const h of ['acc.cName', 'acc.cClass', 'acc.level', 'acc.cMap', 'acc.lastLogin', 'acc.status']) chr.appendChild(el('th', h === 'acc.level' ? 'num' : null, t(h)));
      const cth = el('thead'); cth.appendChild(chr);
      const ctb = el('tbody');
      for (const c of d.characterList) {
        const tr = el('tr');
        tr.classList.toggle('deleted', c.deleted);
        const nameCell = el('td', 'strong');
        const link = el('a', null, c.name);
        link.href = '#/characters/' + c.index;
        nameCell.appendChild(link);
        tr.append(nameCell, el('td', null, t('class.' + c.class)), el('td', 'num', number(c.level)),
          el('td', null, c.map || '–'), el('td', null, dateTime(c.lastLogin)));
        const st = el('td');
        if (c.online) st.appendChild(el('span', 'badge ok', t('acc.online')));
        if (c.deleted) st.appendChild(el('span', 'badge', t('acc.deleted')));
        tr.appendChild(st);
        ctb.appendChild(tr);
      }
      if (!d.characterList.length) { const tr = el('tr'); const td = el('td', 'empty', t('acc.noChars')); td.colSpan = 6; tr.appendChild(td); ctb.appendChild(tr); }
      ct.append(cth, ctb);
      const cw = el('div', 'table-wrap'); cw.appendChild(ct);
      detail.appendChild(cw);

      // actions
      detail.appendChild(el('h3', null, t('acc.actions')));
      const result = el('p', 'action-result');
      const actions = el('div', 'actions');

      async function act(path, payload, okText, after) {
        result.textContent = '';
        try {
          await Api.post('api/accounts/' + a.index + '/' + path, payload);
          result.classList.remove('error');
          result.textContent = okText;
          if (after) after();
          await loadDetail();
          detail.querySelector('.action-result').textContent = okText;
          load();
        } catch (err) {
          result.classList.add('error');
          result.textContent = Api.errorText(err);
        }
      }

      // ban
      const ban = actionBlock('acc.ban');
      if (a.banned) {
        const unban = button(t('acc.unban'));
        unban.addEventListener('click', () => act('unban', {}, t('acc.unbanned')));
        ban.appendChild(unban);
      } else {
        const dur = el('select', 'select');
        dur.setAttribute('aria-label', t('acc.duration'));
        for (const [m, k] of [[60, 'dur.1h'], [1440, 'dur.1d'], [10080, 'dur.7d'], [43200, 'dur.30d'], [0, 'dur.perm']]) {
          const o = el('option', null, t(k)); o.value = String(m); dur.appendChild(o);
        }
        const reason = el('input', 'filter');
        reason.placeholder = t('acc.reason');
        reason.setAttribute('aria-label', t('acc.reason'));
        reason.maxLength = 200;
        const doBan = button(t('acc.banBtn'), 'btn btn-danger');
        doBan.addEventListener('click', () => {
          if (!reason.value.trim()) { result.classList.add('error'); result.textContent = t('acc.needReason'); reason.focus(); return; }
          const m = Number(dur.value);
          act('ban', { minutes: m || null, reason: reason.value.trim() }, t('acc.bannedOk'));
        });
        ban.append(dur, reason, doBan);
      }
      actions.appendChild(ban);

      // chat ban
      const chat = actionBlock('acc.chatBan');
      const cdur = el('select', 'select');
      cdur.setAttribute('aria-label', t('acc.duration'));
      for (const [m, k] of [[10, 'dur.10m'], [60, 'dur.1h'], [1440, 'dur.1d'], [10080, 'dur.7d'], [0, 'dur.lift']]) {
        const o = el('option', null, t(k)); o.value = String(m); cdur.appendChild(o);
      }
      const doChat = button(t('acc.apply'));
      doChat.addEventListener('click', () => act('chat-ban', { minutes: Number(cdur.value) }, t('acc.chatBanOk')));
      chat.append(cdur, doChat);
      actions.appendChild(chat);

      // flags
      const flags = actionBlock('acc.flags');
      const boxes = {};
      for (const f of ['admin', 'observer', 'activated']) {
        const lab = el('label', 'check');
        const cb = el('input'); cb.type = 'checkbox'; cb.checked = !!a[f];
        lab.append(cb, document.createTextNode(' ' + t('acc.flag.' + f)));
        boxes[f] = cb;
        flags.appendChild(lab);
      }
      // decision 13: game master level for admin commands in the game
      const gmLab = el('label', 'check', t('acc.gmLevel') + ' ');
      const gm = el('select', 'select');
      for (let i = 0; i <= 4; i++) { const o = el('option', null, t('acc.gm.' + i)); o.value = String(i); gm.appendChild(o); }
      gm.value = String(a.gmLevel || 0);
      gmLab.appendChild(gm);
      flags.appendChild(gmLab);
      const saveFlags = button(t('acc.save'));
      saveFlags.addEventListener('click', () => act('flags', {
        admin: boxes.admin.checked, observer: boxes.observer.checked, activated: boxes.activated.checked, gmLevel: Number(gm.value),
      }, t('acc.flagsOk')));
      flags.appendChild(saveFlags);
      actions.appendChild(flags);

      // password
      const pw = actionBlock('acc.password');
      const pin = el('input', 'filter');
      pin.type = 'password';
      pin.autocomplete = 'new-password';
      pin.placeholder = t('acc.newPassword');
      pin.setAttribute('aria-label', t('acc.newPassword'));
      const doPw = button(t('acc.resetPw'), 'btn btn-danger');
      let confirmPw = false, pwTimer = null;
      doPw.addEventListener('click', () => {
        if (!pin.value) { result.classList.add('error'); result.textContent = t('acc.needPassword'); pin.focus(); return; }
        if (!confirmPw) {
          confirmPw = true; doPw.textContent = t('acc.confirm');
          result.classList.add('error'); result.textContent = t('acc.pwWarning');
          pwTimer = setTimeout(() => { confirmPw = false; doPw.textContent = t('acc.resetPw'); result.textContent = ''; }, 5000);
          return;
        }
        clearTimeout(pwTimer); confirmPw = false; doPw.textContent = t('acc.resetPw');
        act('password', { password: pin.value }, t('acc.pwOk'), () => { pin.value = ''; });
      });
      pw.append(pin, doPw);
      actions.appendChild(pw);

      // kick
      if (a.online) {
        const kick = actionBlock('acc.kick');
        const doKick = button(t('acc.kickBtn'), 'btn btn-danger');
        doKick.addEventListener('click', () => act('kick', {}, t('acc.kickOk')));
        kick.appendChild(doKick);
        actions.appendChild(kick);
      }

      detail.append(actions, result);
    }

    bar.addEventListener('submit', e => { e.preventDefault(); page = 1; load(); });
    filter.addEventListener('change', () => { page = 1; load(); });
    prev.addEventListener('click', () => { page--; load(); });
    next.addEventListener('click', () => { page++; load(); });

    load();
    if (selected) loadDetail();
    ctx.every(load, 15000);
  });
})();
