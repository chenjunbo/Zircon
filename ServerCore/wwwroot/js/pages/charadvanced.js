// A character's skills (learn, level, forget) and the rest of its stored data: rebirth, fame, crafting, HP/MP, where it
// stands and its bind point, marriage, hermit points, cooldowns (api/characters/<i>/advanced and its actions).
(function () {
  const { el, button, number, dateTime, confirmClick, lookupInput } = Ui;
  const t = (k, v) => I18n.t(k, v);
  const base = i => 'api/characters/' + i;

  function field(form, label, node, cls) {
    const w = el('div', 'db-field' + (cls ? ' ' + cls : ''));
    w.append(el('label', null, t(label)), ...(Array.isArray(node) ? node : [node]));
    form.appendChild(w);
    return node;
  }
  function numInput(value, min, max) {
    const i = el('input', 'filter'); i.type = 'number'; i.min = String(min ?? 0); if (max != null) i.max = String(max); i.value = String(value ?? 0);
    return i;
  }

  // Skills pane: every skill with its level (change or forget) and a row to learn one more.
  async function skills(pane, index, say) {
    pane.textContent = '';
    let a;
    try { a = await Api.get(base(index) + '/advanced'); } catch (err) { pane.appendChild(el('p', 'action-result error', Api.errorText(err))); return; }
    const send = async (path, body, ok) => {
      try { await Api.post(base(index) + path, body); say(ok); await skills(pane, index, say); }
      catch (err) { say(Api.errorText(err), true); }
    };
    if (a.skills.length) {
      const tw = el('div', 'table-wrap'); const tb = el('table', 'grid compact');
      const hr = el('tr'); hr.append(el('th', null, t('chr.magics')), el('th', null, t('ca.school')), el('th', 'num', t('acc.level')), el('th', null, ''));
      const th = el('thead'); th.appendChild(hr); const body = el('tbody');
      for (const m of [...a.skills].sort((x, y) => y.level - x.level)) {
        const tr = el('tr');
        const lv = numInput(m.level, 0, a.maxSkillLevel); lv.classList.add('short'); lv.setAttribute('aria-label', t('acc.level'));
        const save = button(t('acc.apply'));
        save.addEventListener('click', () => send('/skills', { magic: String(m.index), level: Number(lv.value) }, t('ca.skillOk', { s: DbNames.magic(m.magic, m.name), l: lv.value })));
        const forget = button(t('ca.forget'), 'btn btn-danger');
        forget.disabled = a.accountOnline; if (a.accountOnline) forget.title = t('ca.forgetOnline');
        confirmClick(forget, () => send('/skills/' + m.index + '/remove', {}, t('ca.forgotten', { s: DbNames.magic(m.magic, m.name) })));
        const lvCell = el('td', 'num'); lvCell.append(lv);
        const act = el('td', 'row-actions'); act.append(save, forget);
        tr.append(el('td', 'strong', DbNames.magic(m.magic, m.name)), el('td', null, DbNames.value('MagicSchool', m.school)), lvCell, act);
        body.appendChild(tr);
      }
      tb.append(th, body); tw.appendChild(tb); pane.appendChild(tw);
    } else pane.appendChild(el('p', 'empty-line', t('chr.noMagics')));

    const add = el('div', 'action-box');
    add.appendChild(el('h3', null, t('ca.learn')));
    const magic = lookupInput('api/lookup/magics', t('ca.magicSearch'), r => r.name, r => DbNames.magic(r.magic, r.name) + (DbNames.magic(r.magic, r.name) !== r.name ? ' (' + r.name + ')' : ''));
    const lv = numInput(0, 0, a.maxSkillLevel); lv.classList.add('short'); lv.setAttribute('aria-label', t('acc.level'));
    const go = button(t('ca.learnBtn'), 'btn btn-primary');
    go.addEventListener('click', () => {
      if (!magic.input.value.trim()) { say(t('ca.noMagic'), true); return; }
      send('/skills', { magic: magic.input.value.trim(), level: Number(lv.value) }, t('ca.skillOk', { s: magic.input.value.trim(), l: lv.value }));
    });
    const form = el('div', 'db-form');
    field(form, 'ca.magic', [magic.input, magic.list]); field(form, 'acc.level', lv);
    const row = el('div', 'button-row'); row.append(go);
    add.append(form, row, el('p', 'muted small', t(a.online ? 'ca.learnOnline' : 'ca.learnOffline')));
    pane.appendChild(add);
  }

  // Boxes for the actions pane.
  async function actions(container, index, say, reload) {
    let a;
    try { a = await Api.get(base(index) + '/advanced'); } catch (err) { container.appendChild(el('p', 'action-result error', Api.errorText(err))); return; }
    const post = async (path, body, ok) => {
      try { await Api.post(base(index) + path, body); await reload(ok); }
      catch (err) { say(Api.errorText(err), true); }
    };

    // where it stands
    const where = el('div', 'action-box');
    where.appendChild(el('h3', null, t('ca.location')));
    where.appendChild(el('p', null, (a.map ? Names.map(a.map) : '–') + ' (' + a.x + ', ' + a.y + ')' + (a.instance ? ' · ' + t('ca.inInstance', { n: a.instance }) : '')));
    const mf = el('div', 'db-form');
    const map = lookupInput('api/lookup/maps', t('ca.mapSearch'), r => r.fileName, r => Names.map(r.description) + ' (' + r.fileName + ')');
    field(mf, 'ply.map', [map.input, map.list], 'wide');
    const x = el('input', 'filter'); x.type = 'number'; x.min = '0'; x.placeholder = t('ca.random');
    const y = el('input', 'filter'); y.type = 'number'; y.min = '0'; y.placeholder = t('ca.random');
    field(mf, 'ca.x', x); field(mf, 'ca.y', y);
    const move = button(t('ca.move'), 'btn btn-primary'), town = button(t('ca.town'));
    move.addEventListener('click', () => {
      if (!map.input.value.trim()) { say(t('ca.noMap'), true); return; }
      const body = { map: map.input.value.trim() };
      if (x.value !== '' && y.value !== '') { body.x = Number(x.value); body.y = Number(y.value); }
      post('/move', body, t('ca.moved'));
    });
    town.addEventListener('click', () => post('/move', { town: true }, t('ca.moved')));
    const mr = el('div', 'button-row'); mr.append(move, town);
    // bind point
    const bf = el('div', 'db-form');
    const bind = el('select', 'select'); bind.setAttribute('aria-label', t('ca.bind'));
    try {
      for (const z of await Api.get('api/lookup/safezones')) {
        const o = el('option', null, Names.map(z.map) + (z.region ? ' · ' + Names.region(z.region) : '')); o.value = String(z.index);
        if (a.bindPoint && a.bindPoint.index === z.index) o.selected = true;
        bind.appendChild(o);
      }
    } catch { /* the select stays empty */ }
    field(bf, 'ca.bind', bind, 'wide');
    const setBind = button(t('ca.setBind'));
    setBind.addEventListener('click', () => post('/bind', { safeZone: Number(bind.value) }, t('ca.bindOk')));
    const br = el('div', 'button-row'); br.append(setBind);
    where.append(mf, mr, bf, br, el('p', 'muted small', t(a.online ? 'ca.moveOnline' : 'ca.moveOffline')));
    container.appendChild(where);

    // rebirth, fame, crafting, HP/MP
    const adv = el('div', 'action-box');
    adv.appendChild(el('h3', null, t('ca.advanced')));
    const af = el('div', 'db-form');
    const rb = field(af, 'chr.rebirth', numInput(a.rebirth, 0, 1000));
    const fame = field(af, 'ca.fame', numInput(a.fame, 0));
    const cl = field(af, 'ca.craftLevel', numInput(a.craftingLevel, 0, 100));
    const ce = field(af, 'ca.craftExp', numInput(a.craftingExperience, 0));
    const hp = field(af, 'ca.hp', numInput(a.hp, 0));
    const mp = field(af, 'ca.mp', numInput(a.mp, 0));
    const save = button(t('ud.save'), 'btn btn-primary');
    save.disabled = a.accountOnline;
    save.addEventListener('click', async () => {
      const body = {};
      const pick = (k, input, old) => { if (Number(input.value) !== old) body[k] = Number(input.value); };
      pick('rebirth', rb, a.rebirth); pick('fame', fame, a.fame); pick('craftingLevel', cl, a.craftingLevel); pick('craftingExperience', ce, a.craftingExperience); pick('hp', hp, a.hp); pick('mp', mp, a.mp);
      if (!Object.keys(body).length) { say(t('ca.nothing'), true); return; }
      try { await Api.put(base(index) + '/advanced', body); await reload(t('ie.saved')); } catch (err) { say(Api.errorText(err), true); }
    });
    const ar = el('div', 'button-row'); ar.append(save);
    adv.append(af, ar);
    if (a.accountOnline) adv.appendChild(el('p', 'muted small', t('ca.advancedOnline')));
    container.appendChild(adv);

    // marriage, hermit points, cooldowns
    const misc = el('div', 'action-box');
    misc.appendChild(el('h3', null, t('ca.other')));
    const facts = el('dl', 'facts');
    const fact = (k, v) => { const w = el('div'); w.append(el('dt', null, t(k)), el('dd', null, v == null || v === '' ? '–' : String(v))); facts.appendChild(w); };
    fact('chr.partner', a.partner && a.partner.name);
    fact('ca.points', t('ca.pointsValue', { spent: number(a.spentPoints), free: number(a.hermitPoints) }));
    const cds = Object.entries(a.cooldowns).filter(([, v]) => v);
    fact('ca.cooldowns', cds.length ? cds.map(([k, v]) => t('ca.cd.' + k) + ' ' + dateTime(v)).join('；') : t('ca.noCooldowns'));
    misc.appendChild(facts);
    const divorce = button(t('ca.divorce'), 'btn btn-danger'); divorce.disabled = !a.partner;
    confirmClick(divorce, () => post('/divorce', {}, t('ca.divorced')));
    const reset = button(t('ca.resetPoints')); reset.disabled = !a.spentPoints && !Object.keys(a.hermitStats).length;
    confirmClick(reset, () => post('/reset-points', {}, t('ca.pointsReset')));
    const clear = button(t('ca.clearCooldowns')); clear.disabled = !cds.length;
    clear.addEventListener('click', () => post('/cooldowns/clear', {}, t('ca.cooldownsCleared')));
    const mr2 = el('div', 'button-row'); mr2.append(divorce, reset, clear);
    misc.append(mr2, el('p', 'muted small', t('ca.otherHint')));
    container.appendChild(misc);

    // P5-18: buffs (in the game: the live ones; out of it: the saved ones, which start when it logs in).
    const bx = el('div', 'action-box');
    bx.appendChild(el('h3', null, t('ca.buffs')));
    const left = s => s == null ? t('ca.buffForever') : s >= 3600 ? t('ca.buffHours', { n: (s / 3600).toFixed(1) }) : t('ca.buffMinutes', { n: Math.max(1, Math.round(s / 60)) });
    if (a.buffs.length) {
      const list = el('div', 'act-rows');
      for (const b of a.buffs) {
        const line = el('div', 'act-row');
        const stats = Object.entries(b.stats).map(([k, v]) => DbNames.value('Stat', k) + ' ' + (v > 0 ? '+' : '') + v).join('、');
        const label = el('span', null, DbNames.value('BuffType', b.type) + ' · ' + left(b.remaining) + (b.paused ? ' · ' + t('ca.buffPaused') : '') + (stats ? ' · ' + stats : ''));
        line.appendChild(label);
        if (b.account) line.append(' ', el('span', 'badge', t('ca.buffAccount')));
        if (b.removable) line.appendChild(confirmClick(button(t('ca.buffRemove'), 'btn btn-small btn-danger'),
          () => post('/buffs/' + b.index + '/remove', {}, t('ca.buffRemoved', { b: DbNames.value('BuffType', b.type) }))));
        list.appendChild(line);
      }
      bx.appendChild(list);
    } else bx.appendChild(el('p', 'empty-line', t('ca.noBuffs')));
    const buffForm = el('div', 'db-form');
    const bType = el('select', 'select');
    const bMin = numInput(60, 1, 43200);
    try {
      for (const ty of (await Api.get('api/lookup/buffs')).types) { const o = el('option', null, DbNames.value('BuffType', ty)); o.value = ty; bType.appendChild(o); }
    } catch { /* the add row stays empty */ }
    field(buffForm, 'ca.buffType', bType); field(buffForm, 'ca.buffMinutesLabel', bMin);
    const addBuff = button(t('ca.buffAdd'), 'btn btn-primary');
    addBuff.addEventListener('click', () => post('/buffs', { type: bType.value, minutes: Number(bMin.value) }, t('ca.buffAdded', { b: DbNames.value('BuffType', bType.value) })));
    const buffRow = el('div', 'button-row'); buffRow.append(addBuff);
    bx.append(buffForm, buffRow, el('p', 'muted small', t(a.online ? 'ca.buffsOnline' : 'ca.buffsOffline')));
    container.appendChild(bx);
  }

  window.CharAdvanced = { skills, actions };
})();
