// Shared helpers for admin pages, and the page registry. Pages live in js/pages/*.js and call
// Ui.page(id, render); render(root, ctx) builds the page into root. ctx.every(fn, ms) runs fn
// repeatedly until the user leaves the page. Always set text with textContent (never innerHTML).
(function () {
  const pages = {};

  function el(tag, className, text) {
    const node = document.createElement(tag);
    if (className) node.className = className;
    if (text !== undefined && text !== null) node.textContent = text;
    return node;
  }

  function button(label, className) {
    const b = el('button', className || 'btn', label);
    b.type = 'button';
    return b;
  }

  /** The previous / next page buttons, the same on every page: ‹ and ›, named for screen readers and on hover. */
  function pageButtons() {
    const prev = button('‹'), next = button('›');
    prev.title = I18n.t('ud.prev'); next.title = I18n.t('ud.next');
    prev.setAttribute('aria-label', prev.title); next.setAttribute('aria-label', next.title);
    return [prev, next];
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

  function time(iso) { return iso ? new Date(iso).toLocaleTimeString() : '–'; }
  function dateTime(iso) { return iso ? new Date(iso).toLocaleString() : '–'; }

  // A search box with suggestions from a lookup API (rows -> option value / label).
  function lookupInput(path, placeholder, label, format) {
    const input = el('input', 'filter');
    input.placeholder = placeholder;
    input.setAttribute('aria-label', placeholder);
    const list = el('datalist');
    list.id = 'dl-' + Math.random().toString(36).slice(2);
    input.setAttribute('list', list.id);
    let timer = null;
    input.addEventListener('input', () => {
      clearTimeout(timer);
      timer = setTimeout(async () => {
        try {
          const rows = await Api.get(path + (path.includes('?') ? '&' : '?') + 'q=' + encodeURIComponent(input.value.trim()));
          list.textContent = '';
          for (const r of rows) { const o = el('option'); o.value = label(r); o.label = format(r); list.appendChild(o); }
        } catch { /* lookups are best effort */ }
      }, 250);
    });
    return { input, list };
  }

  // A currency's name in the interface language (金币/元宝/赏金; others by their database name).
  const currencyName = c => (window.DbNames && DbNames.value('CurrencyType', c.type) !== c.type && c.type !== 'Other') ? DbNames.value('CurrencyType', c.type) : c.name;

  // The account's currencies with gift / take / set (characters and accounts pages). wallet: [{index, name, type, amount}];
  // path: the POST endpoint; done(text, r): after a change (r.wallet is the new list).
  function walletBox(wallet, path, done, fail) {
    const t = (k, v) => I18n.t(k, v);
    const box = el('div', 'action-box');
    box.appendChild(el('h3', null, t('cur.title')));
    const list = el('div', 'wallet');
    const sel = el('select', 'select'); sel.setAttribute('aria-label', t('ply.currency'));
    for (const c of wallet) {
      list.appendChild(el('span', 'wallet-item', currencyName(c) + ' ' + number(c.amount)));
      const o = el('option', null, currencyName(c)); o.value = String(c.index); sel.appendChild(o);
    }
    const amt = el('input', 'filter short'); amt.type = 'number'; amt.min = '0'; amt.placeholder = t('cur.amount'); amt.setAttribute('aria-label', t('cur.amount'));
    const note = el('input', 'filter'); note.title = t('cur.noteHint'); note.maxLength = 100; note.setAttribute('aria-label', t('cur.note'));
    const give = button(t('cur.give'), 'btn btn-primary'), take = button(t('cur.take')), set = button(t('cur.set'));
    const send = async body => {
      const n = Number(amt.value);
      if (!amt.value || !Number.isFinite(n) || n < 0 || (body.set === undefined && n === 0)) { fail(t('cur.badAmount')); return; }
      if (body.add !== undefined) body.add = body.add * n; else body.set = n;
      try {
        const r = await Api.post(path, Object.assign({ currency: sel.value, note: note.value.trim() || null }, body));
        done(t('ply.currencyOk', { c: currencyName(r.wallet.find(w => w.name === r.currency) || { name: r.currency, type: '' }), a: number(r.before), b: number(r.amount) })
          + (r.online ? ' ' + t('cur.toldPlayer') : ''), r);
      } catch (err) { fail(Api.errorText(err)); }
    };
    give.addEventListener('click', () => send({ add: 1 }));
    take.addEventListener('click', () => send({ add: -1 }));
    set.addEventListener('click', () => send({ set: 0 }));
    const form = el('div', 'db-form');
    const field = (label, node) => { const w = el('div', 'db-field'); w.append(el('label', null, label), node); form.appendChild(w); };
    field(t('ply.currencyBox'), sel); field(t('cur.amount'), amt);
    const noteField = el('div', 'db-field wide'); noteField.append(el('label', null, t('cur.note')), note); form.appendChild(noteField);
    const row = el('div', 'button-row'); row.append(give, take, set);
    box.append(list, form, row, el('p', 'muted small', t('cur.hint')));
    return box;
  }

  // Send items to a character by mail (online or offline; nothing is lost to a full bag).
  function giftBox(character, done, fail) {
    const t = (k, v) => I18n.t(k, v);
    const box = el('div', 'action-box');
    box.appendChild(el('h3', null, t('gift.title')));
    const item = lookupInput('api/lookup/items', t('gift.item'), r => r.name, r => (window.Names ? Names.item(r.name) : r.name));
    const count = el('input', 'filter short'); count.type = 'number'; count.min = '1'; count.value = '1'; count.setAttribute('aria-label', t('gift.count'));
    const subject = el('input', 'filter'); subject.value = t('gift.subjectDefault'); subject.maxLength = 50; subject.setAttribute('aria-label', t('gift.subject'));
    const message = el('input', 'filter'); message.maxLength = 1000; message.setAttribute('aria-label', t('gift.message'));
    const go = button(t('gift.send'), 'btn btn-primary');
    go.addEventListener('click', async () => {
      const name = item.input.value.trim(), n = Number(count.value);
      if (!name) { fail(t('gift.noItem')); return; }
      if (!Number.isInteger(n) || n < 1) { fail(t('gift.badCount')); return; }
      try {
        await Api.post('api/mail', { to: 'characters', characters: [character], sender: t('gift.sender'), subject: subject.value.trim() || t('gift.subjectDefault'),
          message: message.value, gold: 0, items: [{ item: name, count: n }] });
        done(t('gift.sent', { item: window.Names ? Names.item(name) : name, n: number(n), who: character }));
        item.input.value = ''; count.value = '1';
      } catch (err) { fail(Api.errorText(err)); }
    });
    const form = el('div', 'db-form');
    const field = (label, cls, ...nodes) => { const w = el('div', 'db-field' + (cls ? ' ' + cls : '')); w.append(el('label', null, label), ...nodes); form.appendChild(w); };
    field(t('gift.itemLabel'), '', item.input, item.list); field(t('gift.count'), '', count);
    field(t('gift.subject'), 'wide', subject); field(t('gift.message'), 'wide', message);
    const row = el('div', 'button-row'); row.append(go);
    box.append(form, row, el('p', 'muted small', t('gift.hint')));
    return box;
  }

  // A button that acts on the second click within 4 seconds (the first one asks "click again to confirm").
  function confirmClick(btn, action) {
    const label = btn.textContent;
    let armed = false, timer = null;
    btn.addEventListener('click', () => {
      if (!armed) {
        armed = true; btn.textContent = I18n.t('acc.confirm2');
        timer = setTimeout(() => { armed = false; btn.textContent = label; }, 4000);
        return;
      }
      clearTimeout(timer); armed = false; btn.textContent = label;
      action();
    });
    return btn;
  }

  // A game data name (kind: item, map, monster, npc, magic, quest) in the interface language; hovering shows the data's own name.
  function dataName(kind, en, tag, className) {
    const node = el(tag || 'span', className, Names[kind] ? Names[kind](en) : en);
    const original = Names.original(kind, en);
    if (original) node.title = original;
    return node;
  }

  // Shows a page's editor panel in a pop-up window: the window opens when the panel is shown (node.hidden = false) and
  // closes when it is hidden; closing the window (×, Esc, a click outside it) hides the panel and calls onClose.
  // Returns the <dialog> to put in the page in place of the panel. (A <dialog>, not alert/confirm: the page keeps running.)
  function asDialog(node, onClose) {
    const dlg = el('dialog', 'modal');
    const close = el('button', 'btn modal-close', '×'); close.type = 'button';
    close.setAttribute('aria-label', I18n.t('ui.close')); close.title = I18n.t('ui.close');
    close.addEventListener('click', () => dlg.close());
    dlg.addEventListener('click', e => { if (e.target === dlg) dlg.close(); }); // the backdrop
    dlg.addEventListener('close', () => { if (!node.hidden) node.hidden = true; if (onClose) onClose(); });
    dlg.append(close, node);
    const sync = () => {
      if (!node.hidden && !dlg.open && dlg.isConnected) dlg.showModal();
      else if (node.hidden && dlg.open) dlg.close();
    };
    new MutationObserver(sync).observe(node, { attributes: true, attributeFilter: ['hidden'] });
    return dlg;
  }

  window.Ui = {
    el, button, pageButtons, bytes, number, duration, time, dateTime, lookupInput, confirmClick, dataName, asDialog, walletBox, giftBox, currencyName,
    page(id, render) { pages[id] = { render }; },
    pages,
  };
})();
