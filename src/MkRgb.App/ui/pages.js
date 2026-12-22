import { Stage } from './stage.js';
import { furnish } from './lights.js';
import { S, on, call, run, h, icon, btn, slider, toggle, select, toast, menu, confirm, dialog, clone, deviceName, sensorName, effect, sceneNow, gradient, reading, real, format, pickFile, canvas2d, reduced } from './core.js';
import { edit, wheel } from './lights.js';

const page = (root, ...kids) => { const p = h('div.page', {}, h('div.in', {}, ...kids)); root.append(p); return p; };
const top = (title, text, ...actions) => h('div.top', {}, h('div', {}, h('h1', {}, title), text && h('p', {}, text)), ...actions);
const busyIn = el => el.contains(document.activeElement) && ['INPUT', 'SELECT'].includes(document.activeElement.tagName);
/** Redraws a region only when what it shows has changed, and never while you type in it. */
function region(el, key, build) { let last; const go = (force) => { const k = JSON.stringify(key()); if (!force && (k === last || busyIn(el))) return; last = k; const p = el.closest('.page'), y = p?.scrollTop; el.replaceChildren(...[build()].flat().filter(Boolean)); if (p) p.scrollTop = y; }; go(true); return go; }
const set = v => { Object.assign(S.settings, v); return run('set', v); };

// ---- Scenes ----
/** One 3D view that photographs your PC in every scene, a few cards at a time, with the real colors. */
class Gallery {
  constructor() {
    this.cards = new Map(); this.rgb = null; this.order = 0; this.per = 3; this.turn = 0;
    try { this.stage = new Stage(document.createElement('canvas'), { bare: true }); this.stage.size(...SHOT); } catch { this.stage = null; }
    this.seen = new IntersectionObserver(list => { for (const e of list) { const c = this.cards.get(e.target.dataset.id); if (c) c.visible = e.isIntersecting; } }, { rootMargin: '80px' });
    this.off = on('scenes', p => { this.rgb = p; }); this.tick = this.tick.bind(this); this.wake = () => { document.hidden ? this.live = false : this.refresh(); };
    document.addEventListener('visibilitychange', this.wake);
  }
  /** The picture for one card. Cards are redrawn on every change, but their pictures stay. */
  picture(id) {
    let c = this.cards.get(id); if (c) return c.canvas;
    const canvas = h('canvas', { width: SHOT[0], height: SHOT[1], 'data-id': id, 'aria-hidden': true }); c = { canvas, to: canvas.getContext('2d', { alpha: false }), yaw: HOME_YAW, aim: HOME_YAW, near: 11.7, close: 11.7, visible: true, drawn: 0 };
    this.cards.set(id, c); this.seen.observe(canvas); return canvas;
  }
  hover(id, x) { const c = this.cards.get(id); if (!c) return; this.over = x == null ? null : id; c.aim = HOME_YAW + (x == null ? 0 : (x - .5) * 1.1); c.close = x == null ? 11.7 : 10; }
  /** Asks the engine for the scenes as they are now. */
  refresh() {
    if (!this.stage) return; const ids = S.settings.scenes.map(s => s.id), key = JSON.stringify([S.settings.scenes, S.settings.devices, S.devices.map(d => [d.id, d.ledCount])]);
    for (const [id, c] of this.cards) if (!ids.includes(id)) { this.seen.unobserve(c.canvas); this.cards.delete(id); }
    if (this.live && key === this.key) return; this.key = key; this.ids = ids; furnish(this.stage); for (const c of this.cards.values()) c.drawn = 0;
    if (!this.live) { this.live = true; requestAnimationFrame(this.tick); } call('previews', { scenes: true }).catch(() => { });
  }
  tick(now) {
    if (!this.live) return; requestAnimationFrame(this.tick);
    const gap = now - (this.last ?? now - 16); const waiting = this.ids.some(id => { const c = this.cards.get(id); return c?.visible && !c.drawn; }); if (gap < (S.calm && !waiting ? 95 : 15.5)) return; this.last = now; const leds = S.devices.reduce((n, d) => n + d.ledCount, 0) * 3;
    if (!leds || this.rgb?.length !== leds * this.ids.length) return;
    // Slower graphics cards get fewer pictures at a time, never a slower page.
    this.slow = (this.slow ?? 0) * .95 + (gap > 24 && !S.calm ? .05 : 0); if (this.slow > .5 && this.per > 1) { this.per--; this.slow = 0; }
    const calm = reduced(), dt = Math.min(gap / 1000, .05); if (!calm) this.turn -= dt * 5;
    const shown = this.ids.filter(id => this.cards.get(id)?.visible), todo = new Set(this.over && shown.includes(this.over) ? [this.over] : []); for (let i = 0; i < shown.length && todo.size < this.per; i++) todo.add(shown[this.order++ % shown.length]);
    for (const id of todo) {
      const c = this.cards.get(id), i = this.ids.indexOf(id); if (calm && c.drawn > 2) continue; const e = Math.min(.1, (now - (c.at ?? now - 16)) / 1000), k = calm ? 1 : 1 - Math.exp(-6 * e); c.at = now;
      c.yaw += (c.aim - c.yaw) * k; c.near += (c.close - c.near) * k;
      c.to.drawImage(this.stage.shoot(this.rgb.subarray(i * leds, (i + 1) * leds), c.yaw, .13, c.near, this.turn), 0, 0); if (!c.drawn++) c.canvas.classList.add('on');
    }
  }
  close() { this.live = false; this.off(); this.seen.disconnect(); document.removeEventListener('visibilitychange', this.wake); this.stage?.dispose(); call('previews', { scenes: false }).catch(() => { }); }
}
const SHOT = [576, 360], HOME_YAW = .52;
/** A random effect in colors that suit each other: neighbors, opposites or thirds on the color wheel. */
async function surprise() {
  const any = a => a[Math.random() * a.length | 0], hue = Math.random() * 360, steps = any([[0, 28, 56], [0, 180], [0, 120, 240], [0, 35, 190], [0, 150, 210]]);
  const hex = d => { const f = n => { const k = (n + d / 30) % 12; return Math.round(255 * (.52 - .48 * Math.max(-1, Math.min(k - 3, 9 - k, 1)))).toString(16).padStart(2, '0'); }; return ('#' + f(0) + f(8) + f(4)).toUpperCase(); };
  const e = any(S.effects.filter(e => e.group !== 'Live' && !['solid', 'lightning'].includes(e.id))), colors = e.colors.length ? steps.map(s => hex((hue + s) % 360)) : [];
  const base = { ...clone(sceneNow().layers[0]), id: Math.random().toString(16).slice(2, 14).padEnd(12, '0'), effect: e.id, colors, speed: .25 + Math.random() * .45, brightness: 1, scale: 1, span: Math.random() < .6, source: '', opacity: 1, maskStart: 0, maskEnd: 1, hidden: false };
  const name = any(['Lucky', 'Neon', 'Velvet', 'Electric', 'Midnight', 'Candy', 'Solar', 'Frozen', 'Cosmic', 'Wild']) + ' ' + e.name.toLowerCase();
  const id = await run('scene.add', { scene: { name, layers: [base], own: {}, paint: {} } }); if (id) toast(`Made “${name}”.`, '', ['Try another', async () => { await run('scene.remove', { id }); surprise(); }]);
}
export function mountScenes(root) {
  const gallery = new Gallery(); window.__gallery = gallery; let held = null;
  const sort = ids => { held = null; S.settings.scenes.sort((a, b) => ids.indexOf(a.id) - ids.indexOf(b.id)); run('scene.order', { ids }); };
  const shift = (n, by) => { const ids = S.settings.scenes.map(s => s.id); ids.splice(n + by, 0, ids.splice(n, 1)[0]); sort(ids); cards(true); };
  const grid = h('div.grid.looks'), list = h('div.card', { style: { marginTop: '22px' } });
  page(root, top('Scenes', 'A scene is a complete look for your PC. Click one to use it.', btn('Import', async () => { const t = await pickFile('.json'); if (t && await run('scene.add', { scene: t })) toast('Scene added.'); }, { ic: 'open' }), btn('Surprise me', surprise, { ic: 'shuffle' }), btn('New scene', async () => { await run('scene.add', { name: 'New scene' }); location.hash = 'lights'; }, { ic: 'plus', cls: 'go' })), grid, list);
  const cards = region(grid, () => [S.settings.scenes, S.active], () => S.settings.scenes.map((s, n) => h('div.scene' + (s.id === S.active ? '.on' : ''), { style: { '--n': n }, 'data-id': s.id, draggable: true, ondragstart: e => { held = s.id; e.dataTransfer.effectAllowed = 'move'; e.currentTarget.classList.add('held'); }, ondragend: () => { held = null; cards(true); }, ondragover: e => { if (!held || held === s.id) return; e.preventDefault(); const from = grid.querySelector('.held'), r = e.currentTarget.getBoundingClientRect(); e.currentTarget[e.clientX > r.left + r.width / 2 ? 'after' : 'before'](from); }, ondrop: e => { e.preventDefault(); sort([...grid.children].map(c => c.dataset.id)); } },
    h('button.face', { 'aria-label': 'Use ' + s.name, onclick: () => run('scene.use', { id: s.id }), onpointermove: e => { const r = e.currentTarget.getBoundingClientRect(); gallery.hover(s.id, (e.clientX - r.left) / r.width); }, onpointerleave: () => gallery.hover(s.id, null) }, gallery.stage ? gallery.picture(s.id) : h('i', { style: { background: gradient(s.layers[0].colors) } }), s.id === S.active && h('span.badge', {}, 'On now')),
    h('div.foot', {}, h('b.cut', {}, s.name), btn('', e => menu(e.currentTarget, [
      ['Edit', 'edit', async () => { await run('scene.use', { id: s.id }); location.hash = 'lights'; }],
      ['Make a copy', 'copy', () => run('scene.add', { scene: s, name: (s.name + ' copy').slice(0, 80) })],
      n > 0 && ['Move earlier', 'up', () => shift(n, -1)], n < S.settings.scenes.length - 1 && ['Move later', 'down', () => shift(n, 1)],
      ['Save to a file', 'save', async () => { const p = await run('scene.export', { id: s.id }); if (p) toast('Saved to ' + p); }],
      S.settings.scenes.length > 1 && ['Delete', 'trash', async () => { await call('scene.remove', { id: s.id }).then(() => toast(`Deleted “${s.name}”.`, '', ['Undo', () => run('scene.add', { scene: s })]), e => toast(e.message, 'bad')); }, 'bad']]), { ic: 'more', cls: 'sm sq quiet', title: 'More for ' + s.name })))));
  const play = region(list, () => [S.settings.playlist, S.settings.playlistOn, S.settings.playlistMinutes, S.settings.scenes.map(s => [s.id, s.name])], () => [h('div.row', {}, h('div.grow', {}, h('h2', {}, 'Change scenes automatically'), h('p', { style: { marginTop: '5px' } }, 'Moves through the scenes you tick.')), toggle(S.settings.playlistOn, v => { if (v && S.settings.playlist.length < 2) S.settings.playlist = S.settings.scenes.map(s => s.id); set({ playlistOn: v, playlist: S.settings.playlist }); play(true); }, 'Change scenes automatically')),
    S.settings.playlistOn && h('div.stack', { style: { marginTop: '16px' } }, h('div.chips', { style: { margin: 0 } }, S.settings.scenes.map(s => h('button.chip', { 'aria-pressed': S.settings.playlist.includes(s.id), onclick: () => { const p = S.settings.playlist; set({ playlist: p.includes(s.id) ? p.filter(x => x !== s.id) : [...p, s.id] }); play(true); } }, h('i', { style: { background: gradient(s.layers[0].colors) } }), s.name))), h('div', { style: { maxWidth: '340px' } }, slider('Every', S.settings.playlistMinutes, { min: 1, max: 120, step: 1, show: v => v + ' min', done: v => set({ playlistMinutes: v }) })))]);
  gallery.refresh(); const stop = on('state', () => { cards(); play(); gallery.refresh(); });
  return () => { stop(); gallery.close(); };
}

