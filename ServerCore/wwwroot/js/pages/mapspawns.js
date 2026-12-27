// Monsters of one map, under the map view (地图刷怪): the spawn rows — which monster, how many (a range: a new number
// each time the spawn refills), how often, in which area —, the map's spawn percent (several times as many), and
// spawning monsters once. Rows are saved to the game at once (api/mapspawns).
window.MapSpawnsPanel = (function () {
  const { el, button, number } = Ui;
  const t = (k, v) => I18n.t(k, v);

  function numberInput(value, min, max, label) {
    const i = el('input', 'input num');
    i.type = 'number'; i.min = String(min); if (max != null) i.max = String(max); i.value = String(value);
    i.setAttribute('aria-label', label);
    return i;
  }
  function monsterPicker(label) {
    const wrap = el('span', 'monster-pick');
    const input = el('input', 'input');
    input.placeholder = label; input.setAttribute('aria-label', label);
    const list = el('datalist'); list.id = 'ms-' + Math.random().toString(36).slice(2); input.setAttribute('list', list.id);
    let timer = null;
    input.addEventListener('input', () => {
      clearTimeout(timer);
      timer = setTimeout(async () => {
        try {
          const rows = await Api.get('api/db/MonsterInfo/lookup?q=' + encodeURIComponent(input.value.replace(/#\d+\s*$/, '').trim()));
          list.textContent = '';
          for (const r of rows) { const o = el('option'); o.value = Names.monster(r.label) + ' #' + r.index; list.appendChild(o); }
        } catch { /* lookup is a convenience */ }
      }, 250);
    });
    wrap.append(input, list);
    return { wrap, input, value: () => { const m = input.value.trim().match(/#(\d+)\s*$/) || input.value.trim().match(/^(\d+)$/); return m ? Number(m[1]) : null; } };
  }

  return function (root, mapIndex) {
    const panel = el('section', 'panel map-spawns');
    root.appendChild(panel);
    const result = el('p', 'action-result');

    function show(text, error) { result.classList.toggle('error', !!error); result.textContent = text; }

    async function load() {
      let d;
      try { d = await Api.get('api/mapspawns/' + mapIndex); }
      catch (err) { panel.textContent = ''; panel.appendChild(el('p', 'action-result error', Api.errorText(err))); return; }
      panel.textContent = '';
      panel.appendChild(el('h2', null, t('ms.title')));
      panel.appendChild(el('p', 'muted', t('ms.intro')));
      panel.appendChild(result);
      if (d.editorUnsaved) panel.appendChild(el('p', 'action-result error', t('ms.editorUnsaved')));

      // The map's percent.
      const rate = el('div', 'field');
      const pct = numberInput(d.percent, 0, 1000, t('ms.percent'));
      const savePct = button(t('acc.apply'), 'btn btn-small');
      savePct.addEventListener('click', async () => {
        try { const r = await Api.put('api/mapspawns/' + mapIndex, { percent: Number(pct.value) }); show(t('ms.percentSaved', { p: r.percent })); }
        catch (err) { show(Api.errorText(err), true); }
      });
      rate.append(t('ms.percent') + ' ', pct, ' % ', savePct);
      panel.append(rate, el('p', 'muted small', t('ms.percentHint', { p: d.serverPercent, bosses: t(d.bosses ? 'ms.bossesToo' : 'ms.bossesNot') })));

      // The spawn rows.
      panel.appendChild(el('h3', null, t('ms.rows', { n: d.rows.length })));
      const table = el('table', 'table');
      const head = el('tr');
      for (const k of ['ms.monster', 'ms.area', 'ms.count', 'ms.delay', '']) head.appendChild(el('th', null, k ? t(k) : ''));
      table.appendChild(el('thead')).appendChild(head);
      const body = table.appendChild(el('tbody'));
      for (const r of d.rows) {
        const tr = el('tr');
        const name = r.monster ? Names.monster(r.monster.name) + (r.monster.boss ? ' · ' + t('ms.boss') : '') : '–';
        tr.appendChild(el('td', null, name + (r.eventSpawn ? ' · ' + t('ms.eventSpawn') : '')));
        tr.appendChild(el('td', null, (r.region.name ? Names.region(r.region.name) : '#' + r.region.index) + ' (' + number(r.region.size) + ')'));
        const min = numberInput(r.count, 0, 10000, t('ms.countMin')), max = numberInput(r.countMax, 0, 10000, t('ms.countMax'));
        const countCell = el('td', 'nowrap'); countCell.append(min, ' – ', max); tr.appendChild(countCell);
        const delay = numberInput(r.delay, 0, null, t('ms.delay'));
        const delayCell = el('td', 'nowrap'); delayCell.append(delay, ' ' + t('ms.minutes')); tr.appendChild(delayCell);
        const save = button(t('ms.save'), 'btn btn-small');
        const stop = button(t('ms.stop'), 'btn btn-small btn-danger');
        save.addEventListener('click', () => change(r.index, { count: Number(min.value), countMax: Number(max.value), delay: Number(delay.value) }));
        Ui.confirmClick(stop, () => change(r.index, { count: 0, countMax: 0 }));
        const act = el('td', 'nowrap'); act.append(save, ' ', stop); tr.appendChild(act);
        body.appendChild(tr);
      }
      if (!d.rows.length) panel.appendChild(el('p', 'muted', t('ms.noRows')));
      else panel.appendChild(table);

      // A new spawn row.
      panel.appendChild(el('h3', null, t('ms.add')));
      const add = el('div', 'toolbar');
      const mon = monsterPicker(t('ms.monster'));
      const area = el('select', 'select'); area.setAttribute('aria-label', t('ms.area'));
      for (const g of d.regions) { const o = el('option', null, (g.name ? Names.region(g.name) : '#' + g.index) + ' (' + number(g.size) + ')'); o.value = g.index; area.appendChild(o); }
      const aMin = numberInput(5, 0, 10000, t('ms.countMin')), aMax = numberInput(5, 0, 10000, t('ms.countMax')), aDelay = numberInput(10, 0, null, t('ms.delay'));
      const addBtn = button(t('ms.addBtn'), 'btn btn-primary');
      addBtn.disabled = !d.regions.length;
      addBtn.addEventListener('click', async () => {
        const m = mon.value();
        if (m == null) { show(t('ms.pickMonster'), true); return; }
        try {
          await Api.post('api/mapspawns/' + mapIndex + '/rows', { monster: m, region: Number(area.value), count: Number(aMin.value), countMax: Number(aMax.value), delay: Number(aDelay.value) });
          await load(); show(t('ms.added'));
        } catch (err) { show(Api.errorText(err), true); }
      });
      add.append(mon.wrap, area, t('ms.count') + ' ', aMin, ' – ', aMax, ' ' + t('ms.every') + ' ', aDelay, ' ' + t('ms.minutes') + ' ', addBtn);
      panel.appendChild(add);
      if (!d.regions.length) panel.appendChild(el('p', 'muted small', t('ms.noRegions')));

      // Spawn once.
      panel.appendChild(el('h3', null, t('ms.once')));
      const once = el('div', 'toolbar once-at');
      const oMon = monsterPicker(t('ms.monster'));
      const oCount = numberInput(10, 1, 500, t('ms.count'));
      const ox = numberInput('', 0, null, 'X'), oy = numberInput('', 0, null, 'Y'), orange = numberInput(5, 0, 100, t('ms.range'));
      ox.placeholder = 'X'; oy.placeholder = 'Y';
      const onceBtn = button(t('ms.onceBtn'), 'btn btn-primary');
      onceBtn.addEventListener('click', async () => {
        const m = oMon.value();
        if (m == null) { show(t('ms.pickMonster'), true); return; }
        const at = ox.value !== '' && oy.value !== '' ? { x: Number(ox.value), y: Number(oy.value), range: Number(orange.value) } : {};
        try { const r = await Api.post('api/mapspawns/' + mapIndex + '/spawn', Object.assign({ monster: m, count: Number(oCount.value) }, at)); show(t('ms.spawned', { n: r.made })); }
        catch (err) { show(Api.errorText(err), true); }
      });
      once.append(oMon.wrap, t('ms.count') + ' ', oCount, ' ' + t('ms.at') + ' ', ox, oy, ' ' + t('ms.range') + ' ', orange, onceBtn);
      panel.append(once, el('p', 'muted small', t('ms.onceHint')));
    }

    async function change(row, values) {
      try { await Api.put('api/mapspawns/' + mapIndex + '/rows/' + row, values); await load(); show(t('ms.saved')); }
      catch (err) { show(Api.errorText(err), true); }
    }

    load();
  };
})();
