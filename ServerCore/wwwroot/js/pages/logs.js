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

    // ---- the log files (P9-8) ----
    {
      const box = el('section', 'panel');
      box.append(el('h2', null, I18n.t('logs.files')), el('p', 'muted', I18n.t('logs.filesHint')));
      const form = el('form', 'toolbar');
      const file = el('select', 'select'); file.setAttribute('aria-label', I18n.t('logs.files'));
      const words = el('input', 'filter grow'); words.type = 'search'; words.placeholder = I18n.t('logs.fileSearch'); words.setAttribute('aria-label', I18n.t('logs.fileSearch'));
      const find = el('button', 'btn btn-primary', I18n.t('logs.fileShow')); find.type = 'submit';
      const older = button(I18n.t('logs.fileOlder')); older.hidden = true;
      const note = el('p', 'log-info'), lines = el('ol', 'log');
      form.append(file, words, find, older); box.append(form, note, lines); root.appendChild(box);
      let first = null, asked = null;
      async function show(more) {
        if (!file.value) return;
        if (!more) { asked = { file: file.value, q: words.value.trim() }; first = null; }
        find.disabled = older.disabled = true;
        try {
          const r = await Api.get('api/logs/files/' + encodeURIComponent(asked.file) + '?q=' + encodeURIComponent(asked.q) + (more && first ? '&before=' + first : ''));
          if (!more) lines.textContent = '';
          const frag = document.createDocumentFragment();
          for (const l of r.lines) { const li = el('li'); li.appendChild(el('span', null, l.text)); frag.appendChild(li); }
          const height = lines.scrollHeight;
          lines.insertBefore(frag, lines.firstChild);
          lines.scrollTop = more ? lines.scrollHeight - height : lines.scrollHeight;
          if (r.lines.length) first = r.lines[0].line;
          older.hidden = !r.more;
          note.textContent = I18n.t('logs.fileCount', { n: lines.childElementCount });
        } catch (err) { note.textContent = Api.errorText(err); }
        find.disabled = older.disabled = false;
      }
      form.addEventListener('submit', e => { e.preventDefault(); show(false); });
      older.addEventListener('click', () => show(true));
      Api.get('api/logs/files').then(r => {
        for (const f of r.files) { const o = el('option', null, f.name + ' (' + Ui.bytes(f.bytes) + ')'); o.value = f.name; file.appendChild(o); }
        if (r.files.some(f => f.name === 'Logs.txt')) file.value = 'Logs.txt';
      }, err => { note.textContent = Api.errorText(err); });
    }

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
