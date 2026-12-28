// 技能导师 (user 2026-12-28): on/off, the two materials, the price of each skill level (gold + materials, or 元宝) and the
// skills only 元宝 raises. Kept in SkillUpgrade.json on the server. The NPC itself comes from the "skill-tutor" content pack.
(function () {
  const { el, button } = Ui;
  const t = (k, v) => I18n.t(k, v);

  Ui.page('skillupgrade', function (root) {
    root.appendChild(el('h1', null, t('nav.skillupgrade')));
    root.appendChild(el('p', 'muted', t('su.intro')));

    // The NPC: install the content pack (one tutor per town, next to the notice board).
    const npcPanel = el('section', 'panel');
    npcPanel.appendChild(el('h2', null, t('su.npc')));
    const npcInfo = el('p', 'log-info');
    const install = button(t('su.install'), 'btn');
    const npcResult = el('p', 'action-result');
    npcPanel.append(npcInfo, install, npcResult);
    root.appendChild(npcPanel);

    const panel = el('section', 'panel');
    const result = el('p', 'action-result');
    const onLabel = el('label', 'db-check'); const onBox = el('input'); onBox.type = 'checkbox';
    onLabel.append(onBox, document.createTextNode(t('su.enabled')));
    const item1 = el('input', 'filter'); item1.maxLength = 50; item1.setAttribute('aria-label', t('su.item1'));
    const item2 = el('input', 'filter'); item2.maxLength = 50; item2.setAttribute('aria-label', t('su.item2'));
    const found1 = el('span', 'muted'), found2 = el('span', 'muted');
    const head = el('div', 'toolbar');
    head.append(onLabel, el('span', 'muted', t('su.item1')), item1, found1, el('span', 'muted', t('su.item2')), item2, found2);

    const wrap = el('div', 'table-wrap');
    const table = el('table', 'grid');
    const hr = el('tr');
    const h1 = el('th', null, t('su.level')), h2 = el('th', null, t('su.gold')), h3 = el('th'), h4 = el('th'), h5 = el('th', null, t('su.gameGold'));
    hr.append(h1, h2, h3, h4, h5);
    const thead = el('thead'); thead.appendChild(hr);
    const tbody = el('tbody');
    table.append(thead, tbody); wrap.appendChild(table);
    const maxNote = el('p', 'muted');

    panel.append(head, maxNote, wrap);
    panel.appendChild(el('h2', null, t('su.advanced')));
    panel.appendChild(el('p', 'muted', t('su.advancedIntro')));
    const skills = el('div');
    panel.appendChild(skills);
    const save = button(t('ud.save'), 'btn btn-primary');
    panel.append(save, result);
    root.appendChild(panel);

    let rows = [];
    let boxes = [];

    function num(v, aria) {
      const i = el('input', 'filter short'); i.type = 'number'; i.min = '0'; i.value = String(v ?? 0); i.setAttribute('aria-label', aria);
      return i;
    }

    function render(r) {
      onBox.checked = r.enabled;
      item1.value = r.item1 || ''; item2.value = r.item2 || '';
      // The item found (shown in Chinese), or a warning that it is not asked for.
      found1.textContent = r.item1Found ? Names.item(r.item1Found) : t('su.notFound');
      found2.textContent = r.item2Found ? Names.item(r.item2Found) : t('su.notFound');
      h3.textContent = r.item1Found ? Names.item(r.item1Found) : t('su.item1'); h4.textContent = r.item2Found ? Names.item(r.item2Found) : t('su.item2');
      maxNote.textContent = t('su.maxNote', { max: r.maxLevel });
      tbody.textContent = '';
      rows = [];
      for (let i = 0; i < 10; i++) {
        const l = r.levels[i] || { gold: 0, item1: 0, item2: 0, gameGold: 0 };
        const tr = el('tr');
        const lv = i + 1;
        const cells = { gold: num(l.gold, t('su.gold')), item1: num(l.item1, t('su.item1')), item2: num(l.item2, t('su.item2')), gameGold: num(l.gameGold, t('su.gameGold')) };
        tr.appendChild(el('td', lv > r.maxLevel ? 'muted' : null, String(lv)));
        for (const k of ['gold', 'item1', 'item2', 'gameGold']) { const td = el('td'); td.appendChild(cells[k]); tr.appendChild(td); }
        tbody.appendChild(tr);
        rows.push(cells);
      }
      skills.textContent = '';
      boxes = [];
      const chosen = new Set(r.advanced || []);
      let cls = null, group = null;
      for (const s of r.skills) {
        if (s.cls !== cls) {
          cls = s.cls;
          const label = t('su.class.' + cls);
          skills.appendChild(el('h3', null, label === 'su.class.' + cls ? cls : label));
          group = el('div', 'tick-list');
          skills.appendChild(group);
        }
        const line = el('label', 'db-check');
        const box = el('input'); box.type = 'checkbox'; box.checked = chosen.has(s.magic);
        line.append(box, document.createTextNode(Names.magic(s.name)));
        group.appendChild(line);
        boxes.push({ magic: s.magic, box });
      }
    }

    async function load() {
      try { render(await Api.get('api/skill-upgrade')); } catch (err) { result.classList.add('error'); result.textContent = Api.errorText(err); }
      try {
        const packs = await Api.get('api/packs');
        const p = packs.find(x => x.key === 'skill-tutor');
        const done = p ? p.towns.filter(x => x.installed).length : 0, all = p ? p.towns.length : 0;
        npcInfo.textContent = t('su.npcInfo', { done, all });
        install.disabled = !p || done === all;
      } catch (err) { npcInfo.textContent = Api.errorText(err); }
    }

    install.addEventListener('click', async () => {
      npcResult.classList.remove('error');
      try {
        const r = await Api.post('api/packs/skill-tutor/install', {});
        npcResult.textContent = t('su.installed', { n: r.installed });
        load();
      } catch (err) { npcResult.classList.add('error'); npcResult.textContent = Api.errorText(err); }
    });

    save.addEventListener('click', async () => {
      result.classList.remove('error');
      try {
        const body = {
          enabled: onBox.checked, item1: item1.value, item2: item2.value,
          levels: rows.map(c => ({ gold: Number(c.gold.value) || 0, item1: Number(c.item1.value) || 0, item2: Number(c.item2.value) || 0, gameGold: Number(c.gameGold.value) || 0 })),
          advanced: boxes.filter(b => b.box.checked).map(b => b.magic),
        };
        render(await Api.put('api/skill-upgrade', body));
        result.textContent = t('ie.saved');
      } catch (err) { result.classList.add('error'); result.textContent = Api.errorText(err); }
    });

    load();
  });
})();
