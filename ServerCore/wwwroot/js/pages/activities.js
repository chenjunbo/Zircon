// Activities (P5-17 ①): an activity is on at set times and has any mix of contents, each one chosen with its checkbox:
// rate bonuses, extra drops, online rewards, monsters spawned when it starts, reminder announcements. Kept in
// Activities.json on the server (ServerCore/WebAdmin/Activities.cs).
(function () {
  const { el, button, number, dateTime, lookupInput, confirmClick } = Ui;
  const t = (k, v) => I18n.t(k, v);
  const RATES = ['experience', 'drop', 'gold', 'skill', 'companion'];
  const DAYS = [1, 2, 3, 4, 5, 6, 0]; // Monday first

  Ui.page('activities', function (root) {
    root.appendChild(el('h1', null, t('nav.activities')));
    root.appendChild(el('p', 'muted', t('act.intro')));

    const top = el('section', 'panel');
    const totals = el('p', 'log-info');
    const result = el('p', 'action-result');
    const add = button(t('act.add'), 'btn btn-primary');
    const addRow = el('div', 'button-row'); addRow.append(add);
    top.append(totals, addRow, result);
    root.appendChild(top);

    const listPanel = el('section', 'panel');
    const wrap = el('div', 'table-wrap');
    const table = el('table', 'grid');
    const hr = el('tr');
    for (const h of ['act.name', 'act.when', 'act.contents', 'act.status', 'acc.actions']) hr.appendChild(el('th', null, t(h)));
    const thead = el('thead'); thead.appendChild(hr);
    const tbody = el('tbody');
    table.append(thead, tbody); wrap.appendChild(table);
    listPanel.appendChild(wrap);
    root.appendChild(listPanel);

    const editor = el('div', 'act-editor'); editor.hidden = true;
    root.appendChild(Ui.asDialog(editor));

    let currencies = [];
    const currencyLabel = key => { const c = currencies.find(x => String(x.index) === String(key) || x.name === key); return c ? Ui.currencyName(c) : key; };

    function say(text, error) { result.classList.toggle('error', !!error); result.textContent = text; }

    function when(a) {
      switch (a.schedule) {
        case 'always': return t('act.always');
        case 'window': return t('act.windowText', { from: dateTime(a.from), to: dateTime(a.to) });
        case 'daily': return t('act.dailyText', { start: a.start, end: a.end });
        case 'weekly': return t('act.weeklyText', { days: DAYS.filter(d => a.days.includes(d)).map(d => t('act.day' + d)).join('、'), start: a.start, end: a.end });
        default: return a.schedule;
      }
    }

    function contents(a) {
      const parts = [];
      if (a.rates) for (const k of RATES) if (a.rates[k]) parts.push(t('act.rate.' + k) + ' +' + a.rates[k] + '%');
      if (a.drops) parts.push(t('act.dropsText', { list: a.drops.map(d => Names.item(d.item) + ' 1/' + number(d.chance)).join('、') }));
      if (a.reward) parts.push(t('act.rewardText', { n: a.reward.intervalMinutes, list: [...a.reward.items.map(i => Names.item(i.item) + ' x' + i.count), ...a.reward.currencies.map(c => currencyLabel(c.currency) + ' ' + number(c.amount))].join('、') }));
      if (a.spawns) parts.push(t('act.spawnsText', { list: a.spawns.map(s => Names.monster(s.monster) + ' x' + s.count + ' @' + Names.map(mapName(s.map))).join('、') }));
      if (a.reminder) parts.push(t('act.reminderText', { n: a.reminder.intervalMinutes }));
      return parts.join('；');
    }
    // Spawns keep the map's file name; the lookup gives its description for the Chinese name.
    const mapNames = {};
    const mapName = file => mapNames[file] || file;

    async function load() {
      try {
        const r = await Api.get('api/activities');
        const b = r.bonus;
        const on = RATES.filter(k => b[k]).map(k => t('act.rate.' + k) + ' +' + b[k] + '%');
        totals.textContent = (r.worldRunning ? '' : t('act.worldStopped') + ' ') + t('act.totals', { n: r.items.filter(a => a.running).length, now: dateTime(r.now) })
          + (on.length ? t('act.totalsBonus', { list: on.join('、') }) : '');
        tbody.textContent = '';
        if (!r.items.length) { const tr = el('tr'); const td = el('td', 'empty', t('act.none')); td.colSpan = 5; tr.appendChild(td); tbody.appendChild(tr); }
        for (const a of r.items) Object.assign(mapNames, a.mapNames || {});
        for (const a of r.items) {
          const tr = el('tr');
          let status;
          if (!a.enabled) status = t('act.off');
          else if (a.running) status = t('act.running') + (a.next ? ' · ' + t('act.endsAt', { at: dateTime(a.next) }) : '') + (a.spawned ? ' · ' + t('act.alive', { n: a.alive, of: a.spawned }) : '') + (a.rewards ? ' · ' + t('act.rewardsGiven', { n: a.rewards }) : '');
          else status = a.next ? t('act.startsAt', { at: dateTime(a.next) }) : t('act.waiting');
          const act = el('td', 'actions-cell');
          const tog = button(a.enabled ? t('ann.turnOff') : t('ann.turnOn'), 'btn btn-small');
          tog.addEventListener('click', async () => {
            try { await Api.post('api/activities/' + a.id + '/enabled', { enabled: !a.enabled }); say(a.enabled ? t('act.turnedOff') : t('act.turnedOn')); load(); }
            catch (err) { say(Api.errorText(err), true); }
          });
          const edit = button(t('ann.edit'), 'btn btn-small');
          edit.addEventListener('click', () => open(a));
          const del = confirmClick(button(t('ann.delete'), 'btn btn-small btn-danger'), async () => {
            try { await Api.del('api/activities/' + a.id); say(t('act.deleted')); load(); } catch (err) { say(Api.errorText(err), true); }
          });
          act.append(tog, edit, del);
          const name = el('td', a.enabled ? null : 'muted');
          name.append(el('span', a.running ? 'badge ok' : 'badge', a.running ? t('act.badgeOn') : t('act.badgeOff')), document.createTextNode(' ' + a.name));
          tr.append(name, el('td', null, when(a)), el('td', null, contents(a)), el('td', null, status), act);
          tbody.appendChild(tr);
        }
      } catch (err) { totals.textContent = Api.errorText(err); }
    }

    // ---------- editor ----------

    function field(form, label, node, cls) {
      const w = el('div', 'db-field' + (cls ? ' ' + cls : ''));
      w.append(el('label', null, label), node);
      form.appendChild(w);
      return w;
    }
    function numberInput(value, min, max) {
      const i = el('input', 'filter'); i.type = 'number'; i.min = String(min); if (max) i.max = String(max); i.value = String(value ?? '');
      return i;
    }
    function check(label, checked) {
      const l = el('label', 'db-check'); const c = el('input'); c.type = 'checkbox'; c.checked = !!checked;
      l.append(c, document.createTextNode(label));
      return { label: l, box: c };
    }
    // A list of rows (extra drops, reward items ...): make(row data) returns { node, read() }.
    function rows(container, list, make, addLabel) {
      const items = [];
      const body = el('div', 'act-rows');
      const plus = button(addLabel, 'btn btn-small');
      function addOne(d) {
        const r = make(d || {});
        const remove = button('×', 'btn btn-small'); remove.title = t('act.removeRow'); remove.setAttribute('aria-label', t('act.removeRow'));
        const line = el('div', 'act-row'); line.append(r.node, remove);
        remove.addEventListener('click', () => { items.splice(items.indexOf(r), 1); line.remove(); });
        items.push(r); body.appendChild(line);
      }
      (list && list.length ? list : [null]).forEach(addOne);
      plus.addEventListener('click', () => addOne(null));
      container.append(body, plus);
      return () => items.map(r => r.read());
    }
    function lookup(path, placeholder, value, label, format) {
      const l = lookupInput(path, placeholder, label, format);
      l.input.value = value || '';
      const w = el('span', 'act-lookup'); w.append(l.input, l.list);
      return { node: w, input: l.input };
    }
    const itemLookup = v => lookup('api/lookup/items', t('mail.item'), v, r => r.name, r => Names.item(r.name));
    const monsterLookup = (v, ph) => lookup('api/lookup/monsters', ph || t('ply.monster'), v, r => r.name, r => Names.monster(r.name) + ' · Lv ' + r.level + (r.boss ? ' · BOSS' : ''));
    const mapLookup = (v, ph) => lookup('api/lookup/maps', ph || t('ply.map'), v, r => { mapNames[r.fileName] = r.description; return r.fileName; }, r => Names.map(r.description) + ' (' + r.fileName + ')');
    function labelled(label, node) { const w = el('span', 'act-cell'); w.append(el('small', 'muted', label), node); return w; }

    function open(a) {
      a = a || { enabled: true, schedule: 'always', days: [] };
      editor.textContent = '';
      editor.appendChild(el('h2', null, a.id ? t('act.editTitle', { name: a.name }) : t('act.add')));

      const basic = el('div', 'db-form');
      const name = el('input', 'filter'); name.maxLength = 50; name.value = a.name || '';
      field(basic, t('act.name'), name);
      const enabled = check(t('act.enabled'), a.enabled);
      field(basic, t('act.switch'), enabled.label);
      const sched = el('select', 'select');
      for (const v of ['always', 'window', 'daily', 'weekly']) { const o = el('option', null, t('act.sched.' + v)); o.value = v; sched.appendChild(o); }
      sched.value = a.schedule;
      field(basic, t('act.when'), sched);
      const from = el('input', 'filter'); from.type = 'datetime-local'; from.value = a.from || '';
      const to = el('input', 'filter'); to.type = 'datetime-local'; to.value = a.to || '';
      const start = el('input', 'filter'); start.type = 'time'; start.value = a.start || '20:00';
      const end = el('input', 'filter'); end.type = 'time'; end.value = a.end || '22:00';
      const fFrom = field(basic, t('act.from'), from), fTo = field(basic, t('act.to'), to);
      const fStart = field(basic, t('act.startTime'), start), fEnd = field(basic, t('act.endTime'), end);
      const daysBox = el('div', 'act-days');
      const dayChecks = DAYS.map(d => { const c = check(t('act.day' + d), a.days.includes(d)); c.box.value = String(d); daysBox.appendChild(c.label); return c; });
      const fDays = field(basic, t('act.days'), daysBox, 'wide');
      const syncSched = () => {
        const v = sched.value;
        fFrom.hidden = fTo.hidden = v !== 'window';
        fStart.hidden = fEnd.hidden = !(v === 'daily' || v === 'weekly');
        fDays.hidden = v !== 'weekly';
      };
      sched.addEventListener('change', syncSched); syncSched();
      const startMsg = el('input', 'filter'); startMsg.maxLength = 200; startMsg.value = a.startMessage || ''; startMsg.placeholder = t('act.msgDefault');
      const endMsg = el('input', 'filter'); endMsg.maxLength = 200; endMsg.value = a.endMessage || ''; endMsg.placeholder = t('act.msgDefault');
      field(basic, t('act.startMessage'), startMsg, 'wide');
      field(basic, t('act.endMessage'), endMsg, 'wide');
      editor.appendChild(basic);
      editor.appendChild(el('p', 'muted small', t('act.timeHint')));

      // Contents: each a checkbox; checked shows its settings.
      editor.appendChild(el('h3', null, t('act.contents')));
      editor.appendChild(el('p', 'muted small', t('act.contentsHint')));
      const picks = el('div', 'act-picks');
      editor.appendChild(picks);
      const sections = el('div', 'act-sections');
      editor.appendChild(sections);
      function content(key, on, build) {
        const c = check(t('act.c.' + key), on);
        picks.appendChild(c.label);
        const sec = el('section', 'act-section');
        sec.appendChild(el('h4', null, t('act.c.' + key)));
        const read = build(sec);
        sections.appendChild(sec);
        const sync = () => { sec.hidden = !c.box.checked; };
        c.box.addEventListener('change', sync); sync();
        return () => c.box.checked ? read() : null;
      }

      const rateReaders = {};
      for (const k of RATES)
        rateReaders[k] = content('rate.' + k, a.rates && a.rates[k], sec => {
          const f = el('div', 'db-form');
          const n = numberInput(a.rates && a.rates[k] ? a.rates[k] : 100, 1, 1000);
          field(f, t('act.percent'), n);
          sec.appendChild(f);
          return () => Number(n.value) || 0;
        });

      const readDrops = content('drops', !!a.drops, sec => {
        sec.appendChild(el('p', 'muted small', t('act.dropsHint')));
        return rows(sec, a.drops, d => {
          const item = itemLookup(d.item), chance = numberInput(d.chance || 100, 1, 1000000), amount = numberInput(d.amount || 1, 1, 10000);
          const mob = monsterLookup(d.monster, t('act.anyMonster')), map = mapLookup(d.map, t('act.anyMap'));
          const boss = check(t('act.bossOnly'), d.bossOnly);
          const node = el('div', 'act-fields');
          node.append(labelled(t('mail.item'), item.node), labelled(t('act.chance'), chance), labelled(t('act.amount'), amount),
            labelled(t('ply.monster'), mob.node), labelled(t('ply.map'), map.node), boss.label);
          return { node, read: () => ({ item: item.input.value.trim(), chance: Number(chance.value), amount: Number(amount.value), monster: mob.input.value.trim() || null, map: map.input.value.trim() || null, bossOnly: boss.box.checked }) };
        }, t('act.addDrop'));
      });

      const readReward = content('reward', !!a.reward, sec => {
        const f = el('div', 'db-form');
        const every = numberInput(a.reward ? a.reward.intervalMinutes : 30, 1, 1440);
        field(f, t('act.everyMinutes'), every);
        const atStart = check(t('act.atStart'), a.reward && a.reward.atStart);
        field(f, t('act.atStartLabel'), atStart.label);
        sec.append(f, el('p', 'muted small', t('act.rewardHint')), el('h5', null, t('act.rewardItems')));
        const readItems = rows(sec, a.reward && a.reward.items, d => {
          const item = itemLookup(d.item), count = numberInput(d.count || 1, 1, 10000);
          const node = el('div', 'act-fields'); node.append(labelled(t('mail.item'), item.node), labelled(t('act.amount'), count));
          return { node, read: () => ({ item: item.input.value.trim(), count: Number(count.value) }) };
        }, t('act.addItem'));
        sec.appendChild(el('h5', null, t('act.rewardCurrencies')));
        const readMoney = rows(sec, a.reward && a.reward.currencies, d => {
          const cur = el('select', 'select');
          for (const c of currencies) { const o = el('option', null, Ui.currencyName(c)); o.value = String(c.index); cur.appendChild(o); }
          if (d.currency) cur.value = String(currencies.find(c => String(c.index) === String(d.currency) || c.name === d.currency)?.index ?? '');
          const amount = numberInput(d.amount || 100, 1, 1000000000);
          const node = el('div', 'act-fields'); node.append(labelled(t('cur.title'), cur), labelled(t('cur.amount'), amount));
          return { node, read: () => ({ currency: cur.value, amount: Number(amount.value) }) };
        }, t('act.addCurrency'));
        return () => ({ intervalMinutes: Number(every.value), atStart: atStart.box.checked, items: readItems().filter(i => i.item), currencies: readMoney().filter(c => c.currency && c.amount > 0) });
      });

      const readSpawns = content('spawns', !!a.spawns, sec => {
        sec.appendChild(el('p', 'muted small', t('act.spawnsHint')));
        return rows(sec, a.spawns, d => {
          const mob = monsterLookup(d.monster), map = mapLookup(d.map), count = numberInput(d.count || 1, 1, 100);
          const x = numberInput(d.x ?? '', 0), y = numberInput(d.y ?? '', 0);
          const removeEnd = check(t('act.removeAtEnd'), d.removeAtEnd !== false);
          const node = el('div', 'act-fields');
          node.append(labelled(t('ply.monster'), mob.node), labelled(t('ply.map'), map.node), labelled(t('act.amount'), count),
            labelled('X', x), labelled('Y', y), removeEnd.label);
          return { node, read: () => ({ monster: mob.input.value.trim(), map: map.input.value.trim(), count: Number(count.value),
            x: x.value === '' ? null : Number(x.value), y: y.value === '' ? null : Number(y.value), removeAtEnd: removeEnd.box.checked }) };
        }, t('act.addSpawn'));
      });

      const readReminder = content('reminder', !!a.reminder, sec => {
        const f = el('div', 'db-form');
        const every = numberInput(a.reminder ? a.reminder.intervalMinutes : 30, 1, 1440);
        const text = el('input', 'filter'); text.maxLength = 200; text.value = a.reminder ? a.reminder.text : '';
        field(f, t('act.everyMinutes'), every); field(f, t('act.reminderTextLabel'), text, 'wide');
        sec.appendChild(f);
        return () => ({ intervalMinutes: Number(every.value), text: text.value.trim() });
      });

      const msg = el('p', 'action-result');
      const save = button(t('ud.save'), 'btn btn-primary');
      save.addEventListener('click', async () => {
        msg.classList.remove('error');
        const rates = {}; let anyRate = false;
        for (const k of RATES) { const v = rateReaders[k](); rates[k] = v || 0; if (v !== null) anyRate = true; }
        const reward = readReward();
        const body = {
          name: name.value.trim(), enabled: enabled.box.checked, schedule: sched.value,
          from: sched.value === 'window' ? from.value || null : null, to: sched.value === 'window' ? to.value || null : null,
          start: start.value, end: end.value, days: dayChecks.filter(c => c.box.checked).map(c => Number(c.box.value)),
          startMessage: startMsg.value.trim() || null, endMessage: endMsg.value.trim() || null,
          rates: anyRate ? rates : null,
          drops: (() => { const d = readDrops(); return d ? d.filter(x => x.item) : null; })(),
          reward,
          spawns: (() => { const s = readSpawns(); return s ? s.filter(x => x.monster || x.map) : null; })(),
          reminder: readReminder(),
        };
        try {
          if (a.id) await Api.put('api/activities/' + a.id, body); else await Api.post('api/activities', body);
          editor.hidden = true; say(t('act.saved')); load();
        } catch (err) { msg.classList.add('error'); msg.textContent = Api.errorText(err); }
      });
      const row = el('div', 'button-row'); row.append(save);
      const foot = el('div', 'dialog-actions'); foot.append(row, msg); // stays at the bottom of the pop-up
      editor.append(foot);
      editor.hidden = false;
    }

    add.addEventListener('click', () => open(null));
    (async () => {
      try { currencies = await Api.get('api/lookup/currencies'); } catch { currencies = []; }
      load();
    })();
    const timer = setInterval(() => { if (!document.body.contains(root)) clearInterval(timer); else if (editor.hidden) load(); }, 15000);
  });
})();
