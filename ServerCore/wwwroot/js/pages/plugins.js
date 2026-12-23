// Editor plugins (P3-5): the loaded Plugin.*.dll files and their actions. Table actions are also offered on rows in the
// content editor (db.js, PluginActions). Changes go into the editor like any other edit and reach System.db when saved.
(function () {
  const { el, button } = Ui;
  const t = (k, v) => I18n.t(k, v);

  let cache = null;
  async function load(force) {
    if (!cache || force) cache = await Api.get('api/plugins');
    return cache;
  }

  // A form for an action: one input per parameter and a Run button. onDone(result) after a successful run.
  function actionForm(plugin, action, target, say, onDone) {
    const box = el('div', 'plugin-action');
    const head = el('div', null);
    head.append(el('strong', null, action.caption), action.changesData ? el('span', 'muted', ' · ' + t('plugins.changesData')) : '');
    box.appendChild(head);
    if (action.description) box.appendChild(el('p', 'muted', action.description));
    const inputs = {};
    const form = el('div', 'toolbar');
    for (const p of action.parameters) {
      const lab = el('label', null);
      let node;
      if (p.kind === 'boolean') { node = el('input'); node.type = 'checkbox'; node.checked = p.default === 'true'; }
      else { node = el('input'); node.type = p.kind === 'integer' ? 'number' : 'text'; node.value = p.default; }
      node.setAttribute('aria-label', p.caption);
      lab.append(p.caption + (p.required ? ' *' : '') + ' ', node);
      inputs[p.name] = node;
      form.appendChild(lab);
    }
    const run = button(t('plugins.run'), 'btn btn-primary');
    form.appendChild(run);
    box.appendChild(form);
    run.addEventListener('click', async () => {
      const values = {};
      for (const [name, node] of Object.entries(inputs)) values[name] = node.type === 'checkbox' ? String(node.checked) : node.value;
      run.disabled = true;
      try {
        const r = await Api.post('api/plugins/' + encodeURIComponent(plugin.name) + '/' + encodeURIComponent(action.key),
          Object.assign({ values }, target || {}));
        say(r.message || t('plugins.done'), 'info');
        if (onDone) onDone(r);
      } catch (err) {
        say(err.body && err.body.message ? err.body.message : Api.errorText(err), 'error');
      } finally { run.disabled = false; }
    });
    return box;
  }

  // Used by the content editor: the plugin actions for one table row.
  window.PluginActions = {
    async forRow(table, index, say, onDone) {
      let data;
      try { data = await load(false); } catch { return null; }
      const list = [];
      for (const p of data.plugins) for (const a of p.actions) if (a.table === table) list.push([p, a]);
      if (!list.length) return null;
      const section = el('section', 'panel');
      section.appendChild(el('h3', null, t('plugins.rowActions')));
      for (const [p, a] of list) section.appendChild(actionForm(p, a, { table, index }, say, onDone));
      return section;
    },
  };

  Ui.page('plugins', function (root) {
    root.appendChild(el('h1', null, t('nav.plugins')));
    root.appendChild(el('p', 'muted', t('plugins.intro')));
    const message = el('div', 'notice'); message.hidden = true;
    root.appendChild(message);
    function say(text, kind) {
      message.hidden = !text;
      message.className = 'notice ' + (kind === 'error' ? 'notice-error' : 'notice-info');
      message.textContent = text || '';
    }
    const list = el('div');
    root.appendChild(list);

    (async () => {
      let data;
      try { data = await load(true); } catch (err) { say(Api.errorText(err), 'error'); return; }
      if (!data.plugins.length) list.appendChild(el('p', null, t('plugins.none')));
      for (const p of data.plugins) {
        const section = el('section', 'panel');
        section.appendChild(el('h2', null, p.name));
        section.appendChild(el('p', 'muted', (p.description ? p.description + ' · ' : '') + p.file));
        const global = p.actions.filter(a => !a.table), rows = p.actions.filter(a => a.table);
        for (const a of global) section.appendChild(actionForm(p, a, null, say));
        if (rows.length) {
          const note = el('p', 'muted', t('plugins.tableActions', { list: rows.map(a => a.caption + ' (' + a.table + ')').join('、') }));
          section.appendChild(note);
        }
        list.appendChild(section);
      }
      for (const e of data.errors) {
        const n = el('div', 'notice notice-error', t('plugins.loadError', { file: e.file, error: e.error }));
        list.appendChild(n);
      }
    })();
  });
})();
