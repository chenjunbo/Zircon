// GM commands (P5-13 item 7): run a game command as an online character, with the web admin's GM level.
(function () {
  const { el, button } = Ui;
  const t = (k, v) => I18n.t(k, v);
  // The level's name in the page's language (the server's levelName is Chinese only).
  const levelName = l => t('acc.gm.' + ({ None: 0, Supervisor: 1, Operator: 2, Admin: 3, SuperAdmin: 4 }[l] ?? 0));

  Ui.page('gm', function (root) {
    root.appendChild(el('h1', null, t('nav.gm')));
    root.appendChild(el('p', 'muted', t('gm.intro')));

    const runPanel = el('section', 'panel');
    const level = el('p', 'log-info');
    const bar = el('div', 'toolbar');
    const who = el('select', 'filter'); who.setAttribute('aria-label', t('gm.as'));
    const refresh = button(t('gm.refresh'), 'btn');
    const cmd = el('input', 'filter grow'); cmd.maxLength = 500; cmd.placeholder = t('gm.placeholder'); cmd.setAttribute('aria-label', t('gm.command'));
    cmd.setAttribute('list', 'gm-commands'); cmd.autocomplete = 'off';
    const datalist = el('datalist'); datalist.id = 'gm-commands';
    const run = button(t('gm.run'), 'btn btn-primary');
    bar.append(el('span', 'muted', t('gm.as')), who, refresh, cmd, datalist, run);
    const result = el('p', 'action-result');
    const out = el('ul', 'log'); out.style.height = '30vh';
    runPanel.append(level, bar, result, out);
    root.appendChild(runPanel);

    const listPanel = el('section', 'panel');
    listPanel.appendChild(el('h2', null, t('gm.list')));
    const filter = el('input', 'filter'); filter.placeholder = t('gm.filter'); filter.setAttribute('aria-label', t('gm.filter'));
    const wrap = el('div', 'table-wrap');
    const table = el('table', 'grid');
    const hr = el('tr');
    for (const h of ['gm.name', 'gm.aliases', 'gm.kind', 'gm.level', 'gm.params']) hr.appendChild(el('th', null, t(h)));
    const thead = el('thead'); thead.appendChild(hr);
    const tbody = el('tbody');
    table.append(thead, tbody); wrap.appendChild(table);
    listPanel.append(filter, wrap);
    root.appendChild(listPanel);

    let commands = [];
    const history = []; let back = 0;

    function line(text, cls) {
      const li = el('li', cls);
      li.append(el('time', null, new Date().toLocaleTimeString()), el('span', null, text));
      out.appendChild(li); out.scrollTop = out.scrollHeight;
    }

    function drawList() {
      const q = filter.value.trim().toLowerCase();
      tbody.textContent = '';
      for (const c of commands) {
        const names = [c.name].concat(c.aliases);
        if (q && !names.some(n => n.toLowerCase().includes(q))) continue;
        const tr = el('tr');
        if (!c.allowed) tr.classList.add('muted');
        const name = el('td'); const a = button('@' + c.name, 'btn btn-small');
        a.addEventListener('click', () => { cmd.value = '@' + c.name + ' '; cmd.focus(); });
        name.appendChild(a);
        tr.append(name, el('td', null, c.aliases.map(x => '@' + x).join('  ')), el('td', null, t('gm.kind.' + c.kind)),
          el('td', null, c.kind === 'admin' ? levelName(c.level) + (c.allowed ? '' : ' ' + t('gm.notAllowed')) + (c.alone ? ' ' + t('gm.alone') : '') : t('gm.anyone')),
          el('td', null, c.parameters ? String(c.parameters - 1) : '0'));
        tbody.appendChild(tr);
      }
    }

    async function load() {
      try {
        const r = await Api.get('api/gm/commands');
        commands = r.commands;
        level.textContent = t('gm.yourLevel', { level: levelName(r.level), n: r.online.length });
        const keep = who.value;
        who.textContent = '';
        { const o = el('option', null, t('gm.noCharacter')); o.value = ''; who.appendChild(o); } // P9-5
        for (const p of r.online) {
          const o = el('option', null, `${p.name} (Lv ${p.level}${p.map ? ', ' + Names.map(p.map) : ''})`); o.value = String(p.index); who.appendChild(o);
        }
        who.value = r.online.length ? String(r.online[0].index) : '';
        if (keep && [...who.options].some(o => o.value === keep)) who.value = keep;
        datalist.textContent = '';
        for (const c of commands) for (const n of [c.name].concat(c.aliases)) { const o = el('option'); o.value = '@' + n + ' '; datalist.appendChild(o); }
        drawList();
      } catch (err) { result.classList.add('error'); result.textContent = Api.errorText(err); }
    }

    async function exec() {
      const text = cmd.value.trim();
      if (!text) return;
      result.classList.remove('error'); result.textContent = '';
      history.push(text); back = 0;
      const name = who.selectedOptions[0] ? who.selectedOptions[0].textContent : '';
      line(`${name} > ${text.startsWith('@') ? text : '@' + text}`, 'gm-in');
      run.disabled = true;
      try {
        const r = await Api.post('api/gm/run', { character: who.value, command: text });
        if (!r.messages.length) line(t('gm.noReply'), 'muted');
        for (const m of r.messages) line(m);
        cmd.value = '';
      } catch (err) { line(Api.errorText(err), 'error'); }
      finally { run.disabled = false; cmd.focus(); }
    }

    run.addEventListener('click', exec);
    cmd.addEventListener('keydown', e => {
      if (e.key === 'Enter') { e.preventDefault(); exec(); }
      else if (e.key === 'ArrowUp' && history.length) { e.preventDefault(); back = Math.min(back + 1, history.length); cmd.value = history[history.length - back]; }
      else if (e.key === 'ArrowDown' && back > 0) { e.preventDefault(); back--; cmd.value = back ? history[history.length - back] : ''; }
    });
    refresh.addEventListener('click', load);
    filter.addEventListener('input', drawList);
    load();
  });
})();
