import { S, on, call, run, h, icon, btn, slider, toggle, select, toast, menu, clone, deviceName, sensorName, effect, layerId, sceneNow, gradient, editing, dialog, reduced, seen } from './core.js';
import { Stage } from './stage.js';
import { unset, setUpAll } from './pages.js';
import { cooler } from './screen.js';

let stage, box, target = '', index = 0, color = 0, undo = [], redo = [], group = 'All', wheelOpen = true;
const scene = () => sceneNow();
/** The layer the controls act on: the scene's, or one device's own. */
const layer = () => (target && scene().own[target]) || scene().layers[Math.min(index, scene().layers.length - 1)];

// ---- Changing a scene ----
let queued = false, lastKey = '', lastAt = 0;
export function edit(change, key = '', smooth = false) {
  const s = scene(), now = performance.now();
  // One drag is one undo step.
  if (!key || key !== lastKey || now - lastAt > 900) { undo.push(JSON.stringify(s)); if (undo.length > 100) undo.shift(); redo = []; }
  lastKey = key; lastAt = now; change(s); editing(); push(smooth); buttons();
}
let smoothNext = false;
function push(smooth) { smoothNext ||= smooth; if (queued) return; queued = true; requestAnimationFrame(() => { queued = false; run('scene.save', { scene: scene(), smooth: smoothNext }); smoothNext = false; }); }
export function step(from, to) {
  while (from.length) { const was = JSON.parse(from.pop()); if (was.id !== scene().id) continue; to.push(JSON.stringify(scene())); Object.assign(scene(), was); lastKey = ''; editing(); push(true); draw(); return; }
}
export const history = { undo: () => step(undo, redo), redo: () => step(redo, undo) };
const buttons = () => { if (!box) return; box.undo.disabled = !undo.length; box.redo.disabled = !redo.length; };

/** Colors with a meaning, like cold to hot, are never replaced. */
const SCALES = ['fire', 'sensor', 'game'], mine = new Map();
export function useEffect(id) {
  const fx = effect(id);
  edit(s => {
    let l = layer();
    if (target && !s.own[target]) l = s.own[target] = { ...clone(l), id: layerId() };
    // The color you picked follows you to the next effect. One color cannot wave or fade, so the effect adds its own partners.
    const own = l.touched && l.colors.length && !SCALES.includes(l.effect) && effect(l.effect).colors.length ? clone(l.colors) : mine.get(l.id); if (own) mine.set(l.id, own);
    const colors = !fx.colors.length ? l.colors : !own || SCALES.includes(id) ? fx.colors : own.length > 1 || fx.colors.length === 1 ? own : [own[0], ...fx.colors.slice(1)];
    Object.assign(l, { effect: id, speed: fx.speed, scale: fx.scale, reverse: false, span: !target && fx.uses.includes('span') && !['gradient', 'music'].includes(id), colors: clone(colors) });
    if (id === 'sensor') Object.assign(l, { source: !l.source || l.source === 'health' ? 'cpu' : l.source, low: 35, high: 85 });
    if (id === 'game') l.source = 'health';
  }, '', true);
  color = 0; draw();
}

