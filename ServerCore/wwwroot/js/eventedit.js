// Event editor (P5-17 ③): a world, player or monster event with its triggers (what moves its progress) and actions
// (what happens when the progress reaches a value), as forms with only the settings each kind uses. Built on the
// content editor's API (api/db/...); saving writes System.db and applies it to the running game (hot reload).
(function () {
  const { el, button, confirmClick } = Ui;
  const { refPicker, selectOf, num, text, cell, check, rows, saveRows, schema, allRows } = DbForm;
  const t = (k, v) => I18n.t(k, v);

  const TYPES = {
    world: { info: 'WorldEventInfo', trigger: 'WorldEventTrigger', action: 'WorldEventAction', stat: 'WorldEventInfoTriggerStat', triggerEnum: 'WorldEventTriggerType' },
    player: { info: 'PlayerEventInfo', trigger: 'PlayerEventTrigger', action: 'PlayerEventAction', stat: 'PlayerEventInfoTriggerStat', triggerEnum: 'PlayerEventTriggerType' },
    monster: { info: 'MonsterEventInfo', trigger: 'MonsterEventTrigger', action: 'MonsterEventAction', stat: 'MonsterEventInfoTriggerStat', triggerEnum: 'MonsterEventTriggerType' },
  };

  // The settings each trigger uses (from the server's trigger checks).
  const TRIGGER_FIELDS = {
    Dawn: [], Day: [], Dusk: [], Night: [],
    PlayerEnter: ['map', 'region', 'instance'], PlayerLeave: ['map', 'region', 'instance'],
    PlayerDie: ['map', 'region', 'instance'], PlayerCommand: ['command', 'map', 'region', 'instance'],
    TimerMinute: ['timer'],
    MonsterDie: ['monster', 'dropSet', 'map', 'region', 'instance'], MonsterClear: ['monster', 'map', 'region', 'instance'],
  };
  // The settings each action uses (from the server's actions); restrict = only the player who set it off.
  const ACTION_FIELDS = {
    MonsterSpawn: ['monster', 'respawn', 'map', 'region', 'instance'],
    MonsterPlayerSpawn: ['monster', 'map', 'region', 'instance', 'restrict'],
    MonsterBuffAdd: ['buff', 'monster', 'map', 'region', 'instance', 'restrict', 'stats'],
    MonsterBuffRemove: ['buff', 'monster', 'map', 'region', 'instance', 'restrict'],
    PlayerMessage: ['message', 'map', 'region', 'instance', 'restrict'],
    PlayerTeleport: ['map', 'region', 'instance', 'restrict'],
    PlayerEscape: ['map', 'instance', 'restrict'],
    PlayerBuffAdd: ['buff', 'map', 'region', 'instance', 'restrict', 'stats'],
    PlayerBuffRemove: ['buff', 'map', 'region', 'instance', 'restrict'],
    TimerStart: ['timer'], TimerStop: ['timer'], TimerReset: ['timer'],
    ItemDrop: ['item', 'map', 'region', 'instance', 'stats'],
    ItemGive: ['item', 'map', 'instance', 'restrict', 'stats'],
  };
  const WORLD_LACKS = ['TimerStart', 'TimerStop', 'TimerReset']; // timers belong to a player, group or guild

  let schemas = null, buffs = null;
  async function load() {
    if (schemas) return;
    schemas = {};
    for (const kind of Object.values(TYPES))
      for (const ty of [kind.info, kind.trigger, kind.action, kind.stat]) schemas[ty] = await schema(ty);
    buffs = (await Api.get('api/lookup/buffs')).all;
  }

  // Shows or hides each setting of a row by the chosen type; fields: name -> cell.
  function showFields(cells, used) { for (const [name, c] of Object.entries(cells)) c.hidden = !used.includes(name); }

  // open(kind, index or null, root, done): the editor in a pop-up; done() after a save or delete.
  async function open(kind, index, dialogHost, done) {
    const T = TYPES[kind];
    const editor = dialogHost.panel;
    editor.textContent = '';
    editor.hidden = false;
    let info = { MaxValue: 1 }, triggers = [], actions = [], stats = {};
    try {
      await load();
      if (index != null) {
        info = (await Api.get('api/db/' + T.info + '/' + index)).row;
        triggers = await allRows(T.trigger, 'Event:' + index);
        actions = await allRows(T.action, 'Event:' + index);
        for (const a of actions) stats[a.index] = await allRows(T.stat, 'Action:' + a.index);
      }
    } catch (err) { editor.appendChild(el('p', 'action-result error', Api.errorText(err))); return; }

    editor.appendChild(el('h2', null, (index != null ? t('ee.editTitle', { name: info.Description || '#' + index }) : t('ee.new')) + ' · ' + t('evt.' + kind)));
    editor.appendChild(el('p', 'muted small', t('ee.how')));

    const basic = el('div', 'db-form');
    const field = (label, node, hint) => { const w = el('div', 'db-field'); w.append(el('label', null, label), node); if (hint) w.appendChild(el('small', 'muted', hint)); basic.appendChild(w); };
    const desc = text(info.Description, t('ee.descHint'));
    field(t('ee.desc'), desc);
    let tracking = null;
    if (kind !== 'world') {
      tracking = selectOf('EventTrackingType', schemas[T.info].TrackingType.values, info.TrackingType || 'Player');
      field(t('ee.tracking'), tracking, t('ee.trackingHint'));
    }
    const maxValue = num(info.MaxValue ?? 1, 1);
    field(t('ee.maxValue'), maxValue, t('ee.maxValueHint'));
    const reset = check(t('ee.resetWhenMax'), info.ResetWhenMax);
    basic.appendChild(reset.label);
    editor.appendChild(basic);

    const place = r => ({
      map: refPicker('MapInfo', r.MapParameter1, t('act.anyMap')),
      region: refPicker('MapRegion', r.RegionParameter1, t('q.regionSearch')),
      instance: refPicker('InstanceInfo', r.InstanceParameter1, t('ee.instanceHint')),
    });

    // Triggers.
    const trigSec = el('section', 'act-section'); trigSec.appendChild(el('h4', null, t('ee.triggers')));
    trigSec.appendChild(el('p', 'muted small', t('ee.triggersHint.' + kind)));
    const trigRows = rows(trigSec, triggers, r => {
      const type = selectOf(T.triggerEnum, schemas[T.trigger].Type.values, r.Type);
      const value = num(r.Value ?? 1), maxTriggers = num(r.MaxTriggers ?? 0, 0);
      const p = place(r);
      const command = text(r.StringParameter1, t('ee.commandHint')), timer = text(r.StringParameter1, t('ee.timerHint'));
      const monster = kind === 'monster' ? refPicker('MonsterInfo', r.Monster, t('ply.monster')) : null;
      const dropSet = kind === 'monster' ? num(r.DropSet ?? 0, 0) : null;
      const cells = {
        command: cell(t('ee.command'), command), timer: cell(t('ee.timer'), timer),
        monster: cell(t('ply.monster'), monster ? monster.node : el('span')), dropSet: cell(t('ee.dropSet'), dropSet || el('span')),
        map: cell(t('ply.map'), p.map.node), region: cell(t('q.region'), p.region.node), instance: cell(t('ee.instance'), p.instance.node),
      };
      const node = el('div', 'act-fields');
      node.append(cell(t('ee.when'), type), cell(t('ee.adds'), value), cell(t('ee.maxTriggers'), maxTriggers), ...Object.values(cells));
      const sync = () => showFields(cells, TRIGGER_FIELDS[type.value] || []);
      type.addEventListener('change', sync); sync();
      return {
        node, values: () => {
          const used = TRIGGER_FIELDS[type.value] || [];
          const v = { Type: type.value, Value: Number(value.value) || 0, MaxTriggers: Number(maxTriggers.value) || 0,
            StringParameter1: used.includes('command') ? command.value.trim() : used.includes('timer') ? timer.value.trim() : '',
            MapParameter1: used.includes('map') ? p.map.value() : null, RegionParameter1: used.includes('region') ? p.region.value() : null,
            InstanceParameter1: used.includes('instance') ? p.instance.value() : null };
          if (kind === 'monster') { v.Monster = used.includes('monster') ? monster.value() : null; v.DropSet = used.includes('dropSet') ? Number(dropSet.value) || 0 : 0; }
          return v;
        },
      };
    }, t('ee.addTrigger'));
    editor.appendChild(trigSec);

    // Actions.
    const actSec = el('section', 'act-section'); actSec.appendChild(el('h4', null, t('ee.actions')));
    actSec.appendChild(el('p', 'muted small', t('ee.actionsHint')));
    const actionTypes = schemas[T.action].Type.values.filter(v => kind !== 'world' || !WORLD_LACKS.includes(v));
    const statNames = schemas[T.stat].Stat.values;
    const actRows = rows(actSec, actions, r => {
      const type = selectOf('EventActionType', actionTypes, r.Type);
      const at = num(r.TriggerValue ?? 1, 0);
      const restrict = check(t('ee.restrict'), r.Restrict);
      const p = place(r);
      const monster = refPicker('MonsterInfo', r.MonsterParameter1, t('ply.monster'));
      const respawn = refPicker('RespawnInfo', r.RespawnParameter1, t('ee.respawnHint'));
      const item = refPicker('ItemInfo', r.ItemParameter1, t('mail.item'));
      const buff = selectOf('BuffType', buffs, r.StringParameter1);
      const message = text(r.StringParameter1, t('ee.messageHint')); message.classList.add('wide');
      const timer = text(r.StringParameter1, t('ee.timerHint'));
      const statBox = el('div', 'q-details');
      statBox.appendChild(el('small', 'muted', t('ee.stats')));
      const statRows = rows(statBox, stats[r.index], s => {
        const stat = selectOf('Stat', statNames, s.Stat);
        const amount = num(s.Amount ?? 1);
        const line = el('div', 'act-fields'); line.append(cell(t('ee.stat'), stat), cell(t('act.amount'), amount));
        return { node: line, values: () => ({ Stat: stat.value, Amount: Number(amount.value) || 0 }) };
      }, t('ee.addStat'));
      const cells = {
        buff: cell(t('ee.buff'), buff), message: cell(t('ee.message'), message), timer: cell(t('ee.timer'), timer),
        monster: cell(t('ply.monster'), monster.node), respawn: cell(t('ee.respawn'), respawn.node), item: cell(t('mail.item'), item.node),
        map: cell(t('ply.map'), p.map.node), region: cell(t('q.region'), p.region.node), instance: cell(t('ee.instance'), p.instance.node),
        restrict: restrict.label, stats: statBox,
      };
      const node = el('div', 'act-fields q-task');
      node.append(cell(t('ee.do'), type), cell(t('ee.at'), at), ...Object.values(cells));
      const sync = () => showFields(cells, ACTION_FIELDS[type.value] || []);
      type.addEventListener('change', sync); sync();
      return {
        node, stats: statRows, uses: f => (ACTION_FIELDS[type.value] || []).includes(f),
        values: () => {
          const used = ACTION_FIELDS[type.value] || [];
          const has = f => used.includes(f);
          return { Type: type.value, TriggerValue: Number(at.value) || 0, Restrict: has('restrict') && restrict.box.checked,
            StringParameter1: has('buff') ? buff.value : has('message') ? message.value : has('timer') ? timer.value.trim() : '',
            MonsterParameter1: has('monster') ? monster.value() : null, RespawnParameter1: has('respawn') ? respawn.value() : null,
            ItemParameter1: has('item') ? item.value() : null, MapParameter1: has('map') ? p.map.value() : null,
            RegionParameter1: has('region') ? p.region.value() : null, InstanceParameter1: has('instance') ? p.instance.value() : null };
        },
      };
    }, t('ee.addAction'));
    editor.appendChild(actSec);

    const msg = el('p', 'action-result');
    const save = button(t('q.save'), 'btn btn-primary');
    save.addEventListener('click', async () => {
      msg.classList.remove('error'); msg.textContent = t('q.saving'); save.disabled = true;
      try {
        const values = { Description: desc.value.trim(), MaxValue: Number(maxValue.value) || 1, ResetWhenMax: reset.box.checked };
        if (tracking) values.TrackingType = tracking.value;
        if (!values.Description) throw new Error(t('ee.needDesc'));
        let ei = index;
        if (ei == null) ei = (await Api.post('api/db/' + T.info, { values })).row.index;
        else await Api.put('api/db/' + T.info + '/' + ei, { values });
        // A monster event is found through the monster that dies: a trigger without one never fires.
        if (kind === 'monster' && trigRows.items.some(it => !it.removed && it.values().Monster == null)) throw new Error(t('ee.needMonster'));
        await saveRows(T.trigger, trigRows.items, { Event: ei }, null, schemas[T.trigger]);
        await saveRows(T.action, actRows.items, { Event: ei }, async it => {
          // Stats only count for buff and item actions; another type drops them.
          if (!it.uses('stats')) for (const s of it.stats.items) s.removed = true;
          await saveRows(T.stat, it.stats.items, { Action: it.index }, null, schemas[T.stat]);
        }, schemas[T.action]);
        const saved = await Api.post('api/db/save', {});
        const h = saved.hot || {};
        const later = (h.restart || []).map(r => t('q.restartReason', { type: r.type, n: r.count }));
        msg.textContent = h.worldRunning === false ? t('q.savedStopped') : later.length ? t('q.savedPartly', { list: later.join('、') }) : t('q.saved');
        index = ei;
        if (done) done();
      } catch (err) { msg.classList.add('error'); msg.textContent = Api.errorText(err); }
      finally { save.disabled = false; }
    });
    const buttons = el('div', 'button-row'); buttons.append(save);
    if (index != null) {
      buttons.append(confirmClick(button(t('ee.delete'), 'btn btn-danger'), async () => {
        try {
          await Api.del('api/db/' + T.info + '/' + index + '?cascade=true');
          await Api.post('api/db/save', {});
          editor.hidden = true;
          if (done) done();
        } catch (err) { msg.classList.add('error'); msg.textContent = Api.errorText(err); }
      }));
    }
    const foot = el('div', 'dialog-actions'); foot.append(buttons, msg); // stays at the bottom of the pop-up
    editor.append(foot);
  }

  // host(root): the pop-up the editor shows in, put into the page once.
  function host(root) {
    const panel = el('div', 'act-editor'); panel.hidden = true;
    root.appendChild(Ui.asDialog(panel));
    return { panel };
  }

  window.EventEditor = { open, host };
})();
