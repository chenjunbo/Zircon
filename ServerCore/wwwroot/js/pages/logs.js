// System and chat logs (replaces SystemLogView / ChatLogView). Polls "entries after seq N".
(function () {
  const { el, button } = Ui;
  const MAX_LINES = 2000;   // lines kept in the page per view

  Ui.page('logs', function (root, ctx) {
    root.appendChild(el('h1', null, I18n.t('nav.logs')));

    const tabs = el('div', 'tabs');
    tabs.setAttribute('role', 'tablist');
    const views = {};
    for (const kind of ['system', 'chat']) {
      const tab = el('button', 'tab', I18n.t('logs.' + kind));
      tab.type = 'button';
      tab.setAttribute('role', 'tab');
      tabs.appendChild(tab);
      views[kind] = { kind, tab, lines: [], after: -1, missed: 0 };
    }
    root.appendChild(tabs);

    const panel = el('section', 'panel');
    const bar = el('div', 'toolbar');
    const filter = el('input', 'filter');
    filter.type = 'search';
    filter.placeholder = I18n.t('logs.filter');
    filter.setAttribute('aria-label', I18n.t('logs.filter'));
    const pause = button(I18n.t('logs.pause'));
    const clear = button(I18n.t('logs.clear'));
    const follow = el('label', 'check');
    const followBox = el('input');
    followBox.type = 'checkbox';
    followBox.checked = true;
    follow.appendChild(followBox);
    follow.appendChild(document.createTextNode(' ' + I18n.t('logs.follow')));
    bar.append(filter, pause, clear, follow);
    panel.appendChild(bar);

    const info = el('p', 'log-info');
    panel.appendChild(info);
    const list = el('ol', 'log');
    list.setAttribute('aria-live', 'off');
    panel.appendChild(list);
    root.appendChild(panel);

    let current = views.system;
    let paused = false;
    let loading = false;

    function matches(line) {
      const q = filter.value.trim().toLowerCase();
      return !q || line.text.toLowerCase().includes(q);
    }

    function row(line) {
      const li = el('li');
      li.appendChild(el('time', null, new Date(line.time).toLocaleString()));
      li.appendChild(el('span', null, line.text));
      return li;
    }

    function paintInfo() {
      const shown = list.childElementCount;
      let text = I18n.t('logs.count', { shown, total: current.lines.length });
      if (current.missed) text += ' ' + I18n.t('logs.missed', { n: current.missed });
      if (paused) text += ' ' + I18n.t('logs.pausedNote');
      info.textContent = text;
    }

    function repaint() {
      list.textContent = '';
      const frag = document.createDocumentFragment();
      for (const line of current.lines) if (matches(line)) frag.appendChild(row(line));
      list.appendChild(frag);
      paintInfo();
      if (followBox.checked) list.scrollTop = list.scrollHeight;
    }

    function append(view, entries) {
      for (const e of entries) view.lines.push(e);
      const overflow = view.lines.length - MAX_LINES;
      if (overflow > 0) view.lines.splice(0, overflow);
      if (view !== current) return;
      if (overflow > 0) { repaint(); return; }
      const frag = document.createDocumentFragment();
      for (const e of entries) if (matches(e)) frag.appendChild(row(e));
      list.appendChild(frag);
      paintInfo();
      if (followBox.checked) list.scrollTop = list.scrollHeight;
    }

    async function poll() {
      if (paused || loading) return;
      loading = true;
      const view = current;
      try {
        // First call (after = -1) returns the newest lines; later calls only what is new.
        const r = await Api.get('api/logs/' + view.kind + '?after=' + view.after + '&limit=500');
        if (view.after >= 0) view.missed += r.missed;
        view.after = r.last;
        if (r.entries.length) append(view, r.entries);
        else if (view === current) paintInfo();
      } catch (err) {
        info.textContent = Api.errorText(err);
      } finally {
        loading = false;
      }
    }

    function select(kind) {
      current = views[kind];
      for (const v of Object.values(views)) {
        v.tab.classList.toggle('active', v === current);
        v.tab.setAttribute('aria-selected', v === current ? 'true' : 'false');
      }
      repaint();
      poll();
    }

    for (const v of Object.values(views)) v.tab.addEventListener('click', () => select(v.kind));
    filter.addEventListener('input', repaint);
    pause.addEventListener('click', () => {
      paused = !paused;
      pause.textContent = I18n.t(paused ? 'logs.resume' : 'logs.pause');
      paintInfo();
      if (!paused) poll();
    });
    // Clears this page's view only; the server keeps its buffer and Logs.txt.
    clear.addEventListener('click', () => { current.lines = []; current.missed = 0; repaint(); });

    select('system');
    ctx.every(poll, 2000);
  });
})();
