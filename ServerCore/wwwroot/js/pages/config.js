// Server settings: every Config property by section; changed values are saved together to Server.ini.
(function () {
  const { el, button } = Ui;
  const t = (k, v) => I18n.t(k, v);
  const label = (prefix, name) => { const k = prefix + name; const v = t(k); return v === k ? name : v; };

  Ui.page('config', function (root) {
    root.appendChild(el('h1', null, t('nav.config')));
    const intro = el('p', 'muted');
    root.appendChild(intro);

    const bar = el('div', 'toolbar sticky');
    const save = button(t('cfg.save'), 'btn btn-primary');
    const reset = button(t('cfg.reset'));
    const dirtyInfo = el('span', 'muted');
    save.disabled = reset.disabled = true;
    bar.append(save, reset, dirtyInfo);
    const result = el('p', 'action-result');
    root.append(bar, result);

    const layout = el('div', 'config-layout');
    const tabs = el('nav', 'config-tabs');
    tabs.setAttribute('aria-label', t('nav.config'));
    const body = el('section', 'panel config-body');
    layout.append(tabs, body);
    root.appendChild(layout);

    let data = null, active = null;
    const dirty = new Map();      // name -> new value
    const fieldErrors = {};

    function updateBar() {
      save.disabled = reset.disabled = dirty.size === 0;
      dirtyInfo.textContent = dirty.size ? t('cfg.dirty', { n: dirty.size }) : '';
      for (const b of tabs.children) {
        const sec = data.sections.find(s => s.name === b.dataset.section);
        if (sec) b.classList.toggle('changed', sec.fields.some(f => dirty.has(f.name)));
      }
    }

    function input(f) {
      let inp;
      if (f.type === 'bool') {
        inp = el('input'); inp.type = 'checkbox';
        inp.checked = dirty.has(f.name) ? dirty.get(f.name) : !!f.value;
        inp.addEventListener('change', () => setDirty(f, inp.checked));
      } else {
        inp = el('input', 'filter');
        if (f.type === 'int' || f.type === 'ushort') { inp.type = 'number'; inp.step = '1'; if (f.min !== null && f.min !== undefined) inp.min = String(f.min); }
        if (f.secret) {
          inp.type = 'password'; inp.autocomplete = 'new-password';
          inp.placeholder = f.set ? t('cfg.secretSet') : t('cfg.secretUnset');
        } else if (f.type === 'timespan') inp.placeholder = 'd.hh:mm:ss';
        else if (f.type === 'datetime') inp.placeholder = 'yyyy-MM-ddTHH:mm:ss (UTC)';
        inp.value = dirty.has(f.name) ? String(dirty.get(f.name)) : (f.secret || f.value === null ? '' : String(f.value));
        inp.addEventListener('input', () => {
          let v = inp.value;
          if (f.secret && v === '') { dirty.delete(f.name); updateBar(); return; }
          if (f.type === 'int' || f.type === 'ushort') v = v === '' ? null : Number(v);
          setDirty(f, v);
        });
      }
      inp.disabled = f.readOnly;
      inp.id = 'cfg-' + f.name;
      return inp;
    }

    function setDirty(f, v) {
      if (!f.secret && v === f.value) dirty.delete(f.name); else dirty.set(f.name, v);
      delete fieldErrors[f.name];
      updateBar();
    }

    const ENC = '__encryption';

    async function renderEncryption() {
      body.textContent = '';
      body.appendChild(el('h2', null, t('enc.title')));
      body.appendChild(el('p', 'muted', t('enc.intro')));
      const info = el('dl', 'kv');
      const res = el('p', 'action-result');
      body.append(info, res);
      let st;
      try { st = await Api.get('api/encryption'); } catch (err) { res.classList.add('error'); res.textContent = Api.errorText(err); return; }
      if (active !== ENC) return;
      const fileText = v => t('enc.file.' + v);
      const usersKey = !st.enabled ? '–' : st.usersKeySeparate ? st.usersFingerprint : t('enc.usersShared');
      for (const [k, v] of [['enc.state', st.enabled ? t('enc.on') : t('enc.off')], ['enc.fingerprint', st.fingerprint || '–'],
        ['enc.usersFingerprint', usersKey],
        ['enc.systemFile', fileText(st.system)], ['enc.usersFile', fileText(st.users)]]) info.append(el('dt', null, t(k)), el('dd', null, v));
      if (st.enabled && !st.usersKeySeparate) body.appendChild(el('p', 'action-result error', t('enc.splitHint')));

      const actions = el('div', 'toolbar');
      const run = async (payload, okKey) => {
        for (const b of actions.querySelectorAll('button')) b.disabled = true;
        res.classList.remove('error'); res.textContent = t('enc.working');
        try {
          const r = await Api.post('api/encryption', payload);
          await renderEncryption();
          body.querySelector('.action-result').textContent = t(okKey) + ' ' + t('enc.backup', { path: r.backup });
        } catch (err) {
          res.classList.add('error'); res.textContent = Api.errorText(err);
          for (const b of actions.querySelectorAll('button')) b.disabled = false;
        }
      };
      if (!st.worldStopped) body.appendChild(el('p', 'action-result error', t('enc.stopFirst')));
      if (!st.enabled) {
        const on = button(t('enc.enable'), 'btn btn-primary');
        on.addEventListener('click', () => run({ enabled: true }, 'enc.enabledOk'));
        actions.appendChild(on);
      } else {
        const rekey = button(t('enc.rekey'));
        rekey.addEventListener('click', () => run({ enabled: true, newKey: true }, 'enc.rekeyOk'));
        const off = button(t('enc.disable'), 'btn btn-danger');
        off.addEventListener('click', () => run({ enabled: false }, 'enc.disabledOk'));
        actions.append(rekey, off);
      }
      for (const b of actions.querySelectorAll('button')) b.disabled = !st.worldStopped;
      body.insertBefore(actions, res);
      body.appendChild(el('p', 'muted small', t('enc.note')));
    }

    function renderSection() {
      if (active === ENC) { renderEncryption(); return; }
      body.textContent = '';
      const sec = data.sections.find(s => s.name === active);
      body.appendChild(el('h2', null, label('cfgs.', sec.name)));
      const grid = el('div', 'config-grid');
      for (const f of sec.fields) {
        const row = el('div', 'config-row');
        row.classList.toggle('changed', dirty.has(f.name));
        const lab = el('label', 'config-label');
        lab.htmlFor = 'cfg-' + f.name;
        const shown = label('cfg.', f.name);
        lab.append(el('span', null, shown));
        if (shown !== f.name) lab.append(el('span', 'mono small muted', f.name)); // the Server.ini key, unless it is the name already (English)
        const cell = el('div', 'config-input');
        cell.appendChild(input(f));
        const badges = el('span', 'badges');
        if (f.restart === 'world') badges.appendChild(el('span', 'badge warn', t('cfg.restartWorld')));
        if (f.restart === 'process') badges.appendChild(el('span', 'badge bad', t('cfg.restartProcess')));
        if (f.readOnly) badges.appendChild(el('span', 'badge', t('cfg.readOnly')));
        if (f.secret) badges.appendChild(el('span', 'badge accent', t('cfg.secret')));
        cell.appendChild(badges);
        if (fieldErrors[f.name]) cell.appendChild(el('span', 'field-error', I18n.msg(fieldErrors[f.name])));
        row.append(lab, cell);
        row.addEventListener('input', () => row.classList.add('changed'));
        grid.appendChild(row);
      }
      body.appendChild(grid);
    }

    function renderTabs() {
      tabs.textContent = '';
      for (const s of data.sections) {
        const b = button(label('cfgs.', s.name), 'config-tab');
        b.dataset.section = s.name;
        b.setAttribute('aria-current', s.name === active ? 'true' : 'false');
        b.addEventListener('click', () => { active = s.name; renderTabs(); renderSection(); });
        tabs.appendChild(b);
      }
      const eb = button(t('enc.title'), 'config-tab');
      eb.dataset.section = ENC;
      eb.setAttribute('aria-current', active === ENC ? 'true' : 'false');
      eb.addEventListener('click', () => { active = ENC; renderTabs(); renderSection(); });
      tabs.appendChild(eb);
      updateBar();
    }

    async function load() {
      try {
        data = await Api.get('api/config');
        intro.textContent = t('cfg.intro', { file: data.file });
        if (!active || (active !== ENC && !data.sections.some(s => s.name === active))) active = data.sections[0].name;
        renderTabs(); renderSection();
      } catch (err) { intro.textContent = Api.errorText(err); }
    }

    save.addEventListener('click', async () => {
      const values = {};
      for (const [k, v] of dirty) values[k] = v;
      save.disabled = true;
      try {
        const r = await Api.put('api/config', { values });
        dirty.clear();
        for (const k of Object.keys(fieldErrors)) delete fieldErrors[k];
        result.classList.remove('error');
        result.textContent = t('cfg.saved', { n: r.changed.length }) + (r.restart ? ' ' + t('cfg.need.' + r.restart) : '');
        await load();
      } catch (err) {
        result.classList.add('error');
        result.textContent = Api.errorText(err);
        if (err.body && err.body.fields) Object.assign(fieldErrors, err.body.fields);
        renderSection(); updateBar();
      }
    });
    reset.addEventListener('click', () => {
      dirty.clear();
      for (const k of Object.keys(fieldErrors)) delete fieldErrors[k];
      result.textContent = '';
      renderSection(); updateBar();
    });

    load();
  });
})();