// ---- Devices ----
const FANS = [['Fan with 8 lights', 8], ['Fan with 12 lights', 12], ['Fan with 16 lights', 16], ['Fan with 18 lights', 18], ['Fan with 20 lights', 20], ['Fan with 24 lights', 24], ['Fan with 32 lights', 32]];
function setUpHeader(d, z) {
  let kind = 'fan', each = 16, many = 1, exact = z.count || 30;
  dialog(close => {
    const body = h('div.stack'), total = () => kind === 'fan' ? each * many : kind === 'strip' ? exact : 0;
    const draw = () => body.replaceChildren(h('div.seg', {}, [['fan', 'Fans'], ['strip', 'Light strip or other'], ['none', 'Nothing']].map(([k, t]) => h('button', { 'aria-pressed': kind === k, onclick: () => { kind = k; draw(); } }, t))),
      ...(kind === 'fan' ? [h('div.row.wrap', {}, select(String(each), FANS.map(([t, n]) => [String(n), t]), v => { each = +v; draw(); }, 'Kind of fan'), h('span', {}, 'How many?'), num(many, 1, 10, v => { many = v; note.textContent = say(); }))] : kind === 'strip' ? [h('div.row', {}, h('span', {}, 'Number of lights'), num(exact, 1, z.maximum, v => { exact = v; note.textContent = say(); }))] : []), note);
    const say = () => total() > z.maximum ? `That is ${total()} lights, but this header can only drive ${z.maximum}.` : kind === 'none' ? 'This header stays off.' : `${total()} lights in total. If some stay dark or the pattern looks cut off, come back and try another number.`;
    const note = h('p', {}, say()); draw();
    return [h('h2', {}, `What is plugged into ${z.name}?`), h('p', { style: { marginBottom: '16px' } }, 'The box or product page usually lists how many LEDs it has.'), body, h('div.acts', {}, btn('Cancel', close), btn('Save', async e => { const b = e.currentTarget; if (total() > z.maximum) return; b.disabled = true; try { await call('zone', { id: d.id, zone: z.id, count: total(), fans: kind === 'fan' ? many : 0 }); close(); toast('Saved. The lights on it should be on now.'); } catch (x) { toast(x.message, 'bad'); b.disabled = false; } }, { cls: 'go' }))];
  });
}
function num(v, min, max, change) { const i = h('input', { value: v }); i.type = 'number'; i.min = min; i.max = max; i.value = v; i.oninput = () => { const n = Math.round(+i.value); if (n >= min && n <= max) change(n); }; i.onblur = () => { i.value = Math.max(min, Math.min(max, Math.round(+i.value) || min)); change(+i.value); }; return i; }
export function mountDevices(root) {
  let brush = S.settings.recentColors[0] ?? '#FF7A2E', painting = null;
  const notes = h('div'), list = h('div.grid', { style: { gridTemplateColumns: 'repeat(auto-fill,minmax(420px,1fr))', alignItems: 'start' } });
  page(root, top('Devices', 'Everything with lights that MK RGB can reach.', btn('Look again', () => run('scan'), { ic: 'find' })), notes, list);
  const warn = region(notes, () => [S.notes, S.phase, S.message, S.driver, S.service, S.simulated, S.devices.length], () => [
    S.simulated && h('div.note', {}, 'These devices are simulated. Nothing is sent to real hardware.'),
    !S.driver && h('div.note', {}, h('span.grow', {}, 'The PawnIO driver is missing. Memory and some motherboard lights need it.'), btn('Install driver', () => run('driver'), { cls: 'sm' })),
    ...S.notes.map(n => h('div.note', {}, n)),
    !S.devices.length && !S.unlit?.length && h('div.empty', {}, icon('devices'), h('h2', {}, ['scanning', 'starting', 'waking'].includes(S.phase) ? 'Looking for your lights…' : 'No lights found'), h('p', {}, S.phase === 'problem' ? S.message : 'Close other RGB apps such as iCUE, Armoury Crate or SignalRGB, then look again. Two apps can’t control the same lights.'))]);
  const draw = region(list, () => [S.devices, S.unlit, S.settings.devices, sceneNow().paint, painting, brush], () => [...S.devices, ...(S.unlit ?? [])].map((d, n, all) => {
    const cfg = S.settings.devices[d.id] ?? {}, paint = sceneNow().paint[d.id] ?? {}, lit = S.devices.includes(d);
    const name = h('input.name', { value: deviceName(d), 'aria-label': 'Device name', spellcheck: false, onchange: () => run('device', { id: d.id, name: name.value === d.name ? '' : name.value }), onkeydown: e => e.key === 'Enter' && name.blur() }); name.type = 'text';
    const move = by => { const ids = S.devices.map(x => x.id), i = ids.indexOf(d.id); [ids[i], ids[i + by]] = [ids[i + by], ids[i]]; run('device.order', { ids }); };
    return h('article.card.dev', { style: { '--n': n, gridRow: d.zones.filter(z => z.resizable).length > 1 ? 'span 3' : '' }, 'data-id': d.id }, h('div.row', {}, h('div.grow', {}, name, h('div', { style: { color: 'var(--faint)', fontSize: '12.5px' } }, `${d.ledCount} light${d.ledCount === 1 ? '' : 's'}`)),
      lit && btn('', () => run('identify', { id: d.id }), { ic: 'flash', cls: 'sq quiet', title: 'Flash this device' }),
      btn('', e => menu(e.currentTarget, [lit && ['Paint single lights', 'edit', () => { painting = painting === d.id ? null : d.id; draw(true); }], lit && n > 0 && ['Move earlier', 'up', () => move(-1)], lit && n < S.devices.length - 1 && ['Move later', 'down', () => move(1)], ['Fix wrong colors', 'lights', () => fixOrder(d)]]), { ic: 'more', cls: 'sq quiet', title: 'More for ' + deviceName(d) }), toggle(!cfg.off, v => run('device', { id: d.id, off: !v }), 'Lights on this device')),
      lit && d.ledCount <= 400 && h('div.leds', {}, Array.from({ length: d.ledCount }, (_, i) => h('button' + (paint[i] ? '.p' : ''), { 'aria-label': `Light ${i + 1}`, tabIndex: painting === d.id ? 0 : -1, onclick: () => { if (painting !== d.id) { painting = d.id; draw(true); return; } edit(s => { const p = s.paint[d.id] ??= {}; if (p[i] === brush) delete p[i]; else p[i] = brush; if (!Object.keys(p).length) delete s.paint[d.id]; }); draw(true); } }))),
      painting === d.id && h('div.stack', {}, h('p', {}, 'Pick a color, then click lights to paint them. Click a painted light again to clear it.'), wheel(brush, c => { brush = c; }), h('div.row', {}, btn('Clear all', () => { edit(s => { delete s.paint[d.id]; }); draw(true); }, { cls: 'sm', disabled: !Object.keys(paint).length }), btn('Done', () => { painting = null; draw(true); }, { cls: 'sm' }))),
      d.zones.filter(z => z.resizable).map(z => h('div.port', {}, h('div.grow', {}, z.name, h('br'), h('small', {}, z.count ? `${z.count} lights` + (cfg.fans?.[z.id] ? ` on ${cfg.fans[z.id]} fan${cfg.fans[z.id] > 1 ? 's' : ''}` : '') : cfg.zones?.[z.id] === 0 ? 'Marked as empty' : 'Not set up yet')), btn(z.count ? 'Change' : 'Set up', () => setUpHeader(d, z), { cls: z.count || cfg.zones?.[z.id] === 0 ? 'sm' : 'sm go' }))));
  }));
  const paintLeds = p => { for (const c of list.children) { const d = S.devices.find(x => x.id === c.dataset.id); const b = c.querySelector('.leds')?.children; if (!d || !b) continue; for (let i = 0; i < b.length; i++) { const k = (d.start + i) * 3; b[i].style.setProperty('--l', `${p[k]} ${p[k + 1]} ${p[k + 2]}`); } } };
  let last = 0; const stops = [on('state', () => { warn(); draw(); }), on('frame', p => { if (performance.now() - last > 45) { last = performance.now(); paintLeds(p); } })]; if (S.rgb) paintLeds(S.rgb);
  return () => stops.forEach(f => f());
}
function fixOrder(d) {
  dialog(close => {
    const orders = ['RGB', 'GRB', 'BGR', 'BRG', 'RBG', 'GBR'], now = S.settings.devices[d.id]?.colorOrder ?? 'RGB';
    return [h('h2', {}, 'Fix wrong colors'), h('p', { style: { marginBottom: '16px' } }, 'If red looks green or blue on this device, try each of these until its real colors match the app.'), h('div.seg', {}, orders.map(o => h('button', { 'aria-pressed': o === now, onclick: e => { for (const b of e.currentTarget.parentNode.children) b.setAttribute('aria-pressed', b === e.currentTarget); run('device', { id: d.id, colorOrder: o }); } }, o))), h('div.acts', {}, btn('Done', close, { cls: 'go' }))];
  });
}

