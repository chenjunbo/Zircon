// Trend charts (P5-13 item 10): players, connections, load and network over time, from Logs/Stats-*.jsonl.
(function () {
  const { el, button } = Ui;
  const t = (k, v) => I18n.t(k, v);
  const SVG = 'http://www.w3.org/2000/svg';
  const svg = (name, attrs) => { const n = document.createElementNS(SVG, name); for (const k in attrs || {}) n.setAttribute(k, attrs[k]); return n; };
  const W = 760, H = 190, L = 70, R = 12, T = 10, B = 26;

  // The top of the axis: four round steps (in KB / MB steps for bytes, base 1024).
  function niceMax(v, base) {
    if (!(v > 0)) return 4;
    let unit = 1;
    if (base) while (v / 4 / unit >= base) unit *= base;
    const step = v / 4 / unit;
    const p = Math.pow(10, Math.floor(Math.log10(step)));
    let nice = 10 * p;
    for (const m of [1, 2, 2.5, 5, 10]) if (m * p >= step) { nice = m * p; break; }
    if (!base && nice < 1) nice = 1; // whole numbers (players, connections)
    return nice * 4 * unit;
  }
  function timeLabel(d, hours) {
    const x = new Date(d);
    return hours <= 24 ? x.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })
      : x.toLocaleDateString([], { month: 'numeric', day: 'numeric' }) + (hours <= 24 * 7 ? ' ' + x.toLocaleTimeString([], { hour: '2-digit' }) : '');
  }

  // One measure per chart (one y-axis); a legend only when it has two lines.
  function chart(spec, data, hours) {
    const box = el('section', 'panel chart');
    box.appendChild(el('h2', null, t(spec.title)));
    const pts = data.points;
    const from = new Date(data.from).getTime(), to = new Date(data.to).getTime();
    const x = ms => L + (ms - from) / Math.max(1, to - from) * (W - L - R);
    let top = 0;
    for (const p of pts) for (const s of spec.series) if (p[s.key] != null) top = Math.max(top, p[s.key]);
    top = spec.max || niceMax(top * 1.05, spec.base);
    const y = v => T + (1 - v / top) * (H - T - B);

    if (spec.series.length > 1) {
      const legend = el('div', 'chart-legend');
      for (const s of spec.series) {
        const item = el('span');
        const key = el('span', 'chart-key'); key.style.background = s.color;
        item.append(key, document.createTextNode(t(s.label)));
        legend.appendChild(item);
      }
      box.appendChild(legend);
    }

    const wrap = el('div', 'chart-plot');
    const root = svg('svg', { viewBox: `0 0 ${W} ${H}`, role: 'img', 'aria-label': t(spec.title) });
    for (let i = 0; i <= 4; i++) {
      const v = top * i / 4, yy = y(v);
      root.appendChild(svg('line', { x1: L, x2: W - R, y1: yy, y2: yy, class: 'chart-grid' }));
      const lab = svg('text', { x: L - 6, y: yy + 4, 'text-anchor': 'end', class: 'chart-axis' }); lab.textContent = spec.format(v); root.appendChild(lab);
    }
    for (let i = 0; i <= 4; i++) {
      const ms = from + (to - from) * i / 4;
      const lab = svg('text', { x: x(ms), y: H - 6, 'text-anchor': i === 0 ? 'start' : i === 4 ? 'end' : 'middle', class: 'chart-axis' });
      lab.textContent = timeLabel(ms, hours); root.appendChild(lab);
    }
    // A gap longer than two points (server down) breaks the line.
    const gapMs = data.bucketSeconds * 1000 * 2.5;
    for (const s of spec.series) {
      let d = '', last = null;
      for (const p of pts) {
        const v = p[s.key];
        if (v == null) { last = null; continue; }
        const ms = new Date(p.t).getTime();
        d += (last == null || ms - last > gapMs ? 'M' : 'L') + x(ms).toFixed(1) + ' ' + y(v).toFixed(1) + ' ';
        last = ms;
      }
      if (d) root.appendChild(svg('path', { d, class: 'chart-line', stroke: s.color }));
    }
    const cross = svg('line', { y1: T, y2: H - B, class: 'chart-cross', visibility: 'hidden' });
    const dots = spec.series.map(s => { const c = svg('circle', { r: 4, fill: s.color, class: 'chart-dot', visibility: 'hidden' }); return c; });
    root.append(cross, ...dots);
    const hit = svg('rect', { x: L, y: T, width: W - L - R, height: H - T - B, fill: 'transparent' });
    root.appendChild(hit);
    const tip = el('div', 'chart-tip'); tip.hidden = true;
    wrap.append(root, tip);
    box.appendChild(wrap);

    function hide() { tip.hidden = true; cross.setAttribute('visibility', 'hidden'); dots.forEach(d => d.setAttribute('visibility', 'hidden')); }
    hit.addEventListener('mouseleave', hide);
    hit.addEventListener('mousemove', e => {
      if (!pts.length) return;
      const r = root.getBoundingClientRect();
      const vx = (e.clientX - r.left) / r.width * W;
      let best = null, bestD = Infinity;
      for (const p of pts) { const dx = Math.abs(x(new Date(p.t).getTime()) - vx); if (dx < bestD) { bestD = dx; best = p; } }
      if (!best || bestD > (W - L - R) / Math.max(8, pts.length) * 3) { hide(); return; }
      const px = x(new Date(best.t).getTime());
      cross.setAttribute('x1', px); cross.setAttribute('x2', px); cross.setAttribute('visibility', 'visible');
      tip.textContent = '';
      tip.appendChild(el('div', 'chart-tip-time', new Date(best.t).toLocaleString()));
      spec.series.forEach((s, i) => {
        const v = best[s.key];
        if (v == null) { dots[i].setAttribute('visibility', 'hidden'); return; }
        dots[i].setAttribute('cx', px); dots[i].setAttribute('cy', y(v)); dots[i].setAttribute('visibility', 'visible');
        const row = el('div');
        const key = el('span', 'chart-key'); key.style.background = s.color;
        row.append(key, document.createTextNode(t(s.label) + ': ' + spec.format(v) + (s.peak && best[s.peak] != null ? ' (' + t('trd.peak') + ' ' + spec.format(best[s.peak]) + ')' : '')));
        tip.appendChild(row);
      });
      tip.hidden = false;
      const left = px / W * r.width;
      tip.style.left = Math.min(left + 12, r.width - tip.offsetWidth - 4) + 'px';
      tip.style.top = '8px';
    });
    if (!pts.some(p => spec.series.some(s => p[s.key] != null))) box.appendChild(el('p', 'muted', t('trd.noData')));
    return box;
  }

  const BLUE = '#257de0', ORANGE = '#f47230';
  const int = v => Math.round(v).toLocaleString();
  const CHARTS = [
    { title: 'trd.players', series: [{ key: 'players', peak: 'playersMax', label: 'trd.players', color: BLUE }], format: int },
    { title: 'trd.connections', series: [{ key: 'connections', peak: 'connectionsMax', label: 'trd.connections', color: BLUE }], format: int },
    { title: 'trd.cpu', series: [{ key: 'cpu', peak: 'cpuMax', label: 'trd.cpu', color: BLUE }], format: v => (Math.round(v * 10) / 10) + '%' },
    { title: 'trd.memory', series: [{ key: 'memoryMb', label: 'trd.memory', color: BLUE }], format: v => int(v) + ' MB' },
    { title: 'trd.loops', series: [{ key: 'loops', label: 'trd.loops', color: BLUE }], format: int },
    { title: 'trd.objects', series: [{ key: 'objects', label: 'trd.objects', color: BLUE }], format: int },
    { title: 'trd.network', base: 1024, series: [{ key: 'down', label: 'trd.down', color: BLUE }, { key: 'up', label: 'trd.up', color: ORANGE }], format: v => Ui.bytes(v) + '/s' },
  ];

  Ui.page('trends', function (root, ctx) {
    root.appendChild(el('h1', null, t('nav.trends')));
    root.appendChild(el('p', 'muted', t('trd.intro')));
    const bar = el('div', 'toolbar');
    const ranges = [[6, 'trd.6h'], [24, 'trd.24h'], [24 * 7, 'trd.7d'], [24 * 30, 'trd.30d'], [24 * 90, 'trd.90d']];
    let hours = 24;
    const buttons = ranges.map(([h, k]) => {
      const b = button(t(k), 'btn' + (h === hours ? ' btn-primary' : ''));
      b.addEventListener('click', () => { hours = h; buttons.forEach((x, i) => x.className = 'btn' + (ranges[i][0] === hours ? ' btn-primary' : '')); load(); });
      return b;
    });
    const info = el('span', 'muted');
    bar.append(...buttons, info);
    const charts = el('div', 'charts');
    const tableBox = el('details', 'panel');
    root.append(bar, charts, tableBox);

    function table(data) {
      tableBox.textContent = '';
      tableBox.appendChild(el('summary', null, t('trd.table')));
      const wrap = el('div', 'table-wrap');
      const tb = el('table', 'grid');
      const hr = el('tr');
      const cols = [['t', 'trd.time'], ['players', 'trd.players'], ['playersMax', 'trd.peak'], ['connections', 'trd.connections'], ['cpu', 'trd.cpu'], ['memoryMb', 'trd.memory'], ['loops', 'trd.loops'], ['objects', 'trd.objects'], ['down', 'trd.down'], ['up', 'trd.up']];
      for (const [c, k] of cols) hr.appendChild(el('th', c === 't' ? null : 'num', t(k))); // headers align with their numbers
      const thead = el('thead'); thead.appendChild(hr);
      const body = el('tbody');
      for (const p of data.points.slice().reverse()) {
        const tr = el('tr');
        for (const [c] of cols) tr.appendChild(el('td', c === 't' ? null : 'num', c === 't' ? new Date(p.t).toLocaleString() : p[c] == null ? '—' : (c === 'down' || c === 'up') ? Ui.bytes(p[c]) + '/s' : String(p[c])));
        body.appendChild(tr);
      }
      tb.append(thead, body); wrap.appendChild(tb); tableBox.appendChild(wrap);
    }

    async function load() {
      try {
        const data = await Api.get('api/stats/history?hours=' + hours);
        charts.textContent = '';
        for (const spec of CHARTS) charts.appendChild(chart(spec, data, hours));
        info.textContent = t('trd.info', { n: data.samples.toLocaleString(), s: data.sampleSeconds, b: Math.round(data.bucketSeconds / 60) || 1 });
        table(data);
      } catch (err) { info.textContent = Api.errorText(err); }
    }
    ctx.every(load, 60000);
    load();
  });
})();
