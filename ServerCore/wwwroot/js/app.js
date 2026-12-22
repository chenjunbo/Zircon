// App shell: navigation, hash routing, server status. Pages register in PAGES; unbuilt ones show
// which roadmap task delivers them. Text is always set with textContent (never innerHTML) to avoid injection.
(function () {
  const s = Api.session();
  if (!s || new Date(s.expiresAt).getTime() <= Date.now()) {
    Api.clear();
    location.replace('index.html' + (s ? '?reason=expired' : ''));
    return;
  }

  // group -> pages. `task` marks pages that are not built yet.
  const NAV = [
    { group: 'nav.overview', pages: [{ id: 'dashboard', label: 'nav.dashboard' }] },
    { group: 'nav.operations', pages: [
      { id: 'players', label: 'nav.players', task: 'P1-10' },
      { id: 'accounts', label: 'nav.accounts', task: 'P1-8' },
      { id: 'characters', label: 'nav.characters', task: 'P1-9' },
      { id: 'logs', label: 'nav.logs', task: 'P1-7' },
      { id: 'userdata', label: 'nav.userdata', task: 'P1-12' },
    ] },
    { group: 'nav.content', pages: [
      { id: 'items', label: 'nav.items', task: 'P1-15' },
      { id: 'monsters', label: 'nav.monsters', task: 'P1-15' },
      { id: 'maps', label: 'nav.maps', task: 'P1-15' },
      { id: 'npcs', label: 'nav.npcs', task: 'P1-15' },
      { id: 'magics', label: 'nav.magics', task: 'P1-15' },
      { id: 'economy', label: 'nav.economy', task: 'P1-15' },
    ] },
    { group: 'nav.system', pages: [
      { id: 'config', label: 'nav.config', task: 'P1-11' },
      { id: 'diagnostics', label: 'nav.diagnostics', task: 'P1-17' },
    ] },
  ];

  const PAGES = {
    dashboard: { render: renderDashboard },
  };

  const nav = document.getElementById('nav');
  const content = document.getElementById('content');
  let pageTimer = null;
  let lastHealth = null;

  function el(tag, className, text) {
    const node = document.createElement(tag);
    if (className) node.className = className;
    if (text !== undefined) node.textContent = text;
    return node;
  }

  function buildNav() {
    nav.textContent = '';
    for (const section of NAV) {
      nav.appendChild(el('h2', null, I18n.t(section.group)));
      for (const page of section.pages) {
        const a = el('a');
        a.href = '#/' + page.id;
        a.dataset.page = page.id;
        a.appendChild(document.createTextNode(I18n.t(page.label)));
        if (page.task) a.appendChild(el('span', 'todo', I18n.t('nav.todo')));
        nav.appendChild(a);
      }
    }
  }

  function findPage(id) {
    for (const section of NAV) for (const page of section.pages) if (page.id === id) return page;
    return null;
  }

  function route() {
    if (pageTimer) { clearInterval(pageTimer); pageTimer = null; }
    const id = (location.hash.match(/^#\/([\w-]+)/) || [])[1] || 'dashboard';
    const page = findPage(id) || findPage('dashboard');
    nav.querySelectorAll('a').forEach(a => {
      const on = a.dataset.page === page.id;
      a.classList.toggle('active', on);
      if (on) a.setAttribute('aria-current', 'page'); else a.removeAttribute('aria-current');
    });
    content.textContent = '';
    const impl = PAGES[page.id];
    if (impl) impl.render(content);
    else renderTodo(content, page);
    document.title = I18n.t(page.label) + ' · ' + I18n.t('app.title');
  }

  function renderTodo(root, page) {
    root.appendChild(el('h1', null, I18n.t(page.label)));
    const panel = el('section', 'panel');
    panel.appendChild(el('h2', null, I18n.t('todo.title')));
    panel.appendChild(el('p', 'placeholder', I18n.t('todo.body', { task: page.task })));
    root.appendChild(panel);
  }

  function card(label) {
    const c = el('div', 'card');
    c.appendChild(el('div', 'label', I18n.t(label)));
    const v = el('div', 'value', '–');
    c.appendChild(v);
    return { node: c, value: v };
  }

  function bytes(n) {
    if (n == null) return '–';
    const units = ['B', 'KB', 'MB', 'GB', 'TB'];
    let i = 0, v = n;
    while (v >= 1024 && i < units.length - 1) { v /= 1024; i++; }
    return (i === 0 ? v : v.toFixed(1)) + ' ' + units[i];
  }

  function number(n) { return n == null ? '–' : Number(n).toLocaleString(); }

  function duration(fromIso) {
    if (!fromIso) return '–';
    let s = Math.max(0, Math.floor((Date.now() - new Date(fromIso).getTime()) / 1000));
    const d = Math.floor(s / 86400); s -= d * 86400;
    const h = Math.floor(s / 3600); s -= h * 3600;
    const m = Math.floor(s / 60);
    return (d ? d + 'd ' : '') + (d || h ? h + 'h ' : '') + m + 'm';
  }

  function stateText(state) { return I18n.t('state.' + (state || 'offline')); }

  function renderDashboard(root) {
    root.appendChild(el('h1', null, I18n.t('dash.title')));

    // Controls
    const controls = el('section', 'panel');
    controls.appendChild(el('h2', null, I18n.t('dash.controls')));
    const bar = el('div', 'toolbar');
    const btnStart = el('button', 'btn', I18n.t('ctl.start'));
    const btnStop = el('button', 'btn btn-danger', I18n.t('ctl.stop'));
    const btnSave = el('button', 'btn', I18n.t('ctl.save'));
    const btnGc = el('button', 'btn', I18n.t('ctl.gc'));
    for (const b of [btnStart, btnStop, btnSave, btnGc]) { b.type = 'button'; bar.appendChild(b); }
    controls.appendChild(bar);
    const result = el('p', 'action-result');
    controls.appendChild(result);
    root.appendChild(controls);

    // Figures
    const groups = [
      ['dash.group.game', [
        ['state', 'dash.state'], ['players', 'dash.players'], ['connections', 'dash.connections'],
        ['objects', 'dash.objects'], ['loops', 'dash.loops'], ['uptime', 'dash.uptime']]],
      ['dash.group.timing', [
        ['conDelay', 'dash.conDelay'], ['saveDelay', 'dash.saveDelay'], ['lastSave', 'dash.lastSave']]],
      ['dash.group.network', [
        ['down', 'dash.down'], ['up', 'dash.up'], ['downTotal', 'dash.downTotal'], ['upTotal', 'dash.upTotal'], ['emails', 'dash.emails']]],
      ['dash.group.process', [
        ['workingSet', 'dash.workingSet'], ['heap', 'dash.heap'], ['gc', 'dash.gcCounts'], ['threads', 'dash.threads'], ['procUptime', 'dash.procUptime']]],
    ];
    const cards = {};
    for (const [title, items] of groups) {
      root.appendChild(el('h2', 'section-title', I18n.t(title)));
      const grid = el('div', 'cards');
      for (const [key, label] of items) { cards[key] = card(label); grid.appendChild(cards[key].node); }
      root.appendChild(grid);
    }

    const panel = el('section', 'panel');
    panel.appendChild(el('h2', null, I18n.t('dash.session')));
    const kv = el('dl', 'kv');
    const current = Api.session();
    const rows = [
      ['dash.role', current.role === 'Master' ? I18n.t('top.roleMaster') : current.role],
      ['dash.account', current.account || '–'],
      ['dash.expires', new Date(current.expiresAt).toLocaleString()],
    ];
    for (const [k, v] of rows) { kv.appendChild(el('dt', null, I18n.t(k))); kv.appendChild(el('dd', null, v)); }
    panel.appendChild(kv);
    root.appendChild(panel);
    root.appendChild(el('p', 'placeholder', I18n.t('dash.updated')));

    let confirmStop = false;
    let confirmTimer = null;

    function show(text, isError) {
      result.textContent = text;
      result.classList.toggle('error', !!isError);
    }

    function paint(d) {
      const g = d && d.game, p = d && d.process;
      const state = d ? d.state : null;
      cards.state.value.textContent = d && d.busy ? I18n.t('status.busy') : stateText(state);
      cards.players.value.textContent = g ? number(g.players) : '–';
      cards.connections.value.textContent = g ? number(g.connections) + (g.observers ? ' (' + g.observers + ')' : '') : '–';
      cards.objects.value.textContent = g ? number(g.activeObjects) + ' / ' + number(g.objects) : '–';
      cards.loops.value.textContent = g ? number(g.loopsPerSecond) : '–';
      cards.uptime.value.textContent = state === 'running' ? duration(d.environmentStarted) : '–';
      cards.conDelay.value.textContent = g ? number(g.connectionDelayMs) + ' ms' : '–';
      cards.saveDelay.value.textContent = g ? number(g.saveDelayMs) + ' ms' : '–';
      cards.lastSave.value.textContent = g ? (g.saving ? I18n.t('dash.savingNow') : g.lastSave ? new Date(g.lastSave).toLocaleTimeString() : '–') : '–';
      cards.down.value.textContent = g ? bytes(g.downloadBytesPerSecond) + '/s' : '–';
      cards.up.value.textContent = g ? bytes(g.uploadBytesPerSecond) + '/s' : '–';
      cards.downTotal.value.textContent = g ? bytes(g.bytesReceived) : '–';
      cards.upTotal.value.textContent = g ? bytes(g.bytesSent) : '–';
      cards.emails.value.textContent = g ? number(g.emailsSent) : '–';
      cards.workingSet.value.textContent = p ? bytes(p.workingSetBytes) : '–';
      cards.heap.value.textContent = p ? bytes(p.managedHeapBytes) : '–';
      cards.gc.value.textContent = p ? p.gen0 + ' / ' + p.gen1 + ' / ' + p.gen2 : '–';
      cards.threads.value.textContent = p ? number(p.threads) : '–';
      cards.procUptime.value.textContent = p ? duration(p.started) : '–';

      btnStart.disabled = state !== 'stopped';
      btnStop.disabled = state !== 'running';
      btnSave.disabled = state !== 'running' || (g && g.saving);
      btnGc.disabled = !d; // process-level: available whenever the server answers
      if (state !== 'running') resetStop();
    }

    function resetStop() {
      confirmStop = false;
      if (confirmTimer) clearTimeout(confirmTimer);
      btnStop.textContent = I18n.t('ctl.stop');
    }

    async function refresh() {
      let d = null;
      try { d = await Api.get('api/dashboard'); } catch { d = null; }
      paint(d);
      loadHealth();
    }

    async function act(button, path, okText) {
      button.disabled = true;
      try {
        const r = await Api.post(path);
        show(okText(r));
      } catch (err) {
        show(Api.errorText(err), true);
      }
      setTimeout(refresh, 300);
    }

    btnStart.addEventListener('click', () => act(btnStart, 'api/server/start', () => I18n.t('ctl.started')));
    btnSave.addEventListener('click', () => act(btnSave, 'api/server/save', () => I18n.t('ctl.saved')));
    btnGc.addEventListener('click', () => act(btnGc, 'api/server/gc',
      r => I18n.t('ctl.gcDone', { ms: r.elapsedMs, before: bytes(r.managedHeapBeforeBytes), after: bytes(r.managedHeapAfterBytes) })));
    btnStop.addEventListener('click', () => {
      if (!confirmStop) {
        // Two-step confirm in the page (no browser dialogs): stopping disconnects every player.
        confirmStop = true;
        btnStop.textContent = I18n.t('ctl.stopConfirm');
        show(I18n.t('ctl.stopWarning'), true);
        confirmTimer = setTimeout(() => { resetStop(); show(''); }, 5000);
        return;
      }
      resetStop();
      act(btnStop, 'api/server/stop', () => I18n.t('ctl.stopped'));
    });

    refresh();
    pageTimer = setInterval(refresh, 5000);
  }

  function statusText(health) {
    if (!health) return I18n.t('status.offline');
    if (health.status === 'busy') return I18n.t('status.busy');
    return stateText(health.environment);
  }

  async function loadHealth() {
    let health = null;
    try { health = await Api.get('api/health', { anonymous: true }); }
    catch (err) { health = err.status === 503 && err.body ? err.body : null; }
    lastHealth = health;
    paintStatus();
    return health;
  }

  function paintStatus() {
    const dot = document.querySelector('#server-status .status-dot');
    const text = document.querySelector('#server-status .status-text');
    const h = lastHealth;
    dot.className = 'status-dot ' + (!h ? 'bad' : h.status === 'busy' ? 'warn' : h.environment === 'running' ? 'ok' : 'warn');
    text.textContent = statusText(h);
  }

  function paintWho() {
    const current = Api.session();
    document.getElementById('who').textContent = current.account || I18n.t('top.roleMaster');
  }

  document.getElementById('logout').addEventListener('click', () => Api.logout());
  document.getElementById('lang').addEventListener('click', () => I18n.toggle());
  document.addEventListener('languagechange', () => { buildNav(); paintWho(); paintStatus(); route(); });
  window.addEventListener('hashchange', route);

  I18n.apply();
  buildNav();
  paintWho();
  Api.scheduleRefresh();
  // Confirms the stored token is still valid (401 sends us back to login).
  Api.get('api/auth/me').catch(() => {});
  loadHealth();
  setInterval(loadHealth, 15000);
  route();
})();
