// Castles and sieges (P5-2): owner, running siege, registrations; start / end a siege, change the owner,
// remove a registration.
(function () {
  const { el, button, number, dateTime } = Ui;
  const t = (k, v) => I18n.t(k, v);

  Ui.page('castles', function (root, ctx) {
    root.appendChild(el('h1', null, t('nav.castles')));
    root.appendChild(el('p', 'muted', t('cst.intro')));
    const result = el('p', 'action-result');
    root.appendChild(result);
    const rules = el('section', 'panel conquest-rules');
    root.appendChild(rules);
    const list = el('div', 'castle-list');
    root.appendChild(list);

    // How guilds sign up for a siege (Server.ini [Conquest], ConquestRules): any day with the siege some days later
    // (as before), or fixed siege days everyone fights on; optionally only some days to hand the item in.
    const dayNames = t('cst.dayNames').split(',');
    function dayBoxes(name, selected) {
      const wrap = el('div', 'day-boxes');
      const boxes = [];
      for (let d = 1; d <= 7; d++) {
        const label = el('label', 'check');
        const box = el('input');
        box.type = 'checkbox'; box.value = String(d); box.name = name; box.checked = selected.includes(d);
        label.append(box, ' ' + dayNames[d - 1]);
        wrap.appendChild(label);
        boxes.push(box);
      }
      return { wrap, value: () => boxes.filter(b => b.checked).map(b => b.value).join(',') };
    }
    const days = text => String(text || '').split(',').map(Number).filter(n => n >= 1 && n <= 7);
    async function loadRules() {
      rules.textContent = '';
      rules.appendChild(el('h2', null, t('cst.rules')));
      let fields;
      try {
        const config = await Api.get('api/config');
        fields = Object.fromEntries((config.sections.find(s => s.name === 'Conquest') || { fields: [] }).fields.map(f => [f.name, f.value]));
      } catch (err) { rules.appendChild(el('p', 'action-result error', Api.errorText(err))); return; }
      const war = days(fields.ConquestWarDays);
      const modeName = 'conquest-mode';
      const radio = (value, text) => {
        const label = el('label', 'check');
        const r = el('input'); r.type = 'radio'; r.name = modeName; r.value = value;
        r.checked = (value === 'fixed') === (war.length > 0);
        label.append(r, ' ' + text);
        return { label, r };
      };
      const any = radio('any', t('cst.modeAny'));
      const fixed = radio('fixed', t('cst.modeFixed'));
      const warDays = dayBoxes('war-days', war);
      const lead = el('input', 'input');
      lead.type = 'number'; lead.min = '0'; lead.max = '14'; lead.value = String(fields.ConquestLeadDays ?? 2);
      lead.setAttribute('aria-label', t('cst.leadDays'));
      const regDays = dayBoxes('register-days', days(fields.ConquestRegisterDays));
      const showDays = () => { warDays.wrap.hidden = !fixed.r.checked; };
      any.r.addEventListener('change', showDays); fixed.r.addEventListener('change', showDays); showDays();
      const leadRow = el('label', 'field');
      leadRow.append(t('cst.leadDays') + ' ', lead);
      const save = button(t('cst.saveRules'), 'btn btn-primary');
      const saved = el('span', 'action-result');
      save.addEventListener('click', async () => {
        saved.classList.remove('error');
        const warValue = fixed.r.checked ? warDays.value() : '';
        if (fixed.r.checked && !warValue) { saved.classList.add('error'); saved.textContent = t('cst.pickWarDay'); return; }
        try {
          await Api.put('api/config', { values: { ConquestWarDays: warValue, ConquestRegisterDays: regDays.value(), ConquestLeadDays: Number(lead.value) } });
          saved.textContent = t('cst.rulesSaved');
        } catch (err) { saved.classList.add('error'); saved.textContent = Api.errorText(err); }
      });
      rules.append(el('p', 'muted', t('cst.rulesIntro')), any.label, fixed.label, warDays.wrap, leadRow,
        el('h3', null, t('cst.registerDays')), el('p', 'muted small', t('cst.registerDaysHint')), regDays.wrap,
        el('div', 'actions', null));
      rules.lastChild.append(save, saved);
    }
    loadRules();

    async function call(path, payload, okText) {
      result.classList.remove('error');
      try { await Api.post('api/castles/' + path, payload || {}); result.textContent = okText; await load(); }
      catch (err) { result.classList.add('error'); result.textContent = Api.errorText(err); }
    }

    async function guildPicker(current) {
      const sel = el('select', 'select');
      sel.setAttribute('aria-label', t('cst.owner'));
      const none = el('option', null, t('cst.noOwner')); none.value = ''; sel.appendChild(none);
      try {
        const r = await Api.get('api/guilds?pageSize=200');
        for (const g of r.items) { const o = el('option', null, g.name); o.value = String(g.index); sel.appendChild(o); }
      } catch { /* list stays with "none" */ }
      sel.value = current ? String(current.index) : '';
      return sel;
    }

    async function load() {
      let castles;
      try { castles = await Api.get('api/castles'); }
      catch (err) { list.textContent = ''; list.appendChild(el('p', 'action-result error', Api.errorText(err))); return; }
      list.textContent = '';
      if (!castles.length) list.appendChild(el('p', 'muted', t('cst.none')));
      for (const c of castles) {
        const card = el('section', 'panel');
        const title = el('h2');
        title.append(Names.castle(c.name) + ' ');
        const badges = el('span', 'badges');
        badges.appendChild(el('span', c.atWar ? 'badge accent' : 'badge', c.atWar ? t('cst.atWar') : t('cst.peace')));
        title.appendChild(badges);
        card.appendChild(title);
        const dl = el('dl', 'kv');
        const row = (k, v) => { dl.appendChild(el('dt', null, t(k))); dl.appendChild(el('dd', null, v == null || v === '' ? '–' : String(v))); };
        row('cst.map', Names.map(c.map));
        row('cst.owner', c.owner ? c.owner.name : t('cst.noOwner'));
        row('cst.schedule', t('cst.scheduleText', { time: c.startTime, m: number(c.durationMinutes) }));
        if (c.atWar) { row('cst.warEnds', dateTime(c.warEnds)); row('cst.participants', (c.participants || []).join('、') || t('cst.everyone')); }
        card.appendChild(dl);

        card.appendChild(el('h3', null, t('cst.registrations', { n: c.registrations.length })));
        if (!c.registrations.length) card.appendChild(el('p', 'muted', t('cst.noRegistrations')));
        else {
          const ul = el('ul', 'plain');
          for (const r of c.registrations) {
            const li = el('li');
            const a = el('a', null, r.guild); a.href = '#/guilds/' + r.guildIndex;
            const rm = button(t('cst.removeReg'), 'btn btn-small btn-danger');
            Ui.confirmClick(rm, () => call(c.index + '/registrations/' + r.index + '/remove', {}, t('cst.regRemoved')));
            li.append(a, ' · ' + dateTime(r.warDate) + ' ', rm);
            ul.appendChild(li);
          }
          card.appendChild(ul);
        }

        const actions = el('div', 'actions');
        const warBox = el('div', 'action-box');
        warBox.appendChild(el('h3', null, t('cst.siege')));
        if (c.atWar) {
          const end = button(t('cst.end'), 'btn btn-danger');
          Ui.confirmClick(end, () => call(c.index + '/end', {}, t('cst.ended', { name: Names.castle(c.name) })));
          warBox.appendChild(end);
        } else {
          const start = button(t('cst.start'), 'btn btn-primary');
          Ui.confirmClick(start, () => call(c.index + '/start', {}, t('cst.started', { name: Names.castle(c.name) })));
          warBox.append(start, el('p', 'muted small', t('cst.startHint')));
        }
        actions.appendChild(warBox);

        const ownBox = el('div', 'action-box');
        ownBox.appendChild(el('h3', null, t('cst.setOwner')));
        const picker = await guildPicker(c.owner);
        const apply = button(t('acc.apply'));
        apply.disabled = c.atWar;
        Ui.confirmClick(apply, () => call(c.index + '/owner', { guild: picker.value ? Number(picker.value) : null }, t('cst.ownerSet')));
        ownBox.append(picker, apply);
        if (c.atWar) ownBox.appendChild(el('p', 'muted small', t('cst.ownerAtWar')));
        actions.appendChild(ownBox);
        card.appendChild(actions);
        list.appendChild(card);
      }
    }

    load();
    ctx.every(load, 20000);
  });
})();
