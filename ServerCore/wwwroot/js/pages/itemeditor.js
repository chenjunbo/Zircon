// Item editor (P1-25), used by the character page: item fields and added stats (UserItemStat).
// ItemEditor.open(container, itemIndex, onChanged) builds the editor into container.
(function () {
  const { el, button, number } = Ui;
  const t = (k, v) => I18n.t(k, v);
  let meta = null;
  const OFFLINE_ONLY = ['maxDurability', 'colour', 'expireTime'];

  function select(options, value, label, enumType) {
    const s = el('select');
    if (label) s.setAttribute('aria-label', label);
    for (const o of options) { const op = el('option', null, enumType ? DbNames.value(enumType, o) : o); op.value = o; s.appendChild(op); }
    if (value != null) s.value = value;
    return s;
  }

  async function open(container, index, onChanged) {
    container.textContent = '';
    container.hidden = false;
    if (!meta) { try { meta = await Api.get('api/items/meta'); } catch (err) { container.textContent = Api.errorText(err); return; } }
    let item;
    try { item = await Api.get('api/items/' + index); } catch (err) { container.textContent = Api.errorText(err); return; }
    paint(item);

    function paint(it, message, isError) {
      item = it;
      container.textContent = '';
      const title = el('h3', null, t('ie.title', { name: it.info ? Names.item(it.info.name) : '?', index: it.index }));
      container.appendChild(title);
      const result = el('p', 'action-result' + (isError ? ' error' : ''), message || '');
      if (it.online) container.appendChild(el('p', 'muted', t('ie.online')));

      // ---------- fields ----------
      const form = el('div', 'db-form');
      const inputs = {};
      function field(key, node) {
        const id = 'ie-' + key;
        const cell = el('div', 'db-field');
        const lab = el('label', null, t('ie.f.' + key)); lab.htmlFor = id; node.id = id;
        if (it.online && OFFLINE_ONLY.includes(key)) { node.disabled = true; node.title = t('ie.offlineOnly'); }
        cell.append(lab, node);
        form.appendChild(cell);
        inputs[key] = node;
      }
      function num(key, value, step) { const i = el('input'); i.type = 'number'; i.min = 0; i.step = step || 1; i.value = value; field(key, i); }
      num('count', it.count); num('currentDurability', it.currentDurability); num('maxDurability', it.maxDurability);
      num('level', it.level); num('experience', it.experience, 'any');
      const colour = el('input'); colour.type = 'color'; colour.value = it.colour; field('colour', colour);
      const expire = el('input'); expire.value = it.expireTime; expire.placeholder = 'd.hh:mm:ss'; field('expireTime', expire);
      container.appendChild(form);
      const flagBox = el('div', 'badges ie-flags');
      flagBox.appendChild(el('span', 'muted', t('ie.f.flags')));
      const flagInputs = [];
      for (const f of meta.flags) {
        const lab = el('label', 'db-check'); const cb = el('input'); cb.type = 'checkbox'; cb.checked = it.flags.includes(f);
        lab.append(cb, ' ' + DbNames.value('UserItemFlags', f)); flagBox.appendChild(lab); flagInputs.push([f, cb]);
      }
      container.appendChild(flagBox);
      const bar = el('div', 'toolbar');
      const btnSave = button(t('ie.save'), 'btn btn-primary');
      bar.appendChild(btnSave);
      container.appendChild(bar);
      btnSave.addEventListener('click', async () => {
        const values = {};
        const nums = { count: it.count, currentDurability: it.currentDurability, maxDurability: it.maxDurability, level: it.level, experience: it.experience };
        for (const k of Object.keys(nums)) if (!inputs[k].disabled && inputs[k].value !== '' && Number(inputs[k].value) !== nums[k]) values[k] = Number(inputs[k].value);
        if (!colour.disabled && colour.value.toLowerCase() !== it.colour.toLowerCase()) values.colour = colour.value;
        if (!expire.disabled && expire.value.trim() !== it.expireTime) values.expireTime = expire.value.trim();
        const flags = flagInputs.filter(([, cb]) => cb.checked).map(([f]) => f);
        if (flags.join() !== it.flags.join()) values.flags = flags;
        if (!Object.keys(values).length) { result.className = 'action-result'; result.textContent = t('ie.nothing'); return; }
        await call(() => Api.put('api/items/' + it.index, values), t('ie.saved'));
      });
      // P5-6: delete the item (two clicks); an online owner's client loses it at once
      const btnDel = button(t('ie.delete'), 'btn btn-danger');
      bar.appendChild(btnDel);
      let delArmed = false;
      btnDel.addEventListener('click', async () => {
        if (!delArmed) { delArmed = true; btnDel.textContent = t('acc.confirm2'); setTimeout(() => { delArmed = false; btnDel.textContent = t('ie.delete'); }, 4000); return; }
        delArmed = false;
        try {
          await Api.del('api/items/' + it.index);
          container.textContent = '';
          container.appendChild(el('p', 'action-result', t('ie.deleted')));
          if (onChanged) onChanged();
        } catch (err) { result.className = 'action-result error'; result.textContent = Api.errorText(err); }
      });

      // ---------- stats ----------
      container.appendChild(el('h4', null, t('ie.stats')));
      if (it.info && it.info.weapon) container.appendChild(el('p', 'hint', t('ie.oneElement')));
      const tw = el('div', 'table-wrap');
      const tb = el('table', 'grid compact');
      const hr = el('tr');
      for (const h of ['ie.stat', 'ie.amount', 'ie.source', '']) hr.appendChild(el('th', null, h ? t(h) : ''));
      const thead = el('thead'); thead.appendChild(hr);
      const body = el('tbody');
      for (const s of it.stats) {
        const tr = el('tr');
        const st = select(meta.stats, s.stat, t('ie.stat'), 'Stat');
        const am = el('input'); am.type = 'number'; am.value = s.amount; am.setAttribute('aria-label', t('ie.amount')); am.className = 'ie-amount';
        const so = select(meta.sources, s.source, t('ie.source'), 'StatSource');
        const save = button(t('ie.apply'), 'btn'); const del = button(t('ie.remove'), 'btn btn-danger');
        save.addEventListener('click', () => call(() => Api.put('api/items/' + it.index + '/stats/' + s.index, { stat: st.value, amount: Number(am.value), source: so.value }), t('ie.saved')));
        del.addEventListener('click', () => call(() => Api.del('api/items/' + it.index + '/stats/' + s.index), t('ie.removed')));
        const tdA = el('td'); tdA.append(save, ' ', del);
        for (const n of [st, am, so]) { const td = el('td'); td.appendChild(n); tr.appendChild(td); }
        tr.appendChild(tdA);
        body.appendChild(tr);
      }
      {
        const tr = el('tr', 'ie-new');
        const st = select(meta.stats, null, t('ie.stat'), 'Stat');
        const am = el('input'); am.type = 'number'; am.value = 1; am.setAttribute('aria-label', t('ie.amount')); am.className = 'ie-amount';
        const so = select(meta.sources, 'Added', t('ie.source'), 'StatSource');
        const add = button(t('ie.add'), 'btn btn-primary');
        add.addEventListener('click', () => call(() => Api.post('api/items/' + it.index + '/stats', { stat: st.value, amount: Number(am.value), source: so.value }), t('ie.added')));
        for (const n of [st, am, so, add]) { const td = el('td'); td.appendChild(n); tr.appendChild(td); }
        body.appendChild(tr);
      }
      tb.append(thead, body); tw.appendChild(tb);
      container.appendChild(tw);
      const totals = Object.entries(it.total);
      container.appendChild(el('p', 'muted', t('ie.total') + ' ' + (totals.length ? totals.map(([k, v]) => DbNames.value('Stat', k) + ' ' + (v > 0 ? '+' : '') + number(v)).join(' · ') : '–')));
      container.appendChild(result);
    }

    async function call(fn, okText) {
      try {
        const r = await fn();
        const fresh = r && r.index ? r : await Api.get('api/items/' + index);
        paint(fresh, okText);
        if (onChanged) onChanged();
      } catch (err) {
        const fields = err.body && err.body.fields;
        paint(item, Api.errorText(err) + (fields ? ' ' + Object.entries(fields).map(([k, v]) => t('ie.f.' + k) + ': ' + I18n.msg(v)).join('；') : err.code === 'owner_online' && I18n.current() !== 'zh' ? ' ' + err.body.message : ''), true);
      }
    }
  }

  window.ItemEditor = { open };
})();
