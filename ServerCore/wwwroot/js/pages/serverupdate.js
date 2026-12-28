// Server update: check the configured address for a newer version, download it, update and restart.
(function () {
  const { el, button } = Ui;
  const t = (k, v) => I18n.t(k, v);

  Ui.page('serverupdate', function (root, ctx) {
    root.appendChild(el('h1', null, t('nav.serverupdate')));
    root.appendChild(el('p', 'muted', t('su.intro')));

    const panel = el('section', 'panel');
    panel.appendChild(el('h2', null, t('su.status')));
    const facts = el('dl', 'kv');
    const bar = el('div', 'toolbar');
    const btnCheck = button(t('su.check'), 'btn');
    const btnDownload = button(t('su.download'), 'btn');
    const delay = el('select');
    [[0, 'su.now'], [60, 'su.in1'], [300, 'su.in5'], [600, 'su.in10']].forEach(([s, k]) => {
      const o = el('option', null, t(k)); o.value = s; delay.appendChild(o);
    });
    delay.value = '60';
    const btnApply = button(t('su.apply'), 'btn btn-primary');
    bar.append(btnCheck, btnDownload, el('span', 'muted', t('su.warn')), delay, btnApply);
    const message = el('p', 'action-result');
    const notes = el('pre', 'mail-body');
    notes.hidden = true;
    panel.append(facts, bar, message, notes);
    root.appendChild(panel);

    const serve = el('section', 'panel');
    serve.appendChild(el('h2', null, t('su.serveTitle')));
    const serveFacts = el('dl', 'kv');
    serve.append(serveFacts, el('p', 'muted', t('su.publishHelp')));
    root.appendChild(serve);

    function fact(dl, label, value) { dl.append(el('dt', null, t(label)), el('dd', null, value)); }

    function paint(s) {
      facts.textContent = '';
      fact(facts, 'su.current', s.current);
      fact(facts, 'su.url', s.url || t('su.noUrl'));
      if (s.latest) fact(facts, 'su.latest', s.latest.version + ' · ' + Ui.bytes(s.latest.size) + ' · ' + Ui.dateTime(s.latest.published)
        + (s.newerAvailable ? ' — ' + t('su.newer') : ''));
      if (s.checkedAt) fact(facts, 'su.checkedAt', Ui.dateTime(s.checkedAt));
      fact(facts, 'su.downloaded', s.downloaded ? t('su.yes') : t('su.no'));
      message.textContent = s.restarting ? t('su.restarting') : (s.message || '');
      notes.hidden = !(s.latest && s.latest.notes);
      notes.textContent = s.latest && s.latest.notes ? s.latest.notes : '';
      btnCheck.disabled = s.busy || s.restarting || !s.url;
      btnDownload.disabled = s.busy || s.restarting || !s.latest;
      const blocked = s.inContainer && !s.containerCanRestart;
      btnApply.disabled = s.busy || s.restarting || !s.downloaded || blocked;
      if (blocked) message.textContent = t('su.container');
      else if (s.inContainer && !s.message && !s.restarting) message.textContent = t('su.containerOk');

      serveFacts.textContent = '';
      fact(serveFacts, 'su.serve', s.serve ? t('su.serveOn', { url: location.origin + '/server-update/' }) : t('su.serveOff'));
      fact(serveFacts, 'su.serveFolder', s.serveFolder);
      fact(serveFacts, 'su.served', s.served ? s.served.version + ' · ' + Ui.bytes(s.served.size) + ' · ' + Ui.dateTime(s.served.published) : t('su.nothing'));
      fact(serveFacts, 'su.key', s.keySet ? t('su.keyOn') : t('su.keyOff'));
    }

    async function load() { paint(await Api.get('api/server-update')); }
    async function post(path, body) {
      try { paint(await Api.post('api/server-update' + path, body || {})); }
      catch (e) { message.textContent = e.message || String(e); }
    }
    btnCheck.onclick = () => post('/check');
    btnDownload.onclick = () => post('/download');
    btnApply.onclick = () => post('/apply', { seconds: Number(delay.value) });

    load();
    ctx.every(load, 3000);
  });
})();
