// P9-12: rows of the table editor to and from a spreadsheet (tab separated text on the clipboard).
// Column heads are "Chinese name (Field)"; when pasting, either part alone will do. Row numbers are in the "#" column:
// rows without one are new. An empty cell leaves the value as it is; NULL empties it.
(function () {
  const t = (k, v) => I18n.t(k, v);

  // Text -> array of rows of cells. A cell that starts with a quote may hold tabs, line breaks and doubled quotes.
  function parse(text) {
    const rows = []; let row = [], i = 0;
    text = text.replace(/\r\n?/g, '\n');
    while (i <= text.length) {
      let cell = '';
      if (text[i] === '"') {
        let j = i + 1, closed = false;
        for (; j < text.length; j++) {
          if (text[j] !== '"') { cell += text[j]; continue; }
          if (text[j + 1] === '"') { cell += '"'; j++; continue; }
          closed = true; j++; break;
        }
        if (closed && (j >= text.length || text[j] === '\t' || text[j] === '\n')) i = j;
        else cell = null; // only a quote at the start of plain text
      } else cell = null;
      if (cell === null) { let j = i; while (j < text.length && text[j] !== '\t' && text[j] !== '\n') j++; cell = text.slice(i, j); i = j; }
      row.push(cell);
      if (i >= text.length || text[i] === '\n') { if (row.some(c => c.trim() !== '')) rows.push(row); row = []; }
      i++;
    }
    return rows;
  }

  const quote = v => (/[\t\n\r]/.test(v) || v.startsWith('"') ? '"' + v.replace(/"/g, '""') + '"' : v);

  // Enum names as shown, but only where the shown name stands for one value alone.
  function shownValues(f) {
    const all = f.values || Object.keys(f.flagValues || {}), by = new Map();
    for (const v of all) { const s = DbNames.value(f.enumType, v); by.set(s, by.has(s) ? null : v); }
    return by;
  }

  function cellText(f, v, refLabel) {
    if (v === null || v === undefined) return '';
    const one = n => { const s = DbNames.value(f.enumType, n); return shownValues(f).get(s) === n ? s : n; };
    switch (f.kind) {
      case 'bool': return v ? t('ud.yes') : t('ud.no');
      case 'ref': return refLabel(f.refType, v) + ' #' + v.index;
      case 'enum': return one(String(v));
      case 'flags': return String(v).split(/\s*,\s*/).map(one).join('、');
      default: return String(v);
    }
  }

  function copyText(type, fields, rows, refLabel) {
    const used = fields.filter(f => !f.readOnly);
    const lines = [['#'].concat(used.map(f => { const n = DbNames.field(type, f.name); return n === f.name ? n : n + ' (' + f.name + ')'; }))];
    for (const r of rows) lines.push([String(r.index)].concat(used.map(f => cellText(f, r[f.name], refLabel))));
    return lines.map(l => l.map(quote).join('\t')).join('\n');
  }

  function column(type, fields, head) {
    const h = head.trim(), low = h.toLowerCase();
    if (h === '#' || low === 'index' || h === '编号') return { index: true };
    const inside = (h.match(/\(([A-Za-z0-9_]+)\)$/) || [])[1];
    const f = fields.find(x => inside && x.name === inside) || fields.find(x => x.name.toLowerCase() === low);
    if (f) return { field: f };
    const named = fields.filter(x => DbNames.field(type, x.name) === h);
    return named.length === 1 ? { field: named[0] } : null;
  }

  // One cell -> { value } or { error }. find(refType, text) looks a row up by its exact name.
  async function value(f, text, find) {
    const s = text.trim(), bad = { error: t('dbp.badValue', { v: s.slice(0, 40) }) };
    if (s === 'NULL') return f.kind === 'ref' ? { value: null } : f.kind === 'string' ? { value: '' } : bad;
    switch (f.kind) {
      case 'bool': {
        const low = s.toLowerCase();
        if (['是', '1', 'true', 'yes', t('ud.yes').toLowerCase()].includes(low)) return { value: true };
        if (['否', '0', 'false', 'no', t('ud.no').toLowerCase()].includes(low)) return { value: false };
        return bad;
      }
      case 'int': case 'decimal': case 'float': {
        const plain = /^[+-]?\d{1,3}(,\d{3})+(\.\d+)?$/.test(s) ? s.replace(/,/g, '') : s;
        const n = Number(plain);
        if (!Number.isFinite(n) || (f.kind === 'int' && !Number.isSafeInteger(n))) return bad;
        // Excel shows long numbers as 1.23457E+11: the digits it left out are lost, so that is an error, not a number.
        // The same for more digits than a number here can hold. (1e-7 is how a tiny number is copied out.)
        const digits = x => x.toLowerCase().replace(/^\+/, '').replace(/^(-?)0+(?=\d)/, '$1').replace(/^(-?)\./, '$10.').replace(/(\.\d*?)0+$/, '$1').replace(/\.$/, '').replace(/^-0$/, '0');
        if (digits(plain) !== digits(String(n))) return /^[+-]?[\d.]+e/i.test(s) ? { error: t('dbp.exponent', { v: s.slice(0, 40) }) } : bad;
        return { value: n };
      }
      case 'enum': case 'flags': {
        if (/^-?\d+$/.test(s)) return { value: Number(s) };
        const names = f.values || Object.keys(f.flagValues || {}), shown = shownValues(f), out = [];
        for (const part of f.kind === 'flags' ? s.split(/\s*[,，、]\s*/) : [s]) {
          const v = names.find(x => x.toLowerCase() === part.toLowerCase()) || shown.get(part);
          if (!v) return { error: t('dbp.badValue', { v: part.slice(0, 40) }) };
          out.push(v);
        }
        return { value: out.join(', ') };
      }
      case 'ref': {
        const m = s.match(/#(\d+)$/) || s.match(/^(\d+)$/);
        if (m) return { value: Number(m[1]) };
        const hits = await find(f.refType, s);
        return hits.length === 1 ? { value: hits[0] } : { error: t(hits.length ? 'dbp.refMany' : 'dbp.refNone', { v: s.slice(0, 40) }) };
      }
      default: return { value: f.kind === 'string' ? text : s };
    }
  }

  // Pasted text -> { rows: [{ index, values }], updated, created, ignored: [heads], errors: [text] }.
  async function read(type, fields, text, find) {
    const cells = parse(text), out = { rows: [], updated: 0, created: 0, ignored: [], errors: [] };
    if (cells.length < 2) { out.errors.push(t('dbp.noRows')); return out; }
    const cols = cells[0].map(h => column(type, fields, h));
    cells[0].forEach((h, i) => { if (h.trim() && (!cols[i] || (cols[i].field && cols[i].field.readOnly))) { out.ignored.push(h.trim()); cols[i] = null; } });
    const names = cols.filter(c => c && c.field).map(c => c.field.name);
    if (!names.length) { out.errors.push(t('dbp.noColumns')); return out; }
    if (new Set(names).size < names.length || cols.filter(c => c && c.index).length > 1) { out.errors.push(t('dbp.twice')); return out; }
    const seen = new Set();
    for (let r = 1; r < cells.length; r++) {
      const row = { index: null, values: {} };
      const fail = (name, why) => out.errors.push(t('dbp.at', { row: r, column: name, why }));
      if (cells[r].slice(cols.length).some(c => c.trim())) fail('', t('dbp.tooWide'));
      for (let c = 0; c < cols.length; c++) {
        const col = cols[c], cell = cells[r][c] ?? '';
        if (!col || cell.trim() === '') continue;
        if (col.index) {
          const m = cell.trim().match(/^#?(\d+)$/);
          if (!m) fail('#', t('dbp.badValue', { v: cell.trim().slice(0, 40) }));
          else if (seen.has(m[1])) fail('#', t('dbp.sameRow', { v: m[1] }));
          else { seen.add(m[1]); row.index = Number(m[1]); }
          continue;
        }
        const v = await value(col.field, cell, find);
        if (v.error) fail(DbNames.field(type, col.field.name), v.error); else row.values[col.field.name] = v.value;
      }
      if (row.index === null) out.created++; else out.updated++;
      out.rows.push(row);
    }
    return out;
  }

  window.DbPaste = { parse, copyText, read };
})();
