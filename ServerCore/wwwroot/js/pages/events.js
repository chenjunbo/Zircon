// World / player / monster events (P5-11): definitions, live progress; advance a world event, reset progress.
(function () {
  const { el, button, number } = Ui;
  const t = (k, v) => I18n.t(k, v);
  const nm = (enumType, v) => (window.DbNames ? DbNames.value(enumType, v) : v);

  Ui.page('events', function (root, ctx) {
    root.appendChild(el('h1', null, t('nav.events')));
    root.appendChild(el('p', 'muted', t('evt.intro')));
    const result = el('p', 'action-result');
    root.appendChild(result);
    const body = el('div');
    root.appendChild(body);
    const onlineList = el('datalist'); onlineList.id = 'evt-online';
    root.appendChild(onlineList);
    const editorHost = EventEditor.host(root);
    const edit = (kind, index) => EventEditor.open(kind, index, editorHost, load);

    async function post(path, payload, ok) {
      result.classList.remove('error');
      try { const r = await Api.post(path, payload); result.textContent = ok(r); load(); }
      catch (err) { result.classList.add('error'); result.textContent = Api.errorText(err); }
    }
    const lines = (title, items) => { const zh = I18n.current() === 'zh'; const p = el('p', 'small'); p.textContent = title + (zh ? '：' : ': ') + (items.join(zh ? '；' : '; ') || '–'); return p; };

    async function load() {
      try {
        const [r, online] = await Promise.all([Api.get('api/events'), Api.get('api/players')]);
        onlineList.textContent = '';
        for (const p of online.items) { const o = el('option'); o.value = p.name; onlineList.appendChild(o); }
        body.textContent = '';
        for (const [kind, list, title] of [['world', r.world, 'evt.world'], ['player', r.player, 'evt.player'], ['monster', r.monster, 'evt.monster']]) {
          const panel = el('section', 'panel');
          const head = el('div', 'panel-head');
          const add = button(t('ee.new'), 'btn btn-small');
          add.addEventListener('click', () => edit(kind, null));
          head.append(el('h2', null, t(title) + ' (' + list.length + ')'), add);
          panel.appendChild(head);
          if (!list.length) panel.appendChild(el('p', 'muted', t('evt.none')));
          for (const e of list) {
            const box = el('div', 'action-box');
            box.appendChild(el('h3', null, (e.description || '#' + e.index) + (e.tracking ? ' · ' + nm('EventTrackingType', e.tracking) : '')));
            if (kind === 'world') box.appendChild(el('p', null, t('evt.value', { v: number(e.value), max: number(e.maxValue) }) + (e.resetWhenMax ? ' · ' + t('evt.resets') : '')));
            else box.appendChild(el('p', 'muted small', t('evt.max', { max: number(e.maxValue) }) + (e.resetWhenMax ? ' · ' + t('evt.resets') : '')));
            box.appendChild(lines(t('evt.triggers'), e.triggers.map(x => nm(kind === 'world' ? 'WorldEventTriggerType' : kind === 'player' ? 'PlayerEventTriggerType' : 'MonsterEventTriggerType', x.type)
              + (x.monster ? ' ' + Names.monster(x.monster) : '') + ' +' + x.value + (x.maxTriggers ? ' ≤' + x.maxTriggers : '') + (x.fired != null && kind === 'world' ? ' (' + t('evt.fired', { n: x.fired }) + ')' : ''))));
            box.appendChild(lines(t('evt.actions'), e.actions.map(a => nm('EventActionType', a.type) + ' @' + a.at)));
            if (kind !== 'world') {
              const keyText = k => { const [kind, ...rest] = String(k).split(':'); const n = t('evt.key.' + kind); return n === 'evt.key.' + kind ? k : n + ' ' + rest.join(' #'); };
              const logs = e.logs.map(l => (l.player || keyText(l.key)) + (l.instance ? ' [' + l.instance + ']' : '') + ' = ' + l.value);
              box.appendChild(lines(t('evt.progress'), logs));
            }
            const row = el('div', 'action-row');
            let who = null;
            if (kind !== 'world') {
              who = el('input', 'filter'); who.placeholder = t('evt.forPlayer'); who.setAttribute('aria-label', t('evt.forPlayer'));
              who.setAttribute('list', onlineList.id);
              row.appendChild(who);
            }
            const amt = el('input', 'filter short'); amt.type = 'number'; amt.value = '1'; amt.setAttribute('aria-label', t('ie.amount'));
            const adv = button(t('evt.advance'));
            Ui.confirmClick(adv, () => post('api/events/' + kind + '/' + e.index + '/advance',
              { amount: Number(amt.value), player: who ? who.value : null }, x => t('evt.advanced', { a: x.before, b: x.value })));
            row.append(amt, adv);
            box.appendChild(row);
            const rs = button(t('evt.reset'), 'btn btn-small btn-danger');
            let armed = false;
            rs.addEventListener('click', () => {
              if (!armed) { armed = true; rs.textContent = t('acc.confirm2'); setTimeout(() => { armed = false; rs.textContent = t('evt.reset'); }, 4000); return; }
              post('api/events/reset', { kind, event: e.index }, x => t('evt.resetOk', { n: x.reset }));
            });
            const ed = button(t('ann.edit'), 'btn btn-small');
            ed.addEventListener('click', () => edit(kind, e.index));
            const btns = el('div', 'button-row'); btns.append(ed, rs);
            box.appendChild(btns);
            panel.appendChild(box);
          }
          body.appendChild(panel);
        }
      } catch (err) { body.textContent = Api.errorText(err); }
    }
    load();
    ctx.every(load, 15000);
  });
})();
