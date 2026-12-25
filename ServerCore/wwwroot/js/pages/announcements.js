// Scheduled announcements (P5-9): every N minutes or at daily times; kept in Announcements.json on the server.
(function () {
  const { el, button, number, dateTime } = Ui;
  const t = (k, v) => I18n.t(k, v);

  Ui.page('announcements', function (root) {
    root.appendChild(el('h1', null, t('nav.announcements')));
    root.appendChild(el('p', 'muted', t('ann.intro')));

    const addPanel = el('section', 'panel');
    addPanel.appendChild(el('h2', null, t('ann.add')));
    const form = el('div', 'toolbar');
    const text = el('input', 'filter grow'); text.maxLength = 200; text.placeholder = t('ann.text'); text.setAttribute('aria-label', t('ann.text'));
    const every = el('input', 'filter short'); every.type = 'number'; every.min = '0'; every.value = '0'; every.title = t('ann.every'); every.setAttribute('aria-label', t('ann.every'));
    const times = el('input', 'filter'); times.placeholder = t('ann.timesShort'); times.title = t('ann.timesHint'); times.setAttribute('aria-label', t('ann.times'));
    const add = button(t('ann.addBtn'), 'btn btn-primary');
    form.append(text, el('span', 'muted', t('ann.every')), every, el('span', 'muted', t('ann.times')), times, add);
    const addResult = el('p', 'action-result');
    addPanel.append(form, addResult);
    root.appendChild(addPanel);

    const listPanel = el('section', 'panel');
    const summary = el('p', 'log-info');
    const result = el('p', 'action-result');
    const wrap = el('div', 'table-wrap');
    const table = el('table', 'grid');
    const hr = el('tr');
    for (const h of ['ann.text', 'ann.schedule', 'ann.next', 'ann.last', 'ann.count', 'acc.actions']) hr.appendChild(el('th', null, t(h)));
    const thead = el('thead'); thead.appendChild(hr);
    const tbody = el('tbody');
    table.append(thead, tbody); wrap.appendChild(table);
    listPanel.append(summary, result, wrap);
    root.appendChild(listPanel);

    const parseTimes = s => s.split(/[,，\s]+/).map(x => x.trim()).filter(Boolean);
    async function call(fn, ok) {
      result.classList.remove('error');
      try { await fn(); result.textContent = ok; load(); } catch (err) { result.classList.add('error'); result.textContent = Api.errorText(err); }
    }

    add.addEventListener('click', async () => {
      addResult.classList.remove('error');
      try {
        await Api.post('api/announcements', { text: text.value, intervalMinutes: Number(every.value) || 0, times: parseTimes(times.value) });
        addResult.textContent = t('ann.added'); text.value = ''; load();
      } catch (err) { addResult.classList.add('error'); addResult.textContent = Api.errorText(err); }
    });

    async function load() {
      try {
        const r = await Api.get('api/announcements');
        summary.textContent = t('ann.summary', { n: r.items.length, now: r.now });
        tbody.textContent = '';
        if (!r.items.length) { const tr = el('tr'); const td = el('td', 'empty', t('ann.none')); td.colSpan = 6; tr.appendChild(td); tbody.appendChild(tr); }
        for (const a of r.items) {
          const tr = el('tr');
          const sched = [];
          if (a.intervalMinutes) sched.push(t('ann.everyN', { n: a.intervalMinutes }));
          if (a.times.length) sched.push(t('ann.daily', { times: a.times.join('、') }));
          const act = el('td', 'actions-cell');
          const tog = button(a.enabled ? t('ann.turnOff') : t('ann.turnOn'), 'btn btn-small');
          tog.addEventListener('click', () => call(() => Api.put('api/announcements/' + a.id, { enabled: !a.enabled }), t('ie.saved')));
          const send = button(t('ann.sendNow'), 'btn btn-small');
          send.addEventListener('click', () => call(async () => { const x = await Api.post('api/announcements/' + a.id + '/send', {}); result.textContent = t('ann.sent', { n: x.sent }); }, t('ann.sentOk')));
          const edit = button(t('ann.edit'), 'btn btn-small');
          edit.addEventListener('click', () => {
            const row = el('div', 'toolbar');
            const tx = el('input', 'filter grow'); tx.value = a.text; tx.maxLength = 200; tx.setAttribute('aria-label', t('ann.text'));
            const ev = el('input', 'filter short'); ev.type = 'number'; ev.min = '0'; ev.value = String(a.intervalMinutes); ev.setAttribute('aria-label', t('ann.every'));
            const tm = el('input', 'filter'); tm.value = a.times.join(' '); tm.setAttribute('aria-label', t('ann.times'));
            const save = button(t('ud.save'), 'btn btn-primary btn-small');
            save.addEventListener('click', () => call(() => Api.put('api/announcements/' + a.id, { text: tx.value, intervalMinutes: Number(ev.value) || 0, times: parseTimes(tm.value) }), t('ie.saved')));
            row.append(tx, ev, tm, save);
            act.textContent = ''; act.appendChild(row);
          });
          const del = button(t('ann.delete'), 'btn btn-small btn-danger');
          let armed = false;
          del.addEventListener('click', () => {
            if (!armed) { armed = true; del.textContent = t('acc.confirm2'); setTimeout(() => { armed = false; del.textContent = t('ann.delete'); }, 4000); return; }
            call(() => Api.del('api/announcements/' + a.id), t('ann.deleted'));
          });
          act.append(tog, send, edit, del);
          tr.append(el('td', a.enabled ? null : 'muted', a.text), el('td', null, sched.join('；')), el('td', null, a.next ? dateTime(a.next) : t('ann.off')),
            el('td', null, a.lastSent ? dateTime(a.lastSent) : '–'), el('td', 'num', number(a.sentCount)), act);
          tbody.appendChild(tr);
        }
      } catch (err) { summary.textContent = Api.errorText(err); }
    }
    load();
  });
})();
