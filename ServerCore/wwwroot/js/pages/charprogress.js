// A character's progress (shown inside the character page): quests, discipline, milestones, friends and blocks,
// weapons at the refiner, and the account's drop progress and store purchases (api/characters/<i>/progress).
(function () {
  const { el, button, number, dateTime, confirmClick } = Ui;
  const t = (k, v) => I18n.t(k, v);
  const ev = (type, v) => DbNames.value(type, v);
  const REFINE_ZH = { Reset: '重置', Durability: '持久', DC: '攻击', SpellPower: '魔法/道术', Fire: '火', Ice: '冰', Lightning: '雷', Wind: '风', Holy: '神圣', Dark: '暗黑', Phantom: '幻影',
    Rough: '粗糙', Precise: '精确', Quick: '快速', Standard: '标准', Careful: '精心' };
  const refineName = v => (I18n.current() === 'zh' && REFINE_ZH[v]) || v;

  function table(headers, rows, empty) {
    const tw = el('div', 'table-wrap');
    const tb = el('table', 'grid compact');
    const hr = el('tr');
    for (const [h, num] of headers) hr.appendChild(el('th', num ? 'num' : null, t(h)));
    const th = el('thead'); th.appendChild(hr);
    const body = el('tbody');
    for (const r of rows) body.appendChild(r);
    if (!rows.length) return el('p', 'empty-line', t(empty || 'cp.none')); // an empty list is one quiet line, not an empty table
    tb.append(th, body);
    tw.appendChild(tb);
    return tw;
  }

  function row(cells) {
    const tr = el('tr');
    for (const c of cells) {
      if (c instanceof Node) { const td = el('td'); td.appendChild(c); tr.appendChild(td); }
      else if (Array.isArray(c)) tr.appendChild(el('td', c[1], c[0] == null || c[0] === '' ? '–' : String(c[0])));
      else tr.appendChild(el('td', null, c == null || c === '' ? '–' : String(c)));
    }
    return tr;
  }

  function badge(text, cls) { return el('span', 'badge' + (cls ? ' ' + cls : ''), text); }

  async function load(box, index) {
    box.textContent = '';
    const result = el('p', 'action-result');
    let d;
    try { d = await Api.get('api/characters/' + index + '/progress'); }
    catch (err) { box.appendChild(el('p', 'action-result error', Api.errorText(err))); return; }

    const base = 'api/characters/' + index + '/';
    async function act(path, payload, okKey) {
      result.classList.remove('error');
      try {
        if (payload === undefined) await Api.post(base + path, {}); else await Api.put(base + path, payload);
        await load(box, index);
        const r = box.querySelector('.cp-result'); if (r) r.textContent = t(okKey);
      } catch (err) { result.classList.add('error'); result.textContent = Api.errorText(err); }
    }
    const small = (label, cls, fn) => { const b = button(label, 'btn btn-small' + (cls ? ' ' + cls : '')); b.addEventListener('click', fn); return b; };
    const danger = (label, fn) => confirmClick(button(label, 'btn btn-small btn-danger'), fn);
    const actions = (...nodes) => { const s = el('span', 'actions-inline'); s.append(...nodes); return s; };

    // Quests
    box.appendChild(el('h3', null, t('cp.quests', { n: d.quests.length })));
    box.appendChild(table([['cp.quest'], ['cp.state'], ['cp.tasks'], ['cp.taken'], ['acc.actions']], d.quests.map(q => {
      const st = el('span', 'badges');
      st.appendChild(q.completed ? badge(t('cp.completed'), 'ok') : q.ready ? badge(t('cp.ready'), 'accent') : badge(t('cp.inProgress')));
      if (q.account) st.appendChild(badge(t('cp.accountQuest')));
      const tasks = el('div', 'small');
      for (const k of q.tasks) tasks.appendChild(el('div', null, ev('QuestTaskType', k.task) + (k.target ? ' · ' + Names.any(k.target) : '') + ' ' + number(Math.min(k.progress, k.amount)) + '/' + number(k.amount)));
      if (!q.tasks.length) tasks.textContent = '–';
      const ops = [];
      if (!q.completed) {
        if (!q.ready && q.tasks.length) ops.push(small(t('cp.finishTasks'), null, () => act('quests/' + q.index + '/finish-tasks', undefined, 'cp.ok')));
        ops.push(small(t('cp.complete'), null, () => act('quests/' + q.index + '/complete', undefined, 'cp.ok')));
      }
      ops.push(danger(t('cp.removeQuest'), () => act('quests/' + q.index + '/remove', undefined, 'cp.ok')));
      const name = el('div');
      name.appendChild(Ui.dataName('quest', q.name, 'div', 'strong'));
      name.appendChild(el('div', 'muted small', ev('QuestType', q.type) + (q.finishNpc ? ' · ' + t('cp.finishAt', { npc: Names.npc(q.finishNpc) }) : '')));
      return row([name, st, tasks, [dateTime(q.done || q.taken), 'muted small'], actions(...ops)]);
    })));
    box.appendChild(el('p', 'muted small', t('cp.questHint')));

    // Discipline
    const dc = d.discipline;
    box.appendChild(el('h3', null, t('cp.discipline')));
    const dBox = el('div', 'action-box wide');
    dBox.appendChild(el('p', null, t('cp.disciplineNow', { level: dc.level, max: dc.maxLevel, exp: number(dc.experience), next: dc.nextExperience == null ? '–' : number(dc.nextExperience), focus: dc.focus })));
    if (dc.magics.length) {
      const m = el('p', 'badges');
      for (const x of dc.magics) m.appendChild(badge(DbNames.magic(x.magic, x.name) + ' Lv' + x.level));
      dBox.appendChild(m);
    }
    if (dc.levels.length) {
      const lv = el('select', 'select');
      lv.setAttribute('aria-label', t('cp.disciplineLevel'));
      for (const l of dc.levels) { const o = el('option', null, String(l)); o.value = l; if (l === dc.level) o.selected = true; lv.appendChild(o); }
      const exp = el('input', 'filter short'); exp.type = 'number'; exp.min = '0'; exp.value = String(dc.experience);
      exp.setAttribute('aria-label', t('chr.experience'));
      const save = small(t('ud.save'), 'btn-primary', () => {
        const body = { experience: Number(exp.value) };
        if (Number(lv.value) !== dc.level || dc.level === 0) body.level = Number(lv.value);
        act('discipline', body, 'cp.ok');
      });
      const f = el('div', 'toolbar');
      f.append(el('label', null, t('cp.disciplineLevel')), lv, el('label', null, t('chr.experience')), exp, save);
      if (dc.level > 0) f.appendChild(danger(t('cp.removeDiscipline'), () => act('discipline/remove', undefined, 'cp.ok')));
      dBox.appendChild(f);
      dBox.appendChild(el('p', 'muted small', t('cp.disciplineHint')));
    } else dBox.appendChild(el('p', 'muted small', t('cp.noDisciplineInfo')));
    box.appendChild(dBox);

    // Milestones
    box.appendChild(el('h3', null, t('cp.milestones', { n: d.milestones.length })));
    box.appendChild(table([['cp.title'], ['cp.category'], ['cp.earned'], ['cp.state'], ['acc.actions']], d.milestones.map(m => {
      const st = el('span', 'badges');
      if (m.claimed) st.appendChild(badge(t('cp.claimed'), 'ok'));
      if (m.active) st.appendChild(badge(t('cp.activeTitle'), 'accent'));
      return row([[m.title, 'strong'], m.category, [dateTime(m.earned), 'muted small'], st, danger(t('cp.remove'), () => act('milestones/' + m.index + '/remove', undefined, 'cp.ok'))]);
    })));
    if (d.milestoneLogs.length) {
      const det = el('details');
      det.appendChild(el('summary', null, t('cp.milestoneLogs', { n: d.milestoneLogs.length })));
      det.appendChild(table([['cp.logType'], ['cp.target'], ['cp.count', 1]], d.milestoneLogs.map(l => row([ev('MilestoneType', l.type), l.target, [number(l.count), 'num']]))));
      box.appendChild(det);
    }

    // Friends and blocks
    box.appendChild(el('h3', null, t('cp.friends', { n: d.friends.length })));
    box.appendChild(table([['cp.name'], ['cp.state'], ['acc.actions']], d.friends.map(f => {
      const link = el('a', 'strong', f.name);
      if (f.character) link.href = '#/characters/' + f.character;
      return row([link, f.online ? badge(t('acc.online'), 'ok') : badge(t('cp.offline')), danger(t('cp.remove'), () => act('friends/' + f.index + '/remove', undefined, 'cp.ok'))]);
    })));
    if (d.friendedBy.length) box.appendChild(el('p', 'muted small', t('cp.friendedBy', { names: d.friendedBy.map(f => f.name).join('、') })));
    box.appendChild(el('h3', null, t('cp.blocks', { n: d.blocks.length })));
    box.appendChild(table([['cp.name'], ['chr.account'], ['acc.actions']], d.blocks.map(b =>
      row([[b.name, 'strong'], b.account, danger(t('cp.remove'), () => act('blocks/' + b.index + '/remove', undefined, 'cp.ok'))]))));
    box.appendChild(el('p', 'muted small', t('cp.blockHint', { n: d.blockedBy })));

    // Refines
    box.appendChild(el('h3', null, t('cp.refines', { n: d.refines.length })));
    box.appendChild(table([['cp.weapon'], ['cp.refineType'], ['cp.chance', 1], ['cp.retrieve'], ['acc.actions']], d.refines.map(r => {
      const ops = [];
      if (!r.ready) ops.push(small(t('cp.refineNow'), null, () => act('refines/' + r.index + '/finish', undefined, 'cp.ok')));
      ops.push(danger(t('cp.refineReturn'), () => act('refines/' + r.index + '/return', undefined, 'cp.ok')));
      return row([Ui.dataName('item', r.weapon, 'span', 'strong'), refineName(r.type) + ' · ' + refineName(r.quality), [r.chance + '% / ' + r.maxChance + '%', 'num'],
        r.ready ? badge(t('cp.ready'), 'ok') : el('span', 'muted small', dateTime(r.retrieve)), actions(...ops)]);
    })));
    box.appendChild(el('p', 'muted small', t('cp.refineHint')));

    // The account's drops and store purchases (shared by its characters)
    box.appendChild(el('h3', null, t('cp.drops', { n: d.drops.length + d.fortunes.length })));
    box.appendChild(table([['cp.item'], ['cp.progress', 1], ['cp.dropCount', 1]],
      d.drops.map(x => row([Ui.dataName('item', x.item, 'span', 'strong'), [number(x.progress), 'num'], [number(x.dropCount), 'num']]))
        .concat(d.fortunes.map(x => row([[Names.item(x.item) + ' · ' + t('cp.fortune'), 'strong'], [number(x.progress), 'num'], [number(x.dropCount), 'num']])))));
    box.appendChild(el('h3', null, t('cp.purchases', { n: number(d.purchaseCount) })));
    box.appendChild(table([['cp.date'], ['cp.item'], ['cp.count', 1], ['cp.price', 1]], d.purchases.map(x =>
      row([[dateTime(x.date), 'muted small'], Ui.dataName('item', x.item, 'span', 'strong'), [number(x.count), 'num'], [number(x.price) + (x.huntGold ? ' ' + t('cp.huntGold') : ''), 'num']]))));
    if (d.purchaseCount > d.purchases.length) box.appendChild(el('p', 'muted small', t('cp.purchasesMore', { n: d.purchases.length })));

    if (d.atSelect) box.appendChild(el('p', 'muted small', t('cp.atSelect')));
    result.classList.add('cp-result');

    // Each heading starts a card; a card with a wide table (4 columns or more) takes the whole width.
    box.classList.add('cp-grid');
    const nodes = [...box.childNodes];
    box.textContent = '';
    let sec = null;
    for (const n of nodes) {
      if (n.tagName === 'H3') {
        sec = el('section', 'cp-sec');
        box.appendChild(sec);
      }
      (sec || box).appendChild(n);
    }
    for (const s of box.querySelectorAll('.cp-sec')) if ([...s.querySelectorAll('table')].some(tb => tb.querySelectorAll('th').length >= 4)) s.classList.add('wide');
    box.appendChild(result);
  }

  window.CharProgress = { load };
})();
