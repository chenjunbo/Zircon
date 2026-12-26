// Usage: node Tests/PageChecks/eventedit-check.js <web admin token> ServerCore/wwwroot   (a local server on 127.0.0.1:7090,
// world running; get a token by logging in to the web admin). Writes nothing: edits are discarded, the save is faked.
// Drives ServerCore/wwwroot/js/eventedit.js + dbform.js with a minimal fake DOM against the local test server.
// Real GET/POST/PUT/DELETE go to /api/db (the server validates the fields); /api/db/save is faked and the editor
// session is discarded at the end, so nothing is written to System.db.
const fs = require('fs'), vm = require('vm');
const [, , token, wwwroot] = process.argv;
const base = 'http://127.0.0.1:7090/';
const log = [];

class N {
  constructor(tag) { this.tag = tag; this.children = []; this.listeners = {}; this.hidden = false; this._value = ''; this.textContent = ''; this.attrs = {}; this.parent = null;
    this.classList = { add() {}, remove() {}, toggle() {} }; }
  append(...xs) { for (const x of xs) { if (x && typeof x === 'object') { x.parent = this; this.children.push(x); } } }
  appendChild(x) { this.append(x); return x; }
  remove() { if (this.parent) this.parent.children = this.parent.children.filter(c => c !== this); }
  setAttribute(k, v) { this.attrs[k] = v; }
  addEventListener(t, f) { (this.listeners[t] ||= []).push(f); }
  fire(t) { for (const f of this.listeners[t] || []) f({}); }
  get value() { return this._value; }
  set value(v) { this._value = String(v); }
  set textContent(v) { this._text = v; if (v === '') this.children = []; }
  get textContent() { return this._text; }
  all() { const out = [this]; for (const c of this.children) out.push(...c.all()); return out; }
}
const el = (tag, cls, text) => { const n = new N(tag); if (text !== undefined) n.textContent = text; return n; };
const button = (label) => el('button', null, label);
async function call(method, path, body) {
  if (path === 'api/db/save') { log.push('SAVE'); return { hot: { worldRunning: true, restart: [] } }; }
  const r = await fetch(base + path, { method, headers: { Authorization: 'Bearer ' + token, 'Content-Type': 'application/json' }, body: body ? JSON.stringify(body) : undefined });
  const text = await r.text();
  if (method !== 'GET') log.push(method + ' ' + path.split('?')[0] + ' ' + r.status + (body ? ' ' + Object.keys(body.values || {}).join(',') : ''));
  if (!r.ok) { const e = new Error(path + ' ' + r.status + ' ' + text); throw e; }
  return text ? JSON.parse(text) : {};
}
const ctx = {
  console, fetch, setTimeout, clearTimeout,
  document: { createTextNode: t => el('#text', null, t) },
  I18n: { t: (k, v) => k + (v ? JSON.stringify(v) : ''), current: () => 'zh' },
  Names: new Proxy({}, { get: () => x => x }),
  DbNames: { value: (t, v) => v },
  Api: { get: p => call('GET', p), post: (p, b) => call('POST', p, b), put: (p, b) => call('PUT', p, b), del: p => call('DELETE', p), errorText: e => e.message },
  Ui: { el, button, confirmClick: (b, f) => { b.listeners.click = [f]; return b; }, asDialog: n => n,
        lookupInput: (path, ph) => { const i = el('input'); i.placeholder = ph; return { input: i, list: el('datalist') }; } },
};
ctx.window = ctx;
vm.createContext(ctx);
for (const f of ['js/dbform.js', 'js/eventedit.js']) vm.runInContext(fs.readFileSync(wwwroot + '/' + f, 'utf8'), ctx, { filename: f });

const find = (root, pred) => root.all().find(pred);
const btn = (root, label) => find(root, n => n.tag === 'button' && n.textContent === label);
const click = async (root, label) => { const b = btn(root, label); if (!b) throw new Error('no button ' + label); for (const f of b.listeners.click) await f({}); };
const msgOf = root => find(root, n => n.tag === 'p' && (n.textContent || '').match(/^(q\.saved|q\.saving|.*error|.*\d{3}|ee\.)/) && n !== undefined);
const wait = ms => new Promise(r => setTimeout(r, ms));
let failures = 0;
const check = (ok, what) => { console.log((ok ? 'ok   ' : 'FAIL ') + what); if (!ok) failures++; };
const resultText = root => { const ps = root.all().filter(n => n.tag === 'p'); return ps[ps.length - 1].textContent; };
const sections = root => root.all().filter(n => n.tag === 'section');
const selects = node => node.all().filter(n => n.tag === 'select');
const setSelect = (s, v) => { s.value = v; s.fire('change'); };

(async () => {
  try {
    // World event: one Dawn trigger, one message action.
    let host = { panel: el('div') };
    await ctx.EventEditor.open('world', null, host, () => {});
    let p = host.panel;
    find(p, n => n.tag === 'input' && n.placeholder === 'ee.descHint').value = 'Node World Event';
    await click(sections(p)[0], 'ee.addTrigger');
    await click(sections(p)[1], 'ee.addAction');
    const act = selects(sections(p)[1]);
    setSelect(act[0], 'PlayerMessage');
    find(sections(p)[1], n => n.tag === 'input' && n.placeholder === 'ee.messageHint').value = '黎明到了';
    log.length = 0;
    await click(p, 'q.save'); await wait(50);
    check(resultText(p) === 'q.saved', 'world event with a Dawn trigger and a message saves (' + resultText(p).slice(0, 160) + ')');
    console.log('   ' + log.join('\n   '));
    // Remove the trigger, save twice.
    await click(sections(p)[0], '×'); log.length = 0;
    await click(p, 'q.save'); await wait(50);
    const first = resultText(p);
    await click(p, 'q.save'); await wait(50);
    check(first === 'q.saved' && resultText(p) === 'q.saved', 'removing a trigger then saving twice works (' + resultText(p).slice(0, 160) + ')');

    // Monster event: MonsterClear trigger without a monster is refused; with a monster it saves.
    host = { panel: el('div') };
    await ctx.EventEditor.open('monster', null, host, () => {});
    p = host.panel;
    find(p, n => n.tag === 'input' && n.placeholder === 'ee.descHint').value = 'Node Monster Event';
    await click(sections(p)[0], 'ee.addTrigger');
    setSelect(selects(sections(p)[0])[0], 'MonsterClear');
    await click(p, 'q.save'); await wait(50);
    check(resultText(p) === 'ee.needMonster', 'a monster trigger without a monster is refused (' + resultText(p) + ')');
    const mob = (await call('GET', 'api/db/MonsterInfo/lookup?q=Hen'))[0] || (await call('GET', 'api/db/MonsterInfo?pageSize=1')).items[0];
    const mi = find(sections(p)[0], n => n.tag === 'input' && n.placeholder === 'ply.monster');
    mi.value = '#' + mob.index + ' ' + mob.label; mi.fire('change');
    log.length = 0;
    await click(p, 'q.save'); await wait(50);
    check(resultText(p) === 'q.saved', 'monster event with a MonsterClear trigger and its monster saves (' + resultText(p).slice(0, 160) + ')');
    console.log('   ' + log.join('\n   '));
  } catch (e) { console.log('FAIL exception ' + e.stack); failures++; }
  finally {
    try { await call('POST', 'api/db/discard', {}); console.log('discarded editor changes'); } catch (e) { console.log('discard failed: ' + e.message); failures++; }
  }
  console.log(failures ? failures + ' failed' : 'all passed');
})();