// ---- Colors ----
const hex = (r, g, b) => '#' + [r, g, b].map(v => Math.round(v).toString(16).padStart(2, '0')).join('').toUpperCase();
const rgb = x => [1, 3, 5].map(i => parseInt(x.slice(i, i + 2), 16));
function toHsv([r, g, b]) { const m = Math.max(r, g, b), d = m - Math.min(r, g, b); let q = 0; if (d) q = m === r ? ((g - b) / d + 6) % 6 : m === g ? (b - r) / d + 2 : (r - g) / d + 4; return [q / 6, m ? d / m : 0, m / 255]; }
function fromHsv(a, s, v) { const f = n => { const k = (n + a * 6) % 6; return 255 * v * (1 - s * Math.max(0, Math.min(k, 4 - k, 1))); }; return hex(f(5), f(3), f(1)); }
export function wheel(value, change, done) {
  let [a, s, v] = toHsv(rgb(value)); const pin = h('i'), w = h('div.wheel', { tabIndex: 0, role: 'slider', 'aria-label': 'Color. Arrow keys change hue and strength', 'aria-valuetext': value }, pin);
  const text = h('input', { value, maxLength: 7, spellcheck: false, 'aria-label': 'Color code', style: { width: '96px' } }); text.type = 'text';
  const shade = slider('Shade', v, { min: .05, input: x => { v = x; set(); }, done: () => done?.() });
  const show = () => { const c = fromHsv(a, s, v), t = a * Math.PI * 2, R = Math.min(1, s) * 43; w.style.setProperty('--c', c); pin.style.left = 50 + Math.cos(t) * R + '%'; pin.style.top = 50 - Math.sin(t) * R + '%'; if (document.activeElement !== text) text.value = c; w.setAttribute('aria-valuetext', c); return c; };
  const set = () => change(show());
  const move = e => { const r = w.getBoundingClientRect(), x = (e.clientX - r.left) / r.width * 2 - 1, y = 1 - (e.clientY - r.top) / r.height * 2; a = (Math.atan2(y, x) / Math.PI / 2 + 1) % 1; s = Math.min(1, Math.hypot(x, y) / .86); set(); };
  w.addEventListener('pointerdown', e => { w.setPointerCapture(e.pointerId); if (v < .1) v = 1; move(e); w.onpointermove = move; }); w.addEventListener('pointerup', () => { w.onpointermove = null; done?.(); });
  w.addEventListener('keydown', e => { const k = { ArrowLeft: [.01, 0], ArrowRight: [-.01, 0], ArrowUp: [0, .04], ArrowDown: [0, -.04] }[e.key]; if (!k) return; e.preventDefault(); a = (a + k[0] + 1) % 1; s = Math.max(0, Math.min(1, s + k[1])); set(); done?.(); });
  text.addEventListener('input', () => { const m = text.value.trim().match(/^#?([0-9a-f]{6})$/i); if (m) { [a, s, v] = toHsv(rgb('#' + m[1])); set(); done?.(); } });
  show(); return h('div.stack', {}, w, h('div.row', {}, h('div.grow', {}, shade), text));
}
const remember = c => { const r = [c, ...S.settings.recentColors.filter(x => x.toUpperCase() !== c)].slice(0, 12); S.settings.recentColors = r; run('set', { recentColors: r }); };

// ---- Panels ----
function side() {
  const l = layer(), fx = effect(l.effect), uses = fx.uses, own = target && scene().own[target], d = S.devices.find(x => x.id === target);
  const k = p => target + l.id + p, put = (p, v) => edit(() => { layer()[p] = v; }, k(p));
  const out = [], screen = d?.type === 3 && cooler() ? btn('Change its screen', () => location.hash = 'screen', { ic: 'screen' }) : null;
  if (target && !own) {
    out.push(h('div.stack.s', {}, h('h2', {}, d ? deviceName(d) : ''), h('p', {}, 'This follows the scene. Pick an effect below to give it its own look.')), btn('Show me which one this is', () => run('identify', { id: target }), { ic: 'flash' }));
    if (screen) out.push(screen); return out;
  }
  out.push(h('div.row', {}, h('h2.grow.cut', {}, fx.name), box.undo, box.redo));
  if (own) out.push(h('div.row', {}, h('p.grow', {}, `Only on ${d ? deviceName(d) : 'this device'}`), btn('Follow scene', () => { edit(s => { delete s.own[target]; }, '', true); draw(); }, { cls: 'sm' })));
  if (screen) out.push(screen);
  if (uses.includes('colors') || uses.includes('colors1')) {
    const one = uses.includes('colors1'); color = Math.min(color, l.colors.length - 1);
    const list = h('div.cols'), fill = () => list.replaceChildren(...(one ? l.colors.slice(0, 1) : l.colors).map((c, i) => h('button', { style: { '--c': c }, 'aria-label': `Color ${i + 1}, ${c}`, 'aria-pressed': i === color, onclick: () => { color = i; draw(); } })),
      !one && l.colors.length < 8 && h('button.add', { title: 'Add a color', 'aria-label': 'Add a color', onclick: () => { edit(() => { const c = layer().colors; c.splice(color + 1, 0, c[color]); layer().touched = true; }); color++; draw(); } }, icon('plus')) || '');
    fill();
    out.push(list, wheel(l.colors[color] ?? '#FF7A2E', c => { edit(() => { const x = layer(); x.colors[color] = c; x.touched = true; }, k('color' + color)); list.children[color]?.style.setProperty('--c', c); }, () => remember(layer().colors[color])));
    const recent = S.settings.recentColors;
    if (recent.length || l.colors.length > 1) out.push(h('div.row', {}, h('div.recent.grow', {}, recent.map(c => h('button', { style: { '--c': c }, 'aria-label': 'Use ' + c, onclick: () => { edit(() => { layer().colors[color] = c; layer().touched = true; }); draw(); } }))), !one && l.colors.length > 1 && btn('', () => { edit(() => layer().colors.splice(color, 1)); color = Math.max(0, color - 1); draw(); }, { ic: 'trash', cls: 'sm sq quiet', title: 'Remove this color' })));
  }
  if (uses.includes('source')) {
    const temps = S.sensors.filter(s => s.kind === 'temperature' && !/limit|resolution|warning|critical/i.test(s.name));
    out.push(select(l.source, [['cpu', 'Processor'], ['gpu', 'Graphics card'], ...temps.map(s => [s.id, sensorName(s)])], v => put('source', v), 'Sensor'));
    const deg = v => S.settings.fahrenheit ? Math.round(v * 1.8 + 32) + ' °F' : Math.round(v) + ' °C';
    out.push(slider('First color at', l.low, { min: 10, max: 90, step: 1, show: deg, input: v => put('low', v) }), slider('Last color at', l.high, { min: 20, max: 105, step: 1, show: deg, input: v => put('high', v) }));
  }
  if (uses.includes('event')) out.push(h('p', {}, 'Shows your health in Counter-Strike 2. Set it up once in Settings.'), !S.settings.apiEnabled && btn('Open settings', () => location.hash = 'settings'));
  if (l.effect === 'music') out.push(h('p', {}, S.audio ?? 'Moves with whatever your PC is playing.'));
  if (l.effect === 'screen') out.push(h('p', {}, 'Copies the colors on your main screen. Some protected video and full-screen games show as black.'));
  if (uses.includes('speed')) out.push(slider('Speed', Math.sqrt(l.speed / 3), { input: v => put('speed', +(v * v * 3).toFixed(4)) }));
  if (uses.includes('scale')) out.push(slider('Repeat', l.scale, { min: .25, max: 5, step: .05, show: v => v.toFixed(2).replace(/\.?0+$/, '') + '×', input: v => put('scale', v) }));
  out.push(slider('Brightness', l.brightness, { input: v => put('brightness', v) }));
  const flags = [];
  if (uses.includes('reverse')) flags.push(h('div.row', {}, h('span.grow', {}, 'Reverse'), toggle(l.reverse, v => put('reverse', v), 'Reverse')));
  if (uses.includes('span') && !own) flags.push(h('div.row', {}, h('span.grow', {}, 'Flow across the whole PC'), toggle(l.span, v => put('span', v), 'Flow across the whole PC')));
  if (flags.length) out.push(h('div.stack.s', {}, flags));
  if (!own) out.push(layers(l, k, put));
  return out;
}
let layersOpen = false;
function layers(l, k, put) {
  const all = scene().layers, i = Math.min(index, all.length - 1);
  const list = all.map((x, n) => h('div.layer', { 'aria-current': n === i }, h('button.row.grow', { onclick: () => { index = n; color = 0; draw(); } }, h('span.strip', { style: { background: gradient(x.colors) } }), h('span.cut', {}, effect(x.effect).name)),
    btn('', () => { edit(s => { s.layers[n].hidden = !s.layers[n].hidden; }, '', true); draw(); }, { ic: x.hidden ? 'hide' : 'eye', cls: 'sq quiet', title: x.hidden ? 'Show layer' : 'Hide layer' }),
    n < all.length - 1 && btn('', () => { edit(s => s.layers.splice(n + 1, 0, s.layers.splice(n, 1)[0]), '', true); index = n + 1; draw(); }, { ic: 'up', cls: 'sq quiet', title: 'Move up' }),
    all.length > 1 && btn('', () => { edit(s => s.layers.splice(n, 1), '', true); index = Math.max(0, index - 1); draw(); }, { ic: 'x', cls: 'sq quiet', title: 'Remove layer' }))).reverse();
  const d = h('details', { ontoggle: () => layersOpen = d.open }, h('summary', {}, 'Layers', all.length > 1 && h('span', { style: { color: 'var(--faint)' } }, all.length)), h('div.stack', { style: { marginTop: '12px' } }, h('div.layers', {}, list),
    all.length < 8 && btn('Add a layer', () => { edit(s => s.layers.push({ ...clone(s.layers[0]), id: layerId(), effect: 'sparkle', colors: clone(effect('sparkle').colors), speed: .4, scale: 1, blend: 'screen', opacity: 1, hidden: false, maskStart: 0, maskEnd: 1, brightness: 1 }), '', true); index = all.length - 1; draw(); }, { ic: 'plus', cls: 'sm' }),
    i > 0 && select(l.blend, [['normal', 'Cover what is below'], ['screen', 'Glow over it'], ['add', 'Add light'], ['multiply', 'Tint it']], v => put('blend', v), 'How this layer mixes'),
    all.length > 1 && slider('Strength', l.opacity, { input: v => put('opacity', v) }),
    slider('Starts at', l.maskStart, { max: .95, input: v => put('maskStart', Math.min(v, layer().maskEnd - .02)) }), slider('Ends at', l.maskEnd, { min: .05, input: v => put('maskEnd', Math.max(v, layer().maskStart + .02)) })));
  d.open = layersOpen; return d;
}
function chips() {
  const chip = (id, name, own) => h('button.chip', { 'aria-pressed': target === id, 'data-id': id, onclick: () => pick(id) }, h('i'), name, own && h('em', {}, 'own look'));
  box.chips.replaceChildren(chip('', 'Everything'), ...S.devices.map(d => chip(d.id, deviceName(d), scene().own[d.id])));
  if (S.rgb) paintChips(S.rgb); // A still picture sends no more frames that would color the new ones.
}
export function pick(id) { target = id ?? ''; index = 0; color = 0; if (target && !S.devices.some(d => d.id === target)) target = ''; stage?.select(target); draw(); }
function tiles() {
  const l = layer(), now = target && !scene().own[target] ? null : l.effect;
  if (box.fx.dataset.group !== group) {
    box.fx.dataset.group = group; const list = S.effects.map((e, i) => ({ ...e, i })).filter(e => group === 'All' || e.group === group);
    box.fx.replaceChildren(...list.map((e, n) => { const c = h('canvas', { 'data-i': e.i, 'aria-hidden': true }); return h('button', { style: { '--n': n }, 'data-id': e.id, onclick: () => useEffect(e.id) }, c, h('span', {}, e.name)); }));
  }
  for (const b of box.fx.children) b.setAttribute('aria-pressed', b.dataset.id === now);
  for (const b of box.tabs.children) if (b.dataset.g) b.setAttribute('aria-pressed', b.dataset.g === group);
}
let sideKey = '';
function draw(force = true) {
  if (!box) return;
  if (target && !S.devices.some(d => d.id === target)) target = '';
  if (document.activeElement !== box.name) box.name.value = scene().name;
  chips(); tiles(); buttons();
  const key = JSON.stringify([target, index, color, scene(), S.settings.recentColors, S.settings.fahrenheit, S.audio]);
  if (force || key !== sideKey) { const y = box.side.scrollTop; box.side.replaceChildren(...side()); box.side.scrollTop = y; } sideKey = key;
  box.wait.replaceChildren(...waiting());
}
function waiting() {
  if (S.devices.length) return [];
  const looking = ['starting', 'scanning', 'waking'].includes(S.phase);
  if (!looking && S.unlit?.length) return [h('div.card.stack', { style: { maxWidth: '380px' } }, h('h2', {}, 'All your lights are switched off'), h('p', {}, 'MK RGB found your devices, but they are turned off or not set up yet.'), h('div.row', {}, btn('Open Devices', () => location.hash = 'devices', { cls: 'go' })))];
  return [h('div.card.stack', { style: { maxWidth: '380px' } }, h('h2', {}, looking ? 'Looking for your lights…' : 'No lights found yet'), h('p', {}, looking ? 'The first look after starting your PC can take up to a minute.' : S.message), !looking && h('div.row', {}, btn('Look again', () => run('scan'), { ic: 'find', cls: 'go' }), btn('Get help', () => location.hash = 'devices')))];
}
export function mountLights(root) {
  box = { undo: btn('', history.undo, { ic: 'undo', cls: 'sm sq quiet', title: 'Undo (Ctrl+Z)' }), redo: btn('', history.redo, { ic: 'redo', cls: 'sm sq quiet', title: 'Redo (Ctrl+Y)' }) };
  const canvas = h('canvas', { 'aria-label': 'Your PC, showing its live colors' }), tip = h('div.tip');
  box.name = h('input', { maxLength: 80, 'aria-label': 'Scene name', spellcheck: false, onchange: () => { const v = box.name.value.trim(); if (v) edit(s => { s.name = v; }); else box.name.value = scene().name; }, onkeydown: e => e.key === 'Enter' && box.name.blur() }); box.name.type = 'text';
  box.chips = h('div.chips'); box.side = h('section.side', { 'aria-label': 'Effect controls' }); box.wait = h('div', { style: { marginTop: '26px' } }); box.todo = h('div');
  const todo = () => { const n = unset().length; if (box.todo.dataset.n === String(n)) return; box.todo.dataset.n = n; box.todo.replaceChildren(...(n ? [h('button.chip.todo', { onclick: setUpAll }, `${n} motherboard light plug${n === 1 ? ' is' : 's are'} not set up yet`)] : [])); };
  box.fx = h('div.fx', { onwheel: e => { if (!e.deltaX) { box.fx.scrollBy({ left: e.deltaY * 1.6 }); } } });
  box.tabs = h('div.tabs', {}, ['All', 'Calm', 'Motion', 'Nature', 'Live'].map(g => h('button', { 'data-g': g, onclick: () => { group = g; tiles(); } }, g)));
  const dock = h('section.dock', { 'aria-label': 'Effects' }, box.tabs, box.fx);
  root.append(h('div.stage', {}, canvas), h('div.hud', {}, h('div.who', {}, h('div.title', {}, box.name), box.chips, box.todo, box.wait), box.side, dock), tip);
  try { stage = new Stage(canvas, { onPick: id => id === 'cooler' ? cooler() && (location.hash = 'screen') : pick(id), onHover: (id, x, y) => { const d = id === 'cooler' ? S.rig?.cooler : S.devices.find(d => d.id === id); tip.classList.toggle('on', !!d); if (d) { tip.textContent = id === 'cooler' ? d.name : deviceName(d); tip.style.left = x + 'px'; tip.style.top = y + 'px'; } } }); }
  catch { stage = null; canvas.replaceWith(h('div.empty', {}, h('p', {}, 'The 3D view needs graphics acceleration. Everything else works without it.'))); }
  window.__stage = stage;
  if (stage) { stage.pad = { left: 0, right: 324, bottom: 190, top: 70 }; }
  let lastChip = 0, chipTimer; const panels = new Panels();
  const stops = [on('frame', p => { stage?.show(p); chipTimer ??= setTimeout(() => { chipTimer = null; lastChip = performance.now(); paintChips(S.rgb); }, 90 - (performance.now() - lastChip)); }), on('state', () => { sync(); draw(false); todo(); }), on('values', spin), on('preview', p => panels.show(p, box.fx)), on('cooler', p => stage?.picture(p)), on('seen', () => look())];
  const look = () => { seen() ? stage?.start() : stage?.stop(); call('previews', { on: seen(), cooler: seen() }).catch(() => { }); };
  sync(); draw(); todo(); stage?.resize(); stage?.select(target); if (S.rgb) { stage?.show(S.rgb); paintChips(S.rgb); } spin(); look();
  return () => { stops.forEach(f => f()); clearTimeout(chipTimer); stage?.dispose(); stage = box = null; call('previews', { on: false, cooler: false }).catch(() => { }); };
}
/** Builds your own devices into a 3D view. */
export const furnish = stage => stage.build(S.devices.map(({ id, name, type, ledCount, zones, start }) => ({ id, name, type, ledCount, zones: zones.map(({ id, name, start, count, resizable }) => ({ id, name, start, count, resizable })), start })), Object.fromEntries(Object.entries(S.settings.devices).map(([k, v]) => [k, v.fans ?? {}])), S.rig ?? {}) || S.screen && stage.panel && !stage.panel.material.map && stage.picture(S.screen);
function sync() { if (!stage) return; stage.still = reduced(); furnish(stage); }
function spin() { if (!stage) return; const v = S.sensors.filter(s => s.kind === 'fan').map(s => S.values[S.index.get(s.id)]).filter(v => v > 0); stage.spin = v.length ? Math.min(2, v.reduce((a, b) => a + b, 0) / v.length / 1100) : .8; }
/** Effect tiles: small LED panels. One row is the effect right now, the rows after it are the moments before, so you see how it moves. */
class Panels {
  static COLS = 20; static ROWS = 10; static STEP = 2; // A new row every tenth of a second.
  constructor() { this.past = []; this.small = h('canvas', { width: Panels.COLS, height: Panels.ROWS }); this.dots = this.small.getContext('2d'); this.data = this.dots.createImageData(Panels.COLS, Panels.ROWS); }
  /** The shape of the LEDs, drawn once per screen size. */
  shape(w, high, color) {
    const c = h('canvas', { width: w, height: high }), g = c.getContext('2d'), p = w / Panels.COLS, q = high / Panels.ROWS; g.fillStyle = color; g.beginPath();
    for (let y = 0; y < Panels.ROWS; y++) for (let x = 0; x < Panels.COLS; x++) { const r = p * .37, cx = (x + .5) * p, cy = (y + .5) * q; g.moveTo(cx + r, cy); g.arc(cx, cy, r, 0, 7); }
    g.fill(); return c;
  }
  show(now, row) {
    const { COLS, ROWS } = Panels, STEP = S.calm ? 1 : Panels.STEP, keep = (ROWS - 1) * STEP + 1; if (reduced() && this.past.length === keep && row.dataset.still === row.dataset.group) return;
    this.past.unshift(now); while (this.past.length > keep) this.past.pop(); if (this.past.length === keep) row.dataset.still = row.dataset.group;
    const from = row.scrollLeft - 20, to = from + row.clientWidth + 40, k = devicePixelRatio, d = this.data.data;
    for (const b of row.children) {
      if (b.offsetLeft - row.offsetLeft > to || b.offsetLeft - row.offsetLeft + b.offsetWidth < from) continue;
      const c = b.firstChild, w = Math.round(c.clientWidth * k), high = Math.round(c.clientHeight * k); if (!w) continue;
      if (c.width !== w || c.height !== high) { c.width = w; c.height = high; }
      if (this.w !== w || this.high !== high) { this.w = w; this.high = high; this.mask = this.shape(w, high, '#fff'); this.unlit = this.shape(w, high, '#1b181e'); }
      const up = b.dataset.id === 'fire', at = c.dataset.i * COLS * 3; // Flames rise, everything else falls.
      for (let y = 0; y < ROWS; y++) { const f = this.past[y * STEP], o = (up ? ROWS - 1 - y : y) * COLS * 4; for (let x = 0; x < COLS; x++) { const s = at + x * 3, t = o + x * 4; d[t] = f?.[s] ?? 0; d[t + 1] = f?.[s + 1] ?? 0; d[t + 2] = f?.[s + 2] ?? 0; d[t + 3] = 255; } }
      const seen = c.seen ??= new Uint32Array(COLS * ROWS), fresh = this.same ??= new Uint32Array(this.data.data.buffer); let n = 0; if (c.drawn === w) while (n < seen.length && seen[n] === fresh[n]) n++;
      if (n === seen.length) continue; seen.set(fresh); c.drawn = w; // Nothing changed since the last picture.
      this.dots.putImageData(this.data, 0, 0);
      const g = c.getContext('2d'); g.globalCompositeOperation = 'copy'; g.imageSmoothingEnabled = false; g.drawImage(this.small, 0, 0, w, high);
      g.globalCompositeOperation = 'destination-in'; g.drawImage(this.mask, 0, 0);
      g.globalCompositeOperation = 'lighter'; g.drawImage(this.unlit, 0, 0);
      g.globalCompositeOperation = 'destination-over'; g.globalAlpha = .3; g.imageSmoothingEnabled = true; g.drawImage(this.small, 0, 0, w, high); g.globalAlpha = 1;
    }
  }
}
function paintChips(p) { for (const c of box.chips.children) { const d = S.devices.find(d => d.id === c.dataset.id), from = d ? d.start : 0, n = d ? d.ledCount : p.length / 3; let r = 0, g = 0, b = 0; for (let i = from; i < from + n; i++) { r += p[i * 3]; g += p[i * 3 + 1]; b += p[i * 3 + 2]; } c.firstChild.style.setProperty('--c', `rgb(${r / n | 0},${g / n | 0},${b / n | 0})`); } }
