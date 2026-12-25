// Consignment market (P5-4): every listing with search; take one down (the item goes back to the seller by mail).
(function () {
  const { el, button, number, dateTime } = Ui;
  const t = (k, v) => I18n.t(k, v);

  Ui.page('market', function (root) {
    root.appendChild(el('h1', null, t('nav.market')));
    root.appendChild(el('p', 'muted', t('mkt.intro')));

    const bar = el('form', 'toolbar search-bar');
    const q = el('input', 'filter');
    q.type = 'search'; q.placeholder = t('mkt.search'); q.setAttribute('aria-label', t('mkt.search'));
    const reason = el('input', 'filter'); reason.placeholder = t('mkt.reason'); reason.setAttribute('aria-label', t('mkt.reason')); reason.maxLength = 200;
    const go = el('button', 'btn btn-primary', t('acc.searchBtn')); go.type = 'submit';
    bar.append(q, go, reason);
    root.appendChild(bar);

    const panel = el('section', 'panel');
    const summary = el('p', 'log-info');
    const result = el('p', 'action-result');
    const wrap = el('div', 'table-wrap');
    const table = el('table', 'grid');
    const hr = el('tr');
    for (const [h, num] of [['mkt.item'], ['mkt.count', 1], ['mkt.price', 1], ['mkt.total', 1], ['mkt.seller'], ['mkt.date'], ['mkt.message'], ['acc.actions']])
      hr.appendChild(el('th', num ? 'num' : null, t(h)));
    const thead = el('thead'); thead.appendChild(hr);
    const tbody = el('tbody');
    table.append(thead, tbody);
    wrap.appendChild(table);
    const pager = el('div', 'toolbar pager');
    const prev = button(t('acc.prev')), next = button(t('acc.next'));
    const pageInfo = el('span', 'muted');
    pager.append(prev, pageInfo, next);
    panel.append(summary, result, wrap, pager);
    root.appendChild(panel);

    let page = 1, pages = 1;
    async function load() {
      try {
        const r = await Api.get('api/market?pageSize=50&page=' + page + '&q=' + encodeURIComponent(q.value.trim()));
        pages = Math.max(1, Math.ceil(r.matched / r.pageSize));
        summary.textContent = t('mkt.summary', { total: number(r.total), matched: number(r.matched), value: number(r.value) });
        pageInfo.textContent = t('acc.page', { p: r.page, n: pages });
        prev.disabled = page <= 1; next.disabled = page >= pages;
        tbody.textContent = '';
        if (!r.items.length) { const tr = el('tr'); const td = el('td', 'muted', t('mkt.none')); td.colSpan = 8; tr.appendChild(td); tbody.appendChild(tr); }
        for (const l of r.items) {
          const tr = el('tr');
          const seller = el('td');
          if (l.seller) { const a = el('a', null, l.seller.name); a.href = '#/characters/' + l.seller.index; seller.appendChild(a); if (l.online) seller.append(' ', el('span', 'badge ok', t('gld.online'))); }
          const act = el('td', 'actions-cell');
          const down = button(t('mkt.cancel'), 'btn btn-small btn-danger');
          let armed = false;
          down.addEventListener('click', async () => {
            if (!armed) { armed = true; down.textContent = t('acc.confirm2'); setTimeout(() => { armed = false; down.textContent = t('mkt.cancel'); }, 4000); return; }
            result.classList.remove('error');
            try {
              const x = await Api.post('api/market/' + l.index + '/cancel', { reason: reason.value.trim() || null });
              result.textContent = t('mkt.cancelled', { item: Names.item(x.item), count: number(x.count), who: x.returnedTo || '?' });
              load();
            } catch (err) { result.classList.add('error'); result.textContent = Api.errorText(err); }
          });
          act.appendChild(down);
          tr.append(Ui.dataName('item', l.item, 'td'), el('td', 'num', number(l.count)), el('td', 'num', number(l.price)), el('td', 'num', number(l.total)),
            seller, el('td', null, dateTime(l.date)), el('td', 'muted', l.message || ''), act);
          tbody.appendChild(tr);
        }
      } catch (err) { summary.textContent = Api.errorText(err); }
    }
    bar.addEventListener('submit', e => { e.preventDefault(); page = 1; load(); });
    prev.addEventListener('click', () => { if (page > 1) { page--; load(); } });
    next.addEventListener('click', () => { if (page < pages) { page++; load(); } });
    load();
  });
})();
