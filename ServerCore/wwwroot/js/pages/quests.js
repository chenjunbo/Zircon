// Quests (P5-17 ②): one page per quest with what it is, who gives and takes it, what a player needs to take it, what
// they have to do (kill, collect, go to a place) and the rewards. Built on the content editor's API (api/db/...); saving
// writes System.db and applies it to the running game (P1-24 hot reload; new quests, tasks, requirements and rewards
// too), and online clients fetch the changed quest data (P1-23).
(function () {
  const { el, button, number, lookupInput, confirmClick } = Ui;
  const t = (k, v) => I18n.t(k, v);
  const ev = (type, v) => (window.DbNames ? DbNames.value(type, v) : v);

  // "<map> - <region>" in the interface language (either name may contain " - ").
  function regionLabel(label) {
    if (!label) return label;
    for (const both of [true, false])
      for (let i = label.indexOf(' - '); i > 0; i = label.indexOf(' - ', i + 1)) {
        const map = label.slice(0, i), region = label.slice(i + 3);
        const m = Names.map(map) !== map, r = Names.region(region) !== region;
        if (both ? m && r : m || r) return Names.map(map) + ' - ' + Names.region(region);
      }
    return label;
  }
  const refLabel = (type, ref) => {
    if (!ref) return '';
    const l = ref.label || '';
    switch (type) {
      case 'NPCInfo': return Names.npc(l);
      case 'ItemInfo': return Names.item(l);
      case 'MonsterInfo': return Names.monster(l);
      case 'MapInfo': return Names.map(l);
      case 'QuestInfo': return Names.quest(l);
      case 'MapRegion': return regionLabel(l);
      default: return l;
    }
  };

  async function allRows(type, where) {
    const out = [];
    for (let page = 1; ; page++) {
      const r = await Api.get('api/db/' + type + '?pageSize=500&page=' + page + (where ? '&where=' + encodeURIComponent(where) : ''));
      out.push(...r.items);
      if (page * 500 >= r.matched) return out;
    }
  }

  // A search box for a row of a table (by English or Chinese name or number): shows the name in the interface language
  // and keeps the row's index.
  function refPicker(type, ref, placeholder) {
    const l = lookupInput('api/db/' + type + '/lookup', placeholder, r => '#' + r.index + ' ' + refLabel(type, r), r => r.label);
    let index = ref ? ref.index : null;
    l.input.value = ref ? '#' + ref.index + ' ' + refLabel(type, ref) : '';
    l.input.addEventListener('change', () => {
      const m = /^#(\d+)/.exec(l.input.value.trim());
      index = l.input.value.trim() === '' ? null : (m ? Number(m[1]) : index);
    });
    const node = el('span', 'act-lookup'); node.append(l.input, l.list);
    return { node, value: () => index };
  }

  function selectOf(enumType, values, value, empty) {
    const s = el('select', 'select');
    if (empty) { const o = el('option', null, empty); o.value = ''; s.appendChild(o); }
    for (const v of values) { const o = el('option', null, ev(enumType, v)); o.value = v; s.appendChild(o); }
    s.value = values.includes(value) ? value : (empty ? '' : values[0]);
    return s;
  }
  const num = (v, min) => { const i = el('input', 'filter'); i.type = 'number'; if (min !== undefined) i.min = String(min); i.value = String(v ?? 0); return i; };
  const cell = (label, node) => { const w = el('span', 'act-cell'); w.append(el('small', 'muted', label), node); return w; };
  const check = (label, on) => { const l = el('label', 'db-check'); const c = el('input'); c.type = 'checkbox'; c.checked = !!on; l.append(c, document.createTextNode(label)); return { label: l, box: c }; };

  Ui.page('quests', function (root) {
    root.appendChild(el('h1', null, t('nav.quests')));
    root.appendChild(el('p', 'muted', t('q.intro')));

    const top = el('section', 'panel');
    const bar = el('div', 'toolbar');
    const search = el('input', 'filter'); search.placeholder = t('q.search'); search.setAttribute('aria-label', t('q.search'));
    const typeFilter = el('select', 'select'); typeFilter.setAttribute('aria-label', t('q.type'));
    const add = button(t('q.add'), 'btn btn-primary');
    bar.append(search, typeFilter, add);
    const result = el('p', 'action-result');
    top.append(bar, result);
    root.appendChild(top);

    const listPanel = el('section', 'panel');
    const wrap = el('div', 'table-wrap');
    const table = el('table', 'grid');
    const hr = el('tr');
    for (const h of ['q.index', 'q.name', 'q.type', 'q.startNpc', 'q.finishNpc', 'q.parts', 'acc.actions']) hr.appendChild(el('th', null, t(h)));
    const thead = el('thead'); thead.appendChild(hr);
    const tbody = el('tbody');
    table.append(thead, tbody); wrap.appendChild(table);
    listPanel.appendChild(wrap);
    root.appendChild(listPanel);

    const editor = el('div', 'act-editor'); editor.hidden = true;
    root.appendChild(Ui.asDialog(editor));

    const say = (text, error) => { result.classList.toggle('error', !!error); result.textContent = text; };
    let schemas = {}, quests = [], counts = {};

    async function load() {
      try {
        if (!schemas.QuestInfo)
          for (const ty of ['QuestInfo', 'QuestRequirement', 'QuestReward', 'QuestTask', 'QuestTaskMonsterDetails'])
            schemas[ty] = Object.fromEntries((await Api.get('api/db/' + ty + '/schema')).fields.map(f => [f.name, f]));
        if (!typeFilter.options.length) {
          const o = el('option', null, t('q.allTypes')); o.value = ''; typeFilter.appendChild(o);
          for (const v of schemas.QuestInfo.QuestType.values) { const x = el('option', null, ev('QuestType', v)); x.value = v; typeFilter.appendChild(x); }
        }
        quests = await allRows('QuestInfo');
        counts = {};
        for (const [ty, key] of [['QuestRequirement', 'req'], ['QuestTask', 'task'], ['QuestReward', 'reward']])
          for (const r of await allRows(ty)) if (r.Quest) { const c = counts[r.Quest.index] ||= { req: 0, task: 0, reward: 0 }; c[key]++; }
        show();
      } catch (err) { say(Api.errorText(err), true); }
    }

    function show() {
      const q = search.value.trim().toLowerCase(), ty = typeFilter.value;
      tbody.textContent = '';
      const rows = quests.filter(x => (!ty || x.QuestType === ty) && (!q || String(x.index) === q || (x.QuestName || '').toLowerCase().includes(q) || Names.quest(x.QuestName || '').toLowerCase().includes(q)));
      if (!rows.length) { const tr = el('tr'); const td = el('td', 'empty', t('q.none')); td.colSpan = 7; tr.appendChild(td); tbody.appendChild(tr); }
      for (const x of rows) {
        const c = counts[x.index] || { req: 0, task: 0, reward: 0 };
        const tr = el('tr');
        const edit = button(t('ann.edit'), 'btn btn-small');
        edit.addEventListener('click', () => open(x.index));
        const act = el('td', 'actions-cell'); act.append(edit);
        tr.append(el('td', 'num', '#' + x.index), Ui.dataName('quest', x.QuestName, 'td'), el('td', null, ev('QuestType', x.QuestType)),
          el('td', null, refLabel('NPCInfo', x.StartNPC) || '–'), el('td', null, refLabel('NPCInfo', x.FinishNPC) || '–'),
          el('td', null, t('q.partsText', { r: c.req, t: c.task, w: c.reward })), act);
        tbody.appendChild(tr);
      }
    }
    search.addEventListener('input', show);
    typeFilter.addEventListener('change', show);

    // Rows of one child table: rows(container, existing rows, make(row) -> { node, values() }, add label) -> { read() }.
    function rows(container, list, make, addLabel) {
      const items = [];
      const body = el('div', 'act-rows');
      const plus = button(addLabel, 'btn btn-small');
      function addOne(row) {
        const r = make(row || {});
        r.index = row ? row.index : null;
        const remove = button('×', 'btn btn-small'); remove.title = t('act.removeRow'); remove.setAttribute('aria-label', t('act.removeRow'));
        const line = el('div', 'act-row'); line.append(r.node, remove);
        remove.addEventListener('click', () => { r.removed = true; line.remove(); });
        items.push(r); body.appendChild(line);
      }
      (list || []).forEach(addOne);
      plus.addEventListener('click', () => addOne(null));
      container.append(body, plus);
      return { items };
    }

    async function open(index) {
      editor.textContent = '';
      editor.appendChild(el('h2', null, t('ann.edit')));
      editor.hidden = false;
      let quest = { QuestType: 'General' }, reqs = [], rewards = [], tasks = [], details = {};
      try {
        if (index != null) {
          quest = (await Api.get('api/db/QuestInfo/' + index)).row;
          reqs = await allRows('QuestRequirement', 'Quest:' + index);
          rewards = await allRows('QuestReward', 'Quest:' + index);
          tasks = await allRows('QuestTask', 'Quest:' + index);
          for (const task of tasks) details[task.index] = await allRows('QuestTaskMonsterDetails', 'Task:' + task.index);
        }
      } catch (err) { editor.appendChild(el('p', 'action-result error', Api.errorText(err))); return; }
      editor.textContent = '';
      editor.appendChild(el('h2', null, index != null ? t('q.editTitle', { name: Names.quest(quest.QuestName), n: index }) : t('q.add')));

      const basic = el('div', 'db-form');
      const field = (label, node, wide) => { const w = el('div', 'db-field' + (wide ? ' wide' : '')); w.append(el('label', null, label), node); basic.appendChild(w); };
      const name = el('input', 'filter'); name.value = quest.QuestName || '';
      field(t('q.nameEn'), name);
      if (index != null && Names.quest(quest.QuestName) !== quest.QuestName) field(t('q.nameZh'), el('span', null, Names.quest(quest.QuestName)));
      const qtype = selectOf('QuestType', schemas.QuestInfo.QuestType.values, quest.QuestType);
      field(t('q.type'), qtype);
      const startNpc = refPicker('NPCInfo', quest.StartNPC, t('q.npcSearch'));
      const finishNpc = refPicker('NPCInfo', quest.FinishNPC, t('q.npcSearch'));
      field(t('q.startNpc'), startNpc.node); field(t('q.finishNpc'), finishNpc.node);
      const texts = {};
      for (const k of ['AcceptText', 'ProgressText', 'CompletedText', 'ArchiveText']) {
        const a = el('textarea'); a.rows = 2; a.value = quest[k] || '';
        texts[k] = a; field(t('q.text.' + k), a, true);
      }
      editor.appendChild(basic);
      editor.appendChild(el('p', 'muted small', t('q.typeHint')));

      // Requirements: what a player needs to take it.
      const reqSec = el('section', 'act-section'); reqSec.appendChild(el('h4', null, t('q.requirements')));
      const reqRows = rows(reqSec, reqs, r => {
        const type = selectOf('QuestRequirementType', schemas.QuestRequirement.Requirement.values, r.Requirement);
        const level = num(r.IntParameter1, 0);
        const other = refPicker('QuestInfo', r.QuestParameter, t('q.questSearch'));
        const cls = selectOf('RequiredClass', schemas.QuestRequirement.Class.values, r.Class || 'None');
        const cLevel = cell(t('q.level'), level), cQuest = cell(t('q.otherQuest'), other.node), cClass = cell(t('q.class'), cls);
        const sync = () => {
          const v = type.value;
          cLevel.hidden = !(v === 'MinLevel' || v === 'MaxLevel');
          cQuest.hidden = !(v === 'NotAccepted' || v === 'HaveCompleted' || v === 'HaveNotCompleted');
          cClass.hidden = v !== 'Class';
        };
        type.addEventListener('change', sync); sync();
        const node = el('div', 'act-fields'); node.append(cell(t('q.reqType'), type), cLevel, cQuest, cClass);
        return { node, values: () => ({ Requirement: type.value, IntParameter1: Number(level.value) || 0, QuestParameter: other.value(), Class: cls.value }) };
      }, t('q.addRequirement'));
      editor.appendChild(reqSec);

      // Tasks: what they have to do.
      const taskSec = el('section', 'act-section'); taskSec.appendChild(el('h4', null, t('q.tasks')));
      taskSec.appendChild(el('p', 'muted small', t('q.tasksHint')));
      const taskRows = rows(taskSec, tasks, r => {
        const type = selectOf('QuestTaskType', schemas.QuestTask.Task.values, r.Task);
        const amount = num(r.Amount ?? 1, 1);
        const desc = el('input', 'filter'); desc.value = r.MobDescription || ''; desc.placeholder = t('q.mobDescHint');
        const item = refPicker('ItemInfo', r.ItemParameter, t('mail.item'));
        const region = refPicker('MapRegion', r.RegionParameter, t('q.regionSearch'));
        const cItem = cell(t('mail.item'), item.node), cRegion = cell(t('q.region'), region.node);
        const node = el('div', 'act-fields q-task');
        node.append(cell(t('q.taskType'), type), cell(t('act.amount'), amount), cell(t('q.mobDesc'), desc), cItem, cRegion);
        // The monsters that count for it (kill) or drop the item (collect), with the chance.
        const monsters = el('div', 'q-details');
        monsters.appendChild(el('small', 'muted', t('q.monsters')));
        const detailRows = rows(monsters, details[r.index], d => {
          const mob = refPicker('MonsterInfo', d.Monster, t('ply.monster'));
          const map = refPicker('MapInfo', d.Map, t('act.anyMap'));
          const chance = num(d.Chance ?? 1, 1), dAmount = num(d.Amount ?? 1, 1);
          const cChance = cell(t('q.dropChance'), chance), cDropAmount = cell(t('q.dropAmount'), dAmount);
          const line = el('div', 'act-fields'); line.append(cell(t('ply.monster'), mob.node), cell(t('ply.map'), map.node), cChance, cDropAmount);
          return { node: line, values: () => ({ Monster: mob.value(), Map: map.value(), Chance: Number(chance.value) || 1, Amount: Number(dAmount.value) || 1 }) };
        }, t('q.addMonster'));
        node.appendChild(monsters);
        const sync = () => {
          const v = type.value;
          cItem.hidden = v !== 'GainItem';
          cRegion.hidden = v !== 'VisitRegion';
          monsters.hidden = v === 'VisitRegion';
        };
        type.addEventListener('change', sync); sync();
        return { node, details: detailRows, values: () => ({ Task: type.value, Amount: Number(amount.value) || 1, MobDescription: desc.value, ItemParameter: item.value(), RegionParameter: region.value() }) };
      }, t('q.addTask'));
      editor.appendChild(taskSec);

      // Rewards.
      const rewSec = el('section', 'act-section'); rewSec.appendChild(el('h4', null, t('q.rewards')));
      rewSec.appendChild(el('p', 'muted small', t('q.rewardsHint')));
      const rewRows = rows(rewSec, rewards, r => {
        const item = refPicker('ItemInfo', r.Item, t('mail.item'));
        const amount = num(r.Amount ?? 1, 1);
        const choice = check(t('q.choice'), r.Choice), bound = check(t('q.bound'), r.Bound);
        const duration = num(r.Duration ?? 0, 0);
        const cls = selectOf('RequiredClass', schemas.QuestReward.Class.values, r.Class || 'All');
        const node = el('div', 'act-fields');
        node.append(cell(t('mail.item'), item.node), cell(t('act.amount'), amount), cell(t('q.duration'), duration), cell(t('q.forClass'), cls), choice.label, bound.label);
        return { node, values: () => ({ Item: item.value(), Amount: Number(amount.value) || 1, Choice: choice.box.checked, Bound: bound.box.checked, Duration: Number(duration.value) || 0, Class: cls.value }) };
      }, t('q.addReward'));
      editor.appendChild(rewSec);

      const msg = el('p', 'action-result');
      const save = button(t('q.save'), 'btn btn-primary');
      save.addEventListener('click', async () => {
        msg.classList.remove('error'); msg.textContent = t('q.saving');
        save.disabled = true;
        try {
          const values = { QuestName: name.value.trim(), QuestType: qtype.value, StartNPC: startNpc.value(), FinishNPC: finishNpc.value() };
          for (const k in texts) values[k] = texts[k].value;
          if (!values.QuestName) throw new Error(t('q.needName'));
          let qi = index;
          if (qi == null) qi = (await Api.post('api/db/QuestInfo', { values })).row.index;
          else await Api.put('api/db/QuestInfo/' + qi, { values });
          // Each child row: changed ones updated, new ones created, removed ones deleted.
          async function sync(type, items, parent, extra) {
            for (const it of items) {
              if (it.removed) { if (it.index != null) await Api.del('api/db/' + type + '/' + it.index + '?cascade=true'); continue; }
              const v = Object.assign(it.values(), parent);
              if (it.index == null) it.index = (await Api.post('api/db/' + type, { values: v })).row.index;
              else await Api.put('api/db/' + type + '/' + it.index, { values: v });
              if (extra) await extra(it);
            }
          }
          await sync('QuestRequirement', reqRows.items, { Quest: qi });
          await sync('QuestReward', rewRows.items, { Quest: qi });
          await sync('QuestTask', taskRows.items, { Quest: qi }, it => sync('QuestTaskMonsterDetails', it.details.items, { Task: it.index }));
          const saved = await Api.post('api/db/save', {});
          const h = saved.hot || {};
          const later = (h.restart || []).map(r => t('q.restartReason', { type: r.type, n: r.count }));
          msg.textContent = h.worldRunning === false ? t('q.savedStopped')
            : later.length ? t('q.savedPartly', { list: later.join('、') }) : t('q.saved');
          index = qi;
          load();
        } catch (err) { msg.classList.add('error'); msg.textContent = Api.errorText(err); }
        finally { save.disabled = false; }
      });
      const actions = el('div', 'button-row'); actions.append(save);
      if (index != null) {
        const del = confirmClick(button(t('q.delete'), 'btn btn-danger'), async () => {
          try {
            await Api.del('api/db/QuestInfo/' + index + '?cascade=true');
            const saved = await Api.post('api/db/save', {});
            editor.hidden = true;
            say((saved.hot && (saved.hot.restart || []).length) ? t('q.deletedRestart') : t('q.deleted'));
            load();
          } catch (err) { msg.classList.add('error'); msg.textContent = Api.errorText(err); }
        });
        actions.append(del);
      }
      editor.append(actions, msg);
    }

    add.addEventListener('click', () => open(null));
    load();
  });
})();
