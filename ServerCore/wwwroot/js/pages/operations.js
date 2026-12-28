// Running the server: maintenance mode (P9-1), stop / restart after a countdown (P9-2), blocked IP addresses (P9-3).
(function () {
  const { el, button, dateTime } = Ui;
  const t = (k, v) => I18n.t(k, v);

  function panel(root, title, hint) {
    const p = el('section', 'panel');
    p.append(el('h2', null, title), el('p', 'muted', hint));
    root.appendChild(p);
    return p;
  }
  const input = (label, cls, type) => {
    const i = el('input', cls || 'filter'); if (type) i.type = type;
    i.setAttribute('aria-label', label); i.placeholder = label; return i;
  };
  const check = (label, on) => {
    const l = el('label', 'check'), c = el('input'); c.type = 'checkbox'; c.checked = !!on; l.append(c, document.createTextNode(' ' + label));
    return { label: l, box: c };
  };
  function teller(node) {
    return { ok: text => { node.classList.remove('error'); node.textContent = text; }, fail: err => { node.classList.add('error'); node.textContent = Api.errorText(err); } };
  }

  Ui.page('operations', function (root, ctx) {
    root.appendChild(el('h1', null, t('nav.operationsPage')));

    // ---- maintenance ----
    {
      const p = panel(root, t('ops.maint'), t('ops.maintHint'));
      const state = el('p', 'log-info');
      const msg = input(t('ops.maintMsg'), 'filter grow'); msg.maxLength = 200;
      const kick = check(t('ops.maintKick'), true);
      const onBtn = button(t('ops.maintOn'), 'btn btn-danger'), offBtn = button(t('ops.maintOff'), 'btn btn-primary'), save = button(t('ops.maintSave'));
      const row = el('div', 'toolbar'), row2 = el('div', 'toolbar'), out = el('p', 'action-result'), say = teller(out);
      row.append(msg, save); row2.append(onBtn, offBtn, kick.label);
      p.append(state, row, row2, out);
      const draw = r => {
        state.textContent = t(r.on ? 'ops.maintIsOn' : 'ops.maintIsOff');
        onBtn.hidden = kick.label.hidden = r.on; offBtn.hidden = !r.on;
        if (document.activeElement !== msg) msg.value = r.message || '';
      };
      const put = async (body, text) => {
        try { const r = await Api.put('api/maintenance', Object.assign({ message: msg.value }, body)); draw(r); say.ok(text(r)); } catch (err) { say.fail(err); }
      };
      Ui.confirmClick(onBtn, () => put({ on: true, kick: kick.box.checked }, r => t('ops.maintDone', { n: r.kicked })));
      offBtn.addEventListener('click', () => put({ on: false }, () => t('ops.maintEnded')));
      save.addEventListener('click', () => put({}, () => t('ie.saved')));
      Api.get('api/maintenance').then(draw, say.fail);
    }

    // ---- countdown ----
    {
      const p = panel(root, t('ops.count'), t('ops.countHint'));
      const state = el('p', 'log-info');
      const mins = input(t('ops.minutes'), 'filter short', 'number'); mins.min = '1'; mins.max = '1440'; mins.value = '10';
      const kind = el('select', 'select'); kind.setAttribute('aria-label', t('ops.count'));
      for (const k of ['restart', 'stop']) { const o = el('option', null, t('ops.kind.' + k)); o.value = k; kind.appendChild(o); }
      const reason = input(t('ops.reason'), 'filter grow'); reason.maxLength = 100;
      const go = button(t('ops.begin'), 'btn btn-danger'), cancel = button(t('ops.cancel'), 'btn btn-primary');
      const row = el('div', 'toolbar'), out = el('p', 'action-result'), say = teller(out);
      row.append(mins, el('span', 'muted', t('ops.minutes')), kind, reason, go);
      p.append(state, row, cancel, out);
      const clock = s => (s >= 3600 ? Math.floor(s / 3600) + ':' : '') + String(Math.floor(s % 3600 / 60)).padStart(2, '0') + ':' + String(s % 60).padStart(2, '0');
      const draw = r => {
        row.hidden = r.active; cancel.hidden = !r.active || r.stopping;
        state.textContent = !r.active ? t('ops.none') : r.stopping ? t('ops.stopping')
          : t(r.restart ? 'ops.restartIn' : 'ops.stopIn', { left: clock(r.secondsLeft) }) + (r.reason ? ' (' + r.reason + ')' : '');
      };
      const load = async () => { try { draw(await Api.get('api/server/countdown')); } catch { /* shown by the next action */ } };
      Ui.confirmClick(go, async () => {
        try { draw(await Api.post('api/server/countdown', { seconds: Math.round(Number(mins.value) * 60), restart: kind.value === 'restart', reason: reason.value.trim() })); say.ok(t('ops.begun')); }
        catch (err) { say.fail(err); }
      });
      cancel.addEventListener('click', async () => {
        try { await Api.del('api/server/countdown'); say.ok(t('ops.cancelled')); } catch (err) { say.fail(err); }
        load();
      });
      load();
      ctx.every(load, 1000);
    }

    // ---- bot guard (P9-16) ----
    let loadBlocks = () => {};
    {
      const p = panel(root, t('ops.guard'), t('ops.guardHint'));
      const state = el('p', 'log-info'), row = el('div', 'toolbar'), out = el('p', 'action-result'), say = teller(out);
      const strictOn = button(t('ops.strictOn'), 'btn btn-danger'), strictOff = button(t('ops.strictOff'), 'btn btn-primary');
      const limits = el('a', null, t('ops.guardLimits')); limits.href = '#/config';
      row.append(strictOn, strictOff, limits);
      const grid = keys => {
        const wrap = el('div', 'table-wrap'), table = el('table', 'grid'), head = el('thead'), hr = el('tr'), body = el('tbody');
        for (const h of keys) hr.appendChild(el('th', null, t(h)));
        head.appendChild(hr); table.append(head, body); wrap.appendChild(table);
        return { wrap, body, cols: keys.length };
      };
      const none = (g, text) => { const tr = el('tr'), td = el('td', 'empty', text); td.colSpan = g.cols; tr.appendChild(td); g.body.appendChild(tr); };
      const who = grid(['ops.ipAddress', 'ops.gConnections', 'ops.gPlaying', 'ops.gNew', 'acc.actions']);
      const seen = grid(['ops.gLast', 'ops.gKind', 'ops.ipAddress', 'ops.gTimes', 'ops.gDetail']);
      p.append(state, row, out, el('h3', null, t('ops.gWho')), who.wrap, el('h3', null, t('ops.gSeen')), seen.wrap);
      let shown = '';
      const draw = r => {
        state.textContent = t(!r.enabled ? 'ops.guardOff' : r.strict ? 'ops.guardStrict' : 'ops.guardOn');
        strictOn.hidden = !r.enabled || r.strict; strictOff.hidden = !r.enabled || !r.strict;
        const now = JSON.stringify([r.addresses, r.events]);
        if (now === shown) return; // keeps a button that waits for its second click
        shown = now;
        who.body.textContent = seen.body.textContent = '';
        if (!r.addresses.length) none(who, t('ops.gNobody'));
        for (const a of r.addresses) {
          const tr = el('tr'), act = el('td'), block = button(t('ops.gBlock'), 'btn btn-small'), ban = button(t('ops.gBan', { n: a.accounts }), 'btn btn-small btn-danger'), lift = button(t('ops.gUnban', { n: a.banned }), 'btn btn-small');
          Ui.confirmClick(block, async () => {
            try { const b = await Api.post('api/ip-blocks', { ip: a.ip, hours: 24, reason: t('ops.guard') }); say.ok(t('ops.ipDone', { ip: b.ip, n: b.kicked })); loadBlocks(); } catch (err) { say.fail(err); }
          });
          Ui.confirmClick(ban, async () => {
            try { say.ok(t('ops.gBanned', { ip: a.ip, n: (await Api.post('api/bot-guard/ban-accounts', { ip: a.ip, days: 30 })).banned })); } catch (err) { say.fail(err); }
          });
          lift.addEventListener('click', async () => {
            try { say.ok(t('ops.gUnbanned', { ip: a.ip, n: (await Api.post('api/bot-guard/ban-accounts', { ip: a.ip, days: 0 })).lifted })); load(); } catch (err) { say.fail(err); }
          });
          if (!a.exempt && !a.blocked) act.append(block, document.createTextNode(' '));
          if (!a.exempt && a.accounts) act.append(ban, document.createTextNode(' '));
          if (a.banned) act.appendChild(lift);
          tr.append(el('td', 'mono', a.ip + (a.exempt ? ' (' + t('ops.gExempt') + ')' : a.blocked ? ' (' + t('ops.gBlocked') + ')' : '')),
            el('td', null, String(a.connections)), el('td', null, String(a.playing)), el('td', null, String(a.newAccounts)), act);
          who.body.appendChild(tr);
        }
        if (!r.events.length) none(seen, t('ops.gNothing'));
        for (const e of r.events) {
          const tr = el('tr');
          tr.append(el('td', null, dateTime(e.last)), el('td', null, t('ops.g.' + e.kind)), el('td', 'mono', e.ip), el('td', null, String(e.count)), el('td', null, e.detail || '–'));
          seen.body.appendChild(tr);
        }
      };
      const strict = on => async () => { try { draw(await Api.put('api/bot-guard', { strict: on })); say.ok(t(on ? 'ops.strictDone' : 'ops.strictEnded')); } catch (err) { say.fail(err); } };
      Ui.confirmClick(strictOn, strict(true)); strictOff.addEventListener('click', strict(false));
      const load = async () => { try { draw(await Api.get('api/bot-guard')); } catch { state.textContent = t('ops.guardStopped'); } };
      load(); ctx.every(load, 5000);
    }

    // ---- blocked addresses ----
    {
      const p = panel(root, t('ops.ip'), t('ops.ipHint'));
      const ip = input(t('ops.ipAddress')), hours = input(t('ops.ipHours'), 'filter short', 'number'), reason = input(t('ops.reason'), 'filter grow');
      hours.min = '0'; hours.value = '0'; reason.maxLength = 100;
      const add = button(t('ops.ipAdd'), 'btn btn-danger');
      const row = el('div', 'toolbar'), out = el('p', 'action-result'), say = teller(out);
      row.append(ip, hours, el('span', 'muted', t('ops.ipHours')), reason, add);
      const wrap = el('div', 'table-wrap'), table = el('table', 'grid'), head = el('thead'), hr = el('tr'), body = el('tbody');
      for (const h of ['ops.ipAddress', 'ops.ipUntil', 'ops.reason', 'ops.ipKind', 'ops.ipAdded', 'acc.actions']) hr.appendChild(el('th', null, t(h)));
      head.appendChild(hr); table.append(head, body); wrap.appendChild(table);
      p.append(row, out, wrap);
      async function load() {
        let r;
        try { r = await Api.get('api/ip-blocks'); } catch (err) { say.fail(err); return; }
        body.textContent = '';
        if (!r.items.length) { const tr = el('tr'), td = el('td', 'empty', t('ops.ipNone')); td.colSpan = 6; tr.appendChild(td); body.appendChild(tr); }
        for (const e of r.items) {
          const tr = el('tr'), act = el('td'), lift = button(t('ops.ipLift'), 'btn btn-small');
          lift.addEventListener('click', async () => {
            try { await Api.post('api/ip-blocks/remove', { ip: e.ip }); say.ok(t('ops.ipLifted', { ip: e.ip })); } catch (err) { say.fail(err); }
            load();
          });
          act.appendChild(lift);
          tr.append(el('td', 'mono', e.ip), el('td', null, e.until ? dateTime(e.until) : t('ops.ipForever')), el('td', null, e.reason || '–'),
            el('td', null, t(e.manual ? 'ops.ipManual' : 'ops.ipAuto')), el('td', null, dateTime(e.added)), act);
          body.appendChild(tr);
        }
      }
      Ui.confirmClick(add, async () => {
        try {
          const r = await Api.post('api/ip-blocks', { ip: ip.value.trim(), hours: Number(hours.value) || 0, reason: reason.value.trim() });
          say.ok(t('ops.ipDone', { ip: r.ip, n: r.kicked })); ip.value = ''; load();
        } catch (err) { say.fail(err); }
      });
      loadBlocks = load;
      load();
    }

    // ---- names not allowed (P9-10) ----
    {
      const p = panel(root, t('ops.words'), t('ops.wordsHint'));
      const area = el('textarea', 'ops-words'); area.rows = 8; area.setAttribute('aria-label', t('ops.words')); area.spellcheck = false;
      const save = button(t('ops.wordsSave'), 'btn btn-primary'), row = el('div', 'toolbar'), out = el('p', 'action-result'), say = teller(out), hits = el('div');
      row.appendChild(save); p.append(area, row, out, hits);
      save.disabled = area.disabled = true; // until the list is here: saving an empty box would wipe it
      const draw = r => {
        area.value = r.words.join('\n'); save.disabled = area.disabled = false; hits.textContent = '';
        if (!r.total) return;
        hits.appendChild(el('p', null, t('ops.wordsHits', { n: r.total })));
        const ul = el('ul');
        for (const h of r.hits) {
          const li = el('li'), a = el('a', null, h.name); a.href = h.kind === 'guild' ? '#/guilds' : '#/characters/' + h.index;
          li.append(t('ops.words.' + h.kind) + ' ', a, ' (' + h.word + ')' + (h.account ? ' · ' + h.account : '')); ul.appendChild(li);
        }
        hits.appendChild(ul);
      };
      Api.get('api/name-words').then(draw, say.fail);
      save.addEventListener('click', async () => {
        try { const r = await Api.put('api/name-words', { words: area.value.split(/[\n,，;；]/) }); draw(r); say.ok(t('ops.wordsSaved', { n: r.words.length })); } catch (err) { say.fail(err); }
      });
    }

    // ---- characters deleted long ago (P9-11) ----
    {
      const p = panel(root, t('ops.purge'), t('ops.purgeHint'));
      const days = input(t('ops.purgeDays'), 'filter short', 'number'); days.min = '7'; days.max = '3650'; days.value = '180';
      const look = button(t('ops.purgeLook')), go = button(t('ops.purgeGo'), 'btn btn-danger'); go.hidden = true;
      const row = el('div', 'toolbar'), out = el('p', 'action-result'), say = teller(out), wrap = el('div', 'table-wrap');
      row.append(el('span', 'muted', t('ops.purgeBefore')), days, el('span', 'muted', t('ops.purgeAfter')), look, go); p.append(row, out, wrap);
      let shown = null;
      const reset = () => { shown = null; go.hidden = true; wrap.textContent = ''; };
      days.addEventListener('input', reset);
      look.addEventListener('click', async () => {
        reset();
        try {
          const r = await Api.get('api/characters/purge?days=' + (Number(days.value) || 0));
          say.ok(t('ops.purgeFound', { n: r.count, items: r.items, all: r.deleted }) + (r.kept ? ' ' + t('ops.purgeKept', { n: r.kept }) : ''));
          if (r.characters.length) {
            const table = el('table', 'grid'), head = el('thead'), hr = el('tr'), body = el('tbody');
            for (const h of ['acc.cName', 'acc.level', 'chr.account', 'ops.purgeItems', 'ops.purgeDeleted', 'acc.lastLogin', 'ops.purgeState']) hr.appendChild(el('th', null, t(h)));
            head.appendChild(hr); table.append(head, body);
            for (const c of r.characters) {
              const tr = el('tr'), name = el('td'), a = el('a', null, c.name); a.href = '#/characters/' + c.index; name.appendChild(a);
              tr.append(name, el('td', null, String(c.level)), el('td', null, c.account || '–'), el('td', null, String(c.items)), el('td', null, dateTime(c.deletedDate)), el('td', null, dateTime(c.lastLogin)), el('td', null, t(c.keep ? 'ops.keep.' + c.keep : 'ops.purgeWill')));
              body.appendChild(tr);
            }
            wrap.appendChild(table);
          }
          shown = r; go.hidden = r.count === 0;
        } catch (err) { say.fail(err); }
      });
      Ui.confirmClick(go, async () => {
        if (!shown) return;
        go.disabled = look.disabled = true; say.ok(t('ops.purgeWorking'));
        try { await Api.post('api/characters/purge', { days: shown.days, count: shown.count }); reset(); await follow(); }
        catch (err) { reset(); say.fail(err); go.disabled = look.disabled = false; }
      });
      // It runs on the server by itself: this only shows how far it is, also after coming back to the page.
      async function follow() {
        go.disabled = look.disabled = true;
        let misses = 0;
        for (;;) {
          let r;
          try { r = await Api.get('api/characters/purge/progress'); misses = 0; }
          catch (err) { if (++misses > 10 || !root.isConnected) { say.fail(err); break; } await new Promise(ok => setTimeout(ok, 1000)); continue; }
          if (!r.running) {
            const text = r.total ? t('ops.purgeDone', { n: r.done, items: r.items, backup: r.backup || '–' }) : '';
            if (r.message) { say.ok(text + ' ' + I18n.msg(r.message)); out.classList.add('error'); } else say.ok(text);
            break;
          }
          say.ok(r.backup ? t('ops.purgeStep', { done: r.done, total: r.total }) : t('ops.purgeWorking'));
          await new Promise(ok => setTimeout(ok, 1000));
          if (!root.isConnected) break;
        }
        go.disabled = look.disabled = false;
      }
      Api.get('api/characters/purge/progress').then(r => { if (r.running) follow(); }, () => { });
    }
  });
})();
