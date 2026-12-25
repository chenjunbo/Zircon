// Operation log (P5-13 item 8): every change made through the web admin, kept in Logs/WebAdminAudit-*.jsonl.
(function () {
  const { el, button } = Ui;
  const t = (k, v) => I18n.t(k, v);

  Ui.page('audit', function (root) {
    root.appendChild(el('h1', null, t('nav.audit')));
    root.appendChild(el('p', 'muted', t('aud.intro')));

    const panel = el('section', 'panel');
    const bar = el('div', 'toolbar');
    const q = el('input', 'filter grow'); q.placeholder = t('aud.search'); q.setAttribute('aria-label', t('aud.search'));
    const who = el('input', 'filter'); who.placeholder = t('aud.who'); who.setAttribute('aria-label', t('aud.who'));
    const from = el('input', 'filter'); from.type = 'date'; from.title = t('aud.from'); from.setAttribute('aria-label', t('aud.from'));
    const to = el('input', 'filter'); to.type = 'date'; to.title = t('aud.to'); to.setAttribute('aria-label', t('aud.to'));
    const failedLabel = el('label', 'check');
    const failed = el('input'); failed.type = 'checkbox';
    failedLabel.append(failed, document.createTextNode(' ' + t('aud.failed')));
    const go = button(t('aud.searchBtn'), 'btn btn-primary');
    bar.append(q, who, el('span', 'muted', t('aud.from')), from, el('span', 'muted', t('aud.to')), to, failedLabel, go);
    const summary = el('p', 'log-info');
    const wrap = el('div', 'table-wrap');
    const table = el('table', 'grid');
    const hr = el('tr');
    for (const h of ['aud.time', 'aud.who', 'aud.ip', 'aud.action', 'aud.result', 'aud.details']) hr.appendChild(el('th', h === 'aud.result' ? 'num' : null, t(h)));
    const thead = el('thead'); thead.appendChild(hr);
    const tbody = el('tbody');
    table.append(thead, tbody); wrap.appendChild(table);
    panel.append(bar, summary, wrap);
    root.appendChild(panel);

    async function load() {
      const p = new URLSearchParams();
      if (q.value.trim()) p.set('q', q.value.trim());
      if (who.value.trim()) p.set('who', who.value.trim());
      if (failed.checked) p.set('failed', 'true');
      if (from.value) p.set('from', new Date(from.value + 'T00:00:00').toISOString());
      if (to.value) p.set('to', new Date(to.value + 'T23:59:59').toISOString());
      p.set('limit', '500');
      try {
        const r = await Api.get('api/audit?' + p.toString());
        summary.textContent = t('aud.summary', { n: r.items.length }) + (r.more ? ' ' + t('aud.more') : '');
        tbody.textContent = '';
        if (!r.items.length) { const tr = el('tr'); const td = el('td', 'muted', t('aud.none')); td.colSpan = 6; tr.appendChild(td); tbody.appendChild(tr); }
        for (const e of r.items) {
          const tr = el('tr');
          const ok = e.status < 400;
          const res = el('td', 'nowrap num' + (ok ? '' : ' error'), `${e.status} · ${e.ms} ms`);
          const det = el('td');
          for (const d of e.details || []) det.appendChild(el('div', null, d));
          tr.append(el('td', 'nowrap muted', new Date(e.time).toLocaleString()), el('td', 'nowrap', `${e.who}${e.role ? ' (' + e.role + ')' : ''}`), el('td', 'nowrap mono', e.ip),
            el('td', 'nowrap mono', `${e.method} ${e.path}`), res, det);
          tbody.appendChild(tr);
        }
      } catch (err) { summary.textContent = Api.errorText(err); }
    }

    go.addEventListener('click', load);
    for (const i of [q, who]) i.addEventListener('keydown', e => { if (e.key === 'Enter') load(); });
    load();
  });
})();
