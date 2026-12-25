// Player records: mail, drop progress, conquest stats, game gold payments, store sales, NPC script values.
// Click a row for its details and to edit or delete it (P1-25).
(function () {
  const { el, button, number, dateTime } = Ui;
  const t = (k, v) => I18n.t(k, v);
  const KINDS = ['mail', 'drops', 'conquest', 'payments', 'sales', 'npcvalues'];
  const DETAIL = { mail: true, payments: true };

  Ui.page('userdata', function (root) {
    root.appendChild(el('h1', null, t('nav.userdata')));

    const tabs = el('div', 'seg');
    tabs.setAttribute('role', 'tablist');
    const bar = el('div', 'toolbar');
    const q = el('input', 'filter');
    q.type = 'search'; q.placeholder = t('ud.search'); q.setAttribute('aria-label', t('ud.search'));
    bar.appendChild(q);
    const panel = el('section', 'panel');
    const summary = el('p', 'log-info');
    const wrap = el('div', 'table-wrap');
    const table = el('table', 'grid');
    wrap.appendChild(table);
    const pager = el('div', 'toolbar pager');
    const prev = button('‹'), next = button('›');
    prev.setAttribute('aria-label', t('ud.prev')); next.setAttribute('aria-label', t('ud.next'));
    const pageInfo = el('span', 'muted');
    pager.append(prev, pageInfo, next);
    panel.append(summary, wrap, pager);
    const detail = el('section', 'panel detail');
    detail.hidden = true;
    root.append(tabs, bar, panel, Ui.asDialog(detail)); // details and editing in a pop-up window

    const asked = new URLSearchParams((location.hash.split('?')[1]) || '').get('kind'); // e.g. #/userdata?kind=sales (store page)
    let kind = KINDS.includes(asked) ? asked : KINDS[0], page = 1, sort = null, desc = null, last = null;

    for (const k of KINDS) {
      const b = button(t('ud.' + k), 'seg-btn');
      b.setAttribute('role', 'tab');
      b.dataset.kind = k;
      b.addEventListener('click', () => { kind = k; page = 1; sort = desc = null; detail.hidden = true; paintTabs(); load(); });
      tabs.appendChild(b);
    }
    function paintTabs() { for (const b of tabs.children) b.setAttribute('aria-selected', b.dataset.kind === kind ? 'true' : 'false'); }

    function cell(col, v) {
      const td = el('td', ['number', 'decimal'].includes(col.type) ? 'num' : null);
      if (v === null || v === undefined || v === '') { td.textContent = '–'; return td; }
      if (col.type === 'account') { const a = el('a', null, v.name); a.href = '#/accounts/' + v.index; td.appendChild(a); }
      else if (col.type === 'character') { if (v.index) { const a = el('a', null, v.name); a.href = '#/characters/' + v.index; td.appendChild(a); } else td.textContent = v.name; }
      else if (col.type === 'date') td.textContent = dateTime(v);
      else if (col.type === 'bool') td.textContent = v ? t('ud.yes') : t('ud.no');
      else if (col.type === 'number') td.textContent = number(v);
      else if (col.type === 'class') { const k = 'class.' + v; const s = t(k); td.textContent = s === k ? v : s; }
      else td.textContent = String(v);
      return td;
    }

    async function load() {
      const params = new URLSearchParams({ q: q.value.trim(), page: String(page), pageSize: '50' });
      if (sort) { params.set('sort', sort); params.set('desc', String(desc)); }
      try {
        const r = await Api.get('api/userdata/' + kind + '?' + params);
        last = r;
        table.textContent = '';
        const hr = el('tr');
        for (const c of r.columns) {
          const th = el('th', ['number', 'decimal'].includes(c.type) ? 'num' : null);
          const b = button(t('ud.c.' + c.key) + (r.sort === c.key ? (r.desc ? ' ↓' : ' ↑') : ''), 'th-sort');
          b.addEventListener('click', () => { if (sort === c.key || r.sort === c.key) desc = !r.desc; else desc = c.type !== 'text' && c.type !== 'account'; sort = c.key; load(); });
          th.setAttribute('aria-sort', r.sort === c.key ? (r.desc ? 'descending' : 'ascending') : 'none');
          th.appendChild(b); hr.appendChild(th);
        }
        const thead = el('thead'); thead.appendChild(hr);
        const tbody = el('tbody');
        for (const row of r.items) {
          const tr = el('tr');
          for (const c of r.columns) tr.appendChild(cell(c, row[c.key]));
          {
            tr.tabIndex = 0; tr.classList.add('clickable');
            const open = () => showDetail(row.index);
            tr.addEventListener('click', e => { if (e.target.closest('a')) return; open(); });
            tr.addEventListener('keydown', e => { if (e.key === 'Enter') open(); });
          }
          tbody.appendChild(tr);
        }
        if (!r.items.length) { const tr = el('tr'); const td = el('td', 'empty', t('ud.none')); td.colSpan = r.columns.length; tr.appendChild(td); tbody.appendChild(tr); }
        table.append(thead, tbody);
        summary.textContent = t('ud.total', { n: r.matched, m: r.total }) + ' · ' + t('ud.clickHint');
        const pages = Math.max(1, Math.ceil(r.matched / r.pageSize));
        pageInfo.textContent = t('acc.page', { p: r.page, n: pages });
        prev.disabled = r.page <= 1; next.disabled = r.page >= pages;
      } catch (err) { summary.textContent = Api.errorText(err); table.textContent = ''; }
    }

    function kv(dl, k, v) { dl.append(el('dt', null, t(k)), el('dd', null, v === null || v === undefined || v === '' ? '–' : String(v))); }

    async function showDetail(index, message, isError) {
      try {
        const d = DETAIL[kind] ? await Api.get('api/userdata/' + kind + '/' + index) : { index };
        const f = await Api.get('api/userdata/' + kind + '/' + index + '/fields');
        detail.textContent = '';
        detail.hidden = false;
        const dl = el('dl', 'kv');
        if (!DETAIL[kind]) detail.appendChild(el('h2', null, t('ud.' + kind) + ' #' + index));
        else if (kind === 'mail') {
          detail.appendChild(el('h2', null, d.subject || '–'));
          kv(dl, 'ud.c.date', dateTime(d.date)); kv(dl, 'ud.c.account', d.account && d.account.name); kv(dl, 'ud.c.sender', d.sender);
          kv(dl, 'ud.c.opened', d.opened ? t('ud.yes') : t('ud.no'));
          detail.appendChild(dl);
          detail.appendChild(el('h3', null, t('ud.message')));
          detail.appendChild(el('pre', 'mail-body', d.message || ''));
          detail.appendChild(el('h3', null, t('ud.attachments')));
          if (!d.items.length) detail.appendChild(el('p', 'muted', t('ud.noItems')));
          else { const ul = el('ul'); for (const i of d.items) ul.appendChild(el('li', null, (i.name || '?') + ' × ' + number(i.count))); detail.appendChild(ul); }
        } else {
          detail.appendChild(el('h2', null, t('ud.payment') + ' #' + d.index));
          for (const [k, v] of [['ud.c.paymentDate', d.paymentDate], ['ud.c.account', d.account && d.account.name], ['ud.c.character', d.character], ['ud.c.name', d.name],
            ['ud.c.gameGold', number(d.gameGold)], ['ud.c.price', d.price + ' ' + (d.currency || '')], ['ud.c.fee', d.fee], ['ud.c.status', d.status], ['ud.c.type', d.type],
            ['ud.c.transaction', d.transaction], ['ud.c.receiver', d.receiver], ['ud.c.payer', d.payer], ['ud.c.payerId', d.payerId], ['ud.c.error', d.error ? t('ud.yes') : t('ud.no')]]) kv(dl, k, v);
          detail.appendChild(dl);
          detail.appendChild(el('h3', null, t('ud.raw')));
          detail.appendChild(el('pre', 'mail-body', d.raw || ''));
        }
        editForm(index, f.fields, message, isError);
        detail.scrollIntoView({ block: 'nearest' });
      } catch (err) { detail.hidden = false; detail.textContent = Api.errorText(err); }
    }

    // Edit / delete (P1-25). Changing a record only changes the record: it does not move gold or items.
    function editForm(index, fields, message, isError) {
      detail.appendChild(el('h3', null, t('ud.edit')));
      detail.appendChild(el('p', 'muted', t('ud.editHint')));
      const form = el('div', 'db-form');
      const inputs = [];
      for (const fd of fields) {
        const cell = el('div', 'db-field' + (fd.type === 'bool' ? ' db-bool' : ''));
        const id = 'ud-f-' + fd.key;
        const lab = el('label', null, t('ud.c.' + fd.key) === 'ud.c.' + fd.key ? t('ud.' + fd.key) : t('ud.c.' + fd.key)); lab.htmlFor = id;
        let node;
        if (fd.type === 'bool') { node = el('input'); node.type = 'checkbox'; node.checked = !!fd.value; }
        else if (fd.key === 'message') { node = el('textarea'); node.rows = 4; node.value = fd.value || ''; }
        else { node = el('input'); if (fd.type !== 'text') { node.type = 'number'; node.min = 0; node.step = fd.type === 'decimal' ? 'any' : 1; } node.value = fd.value ?? ''; }
        node.id = id;
        cell.append(lab, node); form.appendChild(cell);
        inputs.push({ fd, node });
      }
      detail.appendChild(form);
      const bar = el('div', 'toolbar');
      const btnSave = button(t('ud.save'), 'btn btn-primary');
      const btnDelete = button(t('ud.delete'), 'btn btn-danger');
      const confirmBox = el('span', 'db-confirm');
      bar.append(btnSave, btnDelete, confirmBox);
      const result = el('p', 'action-result' + (isError ? ' error' : ''), message || '');
      detail.append(result, bar); // the bar is pinned to the bottom of the pop-up: the result goes above it

      btnSave.addEventListener('click', async () => {
        const values = {};
        for (const { fd, node } of inputs) {
          const v = fd.type === 'bool' ? node.checked : fd.type === 'text' ? node.value : (node.value === '' ? null : Number(node.value));
          if (v !== fd.value && !(fd.type === 'text' && (fd.value ?? '') === v)) values[fd.key] = v;
        }
        if (!Object.keys(values).length) { result.className = 'action-result'; result.textContent = t('ie.nothing'); return; }
        try { await Api.put('api/userdata/' + kind + '/' + index, values); await load(); showDetail(index, t('ud.saved')); }
        catch (err) {
          const fe = err.body && err.body.fields;
          result.className = 'action-result error';
          const label = k => t('ud.c.' + k) === 'ud.c.' + k ? (t('ud.' + k) === 'ud.' + k ? k : t('ud.' + k)) : t('ud.c.' + k);
          result.textContent = Api.errorText(err) + (fe ? ' ' + Object.entries(fe).map(([k, v]) => label(k) + ': ' + I18n.msg(v)).join(I18n.current() === 'zh' ? '；' : '; ') : err.code === 'owner_online' ? ' ' + I18n.msg(err.body.message) : '');
        }
      });
      // Inline confirmation (no browser dialogs).
      btnDelete.addEventListener('click', () => {
        confirmBox.textContent = '';
        const yes = button(t('ud.deleteConfirm' + (kind === 'mail' ? 'Mail' : '')), 'btn btn-danger');
        const no = button(t('ud.cancel'), 'btn');
        no.addEventListener('click', () => { confirmBox.textContent = ''; });
        yes.addEventListener('click', async () => {
          try { await Api.del('api/userdata/' + kind + '/' + index); detail.hidden = true; await load(); summary.textContent = t('ud.deleted', { index }) + ' · ' + summary.textContent; }
          catch (err) { result.className = 'action-result error'; result.textContent = Api.errorText(err); }
        });
        confirmBox.append(yes, ' ', no);
      });
    }

    let timer = null;
    q.addEventListener('input', () => { clearTimeout(timer); timer = setTimeout(() => { page = 1; load(); }, 300); });
    prev.addEventListener('click', () => { page--; load(); });
    next.addEventListener('click', () => { page++; load(); });
    paintTabs();
    load();
  });
})();
