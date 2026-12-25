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
          const rows = await Api.get(path + '?q=' + encodeURIComponent(input.value.trim()));
          list.textContent = '';
          for (const r of rows) { const o = el('option'); o.value = label(r); o.label = format(r); list.appendChild(o); }
        } catch { /* lookups are best effort */ }
      }, 250);
    });
    return { input, list };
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

  window.Ui = {
    el, button, bytes, number, duration, time, dateTime, lookupInput, confirmClick, dataName,
    page(id, render) { pages[id] = { render }; },
    pages,
  };
})();
