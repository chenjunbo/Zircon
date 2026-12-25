// System mail (P5-3): gold and items to some characters, everyone online or every account.
(function () {
  const { el, button, number } = Ui;
  const t = (k, v) => I18n.t(k, v);

  Ui.page('mail', function (root) {
    root.appendChild(el('h1', null, t('nav.mail')));
    root.appendChild(el('p', 'muted', t('mail.intro')));
    const panel = el('section', 'panel');
    root.appendChild(panel);

    const form = el('div', 'db-form');
    const field = (label, node, wide) => { const c = el('div', 'db-field' + (wide ? ' wide' : '')); c.append(el('label', null, t(label)), node); form.appendChild(c); return node; };
    const to = el('select', 'select');
    for (const v of ['characters', 'online', 'all']) { const o = el('option', null, t('mail.to.' + v)); o.value = v; to.appendChild(o); }
    field('mail.to', to);
    const names = field('mail.characters', el('input', 'filter'), true);
    names.placeholder = t('mail.charactersHint');
    const sender = field('mail.sender', el('input', 'filter')); sender.value = t('mail.defaultSender'); sender.maxLength = 30;
    const subject = field('mail.subject', el('input', 'filter')); subject.maxLength = 50;
    const gold = field('mail.gold', el('input', 'filter')); gold.type = 'number'; gold.min = '0'; gold.value = '0';
    const message = el('textarea', 'filter'); message.rows = 5; message.maxLength = 1000;
    field('mail.message', message, true);
    panel.appendChild(form);
    to.addEventListener('change', () => { names.parentElement.hidden = to.value !== 'characters'; });

    panel.appendChild(el('h3', null, t('mail.items')));
    const rows = el('div');
    panel.appendChild(rows);
    const items = [];
    function addRow() {
      if (items.length >= 7) return;
      const row = el('div', 'toolbar');
      const item = Ui.lookupInput('api/lookup/items', t('mail.item'), r => r.name, r => Names.item(r.name));
      const count = el('input', 'filter short'); count.type = 'number'; count.min = '1'; count.value = '1'; count.setAttribute('aria-label', t('chr.count'));
      const rm = button(t('mail.removeItem'), 'btn btn-small');
      const entry = { item, count, row };
      rm.addEventListener('click', () => { items.splice(items.indexOf(entry), 1); row.remove(); });
      row.append(item.input, item.list, count, rm);
      rows.appendChild(row);
      items.push(entry);
    }
    const add = button(t('mail.addItem'));
    add.addEventListener('click', addRow);
    panel.append(add, el('p', 'muted small', t('mail.limit')));

    const result = el('p', 'action-result');
    const send = button(t('mail.send'), 'btn btn-primary');
    let armed = false, timer = null;
    send.addEventListener('click', async () => {
      result.classList.remove('error');
      if (to.value === 'all' && !armed) {
        armed = true; send.textContent = t('acc.confirm2'); result.textContent = t('mail.allWarning');
        timer = setTimeout(() => { armed = false; send.textContent = t('mail.send'); result.textContent = ''; }, 5000);
        return;
      }
      clearTimeout(timer); armed = false; send.textContent = t('mail.send');
      try {
        const r = await Api.post('api/mail', {
          to: to.value,
          characters: names.value.split(/[,，\s]+/).map(s => s.trim()).filter(Boolean),
          sender: sender.value, subject: subject.value, message: message.value, gold: Number(gold.value) || 0,
          items: items.filter(i => i.item.input.value.trim()).map(i => ({ item: i.item.input.value.trim(), count: Number(i.count.value) || 1 })),
        });
        result.textContent = t('mail.sent', { n: number(r.sent), a: r.attachments });
      } catch (err) { result.classList.add('error'); result.textContent = Api.errorText(err); }
    });
    panel.append(send, result);
  });
})();
