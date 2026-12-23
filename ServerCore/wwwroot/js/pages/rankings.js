// Rankings (P5-8): the game's ranking list by class, optionally online only.
(function () {
  const { el, button, number } = Ui;
  const t = (k, v) => I18n.t(k, v);
  function cls(c) { const k = 'class.' + c; const v = t(k); return v === k ? c : v; }

  Ui.page('rankings', function (root) {
    root.appendChild(el('h1', null, t('nav.rankings')));
    const bar = el('div', 'toolbar');
    const sel = el('select', 'select'); sel.setAttribute('aria-label', t('acc.class'));
    for (const [v, k] of [['All', 'rnk.all'], ['Warrior', 'class.Warrior'], ['Wizard', 'class.Wizard'], ['Taoist', 'class.Taoist'], ['Assassin', 'class.Assassin']]) { const o = el('option', null, t(k)); o.value = v; sel.appendChild(o); }
    const onLabel = el('label', 'check'); const on = el('input'); on.type = 'checkbox'; onLabel.append(on, document.createTextNode(' ' + t('rnk.onlineOnly')));
    bar.append(sel, onLabel);
    root.appendChild(bar);

    const panel = el('section', 'panel');
    const summary = el('p', 'log-info');
    const wrap = el('div', 'table-wrap');
    const table = el('table', 'grid');
    const hr = el('tr');
    for (const [h, num] of [['rnk.rank', 1], ['chr.name'], ['acc.class'], ['acc.level', 1], ['rnk.exp', 1], ['gld.name'], ['rnk.change', 1], ['gld.online']]) hr.appendChild(el('th', num ? 'num' : null, t(h)));
    const thead = el('thead'); thead.appendChild(hr);
    const tbody = el('tbody');
    table.append(thead, tbody); wrap.appendChild(table);
    const pager = el('div', 'toolbar pager');
    const prev = button(t('acc.prev')), next = button(t('acc.next'));
    const pageInfo = el('span', 'muted');
    pager.append(prev, pageInfo, next);
    panel.append(summary, wrap, pager);
    root.appendChild(panel);

    let page = 1, pages = 1;
    async function load() {
      try {
        const r = await Api.get('api/rankings?pageSize=50&page=' + page + '&class=' + sel.value + '&online=' + on.checked);
        pages = Math.max(1, Math.ceil(r.total / r.pageSize));
        summary.textContent = t('rnk.summary', { n: number(r.total) }) + (r.topLimit > 0 ? ' ' + t('rnk.topLimit', { n: r.topLimit }) : '');
        pageInfo.textContent = t('acc.page', { p: r.page, n: pages });
        prev.disabled = page <= 1; next.disabled = page >= pages;
        tbody.textContent = '';
        for (const c of r.items) {
          const tr = el('tr');
          const name = el('td'); const a = el('a', null, c.name); a.href = '#/characters/' + c.index; name.appendChild(a);
          const pct = c.maxExperience > 0 ? ' (' + (100 * c.experience / c.maxExperience).toFixed(1) + '%)' : '';
          tr.append(el('td', 'num', number(c.rank)), name, el('td', null, cls(c.class)), el('td', 'num', number(c.level) + (c.rebirth ? ' · ' + t('rnk.rebirth', { n: c.rebirth }) : '')),
            el('td', 'num', number(Math.floor(c.experience)) + pct), el('td', null, c.guild || ''), el('td', 'num', c.change ? (c.change > 0 ? '+' : '') + c.change : ''),
            el('td', null, c.online ? t('gld.online') : ''));
          tbody.appendChild(tr);
        }
      } catch (err) { summary.textContent = Api.errorText(err); }
    }
    sel.addEventListener('change', () => { page = 1; load(); });
    on.addEventListener('change', () => { page = 1; load(); });
    prev.addEventListener('click', () => { if (page > 1) { page--; load(); } });
    next.addEventListener('click', () => { if (page < pages) { page++; load(); } });
    load();
  });
})();