// ---- Sensors ----
const LINES = ['var(--accent)', '#7cc4ff', '#8ee3a8', '#e6a4ff'];
export function mountSensors(root) {
  let chosen = [real('cpu') || S.sensors[0]?.id].filter(Boolean), hours = 1, data = [], hover = null, seq = 0, find = '';
  const find1 = (re, kind) => S.sensors.find(s => s.kind === kind && re.test(s.id + ' ' + s.name))?.id;
  const dials = h('div.dials'), chart = h('canvas'), legend = h('div.row.wrap', { style: { margin: '0 0 12px' } }), groups = h('div');
  call('watch', { on: true }).catch(() => { });
  const search = h('input', { placeholder: 'Find a sensor', 'aria-label': 'Find a sensor', oninput: () => { find = search.value.toLowerCase(); list(true); } }); search.type = 'text';
  const ranges = h('div.seg'), drawRanges = () => ranges.replaceChildren(...[[1 / 6, '10 min'], [1, '1 hour'], [6, '6 hours'], [24, '1 day'], [168, '7 days']].map(([v, t]) => h('button', { 'aria-pressed': v === hours, onclick: () => { hours = v; drawRanges(); load(); } }, t))); drawRanges();
  page(root, top('Sensors', 'What your PC is doing right now, and over the last week.', btn('Save as spreadsheet', async () => { toast('Writing your history. A full week can take a minute.'); const p = await run('history.export'); if (p) toast('Saved to ' + p); }, { ic: 'save' })), !S.service && S.values.length > 0 && h('div.note', {}, 'The hardware service is off, so some temperatures and fan speeds are missing.'), dials, h('div.card', {}, h('div.row.wrap', { style: { justifyContent: 'space-between' } }, legend, ranges), h('div.chart', {}, chart)), h('div.row', { style: { marginTop: '26px' } }, h('h2.grow', {}, 'All sensors'), search), groups);
  const main = () => { const p = S.settings.pinned.filter(id => S.index.has(id)); const d = [['cpu', 'Processor'], ['gpu', 'Graphics card'], [find1(/cpu.*Total/i, 'load'), 'Processor load'], [find1(/gpu-(nvidia|amd).*GPU Core/i, 'load') && (S.sensors.find(s => s.kind === 'load' && /gpu-nvidia.*load\/0$/.test(s.id))?.id ?? find1(/gpu.*GPU Core/i, 'load')), 'Graphics load']].filter(x => x[0] && real(x[0])).map(([id, n]) => [real(id), n]); return [...p.map(id => [id, sensorName(S.sensors[S.index.get(id)])]), ...d.filter(x => !p.includes(x[0]))].slice(0, Math.max(4, Math.ceil(p.length / 4) * 4)); };
  const cards = region(dials, () => [S.sensors.length, S.settings.pinned, S.settings.sensorNames, S.settings.fahrenheit], () => main().map(([id, name]) => h('button.dial', { 'data-id': id, onclick: () => { chosen = [id]; pick(); } }, h('div.cut', { style: { color: 'var(--soft)' } }, name), h('div.n'), h('canvas'))));
  const list = region(groups, () => [S.sensors, S.settings.sensorNames, S.settings.pinned, S.settings.alerts, S.settings.fahrenheit, S.hardware], () => S.hardware.map(d => [d, S.sensors.filter(s => s.deviceId === d.id && (!find || (sensorName(s) + d.name + s.kind).toLowerCase().includes(find)))]).filter(x => x[1].length).map(([d, ss]) => h('section.grp', {}, h('h3', {}, d.name), h('div.sens', {}, ss.map(s => { const pinned = S.settings.pinned.includes(s.id), bell = S.settings.alerts.some(a => a.sensorId === s.id); return h('div.row', { style: { gap: 0 } }, h('button.sen', { 'data-id': s.id, 'aria-pressed': chosen.includes(s.id), onclick: e => { if (e.ctrlKey || e.shiftKey) chosen = chosen.includes(s.id) ? chosen.filter(x => x !== s.id) : [...chosen, s.id].slice(-4); else chosen = [s.id]; if (!chosen.length) chosen = [s.id]; pick(); }, oncontextmenu: e => { e.preventDefault(); options(e.currentTarget, s); } }, h('span.grow.cut', {}, sensorName(s)), bell && h('span.pin.on', {}, icon('bell')), h('span.v'), h('span.pin' + (pinned ? '.on' : ''), { role: 'button', tabIndex: 0, title: 'Options', 'aria-label': 'Options for ' + sensorName(s), onclick: e => { e.stopPropagation(); options(e.currentTarget, s); }, onkeydown: e => { if (e.key === 'Enter') { e.stopPropagation(); options(e.currentTarget, s); } } }, icon(pinned ? 'pin' : 'more')))); })))));
  function options(anchor, s) {
    const p = S.settings.pinned, a = S.settings.alerts.find(a => a.sensorId === s.id);
    menu(anchor, [[p.includes(s.id) ? 'Remove from the top' : 'Show at the top', 'pin', () => set({ pinned: p.includes(s.id) ? p.filter(x => x !== s.id) : [...p, s.id] }).then(() => { cards(true); list(true); values(); })], ['Compare on the chart', 'sensors', () => { chosen = [...new Set([...chosen, s.id])].slice(-4); pick(); }],
      ['Rename', 'edit', () => dialog(close => { const i = h('input', { value: sensorName(s), maxLength: 60, style: { width: '100%' } }); i.type = 'text'; const ok = () => { const n = { ...S.settings.sensorNames }; if (i.value.trim() && i.value.trim() !== s.name) n[s.id] = i.value.trim(); else delete n[s.id]; set({ sensorNames: n }).then(() => { list(true); cards(true); values(); pick(); }); close(); }; i.onkeydown = e => e.key === 'Enter' && ok(); return [h('h2', {}, 'Rename sensor'), i, h('div.acts', {}, btn('Cancel', close), btn('Save', ok, { cls: 'go' }))]; })],
      ['Warn me…', 'bell', () => dialog(close => { const v = reading(s.id), i = num(a?.above ?? Math.round((v ?? 60) * 1.25), -1e6, 1e6, () => { }); i.step = 'any'; const others = S.settings.alerts.filter(x => x.sensorId !== s.id); const save = l => { set({ alerts: l }).then(() => { list(true); values(); }); close(); }; return [h('h2', {}, `Warn me about ${sensorName(s)}`), h('div.row', {}, 'When it goes above', i, format(s, 0).replace(/^[\d.,]+\s?/, '').replace('°F', '°C')), h('div.acts', {}, a && btn('Remove warning', () => save(others), { cls: 'bad' }), btn('Cancel', close), btn('Save', () => save([...others, { sensorId: s.id, above: +i.value, below: null, enabled: true }]), { cls: 'go' }))]; })]]);
  }
  function values() {
    for (const c of dials.children) { const s = S.sensors[S.index.get(c.dataset.id)]; if (!s) continue; const v = reading(s.id), m = format(s, v).match(/^(\S+)\s?(.*)$/); c.children[1].replaceChildren(m[1], h('small', {}, m[2])); spark(c.lastChild, S.trail.map(t => t.v[S.index.get(s.id)])); }
    for (const b of groups.querySelectorAll('.sen')) { const s = S.sensors[S.index.get(b.dataset.id)]; if (s) b.querySelector('.v').textContent = format(s, reading(s.id)); }
  }
  function spark(c, vs) { const [g, w, H] = canvas2d(c), ok = vs.filter(v => v != null); if (ok.length < 2) return; let lo = Math.min(...ok), hi = Math.max(...ok); const pad = Math.max((hi - lo) * .2, Math.abs(hi) * .03, .5); lo -= pad; hi += pad; const X = i => w - (vs.length - 1 - i) * (w / 60), Y = v => H - 3 - (v - lo) / (hi - lo) * (H - 10); const col = getComputedStyle(c).getPropertyValue('--lamp') && getComputedStyle(root).color; const acc = style('--accent'); g.beginPath(); vs.forEach((v, i) => v != null && g.lineTo(X(i), Y(v))); g.strokeStyle = acc; g.lineWidth = 2; g.lineJoin = 'round'; g.stroke(); g.lineTo(w, H); g.lineTo(X(0), H); const f = g.createLinearGradient(0, 0, 0, H); g.globalAlpha = .22; f.addColorStop(0, acc); f.addColorStop(1, 'transparent'); g.fillStyle = f; g.fill(); g.globalAlpha = 1; }
  const probe = h('i', { style: { display: 'none' } }); root.append(probe); const style = v => { probe.style.color = v.startsWith('--') ? `var(${v})` : v; return getComputedStyle(probe).color; };
  function pick() { for (const b of groups.querySelectorAll('.sen')) b.setAttribute('aria-pressed', chosen.includes(b.dataset.id)); load(); }
  async function load(quiet) { const n = ++seq, ids = [...chosen]; const got = await Promise.all(ids.map(id => call('history', { id, hours, points: 500 }).catch(() => []))); if (n !== seq) return; data = ids.map((id, i) => ({ id, points: got[i] })); names(); graph(); }
  const names = () => legend.replaceChildren(...data.map((d, i) => { const s = S.sensors[S.index.get(d.id)]; return s ? h('div.row', { style: { gap: '8px', marginRight: '10px' } }, h('span', { style: { width: '14px', height: '3px', borderRadius: '3px', background: LINES[i].replace('var(--accent)', 'var(--accent)') } }), h('h2', {}, sensorName(s)), h('span', { style: { color: 'var(--faint)' } }, S.hardware.find(x => x.id === s.deviceId)?.name)) : ''; }));
  function graph() {
    if (!chart.isConnected) return; const [g, w, H] = canvas2d(chart), L = 58, R = 10, B = 26, T = 10, to = Date.now(), from = to - hours * 36e5; g.font = '12px "Segoe UI Variable Text","Segoe UI"'; const all = data.flatMap(d => d.points); const faint = style('--faint');
    if (!all.length) { g.fillStyle = faint; g.textAlign = 'center'; g.fillText('No readings in this time yet', w / 2, H / 2); return; }
    let lo = Math.min(...all.map(p => p[1])), hi = Math.max(...all.map(p => p[3])); if (hi - lo < 1) { lo -= .5; hi += .5; } const q = (hi - lo) * .08; lo = lo >= 0 && lo - q < 0 ? 0 : lo - q; hi += q; const nice = [1, 2, 2.5, 5, 10].map(k => k * 10 ** Math.floor(Math.log10((hi - lo) / 4))).find(k => (hi - lo) / k <= 5) ?? (hi - lo) / 4;
    const X = t => L + (t - from) / (to - from) * (w - L - R), Y = v => T + (1 - (v - lo) / (hi - lo)) * (H - T - B), first = S.sensors[S.index.get(data[0].id)];
    g.textAlign = 'right'; g.textBaseline = 'middle'; for (let v = Math.ceil(lo / nice) * nice; v <= hi; v += nice) { g.strokeStyle = 'rgba(255,238,228,.07)'; g.beginPath(); g.moveTo(L, Y(v)); g.lineTo(w - R, Y(v)); g.stroke(); g.fillStyle = faint; g.fillText(format(first, v).replace(/\.0(?= )/, '').replace(/(\.\d*?)0+(?= V)/, '$1'), L - 8, Y(v)); }
    g.textBaseline = 'alphabetic'; for (let i = 0; i <= 5; i++) { const t = from + (to - from) * i / 5, d = new Date(t); g.textAlign = i === 0 ? 'left' : i === 5 ? 'right' : 'center'; g.fillText(i === 5 ? 'Now' : hours > 24 ? d.toLocaleDateString([], { weekday: 'short', day: 'numeric' }) : d.toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' }), X(t), H - 6); }
    const gap = Math.max(15e3, (to - from) / 500 * 2.6);
    data.forEach((d, i) => { const c = style(i ? LINES[i] : '--accent'), runs = []; let prev = -1e15; for (const p of d.points) { if (p[0] - prev > gap) runs.push([]); runs.at(-1).push(p); prev = p[0]; }
      for (const r of runs) { g.globalAlpha = .17; g.fillStyle = c; g.beginPath(); r.forEach(p => g.lineTo(X(p[0]), Y(p[3]))); r.toReversed().forEach(p => g.lineTo(X(p[0]), Y(p[1]))); g.fill(); g.globalAlpha = 1; g.strokeStyle = c; g.lineWidth = 2; g.lineJoin = 'round'; g.beginPath(); r.forEach(p => g.lineTo(X(p[0]), Y(p[2]))); if (r.length === 1) g.lineTo(X(r[0][0]) + 1.5, Y(r[0][2])); g.stroke(); } });
    if (hover != null && hover > L && hover < w - R) { const t = from + (hover - L) / (w - L - R) * (to - from), near = data.map(d => d.points.reduce((a, p) => !a || Math.abs(p[0] - t) < Math.abs(a[0] - t) ? p : a, null)); if (near[0] && Math.abs(near[0][0] - t) < gap * 3) { const x = X(near[0][0]); g.strokeStyle = 'rgba(255,238,228,.3)'; g.lineWidth = 1; g.beginPath(); g.moveTo(x, T); g.lineTo(x, H - B); g.stroke(); const when = new Date(near[0][0]).toLocaleString([], hours > 24 ? { weekday: 'short', hour: 'numeric', minute: '2-digit' } : { hour: 'numeric', minute: '2-digit', second: '2-digit' }), rows = data.map((d, i) => near[i] && format(S.sensors[S.index.get(d.id)], near[i][2]) + (near[i][3] - near[i][1] > .5 ? `  (${format(S.sensors[S.index.get(d.id)], near[i][1])} to ${format(S.sensors[S.index.get(d.id)], near[i][3])})` : '')); const W = Math.max(...[when, ...rows].map(r => g.measureText(r).width)) + 34, bx = Math.min(w - W - 4, x + 12), by = T + 4; g.fillStyle = '#2b262e'; g.beginPath(); g.roundRect(bx, by, W, 28 + rows.length * 19, 9); g.fill(); g.textAlign = 'left'; g.fillStyle = style('--soft'); g.fillText(when, bx + 11, by + 19); rows.forEach((r, i) => { g.fillStyle = style(i ? LINES[i] : '--accent'); g.fillRect(bx + 11, by + 32 + i * 19, 8, 3); g.fillStyle = style('--text'); g.fillText(r ?? '', bx + 25, by + 38 + i * 19); near[i] && (g.beginPath(), g.arc(X(near[i][0]), Y(near[i][2]), 4, 0, 7), g.fill()); }); } }
  }
  chart.onpointermove = e => { hover = e.offsetX; graph(); }; chart.onpointerleave = () => { hover = null; graph(); };
  let ticks = 0; const stops = [on('values', () => { values(); if (++ticks % (hours <= 1 ? 2 : 20) === 0) load(true); }), on('state', () => { cards(); list(); })], ro = new ResizeObserver(graph); ro.observe(chart); values(); load();
  return () => { stops.forEach(f => f()); ro.disconnect(); seq++; call('watch', { on: false }).catch(() => { }); };
}

// ---- Fans ----
const PRESETS = { Quiet: [[30, 30], [55, 35], [70, 65], [85, 100]], Balanced: [[30, 30], [50, 45], [70, 75], [85, 100]], Cool: [[30, 40], [50, 55], [70, 85], [85, 100]] };
export function mountFans(root) {
  let id = null, draft = null, busy = false, chosen = false; const listEl = h('div.fanl'), body = h('div');
  page(root, top('Fans', 'Your fans normally run on their built-in settings. Take over the ones you want.', btn('Give all fans back', () => confirm('Give all fans back?', 'Every fan returns to its built-in automatic control.', 'Give back', async () => { if (await run('fans.reset') !== undefined) toast('All fans are back on automatic.'); draft = null; draw(true); }), { ic: 'undo' })), h('div.fans', {}, listEl, body));
  const rpmOf = f => f.rpmSensorId ?? (() => { const n = f.id.replace('/control/', '/fan/'); return S.index.has(n) ? n : S.sensors.find(s => s.kind === 'fan' && s.deviceId === f.deviceId && s.name === f.name)?.id; })();
  const saved = f => S.settings.fans.find(p => p.channelId === f.id);
  const temps = () => [['cpu', 'Processor'], ['gpu', 'Graphics card'], ...S.sensors.filter(s => s.kind === 'temperature' && !/limit|resolution|warning|critical/i.test(s.name)).map(s => [s.id, `${sensorName(s)}, ${S.hardware.find(h => h.id === s.deviceId)?.name ?? ''}`])].filter(([v]) => real(v));
  const fresh = f => ({ channelId: f.id, enabled: false, manual: false, manualDuty: 60, sources: [{ sensorId: real(f.deviceId.includes('gpu') ? 'gpu' : 'cpu'), points: PRESETS.Balanced.map(([temperature, duty]) => ({ temperature, duty })) }], mix: 'maximum', mixTemperatures: false, minimum: 30, startDuty: 40, risePerSecond: 20, fallPerSecond: 5, hysteresis: 2, allowStop: false, calibrated: false, pump: f.pump });
  const fans = () => S.fans.filter(f => f.writable).map(f => ({ ...f, rpm: rpmOf(f) })).sort((a, b) => (reading(b.rpm) > 0) - (reading(a.rpm) > 0));
  const nameOf = f => S.settings.sensorNames[f.id] ?? f.name;
  const rotor = () => { const s = document.createElementNS('http://www.w3.org/2000/svg', 'svg'); s.setAttribute('viewBox', '0 0 36 36'); s.setAttribute('class', 'rotor'); s.innerHTML = `<circle cx="18" cy="18" r="16.500" fill="none" stroke="currentColor" stroke-opacity=".3" stroke-width="1.500"/><g fill="currentColor">${[0, 72, 144, 216, 288].map(a => `<path transform="rotate(${a} 18 18)" d="M18 15.500c-1-4 .5-9 4.500-10.500 2.500 3 1 8-3 11z"/>`).join('')}<circle cx="18" cy="18" r="3"/></g>`; s.g = s.querySelector('g'); s.a = 0; return s; };
  const rail = region(listEl, () => [S.fans, S.settings.fans, S.settings.sensorNames, id, fans().map(f => f.id)], () => fans().map(f => h('button.fanb', { 'aria-pressed': f.id === id, 'data-rpm': f.rpm, onclick: () => { chosen = true; id = f.id; draft = null; draw(true); rail(true); nums(); } }, rotor(), h('div.grow', {}, h('div.cut', {}, nameOf(f)), h('small')), saved(f)?.enabled && h('span.dot'))));
  function draw(force) {
    const f = fans().find(f => f.id === id) ?? fans()[0]; if (!f) { body.replaceChildren(h('div.card.empty', {}, icon('fans'), h('h2', {}, 'No fans to control'), h('p', {}, S.service ? 'Your motherboard isn’t sharing its fan controls.' : 'Fan control needs the hardware service. Run the MK RGB setup file to add it.'))); return; }
    if (id !== f.id) { id = f.id; rail(true); } draft ??= clone(saved(f) ?? fresh(f)); body.replaceChildren(S.calibrations[f.id] ? tune(f) : test(f));
  }
  function test(f) {
    let temp = draft.sources[0].sensorId, pump = f.pump, sure = false; const live = reading(f.rpm) > 0; const go = btn('Test this fan', start, { cls: 'go', disabled: true });
    async function start() { if (busy) return; busy = true; go.disabled = true; go.textContent = 'Testing. About 20 seconds…'; try { await call('fans.test', { channelId: f.id, rpmSensorId: f.rpm, temperatureSensorId: temp, isPump: pump, confirmed: true, testStop: false }); toast('This fan responds. You can set its speed now.'); } catch (e) { toast(e.message, 'bad'); } busy = false; draw(true); }
    return h('div.card.stack', {}, h('h2', {}, nameOf(f)), live ? h('p', {}, 'Before MK RGB controls a fan, it checks that the fan really answers. The fan goes to full speed, then slows down in steps while its temperature is watched. If anything looks wrong, it goes back to automatic.') : h('p', {}, 'Nothing is spinning here, so either no fan is plugged in or it has stopped because your PC is cool. A test needs a spinning fan.'),
      live && h('div.stack', {}, h('div.row.wrap', {}, 'Watch this temperature', select(temp, temps().map(([v, t]) => [real(v), t]).filter(([v], i, a) => a.findIndex(x => x[0] === v) === i), v => temp = v, 'Temperature to watch')), h('div.row', {}, toggle(pump, v => pump = v, 'This is a water pump'), 'This is a water pump, so never slow it much'), h('div.row', {}, toggle(false, v => { go.disabled = !v || !f.rpm; }, 'I checked'), 'I know which fan this is, and no other fan app is running'), h('div', {}, go)));
  }
  function tune(f) {
    const src = draft.sources[0], now = () => reading(src.sensorId), apply = btn('Apply', async () => { const policies = [...S.settings.fans.filter(p => p.channelId !== f.id), draft]; apply.disabled = true; try { await call('fans.apply', { policies }); toast(draft.enabled ? `${nameOf(f)} now follows your settings.` : `${nameOf(f)} is back on automatic.`); } catch (e) { toast(e.message, 'bad'); } apply.disabled = false; }, { cls: 'go' });
    const mode = !draft.enabled ? 'auto' : draft.manual ? 'fixed' : 'curve'; const pick = m => { draft.enabled = m !== 'auto'; draft.manual = m === 'fixed'; draw(true); };
    return h('div.card.stack', {}, h('div.row.wrap', {}, h('h2.grow', {}, nameOf(f)), h('div.seg', {}, [['auto', 'Automatic'], ['curve', 'By temperature'], ['fixed', 'Fixed speed']].map(([m, t]) => h('button', { 'aria-pressed': mode === m, onclick: () => pick(m) }, t))), apply),
      mode === 'auto' && h('p', {}, 'Your motherboard or graphics card decides the speed, as it did before MK RGB.'),
      mode === 'fixed' && h('div.stack', {}, slider('Speed', draft.manualDuty, { min: Math.ceil(S.calibrations[f.id].minimum), max: 100, step: 1, show: v => v + '%', input: v => draft.manualDuty = v }), h('p', {}, 'If the temperature gets too high, the fan still goes to full speed.')),
      mode === 'curve' && h('div.stack', {}, h('div.row.wrap', {}, 'Follow', select(src.sensorId, temps().map(([v, t]) => [real(v), t]).filter(([v], i, a) => a.findIndex(x => x[0] === v) === i), v => { src.sensorId = v; draw(true); }, 'Temperature'), h('div.grow'), h('div.seg', {}, Object.entries(PRESETS).map(([n, p]) => h('button', { 'aria-pressed': JSON.stringify(src.points.map(x => [x.temperature, x.duty])) === JSON.stringify(p), onclick: () => { src.points = p.map(([temperature, duty]) => ({ temperature, duty })); draw(true); } }, n)))), curve(src.points, now), h('p', {}, 'Drag the points. The last one stays at full speed by 85 °C to protect your PC.'),
        h('details', {}, h('summary', {}, 'How quickly it reacts'), h('div.stack', { style: { marginTop: '12px', maxWidth: '360px' } }, slider('Speeds up by', draft.risePerSecond, { min: 1, max: 50, step: 1, show: v => v + '% a second', input: v => draft.risePerSecond = v }), slider('Slows down by', draft.fallPerSecond, { min: 1, max: 50, step: 1, show: v => v + '% a second', input: v => draft.fallPerSecond = v }), slider('Ignore changes under', draft.hysteresis, { min: 0, max: 10, step: .5, show: v => v + ' °C', input: v => draft.hysteresis = v })))));
  }
  let mark = null;
  function curve(points, now) {
    const W = 760, H = 400, L = 46, B = 34, X = t => L + (t - 20) / 80 * (W - L - 14), Y = d => 12 + (1 - d / 100) * (H - B - 12), NS = 'http://www.w3.org/2000/svg', s = document.createElementNS(NS, 'svg'), el = (n, a, p = s) => { const e = document.createElementNS(NS, n); for (const k in a) e.setAttribute(k, a[k]); p.append(e); return e; };
    s.setAttribute('viewBox', `0 0 ${W} ${H}`); s.setAttribute('class', 'curve');
    for (const d of [0, 25, 50, 75, 100]) { el('line', { x1: L, x2: W - 14, y1: Y(d), y2: Y(d), stroke: 'rgba(255,238,228,.08)' }); el('text', { x: L - 8, y: Y(d) + 4, 'text-anchor': 'end' }).textContent = d + '%'; }
    for (const t of [20, 40, 60, 80, 100]) el('text', { x: X(t), y: H - 10, 'text-anchor': 'middle' }).textContent = t + '°';
    const area = el('path', { style: 'fill:var(--accent);opacity:.13' }), path = el('path', { fill: 'none', style: 'stroke:var(--accent)', 'stroke-width': 3, 'stroke-linejoin': 'round' });
    const live = el('line', { y1: 12, y2: H - B, stroke: '#fff', 'stroke-opacity': .35, 'stroke-dasharray': '3 5' }), dot = el('circle', { r: 6, fill: '#fff' });
    const duty = t => { const p = points; if (t <= p[0].temperature) return p[0].duty; for (let i = 1; i < p.length; i++) if (t <= p[i].temperature) return p[i - 1].duty + (p[i].duty - p[i - 1].duty) * (t - p[i - 1].temperature) / (p[i].temperature - p[i - 1].temperature); return p.at(-1).duty; };
    const line = () => { const d = `M${X(20)},${Y(points[0].duty)} ` + points.map(p => `L${X(p.temperature)},${Y(p.duty)}`).join(' ') + ` L${X(100)},${Y(points.at(-1).duty)}`; path.setAttribute('d', d); area.setAttribute('d', d + ` L${X(100)},${Y(0)} L${X(20)},${Y(0)}Z`); const t = now(); live.style.display = dot.style.display = t == null ? 'none' : ''; if (t != null) { live.setAttribute('x1', X(t)); live.setAttribute('x2', X(t)); dot.setAttribute('cx', X(t)); dot.setAttribute('cy', Y(duty(t))); } }; mark = line;
    points.forEach((p, i) => { const last = i === points.length - 1, c = el('circle', { r: 8, class: 'pt', tabindex: 0, style: 'fill:var(--accent);stroke:#151317;stroke-width:3', role: 'slider', 'aria-label': `Point ${i + 1}` }); const place = () => { c.setAttribute('cx', X(p.temperature)); c.setAttribute('cy', Y(p.duty)); c.setAttribute('aria-valuetext', `${p.temperature} degrees, ${p.duty} percent`); line(); };
      const move = (t, d) => { p.temperature = Math.round(Math.max(i ? points[i - 1].temperature + 2 : 20, Math.min(last ? 85 : points[i + 1].temperature - 2, t))); if (!last) p.duty = Math.round(Math.max(i ? points[i - 1].duty : 0, Math.min(points[i + 1].duty, d))); place(); };
      c.onpointerdown = e => { c.setPointerCapture(e.pointerId); c.onpointermove = e => { const r = s.getBoundingClientRect(); move(20 + ((e.clientX - r.left) / r.width * W - L) / (W - L - 14) * 80, 100 - ((e.clientY - r.top) / r.height * H - 12) / (H - B - 12) * 100); }; }; c.onpointerup = () => c.onpointermove = null; c.onkeydown = e => { const k = { ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, 1], ArrowDown: [0, -1] }[e.key]; if (k) { e.preventDefault(); move(p.temperature + k[0], p.duty + k[1]); } }; place(); });
    return s;
  }
  let raf, t0 = 0; const turn = t => { raf = requestAnimationFrame(turn); const dt = Math.min(.05, (t - t0) / 1000); t0 = t; if (reduced()) return; for (const b of listEl.children) { const v = reading(b.dataset.rpm), s = b.firstChild; if (v > 0) { s.a = (s.a + dt * Math.min(900, v * .45)) % 360; s.g.style.transform = `rotate(${s.a}deg)`; } } }; raf = requestAnimationFrame(turn);
  const nums = () => { for (const b of listEl.children) { const v = reading(b.dataset.rpm); b.querySelector('small').textContent = v > 0 ? Math.round(v).toLocaleString('en') + ' RPM' : 'Not spinning'; } mark?.(); }; draw(); nums();
  let sig = ''; const stops = [on('values', () => { const f = fans()[0]; if (!chosen && f && f.id !== id) { id = null; draft = null; draw(true); rail(true); } rail(); nums(); }), on('state', () => { rail(); nums(); const k = JSON.stringify([S.fans.length, Object.keys(S.calibrations), S.service]); if (k !== sig && !busy) { sig = k; draw(true); } })];
  return () => { cancelAnimationFrame(raf); stops.forEach(f => f()); };
}

// ---- Rules ----
export function mountRules(root) {
  const list = h('div'), put = rules => { set({ rules }); draw(true); };
  page(root, top('Rules', 'Let your lights react to what you are doing. When a rule ends, your own scene comes back.', btn('Add a rule', () => put([...S.settings.rules, { id: Math.random().toString(16).slice(2, 14), name: '', enabled: true, trigger: 'application', source: '', threshold: 70, start: '22:00', end: '07:00', sceneId: S.settings.scenes[0].id }]), { ic: 'plus', cls: 'go' })), list);
  const draw = region(list, () => [S.settings.rules, S.settings.scenes.map(s => [s.id, s.name]), S.rule], () => {
    const rules = S.settings.rules; if (!rules.length) return h('div.card.empty', {}, icon('rules'), h('h2', {}, 'No rules yet'), h('p', {}, 'For example: switch to a red scene while a game is open, or turn the lights off at night.'));
    return [...rules.map((r, n) => { const up = v => put(rules.map(x => x.id === r.id ? { ...x, ...v } : x)), text = (key, w, ph, type = 'text') => { const i = h('input', { value: r[key], placeholder: ph, 'aria-label': ph || key, style: { width: w }, onchange: () => up({ [key]: i.value }) }); i.type = type; i.value = r[key]; return i; };
      return h('div.rule' + (r.enabled ? '' : '.off') + (S.rule && S.rule === r.sceneId ? '.live' : ''), { style: { '--n': n } }, toggle(r.enabled, v => up({ enabled: v }), 'Rule on'), 'When', select(r.trigger, [['application', 'a program is open'], ['schedule', 'the time is'], ['temperature', 'a temperature passes'], ['battery', 'the battery is under'], ['acPower', 'the charger is']], v => up({ trigger: v, source: v === 'temperature' ? 'cpu' : '', threshold: v === 'acPower' ? 0 : v === 'battery' ? 20 : 75 }), 'Trigger'),
        r.trigger === 'application' && text('source', '170px', 'cs2.exe'), r.trigger === 'schedule' && ['from', text('start', '120px', '', 'time'), 'to', text('end', '120px', '', 'time')],
        r.trigger === 'temperature' && [select(r.source, [['cpu', 'Processor'], ['gpu', 'Graphics card'], ...S.sensors.filter(s => s.kind === 'temperature' && !/limit|resolution|warning|critical/i.test(s.name)).map(s => [s.id, sensorName(s)])], v => up({ source: v }), 'Sensor'), num(r.threshold, 0, 150, () => { }), '°C'], r.trigger === 'battery' && [num(r.threshold, 1, 100, () => { }), '%'], r.trigger === 'acPower' && select(String(r.threshold), [['0', 'unplugged'], ['1', 'plugged in']], v => up({ threshold: +v }), 'Charger'),
        'use', select(r.sceneId, [['off', 'Lights off'], ...(S.settings.scenes.some(s => s.id === r.sceneId) || r.sceneId === 'off' ? [] : [['', 'Pick a scene']]), ...S.settings.scenes.map(s => [s.id, s.name])], v => up({ sceneId: v }), 'Scene'), h('div.grow'), n > 0 && btn('', () => { const a = [...rules];[a[n - 1], a[n]] = [a[n], a[n - 1]]; put(a); }, { ic: 'up', cls: 'sm sq quiet', title: 'Move up' }), btn('', () => { put(rules.filter(x => x.id !== r.id)); toast('Rule deleted.', '', ['Undo', () => put(rules)]); }, { ic: 'trash', cls: 'sm sq quiet', title: 'Delete rule' })); }), rules.length > 1 && h('p', { style: { marginTop: '14px' } }, 'If two rules fit at the same time, the higher one wins.')];
  });
  list.addEventListener('change', e => { if (e.target.type === 'number') { const n = [...list.querySelectorAll('.rule')].indexOf(e.target.closest('.rule')); put(S.settings.rules.map((r, i) => i === n ? { ...r, threshold: +e.target.value } : r)); } });
  return on('state', () => draw());
}

// ---- Settings ----
const KEYS = [['next', 'Next scene'], ['toggle', 'Lights on or off'], ['brighter', 'Brighter'], ['dimmer', 'Dimmer']];
/** A box that takes the next key combination you press. */
function keys(k, title) {
  const now = S.settings.shortcuts[k] ?? '', box = h('button.keys', { 'aria-label': `Shortcut for ${title}: ${now || 'none'}` }, now || 'None'); let on = false;
  const save = v => { on = false; const all = { ...S.settings.shortcuts }; if (v) for (const o in all) if (all[o] === v) all[o] = ''; all[k] = v; S.settings.shortcuts = all; run('set', { shortcuts: all }); };
  box.onclick = () => { on = true; box.textContent = 'Press the keys…'; box.classList.add('at'); }; box.onblur = () => { if (on) { on = false; box.textContent = now || 'None'; box.classList.remove('at'); } };
  box.onkeydown = e => {
    if (!on) return; e.preventDefault(); e.stopPropagation(); if (['Control', 'Alt', 'Shift', 'Meta'].includes(e.key)) return;
    const mods = [e.ctrlKey && 'Ctrl', e.altKey && 'Alt', e.shiftKey && 'Shift', e.metaKey && 'Win'].filter(Boolean); if (e.key === 'Escape' && !mods.length) return box.blur();
    const key = /^Key[A-Z]$|^Digit\d$/.test(e.code) ? e.code.at(-1) : /^F\d+$/.test(e.code) ? e.code : e.code.startsWith('Arrow') ? e.code.slice(5) : ['PageUp', 'PageDown', 'Home', 'End', 'Insert', 'Delete'].includes(e.code) ? e.code : null;
    if (!key || !/^F\d/.test(key) && !e.ctrlKey && !e.altKey && !e.metaKey) return toast('Use Ctrl, Alt or Win together with a letter, a number or an arrow.', 'bad'); save([...mods, key].join('+'));
  };
  return h('div.row', { style: { gap: '4px' } }, box, now && btn('', () => save(''), { ic: 'x', cls: 'sm sq quiet', title: `Remove the shortcut for ${title}` }));
}
export function mountSettings(root) {
  const s = () => S.settings, line = (t, d, ...c) => h('div.set', {}, h('div', {}, t, d && h('small', {}, d)), ...c), sw = (k, t, d) => line(t, d, toggle(s()[k], v => set({ [k]: v }).then(() => draw(true)), t)); const body = h('div.stack', { style: { maxWidth: '780px' } }), perf = h('div'); page(root, top('Settings'), body);
  const draw = region(body, () => [s().startWithWindows, s().startInTray, s().apiEnabled, s().apiPort, s().fps, s().fahrenheit, s().reducedMotion, s().lightsOffWhenLocked, s().awayMinutes, s().checkUpdates, s().shortcuts, S.taken, s().retentionDays, S.driver, S.service], () => [
    h('section.card', {}, h('h2', {}, 'Starting up'), sw('startWithWindows', 'Start with Windows'), s().startWithWindows && sw('startInTray', 'Start quietly', 'Stays next to the clock instead of opening this window.'), sw('lightsOffWhenLocked', 'Lights off while the PC is locked'), line('Lights off while you are away', 'After no mouse or keyboard for this long. Full screen games and videos keep them on.', select(String(s().awayMinutes), [0, 5, 10, 15, 30, 60, ...[s().awayMinutes].filter(m => ![0, 5, 10, 15, 30, 60].includes(m))].map(m => [String(m), m ? m + ' minutes' : 'Never']), v => set({ awayMinutes: +v }), 'Lights off while you are away'))),
    h('section.card', {}, h('h2', {}, 'Look and feel'), sw('reducedMotion', 'Less movement', 'Turns off animations in this window. Your lights are not affected.'), sw('fahrenheit', 'Show temperatures in °F'), line('Smoothness of the lights', 'Higher looks smoother and uses slightly more power.', h('div.seg', {}, [[30, '30'], [60, '60'], [120, '120']].map(([v, t]) => h('button', { 'aria-pressed': s().fps === v, onclick: () => { set({ fps: v }); draw(true); } }, t + ' fps'))))),
    h('section.card', {}, h('h2', {}, 'Shortcuts'), h('p', { style: { margin: '4px 0 6px' } }, 'These work in every program.'), KEYS.map(([k, t]) => line(t, S.taken?.includes(k) && s().shortcuts[k] ? 'Another program already uses this one. Pick a different one.' : null, keys(k, t))), line('Find anything', 'Only in this window.', h('kbd', {}, 'Ctrl+K'))),
    h('section.card', {}, h('h2', {}, 'Games and scripts'), sw('apiEnabled', 'Let programs on this PC change the lights', 'Needed for Counter-Strike 2. Other computers can’t reach it, and it can never control fans.'), s().apiEnabled && line('Counter-Strike 2', 'Save this file into the game’s csgo\\cfg folder, then restart the game.', btn('Save file', async () => { const p = await run('cs2'); if (p) toast('Saved to ' + p); }, { cls: 'sm' })), s().apiEnabled && line('Your own scripts', `Address: http://127.0.0.1:${s().apiPort}`, btn('Copy secret key', async () => { await navigator.clipboard.writeText(await call('token')); toast('Copied. Treat it like a password.'); }, { cls: 'sm' }))),
    h('section.card', {}, h('h2', {}, 'Your data'), line('Keep sensor history for', 'Everything stays on this PC.', select(String(s().retentionDays), [1, 3, 7, 14, 30, 90].map(d => [String(d), d + (d === 1 ? ' day' : ' days')]), v => set({ retentionDays: +v }), 'History length')), line('Backup', 'Scenes, devices, rules and settings in one file.', btn('Restore', async () => { const t = await pickFile('.json'); if (t) confirm('Replace your settings?', 'Your current scenes and rules are replaced by the ones in this backup.', 'Replace', async () => { if (await run('restore', { text: t }) !== undefined) toast('Backup restored.'); }); }, { cls: 'sm' }), btn('Save backup', async () => { const p = await run('backup'); if (p) toast('Saved to ' + p); }, { cls: 'sm' }))),
    h('section.card', {}, h('h2', {}, 'How light MK RGB is'), perf), h('section.card', {}, h('h2', {}, `MK RGB ${S.version}`), sw('checkUpdates', 'Tell me about new versions', 'Asks GitHub once a day. Nothing about you or your PC is sent, and nothing installs by itself.'), line('Look for a new version now', null, btn('Look now', async e => { const b = e.currentTarget; b.disabled = true; const u = await run('updates'); b.disabled = false; if (u) toast(u.newer ? `MK RGB ${u.version} is available.` : 'You have the newest version.', '', u.newer && ['Get it', () => run('url', { url: u.url })]); }, { cls: 'sm' })), line('Something not working?', 'Copies your devices and warnings for a bug report. No names, paths or scenes.', btn('Copy details', async () => { const t = await run('support'); if (t) { await navigator.clipboard.writeText(t); toast('Copied. Paste it into your report.'); } }, { cls: 'sm' })), line('Open source', 'GPL-3.0. Uses OpenRGB, LibreHardwareMonitor and three.js.', btn('View on GitHub', () => run('url', { url: 'https://github.com/' + S.repository }), { cls: 'sm' })))]);
  let last = null; const tick = async () => { const p = await call('performance').catch(() => null); if (!p) return; const now = performance.now(), d = last && (now - last.at) / 1000; const cells = d ? [[(Math.max(0, p.cpu - last.p.cpu) / d * 100).toFixed(1) + '%', 'of one processor core'], [Math.round(p.memory / 1048576) + ' MB', 'memory, without this window'], [p.microseconds.toFixed(0) + ' µs', 'to draw one light frame'], [Math.round((p.sent - last.p.sent) / d) + '/s', 'updates sent to devices'], [(p.history / 1048576).toFixed(1) + ' MB', 'sensor history on disk']] : [['…', 'measuring']]; last = { p, at: now }; perf.replaceChildren(h('div.row.wrap', { style: { gap: '14px 34px', marginTop: '14px' } }, cells.map(([a, b]) => h('div', {}, h('div', { style: { font: '500 26px var(--head)' } }, a), h('div', { style: { color: 'var(--faint)', fontSize: '12.5px' } }, b))))); }; tick(); setTimeout(tick, 900); const timer = setInterval(tick, 3000);
  const stop = on('state', () => draw()); return () => { clearInterval(timer); stop(); };
}
