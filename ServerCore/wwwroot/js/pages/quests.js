// Quests (P5-17 ②): one page per quest with what it is, who gives and takes it, what a player needs to take it, what
// they have to do (kill, collect, go to a place) and the rewards. Built on the content editor's API (api/db/...); saving
// writes System.db and applies it to the running game (P1-24 hot reload; new quests, tasks, requirements and rewards
// too), and online clients fetch the changed quest data (P1-23).
(function () {
  const { el, button, confirmClick } = Ui;
  const t = (k, v) => I18n.t(k, v);
  const ev = (type, v) => (window.DbNames ? DbNames.value(type, v) : v);

  const { refLabel, allRows, refPicker, selectOf, num, cell, check, rows } = DbForm;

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

    // P5-19 ②: the daily Know-It-All: on/off, jobs a day, how often each star rating comes up, and the pool of jobs.
    const dailyPanel = el('section', 'panel');
    async function loadDaily(note) {
      dailyPanel.textContent = '';
      let d;
      try { d = await Api.get('api/daily-quests'); } catch (err) { dailyPanel.appendChild(el('p', 'action-result error', Api.errorText(err))); return; }
      dailyPanel.appendChild(el('h2', null, t('dq.title')));
      dailyPanel.appendChild(el('p', 'muted', t('dq.intro')));
      dailyPanel.appendChild(el('p', d.npc ? null : 'action-result error',
        d.npc ? t('dq.npcAt', { name: Names.npc(d.npc.name), map: Names.map(d.npc.map || ''), n: d.npc.index }) : t('dq.noNpc')));
      const on = check(t('dq.enabled'), d.enabled);
      const perDay = num(d.perDay, 1);
      const weights = d.starWeights.map(w => num(w, 0));
      const top = el('div', 'act-fields');
      top.append(cell(t('dq.switch'), on.label), cell(t('dq.perDay'), perDay));
      const wrow = el('div', 'act-fields star-weights');
      weights.forEach((w, i) => wrow.appendChild(cell(t('dq.weight', { stars: '★'.repeat(i + 1) }), w)));
      dailyPanel.append(top, el('p', 'muted small star-hint', t('dq.weightHint')), wrow);
      const sec = el('div', 'act-section');
      sec.appendChild(el('h4', null, t('dq.pool', { n: d.pool.length })));
      sec.appendChild(el('p', 'muted small', t('dq.poolHint')));
      const starValues = [1, 2, 3, 4, 5];
      const pool = rows(sec, d.pool, e => {
        const quest = refPicker('QuestInfo', e.quest ? { index: e.quest, label: e.name || '' } : null, t('dq.pickQuest'));
        const minL = num(e.minLevel ?? 1, 1), maxL = num(e.maxLevel ?? 0, 0);
        const stars = el('select', 'select');
        for (const s of starValues) { const o = el('option', null, '★'.repeat(s)); o.value = String(s); stars.appendChild(o); }
        stars.value = String(e.stars || 1);
        const node = el('div', 'act-fields');
        node.append(cell(t('dq.quest'), quest.node), cell(t('dq.minLevel'), minL), cell(t('dq.maxLevel'), maxL), cell(t('dq.stars'), stars));
        // Warnings: handed in elsewhere, or also offered by its NPC the usual way.
        if (e.missing) node.appendChild(el('small', 'action-result error', t('dq.missing', { n: e.quest })));
        else if (e.quest && (!e.finishHere || !e.locked || e.others))
          node.appendChild(el('small', 'muted', [!e.finishHere ? t('dq.notHere') : '', !e.locked ? t('dq.notLocked') : '', e.others ? t('dq.others') : ''].filter(Boolean).join(' ')));
        return { node, values: () => ({ quest: quest.value(), minLevel: Number(minL.value), maxLevel: Number(maxL.value), stars: Number(stars.value) }) };
      }, t('dq.addJob'));
      dailyPanel.appendChild(sec);
      const msg = el('p', 'action-result', note || '');
      const save = button(t('q.save'), 'btn btn-primary');
      save.addEventListener('click', async () => {
        save.disabled = true; msg.classList.remove('error');
        try {
          const list = pool.items.filter(x => !x.removed).map(x => x.values());
          if (list.some(x => !x.quest)) throw new Error(t('dq.pickAll'));
          await Api.put('api/daily-quests', { enabled: on.box.checked, perDay: Number(perDay.value), starWeights: weights.map(w => Number(w.value)), pool: list });
          await loadDaily(t('dq.saved'));
        } catch (err) { msg.classList.add('error'); msg.textContent = err instanceof Api.ApiError ? Api.errorText(err) : err.message; }
        finally { save.disabled = false; }
      });
      const row = el('div', 'button-row'); row.append(save);
      dailyPanel.append(row, msg);
    }

    // P5-19: content packs (万事通: one NPC per town with that town's jobs), written as ordinary quests.
    const packPanel = el('section', 'panel');
    root.appendChild(packPanel);
    root.appendChild(dailyPanel);
    async function loadPacks(note) {
      packPanel.textContent = '';
      let packs;
      try { packs = await Api.get('api/packs'); } catch (err) { packPanel.appendChild(el('p', 'action-result error', Api.errorText(err))); return; }
      for (const p of packs) {
        const block = el('div', 'pack-block'); packPanel.appendChild(block);
        const done = p.towns.filter(x => x.installed).length;
        const head = el('div', 'panel-head');
        head.appendChild(el('h2', null, I18n.current() === 'zh' ? p.titleZh : p.title));
        let busy = false;
        const install = confirmClick(button(t(done ? 'q.packFill' : 'q.packInstall'), 'btn btn-small'), async () => {
          if (busy) return;
          busy = true; install.disabled = true;
          try {
            const r = await Api.post('api/packs/' + encodeURIComponent(p.key) + '/install', {});
            // Saved, but did it reach the running game? (as the quest editor's save says)
            const h = (r.save && r.save.hot) || {};
            const later = (h.restart || []).map(x => t('q.restartReason', { type: x.type, n: x.count }));
            let text = t('q.packDone', { towns: r.installed, quests: r.quests, skipped: r.skipped });
            if (r.save && h.worldRunning === false) text += ' ' + t('q.savedStopped');
            else if (later.length) text += ' ' + t('q.savedPartly', { list: later.join('、') });
            if ((h.errors || []).length) text += ' ' + h.errors.join('; ');
            if (r.relinked) text += ' ' + t('dq.relinked');
            if (r.dailyError) text += ' ' + t('dq.notWritten', { msg: r.dailyError });
            await load();
            await loadPacks({ key: p.key, text, error: !!(h.errors || []).length || !!r.dailyError });
            if (p.daily) loadDaily(); // the daily pack places its NPC and fills the pool
          } catch (err) { packSay.classList.add('error'); packSay.textContent = Api.errorText(err); busy = false; install.disabled = false; }
        });
        install.disabled = done === p.towns.length;
        head.appendChild(install);
        block.appendChild(head);
        block.appendChild(el('p', 'muted', (I18n.current() === 'zh' ? p.introZh : p.intro) + ' ' + t('q.packIntro', { done, all: p.towns.length })));
        const list = el('ul', 'pack-towns');
        for (const x of p.towns) {
          const li = el('li', x.installed ? null : 'missing');
          li.append(el('span', null, Names.map(x.map)), el('span', 'muted', x.installed ? t('q.packQuests', { n: x.quests }) : t('q.packMissing')));
          list.appendChild(li);
        }
        block.appendChild(list);
        const packSay = el('p', 'action-result');
        if (note && note.key === p.key) { packSay.textContent = note.text; packSay.classList.toggle('error', note.error); }
        block.appendChild(packSay);
      }
    }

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
      // A quest's name, or the NPC that gives or takes it (English or Chinese).
      const has = s => !!s && (s.toLowerCase().includes(q) || Names.quest(s).toLowerCase().includes(q) || Names.npc(s).toLowerCase().includes(q));
      const rows = quests.filter(x => (!ty || x.QuestType === ty) && (!q || String(x.index) === q || has(x.QuestName)
        || has(x.StartNPC && x.StartNPC.label) || has(x.FinishNPC && x.FinishNPC.label)));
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
          const sync = DbForm.saveRows;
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
      const foot = el('div', 'dialog-actions'); foot.append(actions, msg); // stays at the bottom of the pop-up
      editor.append(foot);
    }

    add.addEventListener('click', () => open(null));
    load();
    loadPacks();
    loadDaily();
  });
})();
