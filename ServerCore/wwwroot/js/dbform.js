// Form pieces for pages that edit game data rows through the content editor's API (api/db/...): the quest page and
// the event editor (P5-17). A search box for a row of another table, enum lists, number boxes, rows of a child table,
// and saving a child table's rows (changed ones updated, new ones created, removed ones deleted).
(function () {
  const { el, button, lookupInput } = Ui;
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
  function refLabel(type, ref) {
    if (!ref) return '';
    const l = ref.label || '';
    switch (type) {
      case 'NPCInfo': return Names.npc(l);
      case 'ItemInfo': return Names.item(l);
      case 'MonsterInfo': return Names.monster(l);
      case 'MapInfo': return Names.map(l);
      case 'QuestInfo': return Names.quest(l);
      case 'MagicInfo': return Names.magic(l);
      case 'MapRegion': return regionLabel(l);
      case 'RespawnInfo': { const i = l.indexOf(' - '); return i > 0 ? Names.monster(l.slice(0, i)) + ' - ' + regionLabel(l.slice(i + 3)) : Names.monster(l); }
      default: return l;
    }
  }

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
  const text = (v, placeholder) => { const i = el('input', 'filter'); i.value = v || ''; if (placeholder) i.placeholder = placeholder; return i; };
  const cell = (label, node) => { const w = el('span', 'act-cell'); w.append(el('small', 'muted', label), node); return w; };
  const check = (label, on) => { const l = el('label', 'db-check'); const c = el('input'); c.type = 'checkbox'; c.checked = !!on; l.append(c, document.createTextNode(label)); return { label: l, box: c }; };

  // Rows of a child table: make(row) -> { node, values(), ... }; the result's items keep each row's index and whether
  // it was removed.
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

  // Saves the rows of a child table: changed ones updated, new ones created, removed ones deleted; extra(item) runs
  // after each kept row (for its own child rows).
  async function saveRows(type, items, parent, extra, fields) {
    for (const it of items) {
      if (it.removed) { if (it.index != null) { await Api.del('api/db/' + type + '/' + it.index + '?cascade=true'); it.index = null; } continue; }
      // Only the table's own fields (a form may know settings other tables of its kind have).
      const v = Object.assign(it.values(), parent);
      if (fields) for (const k of Object.keys(v)) if (!(k in fields)) delete v[k];
      if (it.index == null) it.index = (await Api.post('api/db/' + type, { values: v })).row.index;
      else await Api.put('api/db/' + type + '/' + it.index, { values: v });
      if (extra) await extra(it);
    }
  }

  async function schema(type) {
    return Object.fromEntries((await Api.get('api/db/' + type + '/schema')).fields.map(f => [f.name, f]));
  }

  window.DbForm = { regionLabel, refLabel, allRows, refPicker, selectOf, num, text, cell, check, rows, saveRows, schema };
})();
