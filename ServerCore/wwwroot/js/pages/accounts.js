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

    // ---- hunting time for every account (shown when hunting time is limited) ----
    (async () => {
      let s;
      try { s = await Api.get('api/auto-hunt-time'); } catch { return; }
      if (!s.limited) return;
      const box = el('details', 'panel');
      box.appendChild(el('summary', null, t('aht.title')));
      box.appendChild(el('p', 'muted', t('aht.info', { schedule: s.scheduleText, next: s.nextReset ? dateTime(s.nextReset) : '—',
        free: Math.floor(s.freeSeconds / 60), gold: s.goldPerHour ? t('aht.gold', { n: s.goldPerHour }) : t('aht.noGold') })));
      const row = el('div', 'toolbar');
      const mins = el('input', 'filter'); mins.type = 'number'; mins.value = '60'; mins.setAttribute('aria-label', t('aht.addMinutes'));
      const add = button(t('aht.addAll'), 'btn');
      const reset = button(t('aht.resetAll'), 'btn');
      const out = el('span', 'action-result');
      async function all(body) {
        try { const r = await Api.post('api/auto-hunt-time/all', body); out.classList.remove('error'); out.textContent = t('aht.done', { n: r.accounts }); }
        catch (err) { out.classList.add('error'); out.textContent = Api.errorText(err); }
      }
      add.addEventListener('click', () => all({ addSeconds: Math.round(Number(mins.value) * 60) }));
      reset.addEventListener('click', () => all({ reset: true }));
      row.append(el('span', null, t('aht.addMinutes')), mins, add, reset, out);
      box.append(row, el('p', 'muted small', t('aht.hint')));
      bar.after(box);
    })();

    // ---- new account (P9-4) ----
    {
      const box = el('details', 'panel');
      box.append(el('summary', null, t('acc.new')), el('p', 'muted', t('acc.newHint')));
      const form = el('form', 'toolbar');
      const field = (label, type, max) => { const i = el('input', 'filter'); i.type = type; i.maxLength = max; i.placeholder = label; i.setAttribute('aria-label', label); i.autocomplete = 'off'; form.appendChild(i); return i; };
      const mail = field(t('acc.email'), 'email', 50), pass = field(t('acc.newPassword'), 'password', 50), name = field(t('acc.newName'), 'text', 20);
      pass.autocomplete = 'new-password';
      const create = el('button', 'btn btn-primary', t('acc.newBtn')); create.type = 'submit';
      const out = el('p', 'action-result');
      form.appendChild(create); box.append(form, out); bar.after(box);
      form.addEventListener('submit', async e => {
        e.preventDefault(); out.classList.remove('error');
        try {
          const r = await Api.post('api/accounts', { email: mail.value.trim(), password: pass.value, realName: name.value.trim() });
          out.textContent = t('acc.newDone', { email: r.email }); mail.value = pass.value = name.value = '';
          q.value = r.email; bar.requestSubmit();
        } catch (err) { out.classList.add('error'); out.textContent = Api.errorText(err); }
      });
    }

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
    const [prev, next] = Ui.pageButtons();
    const pageInfo = el('span', 'muted');
    pager.append(prev, pageInfo, next);
    listPanel.append(summary, tableWrap, pager);
    root.appendChild(listPanel);

    // ---- blocked devices (P2-17 ⑧): refused after wrong GM passwords ----
    const devPanel = el('section', 'panel');
    devPanel.hidden = true;
    root.appendChild(devPanel);
    async function loadDevices() {
      let r;
      try { r = await Api.get('api/accounts/blocked-devices'); } catch { devPanel.hidden = true; return; }
      devPanel.replaceChildren();
      if (!r.items.length) { devPanel.hidden = true; return; }
      devPanel.hidden = false;
      devPanel.appendChild(el('h2', null, t('acc.devices', { n: r.items.length })));
      devPanel.appendChild(el('p', 'muted', t('acc.devicesHint')));
      const tw = el('div', 'table-wrap'), tb = el('table', 'grid'), hd = el('thead'), th = el('tr'), bd = el('tbody');
      for (const h of ['acc.deviceKey', 'acc.deviceUntil', 'acc.deviceReason', '']) th.appendChild(el('th', null, h ? t(h) : ''));
      hd.appendChild(th);
      for (const d of r.items) {
        const unblock = button(t('acc.deviceUnblock'));
        Ui.confirmClick(unblock, async () => {
          try { await Api.post('api/accounts/blocked-devices/remove', { key: d.key }); } catch { /* gone already */ }
          loadDevices();
        });
        const tdBtn = el('td'); tdBtn.appendChild(unblock);
        const tr = el('tr'); tr.append(el('td', 'mono', d.key), el('td', null, dateTime(d.until)), el('td', null, d.reason || '–'), tdBtn);
        bd.appendChild(tr);
      }
      tb.append(hd, bd); tw.appendChild(tb); devPanel.appendChild(tw);
    }
    loadDevices();

    // ---- details ----
    const detail = el('section', 'panel detail');
    detail.hidden = true;
    // details in a pop-up window; closing it deselects the account (so the list refresh does not open it again)
    root.appendChild(Ui.asDialog(detail, () => {
      selected = null; history.replaceState(null, '', '#/accounts');
      root.querySelectorAll('tr.selected').forEach(r => r.classList.remove('selected'));
    }));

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
        ['acc.gold', number(d.gold)], ['acc.gameGold', number(d.gameGold)], ['acc.huntGold', number(d.huntGold)], ['acc.autoHunt', d.autoHuntSeconds == null ? null : t('acc.autoHuntLeft', { h: Math.floor(d.autoHuntSeconds / 3600), m: Math.floor(d.autoHuntSeconds % 3600 / 60) })],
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
          c.map ? Ui.dataName('map', c.map, 'td') : el('td', null, '–'), el('td', 'muted', dateTime(c.lastLogin)));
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
        reason.placeholder = t('acc.reasonShort'); reason.title = t('acc.reason'); // the full rule as a tooltip: it did not fit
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
      pin.placeholder = t('acc.newPasswordShort'); pin.title = t('acc.newPassword');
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

      // profile: e-mail, real name, birth date, referral (the old manager's editable columns)
      const prof = actionBlock('acc.profile');
      prof.classList.add('span2'); // two columns wide, its four fields two by two: the row beside it no longer stretches to a tall empty box
      const pfm = el('div', 'db-form');
      const fld = (label, node) => { const w = el('div', 'db-field'); w.append(el('label', null, t(label)), node); pfm.appendChild(w); return node; };
      const pMail = fld('acc.email', el('input', 'filter')); pMail.value = a.email || '';
      const pReal = fld('acc.realName', el('input', 'filter')); pReal.value = d.realName || ''; pReal.maxLength = 20;
      const pBirth = fld('acc.birthDate', el('input', 'filter')); pBirth.type = 'date'; pBirth.value = d.birthDate ? String(d.birthDate).slice(0, 10) : '';
      const pRef = fld('acc.referral', el('input', 'filter')); pRef.value = d.referral || ''; pRef.placeholder = t('acc.referralHint');
      const pSave = button(t('ud.save'), 'btn btn-primary');
      pSave.addEventListener('click', async () => {
        const body = {};
        if (pMail.value.trim() !== (a.email || '')) body.email = pMail.value.trim();
        if (pReal.value !== (d.realName || '')) body.realName = pReal.value;
        if (pBirth.value && pBirth.value !== (d.birthDate ? String(d.birthDate).slice(0, 10) : '')) body.birthDate = pBirth.value + 'T00:00:00';
        if (pRef.value.trim() !== (d.referral || '')) body.referral = pRef.value.trim();
        result.classList.remove('error');
        if (!Object.keys(body).length) { result.textContent = t('ie.nothing'); return; }
        try { await Api.put('api/accounts/' + a.index + '/profile', body); await loadDetail(); detail.querySelector('.action-result').textContent = t('ie.saved'); load(); }
        catch (err) { result.classList.add('error'); result.textContent = Api.errorText(err); }
      });
      prof.append(pfm, pSave, el('p', 'muted small', t('acc.profileHint')));
      actions.appendChild(prof);

      // companions (P5-7)
      const comp = actionBlock('cmp.title');
      comp.classList.add('wide');
      const compBody = el('div');
      comp.appendChild(compBody);
      actions.appendChild(comp);
      (async () => {
        try {
          const [list, types] = await Promise.all([Api.get('api/accounts/' + a.index + '/companions'), Api.get('api/lookup/companions')]);
          const giveRow = el('div', 'toolbar');
          const gType = el('select', 'select'); gType.setAttribute('aria-label', t('cmp.type'));
          for (const ty of types) { const o = el('option', null, Names.monster(ty.name) + (ty.available ? '' : ' · ' + t('cmp.locked'))); o.value = String(ty.index); gType.appendChild(o); }
          const gName = el('input', 'filter'); gName.placeholder = t('cmp.newNameShort'); gName.title = t('cmp.newName'); gName.setAttribute('aria-label', t('cmp.newName'));
          const gBtn = button(t('cmp.give'));
          gBtn.addEventListener('click', async () => {
            result.classList.remove('error');
            try { await Api.post('api/accounts/' + a.index + '/companions', { type: gType.value, name: gName.value.trim() }); await loadDetail(); detail.querySelector('.action-result').textContent = t('cmp.given'); }
            catch (err) { result.classList.add('error'); result.textContent = Api.errorText(err); }
          });
          giveRow.append(gType, gName, gBtn);
          compBody.appendChild(giveRow);
          if (!list.length) { compBody.appendChild(el('p', 'muted', t('cmp.none'))); return; }
          for (const c of list) {
            const row = el('div', 'toolbar');
            const nm = el('input', 'filter'); nm.value = c.name; nm.setAttribute('aria-label', t('chr.name'));
            const lv = el('input', 'filter short'); lv.type = 'number'; lv.min = '1'; lv.max = String(c.maxLevel); lv.value = String(c.level); lv.title = t('acc.level'); lv.setAttribute('aria-label', t('acc.level'));
            const ex = el('input', 'filter short'); ex.type = 'number'; ex.min = '0'; ex.value = String(c.experience); ex.title = t('rnk.exp'); ex.setAttribute('aria-label', t('rnk.exp'));
            const hu = el('input', 'filter short'); hu.type = 'number'; hu.min = '0'; hu.max = String(c.maxHunger); hu.value = String(c.hunger); hu.title = t('cmp.hunger'); hu.setAttribute('aria-label', t('cmp.hunger'));
            const save = button(t('ud.save'), 'btn btn-small btn-primary');
            save.addEventListener('click', async () => {
              const body = {};
              if (nm.value.trim() !== c.name) body.name = nm.value.trim();
              if (Number(lv.value) !== c.level) body.level = Number(lv.value);
              if (Number(ex.value) !== c.experience) body.experience = Number(ex.value);
              if (Number(hu.value) !== c.hunger) body.hunger = Number(hu.value);
              result.classList.remove('error');
              try { await Api.put('api/companions/' + c.index, body); result.textContent = t('ie.saved'); }
              catch (err) { result.classList.add('error'); result.textContent = Api.errorText(err); }
            });
            const info = t('cmp.info', { type: c.type ? Names.monster(c.type) : '?', exp: c.maxExperience, hunger: c.maxHunger, items: c.items.length })
              + (c.outWith ? ' · ' + t('cmp.outWith', { name: c.outWith }) : '') + (c.active ? ' · ' + t('gld.online') : '');
            row.append(nm, el('span', 'muted', t('acc.level')), lv, el('span', 'muted', t('rnk.exp')), ex, el('span', 'muted', t('cmp.hunger')), hu, save);
            compBody.append(row, el('p', 'muted small', info));
          }
        } catch (err) { compBody.appendChild(el('p', 'muted', Api.errorText(err))); }
      })();

      // storage, auto-hunt time, horse, guild cooldown, companion unlocks (P5-16 ③)
      (async () => {
        let v;
        try { v = await Api.get('api/accounts/' + a.index + '/advanced'); } catch { return; }
        const box = actionBlock('aa.title');
        const form = el('div', 'db-form');
        const fieldOf = (label, node) => { const w = el('div', 'db-field'); w.append(el('label', null, t(label)), node); form.appendChild(w); return node; };
        const st = fieldOf('aa.storage', el('input', 'filter')); st.type = 'number'; st.min = String(v.minStorageSize); st.max = String(v.maxStorageSize); st.value = String(v.storageSize);
        const at = fieldOf('aa.autoTime', el('input', 'filter')); at.type = 'number'; at.min = '0'; at.value = String(Math.floor(v.autoTimeSeconds / 60));
        const allowanceMinutes = v.autoTimeAllowanceSeconds > 0 ? Math.floor(v.autoTimeAllowanceSeconds / 60) : v.autoTimeAllowanceSeconds;
        const al = fieldOf('aa.allowance', el('input', 'filter')); al.type = 'number'; al.min = '-1'; al.value = String(allowanceMinutes);
        al.title = t('aa.allowanceHint');
        const addT = fieldOf('aa.addTime', el('input', 'filter')); addT.type = 'number'; addT.value = '0';
        const hs = fieldOf('aa.horse', el('select', 'select'));
        for (const h of v.horses) { const o = el('option', null, t('aa.horse.' + h)); o.value = h; if (h === v.horse) o.selected = true; hs.appendChild(o); }
        const save = button(t('ud.save'), 'btn btn-primary');
        save.addEventListener('click', async () => {
          const body = {};
          if (Number(st.value) !== v.storageSize) body.storageSize = Number(st.value);
          if (Number(at.value) !== Math.floor(v.autoTimeSeconds / 60)) body.autoTimeSeconds = Number(at.value) * 60;
          if (Number(al.value) !== allowanceMinutes) body.autoTimeAllowanceSeconds = Number(al.value) > 0 ? Number(al.value) * 60 : Number(al.value);
          if (Number(addT.value)) body.addAutoTimeSeconds = Math.round(Number(addT.value) * 60);
          if (hs.value !== v.horse) body.horse = hs.value;
          if (!Object.keys(body).length) { result.classList.add('error'); result.textContent = t('ca.nothing'); return; }
          try { await Api.put('api/accounts/' + a.index + '/advanced', body); await loadDetail(); const r = detail.querySelector('.action-result'); if (r) r.textContent = t('ie.saved'); }
          catch (err) { result.classList.add('error'); result.textContent = Api.errorText(err); }
        });
        const row1 = el('div', 'button-row'); row1.append(save);
        const facts = el('dl', 'facts');
        if (v.autoTimeLimited) {
          const ah = el('div'); ah.append(el('dt', null, t('aa.autoReset')), el('dd', null, t('aa.autoResetInfo', {
            schedule: v.autoTime.scheduleText, next: v.autoTime.nextReset ? dateTime(v.autoTime.nextReset) : '—',
            last: v.autoTimeLastReset ? dateTime(v.autoTimeLastReset) : '—', gets: Math.floor(v.autoTimeEffectiveAllowance / 60) })));
          facts.appendChild(ah);
        }
        const cd = el('div'); cd.append(el('dt', null, t('aa.guildCooldown')), el('dd', null, v.guildCooldownUntil ? dateTime(v.guildCooldownUntil) : t('aa.noCooldown'))); facts.appendChild(cd);
        const clear = button(t('aa.clearCooldown')); clear.disabled = !v.guildCooldownUntil;
        clear.addEventListener('click', () => act('guild-cooldown/clear', {}, t('aa.cooldownCleared')));
        const resetT = button(t('aa.resetTime')); resetT.hidden = !v.autoTimeLimited;
        resetT.addEventListener('click', async () => {
          try { await Api.put('api/accounts/' + a.index + '/advanced', { resetAutoTime: true }); await loadDetail(); }
          catch (err) { result.classList.add('error'); result.textContent = Api.errorText(err); }
        });
        const row2 = el('div', 'button-row'); row2.append(clear, resetT);
        const comp = el('div', 'db-flags');
        for (const c of v.companions) {
          const lab = el('label', 'check');
          const cb = el('input'); cb.type = 'checkbox'; cb.checked = c.unlocked; cb.disabled = c.available;
          cb.addEventListener('change', async () => {
            try { await Api.post('api/accounts/' + a.index + '/companion-unlocks', { companion: c.index, unlocked: cb.checked }); result.classList.remove('error'); result.textContent = t('aa.unlockOk'); }
            catch (err) { cb.checked = !cb.checked; result.classList.add('error'); result.textContent = Api.errorText(err); }
          });
          lab.append(cb, document.createTextNode(' ' + Names.monster(c.name || '?') + (c.available ? ' ' + t('aa.always') : '')));
          comp.appendChild(lab);
        }
        box.append(form, row1, facts, row2, el('h4', null, t('aa.companions')), comp, el('p', 'muted small', t('aa.hint') + (v.autoTimeLimited ? '' : ' ' + t('aa.autoUnlimited'))));
        actions.insertBefore(box, actions.querySelector('.wallet') ? actions.querySelector('.wallet').closest('.action-box') : null);
      })();

      // currencies: give, take, set (online or offline)
      if (d.wallet && d.wallet.length) actions.appendChild(Ui.walletBox(d.wallet, 'api/accounts/' + a.index + '/currency',
        async text => { await loadDetail(); const r = detail.querySelector('.action-result'); if (r) { r.classList.remove('error'); r.textContent = text; } load(); },
        text => { result.classList.add('error'); result.textContent = text; }));

      // P5-20: game store favourites (the client is told at once when one is taken away).
      const fav = actionBlock('cs.favourites');
      actions.appendChild(fav);
      (async function drawFavourites(note) {
        let f;
        try { f = await Api.get('api/accounts/' + a.index + '/favourites'); } catch (err) { fav.appendChild(el('p', 'action-result error', Api.errorText(err))); return; }
        fav.querySelectorAll(':scope > :not(h3)').forEach(n => n.remove());
        if (!f.favourites.length) fav.appendChild(el('p', 'empty-line', t('cs.noFavourites')));
        else {
          const list = el('div', 'act-rows');
          for (const x of f.favourites) {
            const line = el('div', 'act-row');
            line.appendChild(el('span', null, (x.item ? Names.item(x.item.name) : '#' + x.store) + ' · ' + number(x.price)));
            const rm = button(t('cs.unfavourite'), 'btn btn-small');
            rm.addEventListener('click', async () => {
              try { await Api.post('api/accounts/' + a.index + '/favourites/' + x.store + '/remove', {}); drawFavourites(t('cs.unfavourited')); }
              catch (err) { result.classList.add('error'); result.textContent = Api.errorText(err); }
            });
            line.appendChild(rm); list.appendChild(line);
          }
          fav.appendChild(list);
        }
        if (note) fav.appendChild(el('p', 'action-result', note));
      })();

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
