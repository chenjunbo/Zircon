// Instances (P5-10): instance types, running copies, cooldowns; close a copy, clear cooldowns.
(function () {
  const { el, button, number, dateTime } = Ui;
  const t = (k, v) => I18n.t(k, v);
  const zh = () => I18n.current() === 'zh';
  const sep = () => zh() ? '、' : ', ', colon = () => zh() ? '：' : ': ';

  Ui.page('instances', function (root, ctx) {
    root.appendChild(el('h1', null, t('nav.instances')));
    const intro = el('p', 'muted');
    root.appendChild(intro);
    const result = el('p', 'action-result');
    root.appendChild(result);
    const list = el('div');
    root.appendChild(list);

    async function post(path, ok) {
      result.classList.remove('error');
      try { const r = await Api.post(path, {}); result.textContent = ok(r); load(); }
      catch (err) { result.classList.add('error'); result.textContent = Api.errorText(err); }
    }

    async function load() {
      try {
        const r = await Api.get('api/instances');
        intro.textContent = t('ins.intro', { n: r.instanceUnloadMinutes });
        list.textContent = '';
        if (!r.items.length) list.appendChild(el('p', 'muted', t('ins.none')));
        for (const i of r.items) {
          const panel = el('section', 'panel');
          panel.appendChild(el('h2', null, Names.instance(i.name) + ' · ' + DbNames.value('InstanceType', i.type)));
          panel.appendChild(el('p', 'muted small', t('ins.meta', { max: i.maxInstances, min: i.minLevel, maxLv: i.maxLevel || '∞', limit: i.timeLimit || '∞', cd: i.cooldown })));
          if (!i.running.length) panel.appendChild(el('p', 'muted', t('ins.notRunning')));
          for (const c of i.running) {
            const box = el('div', 'action-box');
            box.appendChild(el('h3', null, t('ins.copy', { n: c.sequence + 1 })));
            const ul = el('ul', 'plain');
            for (const m of c.maps) ul.appendChild(el('li', null, t('ins.map', { name: Names.map(m.name) || m.fileName, p: m.players, m: number(m.monsters) })));
            box.appendChild(ul);
            box.appendChild(el('p', 'small', t('ins.players') + colon() + (c.players.join(sep()) || '–') + ' · ' + t('ins.recorded') + colon() + (c.recorded.join(sep()) || '–')));
            box.appendChild(el('p', 'muted small', (c.expires ? t('ins.expires', { at: dateTime(c.expires) }) : t('ins.noLimit')) + (c.lastPlayer ? ' · ' + t('ins.lastPlayer', { at: dateTime(c.lastPlayer) }) : '')));
            const close = button(t('ins.close'), 'btn btn-danger btn-small');
            let armed = false;
            close.addEventListener('click', () => {
              if (!armed) { armed = true; close.textContent = t('acc.confirm2'); setTimeout(() => { armed = false; close.textContent = t('ins.close'); }, 4000); return; }
              post('api/instances/' + i.index + '/' + c.sequence + '/close', x => t('ins.closed', { n: x.players }));
            });
            box.appendChild(close);
            panel.appendChild(box);
          }
          const cds = i.userCooldowns.map(c => c.name + ' ' + dateTime(c.until)).concat(i.guildCooldowns.map(c => t('ins.guild') + ' ' + c.name + ' ' + dateTime(c.until)));
          panel.appendChild(el('p', 'small', t('ins.cooldowns') + colon() + (cds.join(zh() ? '；' : '; ') || '–')));
          if (cds.length) {
            const clr = button(t('ins.clearCooldowns'), 'btn btn-small');
            clr.addEventListener('click', () => post('api/instances/' + i.index + '/cooldowns/clear', x => t('ins.cleared', { n: x.cleared })));
            panel.appendChild(clr);
          }
          list.appendChild(panel);
        }
      } catch (err) { intro.textContent = Api.errorText(err); }
    }
    load();
    ctx.every(load, 10000);
  });
})();
