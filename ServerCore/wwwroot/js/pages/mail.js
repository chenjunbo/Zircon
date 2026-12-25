// System mail (P5-3): currencies (gold, 元宝 ...) and items to some characters, everyone online or every account.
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
    const message = el('textarea', 'filter'); message.rows = 5; message.maxLength = 1000;
    field('mail.message', message, true);
    panel.appendChild(form);

    // Currencies: one box per currency the server has (金币, 元宝, 赏金 ...); each amount is one attachment.
    panel.appendChild(el('h3', null, t('mail.currencies')));
    const moneyForm = el('div', 'db-form');
    panel.appendChild(moneyForm);
    const money = [];
    (async () => {
      try {
        for (const c of await Api.get('api/lookup/currencies')) {
          const w = el('div', 'db-field');
          const input = el('input', 'filter'); input.type = 'number'; input.min = '0'; input.value = '0';
          // A currency with no item to carry it (元宝 in the official data) cannot go in a mail: use the panel below.
          if (!c.dropItem && c.type !== 'Gold') { input.disabled = true; input.title = t('mail.noCarrier'); }
          w.append(el('label', null, Ui.currencyName(c) + (input.disabled ? ' ' + t('mail.noCarrierShort') : '')), input);
          moneyForm.appendChild(w);
          money.push({ c, input });
        }
      } catch (err) { moneyForm.appendChild(el('p', 'action-result error', Api.errorText(err))); }
    })();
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
          sender: sender.value, subject: subject.value, message: message.value, gold: 0,
          currencies: money.filter(m => Number(m.input.value) > 0).map(m => ({ currency: String(m.c.index), amount: Number(m.input.value) })),
          items: items.filter(i => i.item.input.value.trim()).map(i => ({ item: i.item.input.value.trim(), count: Number(i.count.value) || 1 })),
        });
        result.textContent = t('mail.sent', { n: number(r.sent), a: r.attachments });
      } catch (err) { result.classList.add('error'); result.textContent = Api.errorText(err); }
    });
    panel.append(send, result);

    // Currencies straight into wallets (no mail, no item needed): 元宝 for everyone, compensation after maintenance ...
    const bulk = el('section', 'panel');
    root.appendChild(bulk);
    bulk.appendChild(el('h2', null, t('bulk.title')));
    bulk.appendChild(el('p', 'muted', t('bulk.intro')));
    const bf = el('div', 'db-form');
    const bfield = (label, node, wide) => { const c = el('div', 'db-field' + (wide ? ' wide' : '')); c.append(el('label', null, t(label)), node); bf.appendChild(c); return node; };
    const bto = el('select', 'select');
    for (const v of ['characters', 'online', 'all']) { const o = el('option', null, t('mail.to.' + v)); o.value = v; bto.appendChild(o); }
    bfield('mail.to', bto);
    const bnames = bfield('mail.characters', el('input', 'filter'), true); bnames.placeholder = t('mail.charactersHint');
    bto.addEventListener('change', () => { bnames.parentElement.hidden = bto.value !== 'characters'; });
    const bcur = bfield('ply.currencyBox', el('select', 'select'));
    (async () => { try { for (const c of await Api.get('api/lookup/currencies')) { const o = el('option', null, Ui.currencyName(c)); o.value = String(c.index); if (c.type === 'GameGold') o.selected = true; bcur.appendChild(o); } } catch { /* empty select */ } })();
    const bamt = bfield('cur.amount', el('input', 'filter')); bamt.type = 'number'; bamt.min = '1';
    const bnote = bfield('cur.note', el('input', 'filter'), true); bnote.maxLength = 100;
    bulk.appendChild(bf);
    const bres = el('p', 'action-result');
    const bsend = button(t('bulk.send'), 'btn btn-primary');
    let barmed = false, btimer = null;
    bsend.addEventListener('click', async () => {
      bres.classList.remove('error');
      if (!(Number(bamt.value) > 0)) { bres.classList.add('error'); bres.textContent = t('cur.badAmount'); return; }
      if (bto.value !== 'characters' && !barmed) {
        barmed = true; bsend.textContent = t('acc.confirm2'); bres.textContent = t('bulk.warning', { n: bamt.value, c: bcur.options[bcur.selectedIndex]?.text || '' });
        btimer = setTimeout(() => { barmed = false; bsend.textContent = t('bulk.send'); bres.textContent = ''; }, 5000);
        return;
      }
      clearTimeout(btimer); barmed = false; bsend.textContent = t('bulk.send');
      try {
        const r = await Api.post('api/currency/bulk', { to: bto.value, characters: bnames.value.split(/[,，\s]+/).map(s => s.trim()).filter(Boolean),
          currency: bcur.value, amount: Number(bamt.value), note: bnote.value.trim() || null });
        bres.textContent = t('bulk.sent', { n: number(r.amount), c: bcur.options[bcur.selectedIndex]?.text || r.currency, a: number(r.accounts), o: number(r.online) });
      } catch (err) { bres.classList.add('error'); bres.textContent = Api.errorText(err); }
    });
    const brow = el('div', 'button-row'); brow.append(bsend);
    bulk.append(brow, bres);
  });
})();
