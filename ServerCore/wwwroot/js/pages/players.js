// Online players: list, announcement, and per-player message / teleport / give item / level / chat ban / kick.
(function () {
  const { el, button, number, duration } = Ui;
  const secs = s => { s = Math.max(0, Math.round(s)); const h = Math.floor(s / 3600), m = Math.floor(s % 3600 / 60); return (h ? h + 'h ' : '') + m + 'm ' + (s % 60) + 's'; };
  const t = (k, v) => I18n.t(k, v);
  function cls(c) { return String(c).split(', ').map(x => { const k = 'class.' + x; const v = t(k); return v === k ? x : v; }).join('、'); }

  // <datalist> fed by a lookup endpoint while typing.
  function lookupInput(path, placeholder, label, format) {
    const input = el('input', 'filter');
    input.placeholder = placeholder;
    input.setAttribute('aria-label', placeholder);
    const list = el('datalist');
    list.id = 'dl-' + Math.random().toString(36).slice(2);
    input.setAttribute('list', list.id);
    let timer = null;
    input.addEventListener('input', () => {
      clearTimeout(timer);
      timer = setTimeout(async () => {
        try {
          const rows = await Api.get(path + '?q=' + encodeURIComponent(input.value.trim()));
          list.textContent = '';
          for (const r of rows) { const o = el('option'); o.value = label(r); o.label = format(r); list.appendChild(o); }
        } catch { /* lookups are best effort */ }
      }, 250);
    });
    return { input, list };
  }

  Ui.page('players', function (root, ctx) {
    root.appendChild(el('h1', null, t('nav.players')));

    // announcement
    const annPanel = el('section', 'panel');
    annPanel.appendChild(el('h2', null, t('ply.announce')));
    const annBar = el('div', 'toolbar');
    const annText = el('input', 'filter grow');
    annText.maxLength = 200;
    annText.placeholder = t('ply.announceText');
    annText.setAttribute('aria-label', t('ply.announceText'));
    const annBtn = button(t('ply.send'), 'btn btn-primary');
    annBar.append(annText, annBtn);
    const annResult = el('p', 'action-result');
    annPanel.append(annBar, annResult);
    root.appendChild(annPanel);

    // clear the monsters of any map (no player needs to be there)
    const clrPanel = el('section', 'panel');
    clrPanel.appendChild(el('h2', null, t('ply.clearAnyMap')));
    const clrBar = el('div', 'toolbar');
    const clrMap = lookupInput('api/lookup/maps', t('ply.map'), r => r.fileName, r => Names.map(r.description) + ' (' + r.fileName + ')');
    const clrBtn = button(t('ply.clearMap'), 'btn btn-danger');
    const clrResult = el('p', 'action-result');
    let clrArmed = false;
    clrBtn.addEventListener('click', async () => {
      clrResult.classList.remove('error');
      const key = clrMap.input.value.trim();
      if (!key) { clrResult.classList.add('error'); clrResult.textContent = t('ply.needMap'); return; }
      if (!clrArmed) { clrArmed = true; clrBtn.textContent = t('acc.confirm2'); setTimeout(() => { clrArmed = false; clrBtn.textContent = t('ply.clearMap'); }, 4000); return; }
      clrArmed = false; clrBtn.textContent = t('ply.clearMap');
      try {
        const maps = await Api.get('api/lookup/maps?q=' + encodeURIComponent(key));
        const m = maps.find(x => x.fileName === key) || (maps.length === 1 ? maps[0] : null);
        if (!m) { clrResult.classList.add('error'); clrResult.textContent = t('ply.mapAmbiguous'); return; }
        const r = await Api.post('api/world/clear-monsters', { map: m.index });
        clrResult.textContent = t('ply.clearedMap', { n: r.cleared, map: Names.map(r.map) });
      } catch (err) { clrResult.classList.add('error'); clrResult.textContent = Api.errorText(err); }
    });
    clrBar.append(clrMap.input, clrMap.list, clrBtn);
    clrPanel.append(clrBar, el('p', 'muted small', t('ply.clearAnyMapHint')), clrResult);
    root.appendChild(clrPanel);
    annBtn.addEventListener('click', async () => {
      if (!annText.value.trim()) return;
      try {
        const r = await Api.post('api/players/announce', { text: annText.value.trim() });
        annResult.classList.remove('error');
        annResult.textContent = t('ply.announced', { n: r.sent });
        annText.value = '';
      } catch (err) { annResult.classList.add('error'); annResult.textContent = Api.errorText(err); }
    });

    // list
    const listPanel = el('section', 'panel');
    const summary = el('p', 'log-info');
    const wrap = el('div', 'table-wrap');
    const table = el('table', 'grid');
    const hr = el('tr');
    for (const [h, num] of [['acc.cName'], ['acc.cClass'], ['acc.level', 1], ['chr.account'], ['acc.cMap'], ['chr.location'], ['acc.lastIP'], ['ply.online'], ['acc.status']])
      hr.appendChild(el('th', num ? 'num' : null, t(h)));
    const thead = el('thead'); thead.appendChild(hr);
    const tbody = el('tbody');
    table.append(thead, tbody);
    wrap.appendChild(table);
    listPanel.append(summary, wrap);
    root.appendChild(listPanel);

    const detail = el('section', 'panel detail');
    detail.hidden = true;
    root.appendChild(Ui.asDialog(detail, () => {
      selected = null; builtFor = null;
      root.querySelectorAll('tr.selected').forEach(r => r.classList.remove('selected'));
    }));

    let selected = null, rows = [];

    async function load() {
      try {
        const r = await Api.get('api/players');
        rows = r.items;
        tbody.textContent = '';
        for (const p of r.items) {
          const tr = el('tr');
          tr.tabIndex = 0;
          tr.classList.toggle('selected', selected === p.index);
          const name = el('td', 'strong');
          const a = el('a', null, p.name); a.href = '#/characters/' + p.index;
          name.appendChild(a);
          tr.append(name, el('td', null, cls(p.class)), el('td', 'num', number(p.level)), el('td', null, p.account),
            p.map ? (() => { const td = el('td'); td.appendChild(Ui.dataName('map', p.map)); return td; })() : el('td', null, '–'), el('td', 'mono', p.x + ', ' + p.y), el('td', 'mono', p.ip || '–'), el('td', null, duration(p.since)));
          const st = el('td'); const b = el('span', 'badges');
          if (p.dead) b.appendChild(el('span', 'badge bad', t('ply.dead')));
          if (p.gameMaster) b.appendChild(el('span', 'badge accent', 'GM'));
          if (p.observers) b.appendChild(el('span', 'badge', t('ply.watchers', { n: p.observers })));
          st.appendChild(b); tr.appendChild(st);
          tr.addEventListener('click', e => { if (e.target.tagName === 'A') return; selected = p.index; load(); });
          tr.addEventListener('keydown', e => { if (e.key === 'Enter') { selected = p.index; load(); } });
          tbody.appendChild(tr);
        }
        if (!r.items.length) { const tr = el('tr'); const td = el('td', 'empty', t('ply.none')); td.colSpan = 9; tr.appendChild(td); tbody.appendChild(tr); }
        const stages = Object.entries(r.stages || {}).map(([k, v]) => t('stage.' + k) + ' ' + v).join(' · ');
        summary.textContent = t('ply.total', { n: r.count, c: r.connections }) + (stages ? ' (' + stages + ')' : '');
        renderDetail();
      } catch (err) {
        summary.textContent = Api.errorText(err);
        tbody.textContent = '';
        detail.hidden = true;
      }
    }

    let builtFor = null;
    let info = null;

    function renderDetail() {
      const p = rows.find(x => x.index === selected);
      if (!p) { detail.hidden = true; builtFor = null; return; }
      detail.hidden = false;
      if (builtFor === p.index) { info.textContent = Names.map(p.map) + ' (' + p.mapFile + ') · ' + p.x + ', ' + p.y + ' · Lv ' + p.level; return; }
      builtFor = p.index;
      detail.textContent = '';
      detail.appendChild(el('h2', null, p.name));
      info = el('p', 'muted', '');
      info.textContent = Names.map(p.map) + ' (' + p.mapFile + ') · ' + p.x + ', ' + p.y + ' · Lv ' + p.level;
      detail.appendChild(info);

      const result = el('p', 'action-result');
      const actions = el('div', 'actions');
      async function act(path, payload, okText) {
        try {
          const r = await Api.post(path, payload);
          result.classList.remove('error');
          result.textContent = typeof okText === 'function' ? okText(r) : okText;
          load();
        } catch (err) { result.classList.add('error'); result.textContent = Api.errorText(err); }
      }
      function box(title) { const b = el('div', 'action-box'); b.appendChild(el('h3', null, t(title))); actions.appendChild(b); return b; }

      // message
      const mBox = box('ply.message');
      const mText = el('input', 'filter'); mText.maxLength = 200; mText.placeholder = t('ply.messageText'); mText.setAttribute('aria-label', t('ply.messageText'));
      const mBtn = button(t('ply.send'));
      mBtn.addEventListener('click', async () => {
        if (!mText.value.trim()) return;
        await act('api/players/' + p.index + '/message', { text: mText.value.trim() }, t('ply.messaged'));
        if (!result.classList.contains('error')) mText.value = '';
      });
      mBox.append(mText, mBtn);

      // P9-17: is this a person?
      const hBox = box('ply.human'), hBtn = button(t('ply.humanAsk'));
      hBtn.addEventListener('click', () => act('api/players/' + p.index + '/human-check', {}, r => t('ply.humanDone', { s: r.seconds })));
      const hNo = button(t('ply.humanCancel'));
      hNo.addEventListener('click', () => act('api/players/' + p.index + '/human-check/cancel', {}, t('ply.humanCancelled')));
      hBox.append(hBtn, hNo, el('p', 'muted small', t('ply.humanHint')));

      // teleport
      const tBox = box('ply.teleport');
      const map = lookupInput('api/lookup/maps', t('ply.map'), r => r.fileName, r => Names.map(r.description) + ' (' + r.fileName + ')');
      const x = el('input', 'filter short'); x.type = 'number'; x.placeholder = 'X'; x.setAttribute('aria-label', 'X');
      const y = el('input', 'filter short'); y.type = 'number'; y.placeholder = 'Y'; y.setAttribute('aria-label', 'Y');
      const tBtn = button(t('ply.go'));
      tBtn.addEventListener('click', () => {
        if (!map.input.value.trim()) { result.classList.add('error'); result.textContent = t('ply.needMap'); return; }
        const body = { map: map.input.value.trim() };
        if (x.value !== '' && y.value !== '') { body.x = Number(x.value); body.y = Number(y.value); }
        act('api/players/' + p.index + '/teleport', body, r => t('ply.moved', { map: Names.map(r.map), x: r.x, y: r.y }));
      });
      const town = button(t('ply.town'));
      town.addEventListener('click', () => act('api/players/' + p.index + '/teleport', { town: true }, r => t('ply.moved', { map: Names.map(r.map), x: r.x, y: r.y })));
      tBox.append(map.input, map.list, x, y, tBtn, town);
      tBox.appendChild(el('p', 'muted small', t('ply.teleportHint')));

      // give
      const gBox = box('ply.give');
      const item = lookupInput('api/lookup/items', t('ply.item'), r => r.name, r => Names.item(r.name) + ' · ' + DbNames.value('ItemType', r.type) + (r.currency ? ' · ' + t('ply.currency') : ''));
      const count = el('input', 'filter short'); count.type = 'number'; count.min = '1'; count.value = '1'; count.setAttribute('aria-label', t('chr.count'));
      const gmLabel = el('label', 'check');
      const gm = el('input'); gm.type = 'checkbox'; gm.checked = true;
      gmLabel.append(gm, document.createTextNode(' ' + t('ply.markGm')));
      const gBtn = button(t('ply.giveBtn'));
      gBtn.addEventListener('click', () => {
        if (!item.input.value.trim()) { result.classList.add('error'); result.textContent = t('ply.needItem'); return; }
        act('api/players/' + p.index + '/give', { item: item.input.value.trim(), count: Number(count.value), markGm: gm.checked },
          r => r.given < r.requested ? t('ply.givenPartial', { n: r.given, m: r.requested, item: Names.item(r.item) }) : t('ply.given', { n: r.given, item: Names.item(r.item) }));
      });
      gBox.append(item.input, item.list, count, gBtn, gmLabel);

      // skill (fork: 授予技能)
      const sBox = box('ply.skill');
      const magic = lookupInput('api/lookup/magics', t('ply.magic'), r => r.name, r => DbNames.magic(r.magic, r.name) + (DbNames.magic(r.magic, r.name) !== r.name ? ' (' + r.name + ')' : '') + ' · ' + cls(r.class));
      const sLv = el('input', 'filter short'); sLv.type = 'number'; sLv.min = '0'; sLv.max = '4'; sLv.value = '3'; sLv.setAttribute('aria-label', t('ply.skillLevel'));
      const sBtn = button(t('ply.skillBtn'));
      sBtn.addEventListener('click', () => {
        if (!magic.input.value.trim()) { result.classList.add('error'); result.textContent = t('ply.needMagic'); return; }
        act('api/players/' + p.index + '/skill', { magic: magic.input.value.trim(), level: Number(sLv.value) },
          r => t(r.added ? 'ply.skillAdded' : 'ply.skillLeveled', { magic: Names.magic(r.magic), level: r.level }));
      });
      sBox.append(magic.input, magic.list, sLv, sBtn);

      // spawn near the player, clear monsters (fork: 刷怪 / 清空地图怪物 / 清空怪物类型)
      const wBox = box('ply.monsters');
      const mob = lookupInput('api/lookup/monsters', t('ply.monster'), r => r.name, r => Names.monster(r.name) + ' · Lv ' + r.level + (r.boss ? ' · BOSS' : ''));
      const mCount = el('input', 'filter short'); mCount.type = 'number'; mCount.min = '1'; mCount.max = '100'; mCount.value = '1'; mCount.setAttribute('aria-label', t('chr.count'));
      const mRange = el('input', 'filter short'); mRange.type = 'number'; mRange.min = '0'; mRange.max = '10'; mRange.value = '3'; mRange.setAttribute('aria-label', t('ply.range')); mRange.title = t('ply.range');
      const spawnBtn = button(t('ply.spawnBtn'));
      spawnBtn.addEventListener('click', () => {
        if (!mob.input.value.trim()) { result.classList.add('error'); result.textContent = t('ply.needMonster'); return; }
        act('api/players/' + p.index + '/spawn', { monster: mob.input.value.trim(), count: Number(mCount.value), range: Number(mRange.value) },
          r => t('ply.spawned', { n: r.spawned, monster: Names.monster(r.monster) }));
      });
      const clearKind = button(t('ply.clearKind'), 'btn btn-danger');
      Ui.confirmClick(clearKind, () => {
        if (!mob.input.value.trim()) { result.classList.add('error'); result.textContent = t('ply.needMonster'); return; }
        act('api/world/clear-monsters', { monster: mob.input.value.trim() }, r => t('ply.clearedKind', { n: r.cleared, monster: Names.monster(r.monster) }));
      });
      const clearMap = button(t('ply.clearMap'), 'btn btn-danger');
      let clearArmed = false;
      clearMap.addEventListener('click', () => {
        if (!clearArmed) { clearArmed = true; clearMap.textContent = t('acc.confirm2'); setTimeout(() => { clearArmed = false; clearMap.textContent = t('ply.clearMap'); }, 4000); return; }
        clearArmed = false; clearMap.textContent = t('ply.clearMap');
        act('api/world/clear-monsters', { map: p.mapIndex }, r => t('ply.clearedMap', { n: r.cleared, map: Names.map(r.map) }));
      });
      wBox.append(mob.input, mob.list, mCount, mRange, spawnBtn, clearKind, clearMap);
      wBox.appendChild(el('p', 'muted small', t('ply.monstersHint')));

      // level
      const lBox = box('chr.setLevel');
      const lv = el('input', 'filter short'); lv.type = 'number'; lv.min = '1'; lv.value = String(p.level); lv.setAttribute('aria-label', t('acc.level'));
      const lBtn = button(t('acc.apply'));
      lBtn.addEventListener('click', () => act('api/characters/' + p.index + '/level', { level: Number(lv.value) }, t('chr.levelOk')));
      lBox.append(lv, lBtn);

      // currencies (set or change)
      const cuBox = box('ply.currencyBox');
      const cuSel = el('select', 'select'); cuSel.setAttribute('aria-label', t('ply.currency'));
      const cuAmt = el('input', 'filter'); cuAmt.type = 'number'; cuAmt.value = '0'; cuAmt.setAttribute('aria-label', t('ie.amount'));
      const cuAdd = button(t('ply.currencyAdd')), cuSet = button(t('ply.currencySet'));
      const cuNow = el('p', 'muted small');
      cuAdd.addEventListener('click', () => act('api/players/' + p.index + '/currency', { currency: cuSel.value, add: Number(cuAmt.value) }, r => t('ply.currencyOk', { c: r.currency, a: number(r.before), b: number(r.amount) })));
      cuSet.addEventListener('click', () => act('api/players/' + p.index + '/currency', { currency: cuSel.value, set: Number(cuAmt.value) }, r => t('ply.currencyOk', { c: r.currency, a: number(r.before), b: number(r.amount) })));
      cuBox.append(cuSel, cuAmt, cuAdd, cuSet, cuNow);

      // PK points, revive / heal
      const pkBox = box('ply.pkBox');
      const pkIn = el('input', 'filter short'); pkIn.type = 'number'; pkIn.min = '0'; pkIn.setAttribute('aria-label', t('ply.pk'));
      const pkBtn = button(t('acc.apply'));
      pkBtn.addEventListener('click', () => act('api/players/' + p.index + '/pk', { points: Number(pkIn.value) }, r => t('ply.pkOk', { n: r.pk })));
      const rev = button(t('ply.revive'));
      rev.addEventListener('click', () => act('api/players/' + p.index + '/revive', {}, r => t(r.revived ? 'ply.revived' : 'ply.healed')));
      const pkNow = el('p', 'muted small');
      pkBox.append(pkIn, pkBtn, rev, pkNow);

      // buffs
      const bBox = box('ply.buffs');
      const bList = el('ul', 'plain');
      const bType = el('select', 'select'); bType.setAttribute('aria-label', t('ply.buffType'));
      const bMin = el('input', 'filter short'); bMin.type = 'number'; bMin.min = '1'; bMin.value = '60'; bMin.setAttribute('aria-label', t('ply.buffMinutes')); bMin.title = t('ply.buffMinutes');
      const bStat = el('select', 'select'); bStat.setAttribute('aria-label', t('ie.stat'));
      const bVal = el('input', 'filter short'); bVal.type = 'number'; bVal.value = '0'; bVal.setAttribute('aria-label', t('ie.amount'));
      const bAdd = button(t('ply.buffAdd'));
      bAdd.addEventListener('click', () => {
        const stats = {}; if (bStat.value && Number(bVal.value)) stats[bStat.value] = Number(bVal.value);
        act('api/players/' + p.index + '/buffs', { type: bType.value, minutes: Number(bMin.value), stats }, t('ply.buffAdded'));
      });
      bBox.append(bList, bType, bMin, bStat, bVal, bAdd, el('p', 'muted small', t('ply.buffHint')));

      (async () => {
        try {
          const [state, curs, buffs] = await Promise.all([Api.get('api/players/' + p.index + '/state'), Api.get('api/lookup/currencies'), Api.get('api/lookup/buffs')]);
          for (const c of state.currencies) { const o = el('option', null, c.name); o.value = String(c.index); cuSel.appendChild(o); }
          cuNow.textContent = state.currencies.map(c => c.name + ' ' + number(c.amount)).join(' · ');
          pkIn.value = String(state.pk);
          pkNow.textContent = t('ply.pkNow', { n: state.pk, red: state.redPoint, hp: number(state.hp), maxHp: number(state.maxHp), mp: number(state.mp), maxMp: number(state.maxMp) }) + (state.dead ? ' · ' + t('ply.isDead') : '');
          const nameOf = v => (window.DbNames && DbNames.value) ? DbNames.value('BuffType', v) : v;
          for (const b of buffs.types) { if (b === 'PKPoint') continue; const o = el('option', null, nameOf(b)); o.value = b; bType.appendChild(o); }
          const none = el('option', null, t('ply.noStat')); none.value = ''; bStat.appendChild(none);
          for (const s of buffs.stats) { const o = el('option', null, (window.DbNames && DbNames.value) ? DbNames.value('Stat', s) : s); o.value = s; bStat.appendChild(o); }
          if (!state.buffs.length) bList.appendChild(el('li', 'muted', t('ply.noBuffs')));
          for (const b of state.buffs) {
            const li = el('li');
            const stats = Object.entries(b.stats).map(([k, v]) => ((window.DbNames && DbNames.value) ? DbNames.value('Stat', k) : k) + ' ' + v).join(', ');
            li.append(nameOf(b.type) + (b.remaining == null ? '' : ' · ' + secs(b.remaining)) + (stats ? ' · ' + stats : '') + ' ');
            const rm = button(t('mail.removeItem'), 'btn btn-small');
            rm.addEventListener('click', () => act('api/players/' + p.index + '/buffs/remove', { type: b.type }, t('ply.buffRemoved')));
            li.appendChild(rm);
            bList.appendChild(li);
          }
        } catch (err) { cuNow.textContent = Api.errorText(err); }
      })();

      // chat ban + kick
      const kBox = box('ply.discipline');
      const cdur = el('select', 'select'); cdur.setAttribute('aria-label', t('acc.duration'));
      for (const [m, k] of [[10, 'dur.10m'], [60, 'dur.1h'], [1440, 'dur.1d'], [0, 'dur.lift']]) { const o = el('option', null, t(k)); o.value = String(m); cdur.appendChild(o); }
      const cBtn = button(t('acc.chatBan'));
      cBtn.addEventListener('click', () => act('api/accounts/' + p.accountIndex + '/chat-ban', { minutes: Number(cdur.value) }, t('acc.chatBanOk')));
      const kick = button(t('acc.kickBtn'), 'btn btn-danger');
      kick.addEventListener('click', () => act('api/characters/' + p.index + '/kick', {}, t('acc.kickOk')));
      kBox.append(cdur, cBtn, kick);

      detail.append(actions, result);
    }

    load();
    ctx.every(load, 5000);
  });
})();
