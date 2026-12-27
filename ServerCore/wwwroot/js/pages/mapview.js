// Map view: the walkable grid of a map file (no game art needed) and its regions (MapRegion), which can be repainted
// cell by cell. Repainted regions go into the content editor like any other edit and reach System.db when it is saved.
// Route: #/mapview/<MapInfo index>?region=<MapRegion index>
(function () {
  const { el, button, number } = Ui;
  const t = (k, v) => I18n.t(k, v);

  const COLORS = { blocked: [29, 32, 38], walkable: [150, 155, 163], inBlocked: [122, 61, 23], inWalkable: [224, 122, 47] };

  function fromBase64(s) { const b = atob(s); const a = new Uint8Array(b.length); for (let i = 0; i < b.length; i++) a[i] = b.charCodeAt(i); return a; }
  function toBase64(a) { let s = ''; for (let i = 0; i < a.length; i += 0x8000) s += String.fromCharCode.apply(null, a.subarray(i, i + 0x8000)); return btoa(s); }
  const getBit = (a, i) => (a[i >> 3] >> (i & 7)) & 1;
  function setBit(a, i, on) { if (on) a[i >> 3] |= 1 << (i & 7); else a[i >> 3] &= ~(1 << (i & 7)); }
  function countBits(a, n) { let c = 0; for (let i = 0; i < n; i++) c += getBit(a, i); return c; }

  Ui.page('mapview', function (root) {
    const m = location.hash.match(/^#\/mapview\/(\d+)(?:\?region=(\d+))?/);
    let mapIndex = m ? Number(m[1]) : null;
    let regionIndex = m && m[2] ? Number(m[2]) : null;

    root.appendChild(el('h1', null, t('nav.mapview')));
    const message = el('div', 'notice'); message.hidden = true; root.appendChild(message);
    function say(text, kind) {
      message.hidden = !text;
      message.className = 'notice ' + (kind === 'error' ? 'notice-error' : 'notice-info');
      message.textContent = text || '';
    }
    root.appendChild(el('p', 'muted', t('mv.hint')));

    // ---------- map picker ----------
    const pick = el('div', 'toolbar');
    const mapInput = el('input', 'filter');
    mapInput.placeholder = t('mv.pickMap'); mapInput.setAttribute('aria-label', t('mv.pickMap'));
    const list = el('datalist'); list.id = 'mv-maps'; mapInput.setAttribute('list', list.id);
    const btnOpen = button(t('mv.open'), 'btn btn-primary');
    const regionSelect = el('select'); regionSelect.setAttribute('aria-label', t('mv.region'));
    const info = el('span', 'muted');
    pick.append(mapInput, list, btnOpen, regionSelect, info);
    root.appendChild(pick);

    let lookupTimer = null;
    mapInput.addEventListener('input', () => {
      clearTimeout(lookupTimer);
      lookupTimer = setTimeout(async () => {
        try {
          const rows = await Api.get('api/db/MapInfo/lookup?q=' + encodeURIComponent(mapInput.value.replace(/#\d+\s*$/, '').trim()));
          list.textContent = '';
          for (const r of rows) { const o = el('option'); o.value = Names.map(r.label) + ' #' + r.index; list.appendChild(o); }
        } catch { /* lookup is a convenience */ }
      }, 250);
    });
    function chosenMap() {
      const v = mapInput.value.trim();
      const mm = v.match(/#(\d+)\s*$/) || v.match(/^(\d+)$/);
      return mm ? Number(mm[1]) : null;
    }
    btnOpen.addEventListener('click', () => { const i = chosenMap(); if (i == null) { say(t('mv.pickMap'), 'error'); return; } go(i, null); });
    mapInput.addEventListener('keydown', e => { if (e.key === 'Enter') btnOpen.click(); });
    regionSelect.addEventListener('change', () => go(mapIndex, regionSelect.value ? Number(regionSelect.value) : null));

    // ---------- tools ----------
    const tools = el('div', 'toolbar mv-tools');
    const toolSel = el('select'); toolSel.setAttribute('aria-label', t('mv.tool'));
    for (const k of ['pan', 'paint', 'erase']) { const o = el('option', null, t('mv.tool.' + k)); o.value = k; toolSel.appendChild(o); }
    const brushSel = el('select'); brushSel.setAttribute('aria-label', t('mv.brush'));
    for (const n of [1, 3, 5, 9, 15]) { const o = el('option', null, n + '×' + n); o.value = n; brushSel.appendChild(o); }
    const walkOnlyLabel = el('label', 'db-check');
    const walkOnly = el('input'); walkOnly.type = 'checkbox'; walkOnly.checked = true;
    walkOnlyLabel.append(walkOnly, ' ' + t('mv.walkOnly'));
    const btnApply = button(t('mv.apply'), 'btn btn-primary');
    const btnRevert = button(t('mv.revert'), 'btn');
    const count = el('span', 'muted');
    tools.append(el('span', null, t('mv.tool')), toolSel, brushSel, walkOnlyLabel, btnApply, btnRevert, count);
    tools.hidden = true;
    root.appendChild(tools);

    const zoomBar = el('div', 'toolbar');
    const btnOut = button('−', 'btn'); btnOut.setAttribute('aria-label', t('mv.zoomOut'));
    const btnIn = button('+', 'btn'); btnIn.setAttribute('aria-label', t('mv.zoomIn'));
    const btnFit = button(t('mv.fit'), 'btn');
    const zoomText = el('span', 'muted');
    const hover = el('span', 'muted mv-hover');
    // The old MapViewer's look: the map drawn with the client's art (Config WebAdminClientPath), under the grid.
    const artSel = el('select'); artSel.setAttribute('aria-label', t('mv.art'));
    for (const k of ['grid', 'floor', 'objects']) { const o = el('option', null, t('mv.art.' + k)); o.value = k; artSel.appendChild(o); }
    artSel.hidden = true;
    const artNote = el('span', 'muted');
    zoomBar.append(btnOut, btnIn, btnFit, zoomText, artSel, artNote, hover);
    zoomBar.hidden = true;
    root.appendChild(zoomBar);

    const wrap = el('div', 'mv-wrap'); wrap.hidden = true;
    const stack = el('div', 'mv-stack');
    const artImg = el('img', 'mv-art'); artImg.alt = ''; artImg.hidden = true;
    const canvas = el('canvas', 'mv-canvas');
    canvas.setAttribute('role', 'img');
    stack.append(artImg, canvas);
    wrap.appendChild(stack);
    root.appendChild(wrap);
    wrap.addEventListener('contextmenu', e => e.preventDefault());

    // ---------- state ----------
    let W = 0, H = 0, walk = null, cells = null, saved = null, img = null, zoom = 1, dirty = false;
    const ctx2d = canvas.getContext('2d');

    function go(map, region) {
      if (dirty && !confirmLeave()) { regionSelect.value = regionIndex ?? ''; return; }
      location.hash = '#/mapview/' + map + (region != null ? '?region=' + region : '');
    }
    // Unapplied repaint: first change of selection only warns, the second goes ahead (no browser dialogs).
    let warned = false;
    function confirmLeave() { if (warned) return true; warned = true; say(t('mv.unapplied'), 'error'); return false; }

    function color(i) {
      const w = getBit(walk, i), c = cells && getBit(cells, i);
      return c ? (w ? COLORS.inWalkable : COLORS.inBlocked) : (w ? COLORS.walkable : COLORS.blocked);
    }
    function paintAll() {
      const d = img.data;
      for (let i = 0, n = W * H; i < n; i++) { const c = color(i); d[i * 4] = c[0]; d[i * 4 + 1] = c[1]; d[i * 4 + 2] = c[2]; d[i * 4 + 3] = 255; }
      ctx2d.putImageData(img, 0, 0);
    }
    function paintRect(x0, y0, x1, y1) {
      const d = img.data;
      for (let y = y0; y <= y1; y++) for (let x = x0; x <= x1; x++) { const i = y * W + x, c = color(i); d[i * 4] = c[0]; d[i * 4 + 1] = c[1]; d[i * 4 + 2] = c[2]; }
      ctx2d.putImageData(img, 0, 0, x0, y0, x1 - x0 + 1, y1 - y0 + 1);
    }
    function setZoom(z, anchor) {
      const old = zoom;
      zoom = Math.max(0.25, Math.min(24, z));
      canvas.style.width = (W * zoom) + 'px'; canvas.style.height = (H * zoom) + 'px';
      artImg.style.width = (W * zoom) + 'px'; artImg.style.height = (H * zoom) + 'px';
      zoomText.textContent = t('mv.zoom', { z: zoom >= 1 ? zoom : zoom.toFixed(2) });
      if (anchor) {
        wrap.scrollLeft = (wrap.scrollLeft + anchor.x) * zoom / old - anchor.x;
        wrap.scrollTop = (wrap.scrollTop + anchor.y) * zoom / old - anchor.y;
      }
    }
    function fit() {
      const z = Math.min((root.clientWidth - 4) / W, (window.innerHeight * 0.7) / H);
      setZoom(z >= 1 ? Math.floor(z) : Math.max(0.25, Math.floor(z * 4) / 4));
    }
    btnIn.addEventListener('click', () => setZoom(zoom >= 1 ? zoom + 1 : zoom * 2));
    btnOut.addEventListener('click', () => setZoom(zoom > 1 ? zoom - 1 : zoom / 2));
    btnFit.addEventListener('click', fit);
    wrap.addEventListener('wheel', e => {
      if (!e.ctrlKey) return;
      e.preventDefault();
      const r = wrap.getBoundingClientRect();
      setZoom(e.deltaY < 0 ? (zoom >= 1 ? zoom + 1 : zoom * 2) : (zoom > 1 ? zoom - 1 : zoom / 2), { x: e.clientX - r.left, y: e.clientY - r.top });
    }, { passive: false });

    function cellAt(e) {
      const r = canvas.getBoundingClientRect();
      const x = Math.floor((e.clientX - r.left) / zoom), y = Math.floor((e.clientY - r.top) / zoom);
      return x >= 0 && y >= 0 && x < W && y < H ? { x, y } : null;
    }
    function updateCount() { count.textContent = t('mv.count', { n: number(countBits(cells, W * H)) }) + (dirty ? ' · ' + t('mv.changed') : ''); }
    function brush(p, on) {
      const r = (Number(brushSel.value) - 1) >> 1;
      const x0 = Math.max(0, p.x - r), x1 = Math.min(W - 1, p.x + r), y0 = Math.max(0, p.y - r), y1 = Math.min(H - 1, p.y + r);
      let changed = false;
      for (let y = y0; y <= y1; y++) for (let x = x0; x <= x1; x++) {
        const i = y * W + x;
        if (on && walkOnly.checked && !getBit(walk, i)) continue;
        if (getBit(cells, i) !== (on ? 1 : 0)) { setBit(cells, i, on); changed = true; }
      }
      if (changed) { paintRect(x0, y0, x1, y1); if (!dirty) { dirty = true; } updateCount(); }
    }

    let drag = null;
    canvas.addEventListener('mousedown', e => {
      const p = cellAt(e);
      const tool = toolSel.value;
      if (cells && p && tool !== 'pan' && e.button !== 1) {
        const on = tool === 'paint' && e.button === 0;
        drag = { mode: 'paint', on };
        brush(p, on);
      } else drag = { mode: 'pan', x: e.clientX, y: e.clientY, sl: wrap.scrollLeft, st: wrap.scrollTop };
      e.preventDefault();
    });
    window.addEventListener('mouseup', () => { drag = null; });
    canvas.addEventListener('mousemove', e => {
      const p = cellAt(e);
      hover.textContent = p ? t('mv.cell', { x: p.x, y: p.y, kind: t(getBit(walk, p.y * W + p.x) ? 'mv.walkable' : 'mv.blocked') })
        + (cells && getBit(cells, p.y * W + p.x) ? ' · ' + t('mv.inRegion') : '') : '';
      if (!drag) return;
      if (drag.mode === 'pan') { wrap.scrollLeft = drag.sl - (e.clientX - drag.x); wrap.scrollTop = drag.st - (e.clientY - drag.y); }
      else if (p) brush(p, drag.on);
    });
    canvas.addEventListener('mouseleave', () => { hover.textContent = ''; });
    // Without a region to paint, a click puts the cell into "spawn once" below the map.
    canvas.addEventListener('click', e => {
      if (cells) return;
      const p = cellAt(e); if (!p) return;
      const once = root.querySelector('.map-spawns .once-at');
      if (once) { once.querySelector('[aria-label=X]').value = p.x; once.querySelector('[aria-label=Y]').value = p.y; }
    });

    btnRevert.addEventListener('click', () => {
      cells = saved.slice(); dirty = false; warned = false; paintAll(); updateCount(); say('');
    });
    btnApply.addEventListener('click', async () => {
      btnApply.disabled = true;
      try {
        const r = await Api.put('api/mapview/region/' + regionIndex, { cells: toBase64(cells) });
        saved = cells.slice(); dirty = false; warned = false; updateCount();
        say(t('mv.applied', { n: number(r.region.size) }));
      } catch (err) { say(Api.errorText(err), 'error'); }
      finally { btnApply.disabled = false; }
    });

    // ---------- load ----------
    (async () => {
      if (mapIndex == null) { regionSelect.hidden = true; return; }
      let g;
      try { g = await Api.get('api/mapview/' + mapIndex); }
      catch (err) { say(Api.errorText(err) + (err.code === 'map_file_missing' || err.code === 'map_file_invalid' ? ' ' + err.body.message : ''), 'error'); return; }
      W = g.width; H = g.height; walk = fromBase64(g.walkable);
      MapSpawnsPanel(root, mapIndex); // the map's monsters, under the map
      if (g.art == null) artSel.hidden = false;
      else artNote.textContent = t('mv.artOff.' + g.art);
      let artUrl = null;
      artSel.addEventListener('change', async () => {
        const mode = artSel.value;
        if (mode === 'grid') { artImg.hidden = true; canvas.classList.remove('mv-over'); artNote.textContent = ''; return; }
        artNote.textContent = t('mv.artLoading');
        try {
          const b = await Api.blob('api/mapview/' + mapIndex + '/art?objects=' + (mode === 'objects') + '&cellPx=' + Math.max(1, Math.min(12, Math.floor(4096 / W))));
          if (artUrl) URL.revokeObjectURL(artUrl);
          artUrl = URL.createObjectURL(b);
          artImg.src = artUrl; artImg.hidden = false; canvas.classList.add('mv-over');
          artNote.textContent = '';
        } catch (err) { artNote.textContent = Api.errorText(err); artSel.value = 'grid'; }
      });
      mapInput.value = Names.map(g.map.label) + ' #' + g.map.index;
      info.textContent = t('mv.info', { file: g.map.fileName, w: W, h: H, n: number(countBits(walk, W * H)) });
      canvas.setAttribute('aria-label', Names.map(g.map.label));
      regionSelect.textContent = '';
      const none = el('option', null, g.regions.length ? t('mv.noRegion') : t('mv.noRegions')); none.value = ''; regionSelect.appendChild(none);
      for (const r of g.regions) { const o = el('option', null, (r.description ? Names.region(r.description) : r.label) + ' (' + number(r.size) + ')'); o.value = r.index; regionSelect.appendChild(o); }
      regionSelect.value = regionIndex ?? '';

      if (regionIndex != null) {
        try {
          const r = await Api.get('api/mapview/region/' + regionIndex);
          if (r.map.index !== mapIndex) { go(r.map.index, regionIndex); return; }
          cells = fromBase64(r.cells); saved = cells.slice();
          tools.hidden = false; toolSel.value = 'paint';
          updateCount();
          if (r.outside) say(t('mv.outside', { n: r.outside }), 'error');
        } catch (err) { say(Api.errorText(err), 'error'); }
      }
      canvas.width = W; canvas.height = H;
      img = ctx2d.createImageData(W, H);
      paintAll();
      wrap.hidden = false; zoomBar.hidden = false;
      fit();
      // Jump to the region when there is one.
      if (cells) {
        for (let i = 0, n = W * H; i < n; i++) if (getBit(cells, i)) {
          wrap.scrollLeft = (i % W) * zoom - wrap.clientWidth / 2; wrap.scrollTop = Math.floor(i / W) * zoom - wrap.clientHeight / 2; break;
        }
      }
    })();
  });
})();
