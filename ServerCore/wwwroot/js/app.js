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

  function renderDashboard(root) {
    root.appendChild(el('h1', null, I18n.t('dash.title')));

    const cards = el('div', 'cards');
    const env = card('dash.environment');
    const players = card('dash.players');
    const version = card('dash.version');
    cards.append(env.node, players.node, version.node);
    root.appendChild(cards);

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

    async function refresh() {
      const health = await loadHealth();
      env.value.textContent = statusText(health);
      players.value.textContent = health && health.players != null ? String(health.players) : '–';
      version.value.textContent = health && health.version ? health.version : '–';
    }
    refresh();
    pageTimer = setInterval(refresh, 5000);
  }

  function statusText(health) {
    if (!health) return I18n.t('status.offline');
    if (health.status === 'busy') return I18n.t('status.busy');
    return I18n.t(health.environment === 'running' ? 'status.running' : 'status.stopped');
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
