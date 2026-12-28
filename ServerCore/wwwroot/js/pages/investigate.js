// Looking into things: accounts sharing a computer or address (P9-6), where an item is (P9-7), bosses (P9-9). Read only.
(function () {
  const { el, button, dateTime, number } = Ui;
  const t = (k, v) => I18n.t(k, v);
  const name = (kind, s) => (window.Names ? Names[kind](s) : s);

  function table(keys) {
    const wrap = el('div', 'table-wrap'), tb = el('table', 'grid'), head = el('thead'), hr = el('tr'), body = el('tbody');
    for (const k of keys) hr.appendChild(el('th', null, t(k)));
    head.appendChild(hr); tb.append(head, body); wrap.appendChild(tb);
    const row = (...cells) => { const tr = el('tr'); for (const c of cells) { if (c instanceof Node) { const td = el('td'); td.appendChild(c); tr.appendChild(td); } else tr.appendChild(el('td', null, c == null || c === '' ? '–' : String(c))); } body.appendChild(tr); return tr; };
    const none = text => { const tr = el('tr'), td = el('td', 'empty', text); td.colSpan = keys.length; tr.appendChild(td); body.appendChild(tr); };
    return { wrap, body, row, none };
  }
  const link = (text, href) => { const a = el('a', null, text); a.href = href; return a; };

  function accounts(root) {
    root.appendChild(el('p', 'muted', t('inv.accHint')));
    const form = el('form', 'toolbar'), by = el('select', 'select'), q = el('input', 'filter grow'), min = el('input', 'filter short');
    by.setAttribute('aria-label', t('inv.by'));
    for (const k of ['device', 'ip']) { const o = el('option', null, t('inv.by.' + k)); o.value = k; by.appendChild(o); }
    q.type = 'search'; q.placeholder = t('inv.accSearch'); q.setAttribute('aria-label', t('inv.accSearch'));
    min.type = 'number'; min.min = '1'; min.value = '2'; min.setAttribute('aria-label', t('inv.min'));
    const go = el('button', 'btn btn-primary', t('inv.find')); go.type = 'submit';
    form.append(by, el('span', 'muted', t('inv.min')), min, q, go);
    const info = el('p', 'log-info'), out = el('div');
    root.append(form, info, out);
    async function load() {
      let r;
      try { r = await Api.get('api/investigate/accounts?by=' + by.value + '&min=' + (Number(min.value) || 2) + '&q=' + encodeURIComponent(q.value.trim())); }
      catch (err) { info.textContent = Api.errorText(err); return; }
      out.textContent = '';
      info.textContent = t('inv.accFound', { n: r.total, shown: r.groups.length });
      for (const g of r.groups) {
        const d = el('details', 'panel');
        d.appendChild(el('summary', null, t('inv.accGroup', { key: g.key, n: g.count, online: g.online })));
        d.addEventListener('toggle', () => {
          if (!d.open || d.childElementCount > 1) return;
          const tb = table(['acc.email', 'inv.characters', 'inv.state', 'inv.lastIP', 'inv.created', 'inv.lastLogin']);
          for (const a of g.accounts) tb.row(link(a.email, '#/accounts/' + a.index), a.characters.map(c => c.name + ' (' + c.level + ')').join('、'),
            [a.online ? t('inv.online') : '', a.banned ? t('inv.banned') : ''].filter(Boolean).join(' '), a.lastIP, a.created && dateTime(a.created), a.lastLogin && dateTime(a.lastLogin));
          d.appendChild(tb.wrap);
        });
        out.appendChild(d);
      }
    }
    form.addEventListener('submit', e => { e.preventDefault(); load(); });
    by.addEventListener('change', load);
    load();
  }

  function items(root) {
    root.appendChild(el('p', 'muted', t('inv.itemHint')));
    const form = el('form', 'toolbar'), item = Ui.lookupInput('api/lookup/items', t('inv.itemName'), r => r.name, r => name('item', r.name));
    const twins = el('label', 'check'), box = el('input'); box.type = 'checkbox'; twins.append(box, document.createTextNode(' ' + t('inv.twinsOnly')));
    const go = el('button', 'btn btn-primary', t('inv.find')); go.type = 'submit';
    const [prev, next] = Ui.pageButtons();
    prev.hidden = next.hidden = true;
    form.append(item.input, item.list, twins, go, prev, next);
    const info = el('p', 'log-info'), out = el('div');
    root.append(form, info, out);
    let page = 1, asked = null;
    async function load() {
      let r;
      try { r = await Api.get('api/investigate/items?' + asked + '&page=' + page); }
      catch (err) { info.textContent = Api.errorText(err); return; }
      out.textContent = '';
      const pages = Math.max(1, Math.ceil(r.total / r.pageSize));
      info.textContent = t('inv.itemFound', { n: number(r.total), count: number(r.count), page: r.page, pages });
      prev.hidden = next.hidden = pages < 2; prev.disabled = page <= 1; next.disabled = page >= pages;
      const tb = table(['inv.no', 'inv.item', 'inv.count', 'inv.added', 'inv.place', 'inv.owner', 'inv.twins']);
      for (const i of r.items) {
        const h = i.holder, who = h.characterIndex ? link(h.character, '#/characters/' + h.characterIndex) : h.accountIndex ? link(h.account, '#/accounts/' + h.accountIndex) : h.other;
        const tr = tb.row(i.index, name('item', i.name) + (i.level > 1 ? ' Lv.' + i.level : ''), number(i.count), i.added.map(s => (window.DbNames ? DbNames.value('Stat', s.stat) : s.stat) + ' ' + (s.amount > 0 ? '+' : '') + s.amount).join('、'),
          t('inv.at.' + h.place) + (h.gem ? ' ' + t('inv.asGem') : ''), who, i.twins ? t('inv.same', { n: i.twins }) : '');
        if (i.twins) tr.classList.add('selected');
      }
      if (!r.items.length) tb.none(t('inv.nothing'));
      out.appendChild(tb.wrap);
    }
    form.addEventListener('submit', e => { e.preventDefault(); page = 1; asked = 'q=' + encodeURIComponent(item.input.value.trim()) + '&twins=' + box.checked; load(); });
    prev.addEventListener('click', () => { page--; load(); }); next.addEventListener('click', () => { page++; load(); });
  }

  function bosses(root, ctx, alive) {
    root.appendChild(el('p', 'muted', t('inv.bossHint')));
    const bar = el('div', 'toolbar'), filter = el('input', 'filter'), all = el('label', 'check'), box = el('input');
    filter.type = 'search'; filter.placeholder = t('inv.bossFilter'); filter.setAttribute('aria-label', t('inv.bossFilter'));
    box.type = 'checkbox'; all.append(box, document.createTextNode(' ' + t('inv.bossAll'))); bar.append(filter, all);
    const info = el('p', 'log-info'), out = el('div');
    root.append(bar, info, out);
    let last = null;
    function draw() {
      if (!last) return;
      const f = filter.value.trim().toLowerCase(), hit = b => !f || [b.monster, name('monster', b.monster), b.map, name('map', b.map)].some(x => (x || '').toLowerCase().includes(f));
      info.textContent = t('inv.bossCount', { alive: last.bosses.filter(b => b.state === 'alive').length, waiting: last.bosses.filter(b => b.state === 'waiting').length, sleeping: last.notLoaded });
      out.textContent = '';
      const tb = table(['inv.boss', 'inv.level', 'inv.map', 'inv.state', 'inv.next', 'inv.where']);
      const every = d => (d >= 1000000 ? t('inv.daily') : t('inv.every', { n: d }));
      for (const b of last.bosses.filter(hit)) {
        const wait = b.next ? Math.max(0, Math.round((new Date(b.next) - new Date(last.now)) / 60000)) : 0;
        tb.row(name('monster', b.monster), b.level, name('map', b.map) + (b.instance ? ' #' + b.instance : ''), t('inv.boss.' + b.state) + (b.target > 1 ? ' ' + b.alive + '/' + b.target : ''),
          b.next ? dateTime(b.next) + ' (' + t('inv.minutes', { n: wait }) + ')' : b.state === 'event' ? '' : every(b.delay), b.at.map(p => p.x + ',' + p.y + ' (' + (p.maxHp ? Math.round(p.hp * 100 / p.maxHp) : 0) + '%)').join('  '));
      }
      for (const b of last.asleep.filter(hit)) tb.row(name('monster', b.monster), b.level, name('map', b.map), t('inv.boss.asleep'), b.eventSpawn ? t('inv.boss.event') : every(b.delay), '');
      if (!tb.body.childElementCount) tb.none(t('inv.nothing'));
      out.appendChild(tb.wrap);
    }
    async function load() {
      if (!alive()) return;
      try { last = await Api.get('api/investigate/bosses?all=' + box.checked); draw(); } catch (err) { info.textContent = Api.errorText(err); }
    }
    filter.addEventListener('input', draw); box.addEventListener('change', load);
    load(); ctx.every(load, 15000);
  }

  Ui.page('investigate', function (root, ctx) {
    root.appendChild(el('h1', null, t('nav.investigate')));
    const tabs = el('div', 'tabs'), panel = el('section', 'panel');
    tabs.setAttribute('role', 'tablist');
    root.append(tabs, panel);
    const views = { accounts, items, bosses }, made = {};
    function select(id) {
      for (const k of Object.keys(views)) {
        const on = k === id;
        made[k].tab.classList.toggle('active', on); made[k].tab.setAttribute('aria-selected', String(on)); made[k].box.hidden = !on;
      }
      if (!made[id].drawn) { made[id].drawn = true; views[id](made[id].box, ctx, () => !made[id].box.hidden); }
    }
    for (const k of Object.keys(views)) {
      const tab = el('button', 'tab', t('inv.tab.' + k)); tab.type = 'button'; tab.setAttribute('role', 'tab');
      const box = el('div'); box.hidden = true;
      tabs.appendChild(tab); panel.appendChild(box);
      made[k] = { tab, box, drawn: false };
      tab.addEventListener('click', () => select(k));
    }
    (window.Names ? Names.load().catch(() => {}) : Promise.resolve()).then(() => select('accounts'));
  });
})();
