// Generic game data editor (replaces the old server *InfoView grids): pick a table, search / sort / page its rows,
// edit a row in a form, add, insert after, delete. Edits stay in the editor until "Save to System.db"; saved data is
// used when the game world is next started. Route: #/db/<Type>[/<index>][?where=Field:index]
(function () {
  const { el, button, number } = Ui;
  const t = (k, v) => I18n.t(k, v);
  const DEFAULT_COLUMNS = 10;

  // Content pages: each nav entry edits its own group of tables (the old server views); 'db' edits them all.
  const GROUPS = {
    items: ['ItemInfo', 'ItemInfoStat', 'SetInfo', 'SetInfoStat', 'WeaponCraftStatInfo'],
    monsters: ['MonsterInfo', 'MonsterInfoStat', 'DropInfo', 'RespawnInfo'],
    maps: ['MapInfo', 'MapInfoStat', 'MapRegion', 'SafeZoneInfo', 'MovementInfo', 'MineInfo', 'GuardInfo',
      'InstanceInfo', 'InstanceInfoStat', 'InstanceMapInfo', 'DungeonInfo', 'DungeonMapInfo'],
    npcs: ['NPCInfo', 'NPCPage', 'NPCAction', 'NPCButton', 'NPCCheck', 'NPCGood', 'NPCRequirement', 'NPCType', 'NPCValue',
      'QuestInfo', 'QuestRequirement', 'QuestReward', 'QuestTask', 'QuestTaskMonsterDetails'],
    store: ['StoreInfo'],
    magics: ['BaseStat', 'MagicInfo', 'DisciplineInfo', 'FameInfo', 'FameInfoStat', 'FameInfoReward', 'MilestoneInfo', 'MilestoneInfoTask'],
    economy: ['CurrencyInfo', 'CurrencyInfoImage', 'BundleInfo', 'BundleItemInfo', 'LootBoxInfo', 'LootBoxItemInfo',
      'CraftingLevelInfo', 'CraftingRecipeInfo', 'CraftingIngredientInfo', 'FishingInfo', 'FishingDropInfo',
      'CompanionInfo', 'CompanionLevelInfo', 'CompanionSkillInfo', 'CompanionSpeech',
      'CastleInfo', 'CastleFlagInfo', 'CastleGateInfo', 'CastleGuardInfo',
      'MonsterEventInfo', 'MonsterEventTrigger', 'MonsterEventAction', 'MonsterEventInfoTriggerStat',
      'PlayerEventInfo', 'PlayerEventTrigger', 'PlayerEventAction', 'PlayerEventInfoTriggerStat',
      'WorldEventInfo', 'WorldEventTrigger', 'WorldEventAction', 'WorldEventInfoTriggerStat', 'BaseEventAction',
      'HelpInfo', 'HelpPageInfo', 'HelpItemInfo'],
  };
  window.DbGroups = GROUPS;

  function parseHash(pageId) {
    const m = location.hash.match(/^#\/\w+(?:\/(\w+))?(?:\/(\d+))?(?:\?(.*))?$/) || [];
    const params = new URLSearchParams(m[3] || '');
    return { type: m[1] || null, index: m[2] ? Number(m[2]) : null, where: params.get('where') };
  }
  let currentPage = 'db';
  // Reference fields whose picker can hide rows already used by the same field of another row
  // (the old MovementInfo window's "Hide Used Sources / Destinations").
  const UNUSED_FILTERS = { MovementInfo: ['SourceRegion', 'DestinationRegion'] };

  function hashFor(type, index, where) {
    const page = currentPage !== 'db' && GROUPS[currentPage].includes(type) ? currentPage : 'db';
    return '#/' + page + '/' + type + (index != null ? '/' + index : '') + (where ? '?where=' + encodeURIComponent(where) : '');
  }

  // A row's display name in the interface language (the name fields themselves stay as stored).
  const NAME_KIND = { ItemInfo: 'item', MonsterInfo: 'monster', MapInfo: 'map', NPCInfo: 'npc', MagicInfo: 'magic', QuestInfo: 'quest', CastleInfo: 'castle', InstanceInfo: 'instance' };
  const rowLabel = (type, label) => {
    const m = /^(.*?)( #\d+)$/.exec(label || ''); // some labels end in " #<index>" (a store entry names its item)
    if (m) return rowLabel(type, m[1]) + '\u00a0' + m[2].trim(); // "战士 #1" stays on one line
    if (NAME_KIND[type]) return Names[NAME_KIND[type]](label);
    // "<owner> · <kind>" (an item's stat, a quest's task): each part on its own.
    if (label && label.includes(' · ')) return label.split(' · ').map((p, i) => i === 0 ? rowLabel(null, p) : DbNames.anyValue(p)).join(' · ');
    const any = Names.any(label);
    if (any !== label || !label) return any;
    // A map region: "<map> - <region>"; either name may have " - " in it ("Dragon Abyss Lv 3 - OLD", "Lost Pass - Door").
    // A split where both names are known wins, then one where either is.
    if (label) for (const both of [true, false])
      for (let i = label.indexOf(' - '); i > 0; i = label.indexOf(' - ', i + 1)) {
        const map = label.slice(0, i), region = label.slice(i + 3);
        const m = Names.map(map) !== map, r = Names.region(region) !== region;
        if (both ? m && r : m || r) return Names.map(map) + ' - ' + Names.region(region);
      }
    return DbNames.anyValue(label); // a row named after its class or attribute (BaseStat "Warrior", WeaponCraftStatInfo "Health")
  };

  function display(f, v) {
    if (v === null || v === undefined || v === '') return '–';
    if (f.kind === 'ref') return rowLabel(f.refType, v.label) + ' #' + v.index;
    if (f.kind === 'bool') return v ? t('ud.yes') : t('ud.no');
    if (f.kind === 'int' || f.kind === 'decimal' || f.kind === 'float') return number(v);
    if (f.kind === 'flags') return String(v).split(/\s*,\s*/).map(n => DbNames.value(f.enumType, n)).join('、');
    if (f.enumType) return DbNames.value(f.enumType, v);
    return String(v);
  }

  // [Flags] enums: the number of a value as the server writes it ("All", "Warrior, Wizard"); the single flags, one checkbox each.
  function flagNumber(f, v) {
    return String(v ?? '').split(/\s*,\s*/).reduce((sum, n) => sum | (f.flagValues?.[n] ?? 0), 0);
  }
  function singleFlags(f) {
    return Object.entries(f.flagValues || {}).filter(([, n]) => n > 0 && (n & (n - 1)) === 0);
  }

  function render(pageId, root) {
    currentPage = pageId;
    const group = GROUPS[pageId] || null;
    const route = parseHash(pageId);
    root.appendChild(el('h1', null, group ? t('nav.' + pageId) : t('db.title')));
    if (pageId === 'store') {
      // The in-game store: items for sale here; what players bought and topped up are player records.
      const links = el('p', 'muted');
      const sales = el('a', null, t('ud.sales')); sales.href = '#/userdata?kind=sales';
      const payments = el('a', null, t('ud.payments')); payments.href = '#/userdata?kind=payments';
      links.append(t('store.intro') + ' ', sales, ' · ', payments);
      root.appendChild(links);
    }

    const banner = el('div', 'notice notice-info db-banner');
    const bannerText = el('span');
    const btnSave = button(t('db.save'), 'btn btn-primary btn-small');
    const btnDiscard = button(t('db.discard'), 'btn btn-small');
    const btnToClient = button(t('sync.local'), 'btn btn-small');
    const btnToRemote = button(t('sync.remote'), 'btn btn-small');
    banner.append(bannerText, btnSave, btnDiscard, btnToClient, btnToRemote);
    const message = el('div', 'notice');
    message.hidden = true;
    root.append(banner, message);

    const bar = el('div', 'toolbar');
    const picker = el('select', 'filter');
    picker.setAttribute('aria-label', t('db.table'));
    const q = el('input', 'filter');
    q.type = 'search'; q.placeholder = t('db.search'); q.setAttribute('aria-label', t('db.search'));
    const btnNew = button(t('db.new'), 'btn');
    const btnExport = button(t('db.export'), 'btn');
    const btnImport = button(t('db.import'), 'btn');
    const fileInput = el('input');
    fileInput.type = 'file'; fileInput.accept = '.json,application/json'; fileInput.hidden = true;
    const allCols = el('label', 'muted db-check');
    const allColsBox = el('input'); allColsBox.type = 'checkbox';
    allCols.append(allColsBox, document.createTextNode(' ' + t('db.allColumns')));
    const btnPaste = button(t('dbp.paste'), 'btn');
    bar.append(picker, q, btnNew, btnPaste, btnExport, btnImport, fileInput, allCols);
    root.appendChild(bar);
    // What to do with the ticked rows (P9-12); they stay ticked while paging and searching.
    const picked = new Map(); // row number -> the row as listed
    const pickBar = el('div', 'toolbar');
    const pickText = el('span', 'muted');
    const btnCopy = button(t('dbp.copy'), 'btn btn-small'), btnUnpick = button(t('dbp.clear'), 'btn btn-small'), btnDeleteMany = button(t('dbp.delete'), 'btn btn-danger btn-small');
    const pickAsk = el('span');
    pickBar.append(pickText, btnCopy, btnUnpick, btnDeleteMany, pickAsk);
    pickBar.hidden = true;
    root.appendChild(pickBar);
    function paintPicked() {
      pickBar.hidden = !picked.size; pickAsk.textContent = '';
      pickText.textContent = t('dbp.picked', { n: number(picked.size) });
    }
    const pasteBox = el('section', 'panel detail');
    pasteBox.hidden = true;

    const whereNote = el('p', 'log-info');
    whereNote.hidden = true;
    const panel = el('section', 'panel');
    const summary = el('p', 'log-info');
    const wrap = el('div', 'table-wrap');
    const table = el('table', 'grid compact');
    wrap.appendChild(table);
    const pager = el('div', 'toolbar pager');
    const [prev, next] = Ui.pageButtons();
    const pageInfo = el('span', 'muted');
    pager.append(prev, pageInfo, next);
    panel.append(whereNote, summary, wrap, pager);
    const editor = el('section', 'panel detail');
    editor.hidden = true;
    // The row editor is a pop-up window; closing it leaves the row selected in the list but drops it from the address.
    root.append(panel, Ui.asDialog(pasteBox), Ui.asDialog(editor, () => { if (type) history.replaceState(null, '', hashFor(type, null, where)); }));
    let editorMsg = null; // the message line inside the pop-up (the page's own one is behind it)

    let type = route.type, where = route.where, schema = null, page = 1, sort = null, desc = false, selected = route.index;

    function say(text, kind) {
      message.hidden = !text;
      message.className = 'notice ' + (kind === 'error' ? 'notice-error' : 'notice-info');
      message.textContent = text || '';
      if (editorMsg) { editorMsg.hidden = message.hidden; editorMsg.className = message.className; editorMsg.textContent = message.textContent; }
    }

    function paintStatus(s) {
      if (!s) return;
      btnSave.hidden = btnDiscard.hidden = !s.dirty;
      btnToClient.hidden = btnToRemote.hidden = !!s.dirty;
      if (s.dirty) bannerText.textContent = t('db.unsaved');
      else if (s.savedAt) bannerText.textContent = t('db.saved', { time: Ui.dateTime(s.savedAt) });
      else bannerText.textContent = t('db.intro');
      banner.classList.toggle('notice-error', !!s.dirty);
    }
    async function loadStatus() { try { paintStatus(await Api.get('api/db/status')); } catch { /* shown elsewhere */ } }

    async function loadTypes() {
      const r = await Api.get('api/db');
      paintStatus(r.status);
      picker.textContent = '';
      const types = group ? group.map(name => r.types.find(x => x.name === name)).filter(Boolean) : r.types;
      for (const ty of types) {
        const o = el('option', null, DbNames.table(ty.name) + (DbNames.table(ty.name) !== ty.name ? ' · ' + ty.name : '') + ' (' + number(ty.count) + ')');
        o.value = ty.name;
        picker.appendChild(o);
      }
      if (!type || !types.some(x => x.name === type)) type = (group ? types[0] : (types.find(x => x.name === 'ItemInfo') || types[0])).name;
      picker.value = type;
    }

    function visibleFields() {
      const fields = schema.fields;
      return allColsBox.checked ? fields : fields.slice(0, DEFAULT_COLUMNS);
    }

    async function loadRows() {
      const params = new URLSearchParams({ q: q.value.trim(), page: String(page), pageSize: '50' });
      if (sort) { params.set('sort', sort); params.set('desc', String(desc)); }
      if (where) params.set('where', where);
      try {
        const r = await Api.get('api/db/' + type + '?' + params);
        const fields = visibleFields();
        const cols = [{ name: 'index', kind: 'int' }, { name: 'label', kind: 'string' }].concat(fields);
        table.textContent = '';
        const hr = el('tr');
        for (const c of cols) {
          const num = c.kind === 'int' || c.kind === 'decimal' || c.kind === 'float';
          const th = el('th', num ? 'num' : null);
          const name = c.name === 'index' ? '#' : c.name === 'label' ? t('db.label') : DbNames.field(type, c.name);
          const b = button(name + (r.sort === c.name ? (r.desc ? ' ↓' : ' ↑') : ''), 'th-sort');
          b.addEventListener('click', () => { desc = r.sort === c.name ? !r.desc : false; sort = c.name; loadRows(); });
          th.setAttribute('aria-sort', r.sort === c.name ? (r.desc ? 'descending' : 'ascending') : 'none');
          if (c.name !== 'index' && c.name !== 'label') b.title = c.name;
          th.appendChild(b); hr.appendChild(th);
        }
        const pageBox = el('input'); pageBox.type = 'checkbox'; pageBox.setAttribute('aria-label', t('dbp.page')); pageBox.title = t('dbp.page');
        const pageTh = el('th'); pageTh.appendChild(pageBox); hr.prepend(pageTh);
        const boxes = [];
        const allOn = () => { pageBox.checked = r.items.length > 0 && r.items.every(x => picked.has(x.index)); };
        pageBox.addEventListener('change', () => {
          r.items.forEach((x, i) => { boxes[i].checked = pageBox.checked; if (pageBox.checked) picked.set(x.index, x); else picked.delete(x.index); });
          paintPicked();
        });
        const thead = el('thead'); thead.appendChild(hr);
        const tbody = el('tbody');
        for (const row of r.items) {
          const tr = el('tr');
          tr.tabIndex = 0;
          if (picked.has(row.index)) picked.set(row.index, row); // as it is now
          const pickTd = el('td'), pick = el('input'); pick.type = 'checkbox'; pick.checked = picked.has(row.index);
          pick.setAttribute('aria-label', t('dbp.pick', { index: row.index }));
          pick.addEventListener('change', () => { if (pick.checked) picked.set(row.index, row); else picked.delete(row.index); allOn(); paintPicked(); });
          pickTd.addEventListener('click', e => e.stopPropagation()); // ticking a row does not open it
          pickTd.addEventListener('keydown', e => e.stopPropagation());
          pickTd.appendChild(pick); tr.appendChild(pickTd); boxes.push(pick);
          if (row.index === selected) tr.classList.add('selected');
          tr.appendChild(el('td', 'num', String(row.index)));
          const lab = el('td', null, rowLabel(type, row.label));
          if (lab.textContent !== row.label) lab.title = row.label;
          tr.appendChild(lab);
          for (const f of fields) {
            const num = f.kind === 'int' || f.kind === 'decimal' || f.kind === 'float';
            tr.appendChild(el('td', num ? 'num' : null, display(f, row[f.name])));
          }
          const open = () => { say(null); selected = row.index; history.replaceState(null, '', hashFor(type, row.index, where)); tbody.querySelectorAll('tr').forEach(x => x.classList.toggle('selected', x === tr)); openRow(row.index); };
          tr.addEventListener('click', open);
          tr.addEventListener('keydown', e => { if (e.key === 'Enter') open(); });
          tbody.appendChild(tr);
        }
        if (!r.items.length) { const tr = el('tr'); const td = el('td', 'empty', t('ud.none')); td.colSpan = cols.length + 1; tr.appendChild(td); tbody.appendChild(tr); }
        allOn();
        table.append(thead, tbody);
        summary.textContent = t('ud.total', { n: number(r.matched), m: number(r.total) }) + ' · ' + t('db.clickHint')
          + (schema.fields.length > DEFAULT_COLUMNS && !allColsBox.checked ? ' · ' + t('db.moreColumns', { n: schema.fields.length - DEFAULT_COLUMNS }) : '');
        const pages = Math.max(1, Math.ceil(r.matched / r.pageSize));
        pageInfo.textContent = t('acc.page', { p: r.page, n: pages });
        prev.disabled = r.page <= 1; next.disabled = r.page >= pages;
      } catch (err) { summary.textContent = Api.errorText(err); table.textContent = ''; }
    }

    async function selectType(name, keepWhere) {
      type = name;
      if (!keepWhere) where = null;
      page = 1; sort = null; desc = false;
      editor.hidden = true;
      picked.clear(); paintPicked();
      say(null);
      schema = await Api.get('api/db/' + type + '/schema');
      whereNote.hidden = !where;
      if (where) {
        whereNote.textContent = '';
        const [field, idx] = where.split(':');
        const back = schema.fields.find(f => f.name === field);
        whereNote.appendChild(document.createTextNode(t('db.where', { field, index: idx }) + ' '));
        const clear = el('a', null, t('db.clearWhere'));
        clear.href = hashFor(type);
        whereNote.appendChild(clear);
        if (back && back.refType) {
          whereNote.appendChild(document.createTextNode(' · '));
          const up = el('a', null, t('db.backTo', { type: back.refType, index: idx }));
          up.href = hashFor(back.refType, Number(idx));
          whereNote.appendChild(up);
        }
      }
      await loadRows();
    }

    // ---------- row editor ----------

    function input(f, value) {
      let node;
      if (f.readOnly) { node = el('input'); node.value = display(f, value); node.disabled = true; return node; }
      switch (f.kind) {
        case 'bool': node = el('input'); node.type = 'checkbox'; node.checked = !!value; break;
        case 'enum':
          node = el('select');
          for (const v of f.values) { const o = el('option', null, DbNames.value(f.enumType, v)); o.value = v; node.appendChild(o); }
          // A number the enum no longer names (ItemInfo Effect 1: upstream commented out Gold = 1): keep it as its own choice,
          // or the box showed empty and Apply sent "" for a field nobody touched, refusing the whole save.
          if (value !== null && value !== undefined && value !== '' && !f.values.includes(value)) {
            const o = el('option', null, t('db.unknownValue', { v: value })); o.value = value; node.appendChild(o);
          }
          node.value = value; break;
        case 'flags': {
          // One checkbox per flag (not a text box holding "All" or "Warrior, Wizard").
          node = el('div', 'db-flags');
          const now = flagNumber(f, value);
          for (const [name, n] of singleFlags(f)) {
            const lab = el('label', 'db-check'); const cb = el('input'); cb.type = 'checkbox';
            cb.checked = (now & n) === n; cb.dataset.flag = n;
            lab.append(cb, ' ', DbNames.value(f.enumType, name)); node.appendChild(lab);
          }
          if (!node.children.length) { node = el('input'); node.value = value ?? ''; } // no single flags known: as text
          break;
        }
        case 'int': case 'decimal': case 'float':
          node = el('input'); node.type = 'number'; node.step = f.kind === 'int' ? '1' : 'any'; node.value = value ?? 0; break;
        case 'ref': {
          node = el('input'); node.type = 'search';
          node.value = value ? DbForm.refLabel(f.refType, value) + ' #' + value.index : '';
          node.placeholder = t('db.refHint', { type: f.refType });
          const list = el('datalist');
          list.id = 'db-ref-' + f.name;
          node.setAttribute('list', list.id);
          let timer = null, hideUsed = null;
          if ((UNUSED_FILTERS[type] || []).includes(f.name)) {
            const wrap = el('label', 'muted db-unused');
            hideUsed = el('input'); hideUsed.type = 'checkbox';
            wrap.append(hideUsed, ' ', t('db.hideUsed'));
            node.dbExtra = wrap;
          }
          node.addEventListener('input', () => {
            clearTimeout(timer);
            timer = setTimeout(async () => {
              try {
                const rows = await Api.get('api/db/' + f.refType + '/lookup?q=' + encodeURIComponent(node.value.replace(/#\d+\s*$/, '').trim())
                  + (hideUsed && hideUsed.checked ? '&unusedBy=' + encodeURIComponent(type + '.' + f.name) : ''));
                list.textContent = '';
                // The name as the page shows it (Chinese when there is one): the browser hides every choice whose text
                // does not contain what was typed, so a choice found by its Chinese name must carry that name. The
                // English one goes in the label, which the browser searches as well.
                for (const r of rows) {
                  const o = el('option');
                  const shown = DbForm.refLabel(f.refType, r);
                  o.value = shown + ' #' + r.index;
                  if (shown !== r.label) o.label = r.label;
                  list.appendChild(o);
                }
              } catch { /* ignore */ }
            }, 250);
          });
          node.dbList = list;
          break;
        }
        default: node = el('input'); node.value = value ?? ''; break;
      }
      return node;
    }

    function readInput(f, node) {
      switch (f.kind) {
        case 'bool': return node.checked;
        case 'flags':
          if (node.tagName === 'INPUT') return node.value;
          return [...node.querySelectorAll('input[data-flag]')].reduce((sum, cb) => cb.checked ? sum | Number(cb.dataset.flag) : sum, 0);
        case 'int': case 'decimal': case 'float': return node.value === '' ? null : Number(node.value);
        case 'ref': {
          const v = node.value.trim();
          if (!v) return null;
          const m = v.match(/#(\d+)\s*$/) || v.match(/^(\d+)$/);
          return m ? Number(m[1]) : v; // text without an index is sent as-is and rejected by the server with a message
        }
        default: return node.value;
      }
    }
    function sameValue(f, original, now) {
      if (f.kind === 'ref') return (original ? original.index : null) === now;
      if (f.kind === 'string') return (original ?? '') === now;
      if (f.kind === 'flags' && typeof now === 'number') return flagNumber(f, original) === now;
      return original === now;
    }

    async function openRow(index) {
      let d;
      try { d = await Api.get('api/db/' + type + '/' + index); }
      catch (err) { editor.hidden = false; editor.textContent = Api.errorText(err); return; }
      editor.textContent = '';
      editorMsg = el('div', message.className); editorMsg.hidden = message.hidden; editorMsg.textContent = message.textContent;
      editor.hidden = false;
      const row = d.row;
      const heading = el('h2', null, DbNames.table(type) + ' #' + row.index + ' · ' + rowLabel(type, row.label));
      if (rowLabel(type, row.label) !== row.label) heading.title = row.label;
      editor.append(heading, editorMsg);

      const form = el('div', 'db-form');
      const inputs = [];
      for (const f of schema.fields) {
        const id = 'db-f-' + f.name;
        const lab = el('label', null, DbNames.field(type, f.name));
        if (DbNames.field(type, f.name) !== f.name) { lab.title = f.name; lab.append(' ', el('span', 'muted small', f.name)); }
        lab.htmlFor = id;
        const node = input(f, row[f.name]);
        node.id = id;
        const cell = el('div', 'db-field' + (f.kind === 'bool' ? ' db-bool' : ''));
        cell.append(lab, node);
        if (node.dbList) cell.appendChild(node.dbList);
        if (node.dbExtra) cell.appendChild(node.dbExtra);
        if (f.kind === 'ref' && row[f.name]) {
          const go = el('a', 'muted', '→');
          go.href = hashFor(f.refType, row[f.name].index);
          go.title = t('db.open', { type: f.refType });
          go.setAttribute('aria-label', t('db.open', { type: f.refType }));
          lab.append(' ', go);
        }
        const err = el('span', 'db-error');
        cell.appendChild(err);
        form.appendChild(cell);
        inputs.push({ f, node, err });
      }
      editor.appendChild(form);

      if (d.children.length) {
        editor.appendChild(el('h3', null, t('db.children')));
        const ul = el('ul', 'db-children');
        for (const c of d.children) {
          const li = el('li');
          if (c.via) { const a = el('a', null, DbNames.table(c.type) + ' (' + number(c.count) + ')'); a.href = hashFor(c.type, null, c.via + ':' + row.index); li.appendChild(a); }
          else li.textContent = DbNames.table(c.type || c.name) + ' (' + number(c.count) + ')';
          ul.appendChild(li);
        }
        editor.appendChild(ul);
      }

      if (type === 'MapInfo' || (type === 'MapRegion' && row.Map)) {
        const a = el('a', 'btn', t(type === 'MapInfo' ? 'db.openMap' : 'db.editRegion'));
        a.href = type === 'MapInfo' ? '#/mapview/' + row.index : '#/mapview/' + row.Map.index + '?region=' + row.index;
        editor.appendChild(el('p')).appendChild(a);
      }

      // P3-5: actions that plugins offer for rows of this table.
      if (window.PluginActions) {
        const holder = el('div');
        editor.appendChild(holder);
        PluginActions.forRow(type, row.index, say, r => { if (r.changed) { loadRows(); openRow(row.index); } })
          .then(section => { if (section) holder.appendChild(section); });
      }

      const actions = el('div', 'toolbar');
      const btnApply = button(t('db.apply'), 'btn btn-primary');
      const btnInsert = button(t('db.insertAfter'), 'btn');
      const btnDelete = button(t('db.delete'), 'btn btn-danger');
      const btnExportRow = button(t('db.exportRow'), 'btn');
      btnExportRow.addEventListener('click', () => exportRows([row.index]));
      const confirmBox = el('span', 'db-confirm');
      actions.append(btnApply, btnInsert, btnExportRow, btnDelete, confirmBox);
      // The hint goes above the buttons: the bar is pinned to the bottom of the pop-up and covered anything after it.
      const hint = el('p', 'muted', t('db.stopHint'));
      editor.append(hint, actions);

      function showErrors(err) {
        for (const i of inputs) i.err.textContent = '';
        const fields = err && err.body && err.body.fields;
        if (fields) for (const i of inputs) if (fields[i.f.name]) i.err.textContent = I18n.msg(fields[i.f.name]);
        say(Api.errorText(err), 'error');
      }

      btnApply.addEventListener('click', async () => {
        const values = {};
        for (const i of inputs) {
          if (i.f.readOnly) continue;
          const v = readInput(i.f, i.node);
          if (!sameValue(i.f, row[i.f.name], v)) values[i.f.name] = v;
        }
        if (!Object.keys(values).length) { say(t('db.nothingChanged')); return; }
        try {
          const r = await Api.put('api/db/' + type + '/' + row.index, { values });
          paintStatus(r.status);
          say(t('db.applied', { n: Object.keys(values).length }));
          await loadRows();
          openRow(row.index);
        } catch (err) { showErrors(err); }
      });

      // Inline confirmation instead of a browser dialog.
      function ask(text, label, action) {
        confirmBox.textContent = '';
        confirmBox.appendChild(document.createTextNode(text + ' '));
        const yes = button(label, 'btn btn-danger btn-small');
        const no = button(t('db.cancel'), 'btn btn-small');
        yes.addEventListener('click', () => { confirmBox.textContent = ''; action(); });
        no.addEventListener('click', () => { confirmBox.textContent = ''; });
        confirmBox.append(yes, no);
        yes.focus();
      }

      async function doDelete(cascade) {
        try {
          const r = await Api.del('api/db/' + type + '/' + row.index + (cascade ? '?cascade=true' : ''));
          paintStatus(r.status);
          say(t('db.deleted', { type, index: row.index }));
          editor.hidden = true; selected = null;
          history.replaceState(null, '', hashFor(type, null, where));
          await loadRows();
        } catch (err) {
          if (err.code === 'has_children') ask(err.body.message, t('db.deleteAll'), () => doDelete(true));
          else if (err.code === 'referenced') say(t('db.referenced', { list: Object.entries(err.body.references).map(([k, n]) => k + ' ×' + n).join(', ') }), 'error');
          else showErrors(err);
        }
      }
      btnDelete.addEventListener('click', () => ask(t('db.confirmDelete', { type, index: row.index }), t('db.delete'), () => doDelete(false)));

      btnInsert.addEventListener('click', () => ask(t('db.confirmInsert', { index: row.index }), t('db.insertAfter'), async () => {
        try {
          const r = await Api.post('api/db/' + type, { values: {}, after: row.index });
          paintStatus(r.status);
          say(t('db.inserted', { index: r.row.index }));
          selected = r.row.index;
          history.replaceState(null, '', hashFor(type, selected, where));
          await loadRows();
          openRow(selected);
        } catch (err) { showErrors(err); }
      }));

      editor.scrollIntoView({ block: 'nearest' });
    }

    // ---------- JSON export / import ----------

    async function exportRows(indexes) {
      const s = Api.session();
      try {
        const r = await fetch('api/db/' + type + '/export' + (indexes ? '?indexes=' + indexes.join(',') : ''),
          { headers: { 'Authorization': 'Bearer ' + (s && s.token) }, cache: 'no-store' });
        if (!r.ok) { let body = null; try { body = await r.json(); } catch { } throw new Api.ApiError(r.status, body); }
        const name = ((r.headers.get('Content-Disposition') || '').match(/filename\*?=(?:UTF-8'')?"?([^";]+)/i) || [])[1];
        const url = URL.createObjectURL(await r.blob());
        const a = el('a');
        a.href = url; a.download = name ? decodeURIComponent(name) : type + '.json';
        document.body.appendChild(a); a.click(); a.remove();
        setTimeout(() => URL.revokeObjectURL(url), 10000);
        say(t('db.exported', { type }));
      } catch (err) { say(Api.errorText(err), 'error'); }
    }

    btnExport.addEventListener('click', () => exportRows(null));
    btnImport.addEventListener('click', () => fileInput.click());
    fileInput.addEventListener('change', async () => {
      const file = fileInput.files[0];
      fileInput.value = '';
      if (!file) return;
      try {
        const text = await file.text();
        const s = Api.session();
        const r = await fetch('api/db/' + type + '/import', { method: 'POST', body: text, cache: 'no-store',
          headers: { 'Authorization': 'Bearer ' + (s && s.token), 'Content-Type': 'application/json' } });
        let body = null; try { body = await r.json(); } catch { }
        if (!r.ok) throw new Api.ApiError(r.status, body);
        await loadTypes(); await selectType(type, true);
        paintStatus(body.status);
        say(t('db.imported', { n: body.rows, created: body.created }) + (body.pending ? ' ' + t('db.importPending', { n: body.pending }) : ''));
      } catch (err) {
        try { await selectType(type, true); } catch { } // a failed import reloads the editor from System.db
        loadStatus();
        say(err.code === 'import_failed' ? t('db.importFailed', { msg: err.body.message }) : Api.errorText(err), 'error');
      }
    });

    // ---------- several rows at once (P9-12) ----------

    btnUnpick.addEventListener('click', () => { picked.clear(); paintPicked(); loadRows(); });
    btnCopy.addEventListener('click', async () => {
      let rows; // as they are now: a ticked row on another page may have been changed since
      try { rows = await Api.post('api/db/' + type + '/rows', { indexes: [...picked.keys()] }); } catch (err) { say(Api.errorText(err), 'error'); return; }
      const text = DbPaste.copyText(type, schema.fields, rows, DbForm.refLabel);
      try { await navigator.clipboard.writeText(text); say(t('dbp.copied', { n: number(rows.length) })); }
      catch { openPaste(text); } // no clipboard access (the page is not on https or localhost): shown to copy by hand
    });
    async function deleteMany(cascade) {
      pickAsk.textContent = '';
      try {
        const r = await Api.post('api/db/' + type + '/delete-batch', { indexes: [...picked.keys()], cascade });
        paintStatus(r.status);
        picked.clear(); paintPicked();
        await loadRows();
        say(t('dbp.deleted', { n: number(r.deleted.length) }) + (r.used.length ? ' ' + t('dbp.used', { n: number(r.used.length),
          list: r.used.slice(0, 10).map(u => rowLabel(type, u.label) + ' #' + u.index + '（' + Object.entries(u.references).map(([k, n]) => DbNames.table(k) + ' ×' + n).join('、') + '）').join('；') + (r.used.length > 10 ? '…' : '') }) : ''),
          r.used.length ? 'error' : null);
      } catch (err) {
        if (err.code === 'has_children') askMany(t('dbp.children', { list: Object.entries(err.body.children).map(([k, n]) => DbNames.table(k) + ' ×' + n).join('、') }), t('db.deleteAll'), () => deleteMany(true));
        else say(Api.errorText(err), 'error');
      }
    }
    function askMany(text, label, action) {
      pickAsk.textContent = text + ' ';
      const yes = button(label, 'btn btn-danger btn-small'), no = button(t('db.cancel'), 'btn btn-small');
      yes.addEventListener('click', action); no.addEventListener('click', () => { pickAsk.textContent = ''; });
      pickAsk.append(yes, ' ', no);
      yes.focus();
    }
    btnDeleteMany.addEventListener('click', () => askMany(t('dbp.confirmDelete', { n: number(picked.size) }), t('db.delete'), () => deleteMany(false)));

    function openPaste(text) {
      pasteBox.textContent = '';
      const area = el('textarea', 'db-paste'); area.rows = 12; area.value = text || ''; area.setAttribute('aria-label', t('dbp.title')); area.spellcheck = false; area.wrap = 'off';
      const out = el('p', 'action-result'), errors = el('ul', 'db-paste-errors');
      const check = button(t('dbp.check'), 'btn btn-primary'), apply = button(t('dbp.apply'), 'btn btn-danger');
      apply.hidden = true;
      const row = el('div', 'toolbar'); row.append(check, apply);
      pasteBox.append(el('h2', null, t('dbp.title') + '：' + DbNames.table(type)), el('p', 'muted', t('dbp.hint')), area, row, out, errors);
      let ready = null;
      const fail = (text, list) => { out.classList.add('error'); out.textContent = text; errors.textContent = ''; for (const e of (list || []).slice(0, 20)) errors.appendChild(el('li', null, e)); };
      area.addEventListener('input', () => { apply.hidden = true; ready = null; });
      check.addEventListener('click', async () => {
        check.disabled = true; apply.hidden = true; errors.textContent = ''; out.classList.remove('error'); out.textContent = t('dbp.checking');
        const known = new Map(), source = area.value;
        const find = async (refType, name) => { // rows of another table by exact name, stored or shown
          const key = refType + '|' + name;
          if (!known.has(key)) known.set(key, (await Api.get('api/db/' + refType + '/lookup?all=true&q=' + encodeURIComponent(name))).filter(x => x.label === name || DbForm.refLabel(refType, x) === name).map(x => x.index));
          return known.get(key);
        };
        try {
          const r = await DbPaste.read(type, schema.fields, source, find);
          const ignored = r.ignored.length ? ' ' + t('dbp.ignored', { list: r.ignored.join('、') }) : '';
          if (r.errors.length) fail(t('dbp.errors', { n: number(r.errors.length) }) + ignored, r.errors);
          else if (r.rows.length > 500) fail(t('dbp.tooMany', { n: number(r.rows.length) }));
          else if (area.value === source) { ready = r.rows; out.textContent = t('dbp.ready', { updated: number(r.updated), created: number(r.created) }) + ignored; apply.hidden = false; }
          else out.textContent = '';
        } catch (err) { fail(Api.errorText(err)); }
        check.disabled = false;
      });
      apply.addEventListener('click', async () => {
        if (!ready) return;
        apply.disabled = true;
        try {
          const r = await Api.post('api/db/' + type + '/batch', { rows: ready });
          pasteBox.hidden = true;
          paintStatus(r.status); await loadTypes(); await loadRows();
          say(t('dbp.done', { updated: number(r.updated), created: number(r.created) }));
        } catch (err) {
          const fields = err.body && err.body.fields;
          if (fields) fail(t('dbp.errors', { n: number(Object.keys(fields).length) }), Object.entries(fields).map(([k, v]) => I18n.msg(k + ' ' + v)));
          else fail(Api.errorText(err));
        }
        apply.disabled = false;
      });
      pasteBox.hidden = false;
      area.focus(); if (text) area.select();
    }
    btnPaste.addEventListener('click', () => openPaste(''));

    // ---------- toolbar ----------

    btnNew.addEventListener('click', async () => {
      try {
        const r = await Api.post('api/db/' + type, { values: {} });
        paintStatus(r.status);
        say(t('db.created', { type, index: r.row.index }));
        selected = r.row.index;
        history.replaceState(null, '', hashFor(type, selected, where));
        sort = 'index'; desc = true; page = 1;
        await loadRows();
        openRow(selected);
      } catch (err) { say(Api.errorText(err), 'error'); }
    });
    // Distribute the saved System.db (target folder / server and key come from the server configuration).
    async function sync(kind, button) {
      button.disabled = true;
      try {
        const r = await Api.post('api/sync/' + kind);
        say(kind === 'local' ? t('sync.localDone', { target: r.target }) : t('sync.remoteDone', { target: r.target, size: Ui.bytes(r.bytes) }));
      } catch (err) { say(Api.errorText(err) + (err.code === 'remote_refused' || err.code === 'remote_unreachable' ? ' ' + err.body.message : ''), 'error'); }
      finally { button.disabled = false; }
    }
    btnToClient.addEventListener('click', () => sync('local', btnToClient));
    btnToRemote.addEventListener('click', () => sync('remote', btnToRemote));

    btnSave.addEventListener('click', async () => {
      try {
        const r = await Api.post('api/db/save'); paintStatus(r.status);
        const h = r.hot || {};
        let msg = !h.worldRunning ? t('db.savedNow', { version: r.version })
          : t('db.savedHot', { version: r.version, fields: h.fields || 0, rows: h.rows || 0, inserted: h.inserted || 0 });
        if (h.worldRunning && h.heldBack) msg += ' ' + t('db.hotHeldBack', { n: h.heldBack });
        if (h.worldRunning && (h.mapsRemarked || h.npcsRespawned || h.safeZoneMaps))
          msg += ' ' + t('db.hotRemarked', { maps: (h.mapsRemarked || 0) + (h.safeZoneMaps || 0), npcs: h.npcsRespawned || 0 });
        if (h.worldRunning && h.restart && h.restart.length)
          msg += ' ' + t('db.hotRestart', { list: h.restart.map(x => `${x.type}（${t('db.hotReason.' + x.reason)}，${x.count}）`).join('、') });
        if (h.errors && h.errors.length) msg += ' ' + t('db.hotErrors', { list: h.errors.join('; ') });
        say(msg);
      }
      catch (err) { say(Api.errorText(err), 'error'); }
    });
    btnDiscard.addEventListener('click', async () => {
      try { paintStatus(await Api.post('api/db/discard')); say(t('db.discarded')); await loadTypes(); await selectType(type, true); }
      catch (err) { say(Api.errorText(err), 'error'); }
    });
    picker.addEventListener('change', () => { history.replaceState(null, '', hashFor(picker.value)); selected = null; selectType(picker.value); });
    allColsBox.addEventListener('change', loadRows);
    let timer = null;
    q.addEventListener('input', () => { clearTimeout(timer); timer = setTimeout(() => { page = 1; loadRows(); }, 300); });
    prev.addEventListener('click', () => { page--; loadRows(); });
    next.addEventListener('click', () => { page++; loadRows(); });

    (async () => {
      try {
        await loadTypes();
        await selectType(type, true);
        if (selected != null) openRow(selected);
      } catch (err) { say(Api.errorText(err), 'error'); }
    })();
    loadStatus();
  }

  Ui.page('db', root => render('db', root));
  for (const id of Object.keys(GROUPS)) Ui.page(id, root => render(id, root));
})();
