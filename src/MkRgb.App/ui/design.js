// The editor for a screen you make yourself. The engine draws every picture here exactly as it draws the one for the cooler,
// so what you see is what you get. The page only adds the frame and the handles around the thing you picked.
import { S, on, call, run, h, icon, btn, slider, toggle, toast, dialog, confirm, menu, clone, seen, sensorName, layerId, editing } from './core.js';
import { wheel } from './lights.js';

// ---- What a screen is made of ----
const BASE = { name: '', x: 0, y: 0, w: 240, h: 60, angle: 0, full: false, hidden: false, locked: false, opacity: 1, colors: ['#FFFFFF'], match: false, byValue: false, back: '', slant: 0, text: '', font: '', bold: false, italic: false, align: 'center', outline: 0, glow: 0, source: 'cpu', low: 20, high: 95, unit: true, decimals: 0, style: '', thick: .16, round: 0, start: 135, sweep: 270, flip: false, seconds: true, span: 60, file: '', zoom: 1, panX: 0, panY: 0, look: '', clear: false, motion: '', speed: .5 };
/** Name, icon, how a new one starts, and its variants. The first variant is the usual one. */
const KINDS = {
  text: ['Text', 'text', { text: 'Your text', w: 280, h: 70 }, []],
  reading: ['Reading', 'sensors', { w: 180, h: 90 }, []],
  ring: ['Ring', 'ring', { w: 260, h: 260, round: 1, back: '#262A33', colors: ['#22D3EE', '#FF2D55'] }, [['smooth', 'Smooth'], ['steps', 'Blocks'], ['needle', 'Needle']]],
  bar: ['Bar', 'bar', { w: 280, h: 28, round: 1, back: '#262A33', colors: ['#22D3EE', '#FF2D55'] }, [['smooth', 'Smooth'], ['steps', 'Blocks']]],
  graph: ['Graph', 'graph', { w: 320, h: 130, colors: ['#22D3EE'] }, [['filled', 'Filled'], ['line', 'Line'], ['bars', 'Bars']]],
  time: ['Time or date', 'time', { w: 280, h: 90, seconds: false }, [['time', 'Time'], ['hour', 'Hour'], ['minute', 'Minute'], ['second', 'Second'], ['weekday', 'Weekday'], ['date', 'Date'], ['short', 'Short date'], ['day', 'Day number'], ['year', 'Year']]],
  clock: ['Clock with hands', 'clock', { w: 300, h: 300, colors: ['#FFFFFF', '#FF2D55'] }, [['marks', 'Lines'], ['numbers', 'Numbers'], ['dots', 'Dots'], ['bare', 'Only hands']]],
  picture: ['Picture, GIF or video', 'picture', { w: 260, h: 260 }, [['fill', 'Fill'], ['whole', 'Whole'], ['stretch', 'Stretch']]],
  look: ['Animation', 'spark', { w: 300, h: 300, colors: [], look: 'tunnel' }, []],
  shape: ['Shape', 'shape', { w: 200, h: 200, thick: 0, colors: ['#8B5CF6'] }, [['box', 'Box'], ['circle', 'Circle'], ['line', 'Line'], ['triangle', 'Triangle'], ['hexagon', 'Hexagon'], ['star', 'Star'], ['heart', 'Heart'], ['glow', 'Soft light']]],
};
const MOTIONS = [['', 'Stays still'], ['spin', 'Spins'], ['pulse', 'Breathes'], ['float', 'Floats'], ['sway', 'Swings'], ['blink', 'Blinks'], ['slide', 'Slides through'], ['bounce', 'Bounces around']];
const SOURCES = [['cpu', 'Processor temperature'], ['gpu', 'Graphics card temperature'], ['cpu-load', 'Processor load'], ['gpu-load', 'Graphics card load']];
const WORDS = ['text', 'reading', 'time'], READS = ['reading', 'ring', 'bar', 'graph'], EVEN = [...WORDS, 'ring', 'clock', 'picture', 'shape', 'look'];
const MOST = 40;
export const item = (kind, over) => ({ ...clone(BASE), id: layerId(), kind, style: KINDS[kind][3][0]?.[0] ?? '', ...clone(KINDS[kind][2]), ...over });
const design = (name, items, colors = ['#000000']) => ({ id: layerId(), name, colors, slant: 90, items });
const sourceName = id => { const own = SOURCES.find(s => s[0] === id); if (own) return own[1]; const s = S.sensors[S.index.get(id)]; return s ? sensorName(s) : 'Not found on this PC'; };
const label = i => i.kind !== 'picture' || !i.file ? KINDS[i.kind][0] : i.file.endsWith('.clip') ? 'Video' : i.file.endsWith('.gif') ? 'GIF' : 'Picture';
const title = i => i.name || (i.kind === 'text' ? i.text.split('\n')[0].trim() || 'Empty text' : READS.includes(i.kind) ? sourceName(i.source) : i.kind === 'look' ? S.looks.find(l => l.id === i.look)?.name ?? 'Animation' : i.kind === 'time' || i.kind === 'shape' ? KINDS[i.kind][3].find(s => s[0] === i.style)?.[1] : label(i));

/** The size of a cooler's screen in the units of a design: half its width and half its height, with 240 for the shorter one. */
export const halves = (screen, turn) => { const [w, h] = turn === 90 || turn === 270 ? [screen.height, screen.width] : [screen.width, screen.height], k = 240 / Math.min(w, h); return [w * k, h * k]; };
/** Turns one of the ready-made looks into a screen of your own. Those with numbers come apart, so every part can be moved. */
export async function fromLook(look, s, turned) {
  const own = s.match ? { match: true } : s.colors.length ? { colors: clone(s.colors) } : {}, name = 'My ' + look.name[0].toLowerCase() + look.name.slice(1).replace(/^your /, '');
  if (look.ready) return { ...(await call('design.ready', { look: look.id, colors: s.colors, turned }))[0], name };
  const items = { picture: () => [item('picture', { full: true, file: s.picture, speed: s.speed })],
    gauge: () => [item('ring', { w: 440, h: 440, thick: .14, glow: .5, ...own }), item('reading', { y: -8, w: 250, h: 130, bold: true }), item('text', { text: 'Processor', y: 78, w: 200, h: 36, opacity: .7 })] }[look.id]?.() ?? [item('look', { look: look.id, full: true, speed: s.speed, colors: [], ...own })];
  return design(name, items);
}

// ---- Files ----
const choose = accept => new Promise(ok => { const i = h('input', { accept }); i.type = 'file'; i.onchange = () => ok(i.files[0]); i.addEventListener('cancel', () => ok()); i.click(); });
const clockText = s => `${Math.floor(s / 60)}:${String(Math.floor(s % 60)).padStart(2, '0')}`;
/** Hands a file to the engine in pieces and returns its number, or nothing when it was stopped. */
async function send(file) {
  let stopped = false, bar, close; const id = await call('media.begin', { name: file.name, size: file.size });
  const slow = setTimeout(() => { close = dialog(end => [h('h2', {}, 'Reading the file'), bar = h('progress', { max: 1, value: 0 }), h('div.acts', {}, btn('Cancel', end))], '', () => { stopped = true; }); }, 350);
  try {
    for (let at = 0; at < file.size && !stopped; at += 1.5e6) {
      const data = await new Promise((ok, bad) => { const r = new FileReader(); r.onload = () => ok(r.result.slice(r.result.indexOf(',') + 1)); r.onerror = () => bad(new Error('That file could not be read.')); r.readAsDataURL(file.slice(at, at + 1.5e6)); });
      await call('media.add', { id, data }); if (bar) bar.value = at / file.size;
    }
  } catch (e) { stopped = true; call('media.drop', { id }).catch(() => { }); throw e; }
  finally { clearTimeout(slow); const s = stopped; close?.(); stopped = s; }
  if (stopped) { call('media.drop', { id }).catch(() => { }); return; }
  return id;
}
/** Lets you pick a picture, GIF or video and, for a video, the part to use. Returns its name and size, or nothing. */
export async function bring(tall, file) {
  let id;
  try {
    const f = file ?? await choose('image/png,image/jpeg,image/gif,image/bmp,video/*,.mkv,.mov,.avi,.wmv,.mp4,.m4v,.webm,.mpg,.mpeg,.ts,.3gp'); if (!f) return; id = await send(f); if (!id) return;
    const m = await call('media.look', { id }); if (m.kind === 'video') return await cut(id, m, tall);
    return { file: await call('media.keep', { id }), ...m };
  } catch (e) { toast(e.message, 'bad'); if (id) call('media.drop', { id }).catch(() => { }); }
}
function cut(id, m, tall) {
  return new Promise(ok => {
    let start = 0, length = Math.min(m.seconds || 20, 20), asking = false, again = false, busy = false, result; const all = m.seconds || 60;
    const face = h('img.peek', { alt: 'The clip starts here' }), text = h('p'), box = h('div.stack'), bar = h('progress', { max: 1, value: 0 });
    const peek = async () => { if (asking) { again = true; return; } asking = true; do { again = false; try { face.src = 'data:image/jpeg;base64,' + await call('media.peek', { id, at: start }); } catch { } } while (again && !result); asking = false; };
    const say = () => { text.textContent = `Shows ${clockText(start)} to ${clockText(Math.min(all, start + length))} and then starts over.`; };
    const stop = on('media', p => { if (p.id === id) bar.value = p.part; });
    dialog(close => {
      const go = btn('Use this part', async () => {
        busy = true; go.disabled = true; box.replaceChildren(h('p', {}, 'Getting the clip ready for the cooler…'), bar);
        try { result = { file: await call('media.keep', { id, start, length, tall: !!tall }), ...m }; } catch (e) { if (busy) toast(e.message, 'bad'); }
        busy = false; close();
      }, { cls: 'go' });
      box.append(...[all > 1.5 && slider('Start', 0, { max: Math.max(.1, all - 1), step: .1, show: clockText, input: v => { start = v; say(); peek(); } }), all > 1.5 && slider('Length', length, { min: 1, max: Math.min(60, all), step: .5, show: v => v + ' s', input: v => { length = v; say(); } }), text].filter(Boolean)); say(); peek();
      return [h('h2', {}, 'Which part of the video?'), face, box, h('div.acts', {}, btn('Cancel', close), go)];
    }, '', () => { stop(); busy = false; if (!result) call('media.drop', { id }).catch(() => { }); ok(result); });
  });
}
/** Reads a screen somebody shared and returns its number. */
export async function bringScreen() {
  try { const f = await choose('.mkscreen'); if (!f) return; const id = await send(f); return id && await call('design.import', { id }); } catch (e) { toast(e.message, 'bad'); }
}
/** Asks how a new screen should start: empty, with your own video, or with one of the ready-made ones. */
export async function chooseStart(screen, turn, use) {
  const [, H] = halves(screen, turn), turned = turn === 90 || turn === 270, ready = await call('design.ready', { turned }).catch(e => { toast(e.message, 'bad'); return []; });
  const all = [design('Empty', []), design('Your video with time', [item('picture', { full: true }), item('time', { y: H - 92, w: 230, h: 84, bold: true, outline: .45 })]), ...ready];
  dialog(close => [h('h2', {}, 'Start with'), h('p', {}, 'You can change every part of it afterwards.'), h('div.starts', {}, all.map((d, i) => {
    const face = h('img', { alt: '' }); if (i) call('design.draw', { design: d, turned }).then(b => { face.src = 'data:image/jpeg;base64,' + b; }).catch(() => { });
    return h('button.look', { style: { '--n': i }, onclick: () => { close(); use({ ...d, name: i ? d.name : 'My screen' }); } }, h('span.face' + (screen.round ? '.round' : ''), {}, i ? face : icon('plus')), h('span.cut', {}, d.name));
  })), h('div.acts', {}, btn('Cancel', close))], '.wide');
}

// ---- The editor ----
let copied = null;
export function mountDesign(root, { cooler, turn, id, close }) {
  const [W, H] = halves(cooler.screen, turn), short = 240; let d = clone(S.settings.designs.find(x => x.id === id)), sel = null, k = 1, op = null, color = -1, undo = [], redo = [], lastKey = '', lastAt = 0, fonts = null;
  const at = i => d.items.find(x => x.id === i), now = () => at(sel);

  // Every change goes to the engine whole. The next one waits until the last arrived, so nothing piles up while you drag.
  let flying = false, waiting = false;
  function push() {
    const n = S.settings.designs.findIndex(x => x.id === d.id); n < 0 ? S.settings.designs.push(d) : S.settings.designs[n] = d; editing();
    if (flying) { waiting = true; return; } flying = true; call('design.save', { design: d }).catch(e => toast(e.message, 'bad')).finally(() => { flying = false; if (waiting) { waiting = false; push(); } });
  }
  /** One drag, or one row of quick changes with the same key, is one step back. */
  function change(fn, key = '', redraw = false) {
    const t = performance.now(); if (!key || key !== lastKey || t - lastAt > 900) { undo.push(JSON.stringify(d)); if (undo.length > 200) undo.shift(); redo = []; }
    lastKey = key; lastAt = t; fn(d); push(); frame(); steps(); if (redraw) { list(); inspect(); } else names();
  }
  const set = (i, v, key, redraw) => change(() => Object.assign(at(i), v), key && key + i, redraw);
  function step(from, to) { if (!from.length) return; to.push(JSON.stringify(d)); d = JSON.parse(from.pop()); lastKey = ''; if (!now()) sel = null; push(); all(); }
  const back = { undo: () => step(undo, redo), redo: () => step(redo, undo) }; S.history = back;

  // ---- The picture with its handles ----
  const live = h('canvas', { 'aria-label': 'Your screen' }), glass = h('div.glass' + (cooler.screen.round ? '.round' : ''), {}, live), grip = (n, title) => h('i', { 'data-d': n, title });
  const box = h('div.pick', { hidden: true }, ['nw', 'n', 'ne', 'e', 'se', 's', 'sw', 'w'].map(n => grip(n)), grip('turn', 'Turn')), gx = h('div.guide.x', { hidden: true }), gy = h('div.guide.y', { hidden: true }), over = h('div.over', {}, gx, gy, box);
  const board = h('div.board', { tabIndex: 0, role: 'application', 'aria-label': 'Your screen. Arrow keys move what you picked' }, glass, over), hint = h('p.hint', {}, 'Drag to move. Hold Alt for free placing, Shift to keep it straight.');
  const show = image => { if (live.width !== image.width || live.height !== image.height) { live.width = image.width; live.height = image.height; } live.getContext('2d').drawImage(image, 0, 0); };
  function fit() { const r = board.getBoundingClientRect(); k = Math.max(.2, Math.min((r.width - 96) / (W * 2), (r.height - 120) / (H * 2), 720 / Math.max(W, H) / 2)); for (const e of [glass, over]) { e.style.width = W * 2 * k + 'px'; e.style.height = H * 2 * k + 'px'; } frame(); }
  const area = i => i.full ? { x: 0, y: 0, w: W * 2, h: H * 2, angle: 0 } : i;
  function frame() {
    const i = now(); box.hidden = !i; if (!i) return; const b = area(i);
    Object.assign(box.style, { left: (b.x + W - b.w / 2) * k + 'px', top: (b.y + H - b.h / 2) * k + 'px', width: b.w * k + 'px', height: b.h * k + 'px', transform: `rotate(${b.angle}deg)` });
    box.classList.toggle('fixed', i.full || i.locked); box.classList.toggle('tiny', Math.min(b.w, b.h) * k < 34); place?.();
  }
  const rad = a => a * Math.PI / 180, spin = (x, y, a) => [x * Math.cos(a) - y * Math.sin(a), x * Math.sin(a) + y * Math.cos(a)];
  const point = e => { const r = over.getBoundingClientRect(); return [(e.clientX - r.left) / k - W, (e.clientY - r.top) / k - H]; };
  const inside = (i, [x, y]) => { const b = area(i), [u, v] = spin(x - b.x, y - b.y, -rad(b.angle)), more = 6 / k, a = Math.abs(u) / (b.w / 2 + more), c = Math.abs(v) / (b.h / 2 + more), round = !i.full && (i.kind === 'ring' || i.kind === 'clock' || i.kind === 'shape' && (i.style === 'circle' || i.style === 'glow')); return round ? Math.hypot(a, c) <= 1 : a <= 1 && c <= 1; };
  /** The front thing under the mouse. What you already picked wins, and what fills the whole screen comes last. */
  function under(p) { const free = d.items.filter(i => !i.hidden && !i.locked && inside(i, p)).reverse(), i = now(); if (i && !i.full && free.includes(i)) return i; return free.find(x => !x.full) ?? free[0]; }
  const reach = i => { const a = rad(i.angle), c = Math.abs(Math.cos(a)), s = Math.abs(Math.sin(a)); return [(c * i.w + s * i.h) / 2, (s * i.w + c * i.h) / 2]; };
  const lines = (id, axis) => { const half = axis ? H : W, out = [0, -half, half]; for (const o of d.items) if (o.id !== id && !o.hidden && !o.full) { const r = reach(o)[axis], c = axis ? o.y : o.x; out.push(c, c - r, c + r); } return out; };
  /** Finds the nearest line for one of these edges and says how far it is. */
  function snap(edges, to) { let best = null; for (const e of edges) for (const l of to) { const far = l - e; if (Math.abs(far) < 7 / k && (!best || Math.abs(far) < Math.abs(best[0]))) best = [far, l]; } return best; }
  const guide = (x, y) => { gx.hidden = x == null; gy.hidden = y == null; if (x != null) gx.style.left = (x + W) * k + 'px'; if (y != null) gy.style.top = (y + H) * k + 'px'; };
  const tidy = v => Math.round(v * 10) / 10;

  const moving = (i, p) => { const { x, y } = i, r = reach(i), X = lines(i.id, 0), Y = lines(i.id, 1); return (q, e) => {
    let a = x + q[0] - p[0], b = y + q[1] - p[1]; if (e.shiftKey) Math.abs(a - x) > Math.abs(b - y) ? b = y : a = x;
    const sx = !e.altKey && snap([a - r[0], a, a + r[0]], X), sy = !e.altKey && snap([b - r[1], b, b + r[1]], Y); if (sx) a += sx[0]; if (sy) b += sy[0]; guide(sx?.[1], sy?.[1]);
    set(i.id, { x: Math.round(Math.max(-W - r[0] + 12, Math.min(W + r[0] - 12, a))), y: Math.round(Math.max(-H - r[1] + 12, Math.min(H + r[1] - 12, b))) }, 'drag' + op.n);
  }; };
  const sizing = (i, dir) => { const { x, y, w, h: tall, angle } = i, a = rad(angle), sx = dir.includes('e') ? 1 : dir.includes('w') ? -1 : 0, sy = dir.includes('s') ? 1 : dir.includes('n') ? -1 : 0, X = lines(i.id, 0), Y = lines(i.id, 1); return (q, e) => {
    q = [...q]; let gX, gY; if (!angle && !e.altKey) { const u = sx && snap([q[0]], X), v = sy && snap([q[1]], Y); if (u) { q[0] += u[0]; gX = u[1]; } if (v) { q[1] += v[0]; gY = v[1]; } }
    const [u, v] = spin(q[0] - x, q[1] - y, -a), mid = e.ctrlKey; let nw = sx ? Math.max(6, mid ? Math.abs(u) * 2 : sx * u + w / 2) : w, nh = sy ? Math.max(6, mid ? Math.abs(v) * 2 : sy * v + tall / 2) : tall;
    // Corners keep the form of things that look wrong without it. Shift does the opposite.
    if (sx && sy && EVEN.includes(i.kind) !== e.shiftKey) { const f = Math.max(nw / w, nh / tall); nw = w * f; nh = tall * f; if (gX != null && Math.abs(f - nh / tall) < 1e-6 && nw / w !== f) gX = null; }
    nw = Math.min(4000, nw); nh = Math.min(4000, nh); const [mx, my] = mid ? [0, 0] : spin(sx * (nw - w) / 2, sy * (nh - tall) / 2, a); guide(gX, gY); set(i.id, { x: tidy(x + mx), y: tidy(y + my), w: tidy(nw), h: tidy(nh) }, 'drag' + op.n);
  }; };
  const turning = i => (q, e) => { let a = Math.atan2(q[1] - i.y, q[0] - i.x) * 180 / Math.PI + 90; if (e.shiftKey) a = Math.round(a / 15) * 15; else if (!e.altKey && Math.abs(a - Math.round(a / 45) * 45) < 3) a = Math.round(a / 45) * 45; a = ((a + 180) % 360 + 360) % 360 - 180; set(i.id, { angle: Math.round(a) }, 'drag' + op.n); };
  let drags = 0;
  board.addEventListener('pointerdown', e => {
    if (e.button) return; board.focus({ preventScroll: true }); const p = point(e), dir = e.target.dataset?.d, i = dir ? now() : under(p); if (i?.id !== sel) pick(i?.id ?? null); if (!i || i.full || i.locked) return;
    const start = clone(i); op = { n: ++drags, from: [e.clientX, e.clientY], go: null, make: () => dir === 'turn' ? turning(start) : dir ? sizing(start, dir) : moving(start, p) }; board.setPointerCapture(e.pointerId);
  });
  board.addEventListener('pointermove', e => {
    if (!op) { board.style.cursor = !e.target.dataset?.d && (i => i && !i.full && !i.locked)(under(point(e))) ? 'move' : ''; return; }
    // A click with a shaky hand is still a click.
    if (!op.go) { if (Math.hypot(e.clientX - op.from[0], e.clientY - op.from[1]) < 3) return; op.go = op.make(); if (now().motion) call('design.hold', { id: sel }).catch(() => { }); } op.go(point(e), e);
  });
  const drop = () => { if (!op) return; const went = op.go; op = null; guide(); if (went) { inspect(); call('design.hold', { id: '' }).catch(() => { }); } };
  board.addEventListener('pointerup', drop); board.addEventListener('lostpointercapture', drop);
  board.addEventListener('dblclick', e => { const i = under(point(e)); if (!i) return; pick(i.id); if (i.kind === 'picture') swap(i.id); else side.querySelector('textarea, select')?.focus(); });
  board.addEventListener('contextmenu', e => { const i = under(point(e)); if (i) { pick(i.id); options(i.id, e); } });

  // ---- Things you can do ----
  const pick = i => { if (i === sel) return; sel = i; color = -1; list(); inspect(); frame(); };
  function add(i, low) { if (d.items.length >= MOST) return toast(`A screen holds up to ${MOST} things.`, 'bad'); sel = i.id; color = -1; change(() => low ? d.items.unshift(i) : d.items.push(i), '', true); }
  async function addPicture(file) { const m = await bring(H > W, file); if (!m) return; const first = !d.items.some(i => i.full), f = Math.min(1, W * 1.3 / m.width, H * 1.3 / m.height) || 1; add(item('picture', { file: m.file, full: first, w: Math.max(20, Math.round(m.width * f)), h: Math.max(20, Math.round(m.height * f)) }), first); }
  async function swap(i) { const m = await bring(H > W); if (m && at(i)) set(i, { file: m.file }, '', true); }
  const remove = i => { if (i === sel) sel = null; change(() => { d.items = d.items.filter(x => x.id !== i); }, '', true); };
  const double = i => add({ ...clone(at(i)), id: layerId(), x: at(i).x + (at(i).full ? 0 : 16), y: at(i).y + (at(i).full ? 0 : 16) });
  const order = (i, to) => change(() => { const from = d.items.findIndex(x => x.id === i), [x] = d.items.splice(from, 1); d.items.splice(Math.max(0, Math.min(d.items.length, to(from))), 0, x); }, '', true);
  /** A picture or animation that fills the screen goes behind the rest, or it would hide everything. */
  const full = i => change(() => {
    const x = at(i); if (x.full) return Object.assign(x, { full: false, x: 0, y: 0, angle: 0, w: Math.round(W * 1.4), h: Math.round(H * 1.4) }); x.full = true;
    if (x.kind === 'picture' || x.kind === 'look') { const rest = d.items.filter(o => o !== x), to = rest.findIndex(o => !o.full); rest.splice(to < 0 ? rest.length : to, 0, x); d.items = rest; }
  }, '', true);
  const options = (i, e) => menu(e.clientX ? { getBoundingClientRect: () => new DOMRect(e.clientX, e.clientY - 6, 190, 0) } : e.currentTarget, [
    ['Make a copy', 'copy', () => double(i)], ['To the front', 'up', () => order(i, () => MOST)], ['To the back', 'down', () => order(i, () => 0)], ['Fill the screen', 'full', () => full(i)].map((v, n) => n === 0 && at(i).full ? 'Smaller again' : v),
    [at(i).locked ? 'Unlock' : 'Lock', at(i).locked ? 'free' : 'lock', () => set(i, { locked: !at(i).locked }, '', true)], ['Rename', 'edit', () => rename(i)], ['Remove', 'trash', () => remove(i), 'bad']]);
  const rename = i => dialog(end => { const t = h('input', { value: at(i).name || title(at(i)), maxLength: 60, style: { width: '100%' }, onkeydown: e => e.key === 'Enter' && ok() }); t.type = 'text'; const ok = () => { end(); set(i, { name: t.value.trim() }, '', true); }; return [h('h2', {}, 'Name'), t, h('div.acts', {}, btn('Cancel', end), btn('Save', ok, { cls: 'go' }))]; });
  const keys = e => {
    if (e.target.closest?.('input,select,textarea') || document.querySelector('.veil,.menu')) return; const i = now(), key = e.key.toLowerCase(), done = () => { e.preventDefault(); e.stopPropagation(); };
    if (e.ctrlKey && key === 'v' && copied) { done(); return add({ ...clone(copied), id: layerId(), x: copied.x + 16, y: copied.y + 16 }); }
    if (!i) return; const move = { arrowleft: [-1, 0], arrowright: [1, 0], arrowup: [0, -1], arrowdown: [0, 1] }[key];
    if (move && !e.target.closest?.('.layers')) { done(); if (i.full || i.locked) return; const f = e.shiftKey ? 10 : 1; set(i.id, { x: tidy(Math.max(-4000, Math.min(4000, i.x + move[0] * f))), y: tidy(Math.max(-4000, Math.min(4000, i.y + move[1] * f))) }, 'nudge'); }
    else if (key === 'delete' || key === 'backspace') { done(); remove(i.id); } else if (key === 'escape') { done(); pick(null); }
    else if (e.ctrlKey && key === 'd') { done(); double(i.id); } else if (e.ctrlKey && key === 'c') { done(); copied = clone(i); } else if (e.ctrlKey && key === 'x') { done(); copied = clone(i); remove(i.id); }
    else if (e.ctrlKey && key === ']') { done(); order(i.id, n => n + 1); } else if (e.ctrlKey && key === '[') { done(); order(i.id, n => n - 1); }
  };
  addEventListener('keydown', keys);
  // A file can also be dropped on the screen or pasted.
  board.addEventListener('dragover', e => { if (e.dataTransfer.types.includes('Files')) { e.preventDefault(); e.dataTransfer.dropEffect = 'copy'; } });
  board.addEventListener('drop', e => { const f = e.dataTransfer.files[0]; if (f) { e.preventDefault(); addPicture(f); } });
  const paste = e => { const f = e.clipboardData?.files[0]; if (f && !e.target.closest?.('input,textarea') && !document.querySelector('.veil')) { e.preventDefault(); addPicture(f); } }; addEventListener('paste', paste);

  // ---- The list, front first ----
  const layers = h('div.layers', { role: 'listbox', 'aria-label': 'What is on the screen, front first' }); let dragged = null;
  const names = () => { for (const r of layers.children) { const i = at(r.dataset.id); if (i) r.querySelector('.cut').textContent = title(i); } };
  function list() {
    layers.replaceChildren(...d.items.toReversed().map(i => {
      const r = h('div.layer', { tabIndex: 0, role: 'option', 'data-id': i.id, draggable: true, 'aria-current': i.id === sel, 'aria-selected': i.id === sel, onclick: () => pick(i.id), onkeydown: e => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); pick(i.id); } }, ondblclick: () => rename(i.id), oncontextmenu: e => { pick(i.id); options(i.id, e); },
        ondragstart: e => { dragged = i.id; e.dataTransfer.effectAllowed = 'move'; e.dataTransfer.setData('text/plain', ''); }, ondragend: () => { dragged = null; for (const x of layers.children) x.classList.remove('above', 'below'); },
        ondragover: e => { if (!dragged || dragged === i.id) return; e.preventDefault(); const q = r.getBoundingClientRect(), low = e.clientY > q.top + q.height / 2; r.classList.toggle('below', low); r.classList.toggle('above', !low); }, ondragleave: () => r.classList.remove('above', 'below'),
        ondrop: e => { e.preventDefault(); if (!dragged || dragged === i.id) return; const low = r.classList.contains('below'), who = dragged; change(() => { const [x] = d.items.splice(d.items.findIndex(x => x.id === who), 1); d.items.splice(d.items.findIndex(x => x.id === i.id) + (low ? 0 : 1), 0, x); }, '', true); } },
        icon(KINDS[i.kind][1]), h('span.grow.cut', {}, title(i)), i.locked && btn('', e => { e.stopPropagation(); set(i.id, { locked: false }, '', true); }, { ic: 'lock', cls: 'quiet sm sq', title: 'Unlock' }), btn('', e => { e.stopPropagation(); set(i.id, { hidden: !i.hidden }, '', true); }, { ic: i.hidden ? 'hide' : 'eye', cls: 'quiet sm sq', title: i.hidden ? 'Show' : 'Hide' }));
      if (i.hidden) r.classList.add('off'); return r;
    }), h('button.layer', { 'aria-current': sel === null, onclick: () => pick(null) }, h('span.strip', { style: { background: d.colors.length > 1 ? `linear-gradient(90deg,${d.colors.join(',')})` : d.colors[0] } }), h('span.grow', {}, 'Background')));
  }

  // ---- Settings of what you picked ----
  const side = h('section.edside', { 'aria-label': 'Settings' }); let place = null;
  const row = (label, control) => h('label.row', {}, h('span.grow', {}, label), control), group = (name, ...kids) => { kids = kids.filter(Boolean); return kids.length && h('div.stack.s', {}, name && h('h3', {}, name), kids); };
  const field = (label, value, low, high, use, step = 1) => { const i = h('input', { 'aria-label': label, min: low, max: high, step, value: +(+value).toFixed(2) }); i.type = 'number'; i.min = low; i.max = high; i.step = step; i.value = +(+value).toFixed(2); i.oninput = () => { const v = i.value === '' ? NaN : +i.value; if (Number.isFinite(v) && v >= low && v <= high) use(v); }; i.onchange = () => { const v = +i.value; if (i.value === '' || !Number.isFinite(v)) return; const w = Math.max(low, Math.min(high, v)); if (w !== v) { i.value = w; use(w); } }; return i; };
  const pickOne = (value, options, use, label) => h('div.seg', { role: 'group', 'aria-label': label }, options.map(([v, t, ic]) => { const b = h('button', { 'aria-pressed': v === value, title: ic && t, 'aria-label': t, onclick: () => use(v) }, ic ? icon(ic) : t); return b; }));
  const drop1 = (value, groups, use, label) => { const s = h('select', { 'aria-label': label, onchange: () => use(s.value) }, groups.map(([g, options]) => { const o = options.map(([v, t]) => h('option', { value: v, selected: v === value }, t)); return g ? (e => { e.label = g; e.append(...o); return e; })(document.createElement('optgroup')) : o; })); s.style.width = '100%'; return s; };
  /** A row of colors. A click opens the color wheel below them. */
  function colors(cs, use, { least = 1, most = 6, first = 0 } = {}) {
    const n = color - first, open = n >= 0 && n < cs.length, put = redraw => use([...cs], redraw), boxes = cs.map((v, i) => h('button', { style: { '--c': v }, 'aria-label': `Color ${i + 1}, ${v}`, 'aria-pressed': n === i, onclick: () => { color = n === i ? -1 : first + i; inspect(); } }));
    return h('div.stack.s', {}, h('div.cols', {}, boxes, cs.length < most && h('button.add', { title: 'Add a color', 'aria-label': 'Add a color', onclick: () => { cs.push(cs.at(-1) ?? '#FFFFFF'); color = first + cs.length - 1; put(true); } }, icon('plus'))),
      open && h('div.stack.s', {}, wheel(cs[n], v => { cs[n] = v; boxes[n].style.setProperty('--c', v); put(); }), h('div.row', {}, h('div.recent.grow', {}, [...new Set(['#FFFFFF', '#000000', ...S.settings.recentColors])].slice(0, 9).map(c => h('button', { style: { '--c': c, boxShadow: 'inset 0 0 0 1px #fff3' }, 'aria-label': 'Use ' + c, onclick: () => { cs[n] = c; put(true); } }))), cs.length > least && btn('', () => { cs.splice(n, 1); color = -1; put(true); }, { ic: 'trash', cls: 'sm sq quiet', title: 'Remove this color' }))));
  }
  function sensors(i) {
    const by = S.hardware.map(x => [x.name, S.sensors.filter(s => s.deviceId === x.id).map(s => [s.id, sensorName(s)])]).filter(x => x[1].length), known = SOURCES.some(s => s[0] === i.source) || S.index.has(i.source);
    return drop1(i.source, [['Works on every PC', SOURCES], ...(known ? [] : [['Missing', [[i.source, 'Not found on this PC']]]]), ...by], v => {
      const kind = v.endsWith('-load') ? 'load' : S.sensors[S.index.get(v)]?.kind ?? 'temperature', has = S.values[S.index.get(v)] ?? 0, round = (n, m) => Math.ceil(n * 1.4 / m) * m;
      const [low, high] = { temperature: [20, 95], load: [0, 100], control: [0, 100], fan: [0, Math.max(2000, round(has, 500))], power: [0, Math.max(100, round(has, 50))], clock: [0, Math.max(5000, round(has, 1000))], voltage: [0, Math.max(1.5, round(has, 1))] }[kind] ?? [0, Math.max(1, round(has, 10))];
      set(i.id, { source: v, low, high }, '', true);
    }, 'What it shows');
  }
  function lettering(i) {
    const f = drop1(i.font, [['', [['', 'MK RGB'], ...(fonts ?? (i.font ? [i.font] : [])).map(n => [n, n])]]], v => set(i.id, { font: v }), 'Font');
    if (!fonts) call('fonts').then(all => { fonts = all; if (f.isConnected && document.activeElement !== f) f.replaceWith(lettering(at(i.id)).font); }).catch(() => { });
    const flip = (key, t, style) => h('button', { 'aria-pressed': i[key], 'aria-label': t, title: t, style, onclick: () => set(i.id, { [key]: !i[key] }, '', true) }, t[0]);
    return { font: f, more: h('div.row', {}, h('div.seg', {}, flip('bold', 'Bold', { fontWeight: 700 }), flip('italic', 'Italic', { fontStyle: 'italic' })), pickOne(i.align, [['left', 'Left', 'left'], ['center', 'Middle', 'center'], ['right', 'Right', 'right']], v => set(i.id, { align: v }, '', true), 'Side')) };
  }
  function own(i) {
    const up = (v, key, redraw) => set(i.id, v, key, redraw), variants = KINDS[i.kind][3], text = WORDS.includes(i.kind) || i.kind === 'clock' && i.style === 'numbers', part = [], letters = text && lettering(i);
    const sl = (label, key, o) => slider(label, i[key], { ...o, input: v => up({ [key]: v }, key) }), sw = (label, key, redraw, on = v => v) => row(label, toggle(on(i[key]), v => up({ [key]: on(v) }, '', redraw), label)), deg = { min: -180, max: 180, step: 1, show: v => Math.round(v) + '°' };
    if (i.kind === 'text') { const t = h('textarea', { value: i.text, rows: 2, maxLength: 400, 'aria-label': 'Text', placeholder: 'Write something' }); t.oninput = () => up({ text: t.value }, 'text'); part.push(t); }
    if (READS.includes(i.kind)) part.push(sensors(i));
    if (i.kind === 'reading') { const t = h('input', { value: i.text, maxLength: 60, placeholder: 'Nothing', 'aria-label': 'Words in front', style: { width: '130px' } }); t.type = 'text'; t.oninput = () => up({ text: t.value }, 'text'); part.push(row('Words in front', t), sw('Show the unit', 'unit'), row('Digits after the point', pickOne(i.decimals, [[0, '0'], [1, '1'], [2, '2']], v => up({ decimals: v }, '', true), 'Digits after the point'))); }
    if (i.kind === 'look') part.push(drop1(i.look, ['Videos', 'In your own colors'].map(g => [g, S.looks.filter(l => l.group === g).map(l => [l.id, l.name])]), v => up({ look: v, colors: [] }, '', true), 'Animation'), sw('Black is see-through', 'clear'));
    if (i.kind === 'picture') part.push(btn(i.file ? 'Choose another file' : 'Choose a picture, GIF or video', () => swap(i.id), { ic: 'open', cls: i.file ? '' : 'go' }));
    if (variants.length) part.push(variants.length > 4 ? drop1(i.style, [['', variants]], v => up({ style: v }, '', true), 'Kind') : pickOne(i.style, variants, v => up({ style: v }, '', true), 'Kind'));
    if (i.kind === 'time' && i.style === 'time' || i.kind === 'clock') part.push(sw('Seconds', 'seconds'));
    if (i.kind === 'picture' && i.file) part.push(sl('Zoom', 'zoom', { min: .2, max: 4 }), i.style !== 'stretch' && sl('Left or right', 'panX', { min: -1, show: v => Math.round(v * 100) }), i.style !== 'stretch' && sl('Up or down', 'panY', { min: -1, show: v => Math.round(v * 100) }), sw('Mirror it', 'flip'), /\.(gif|clip)$/.test(i.file) && !i.motion && sl('Speed', 'speed'));
    if (['ring', 'bar', 'graph'].includes(i.kind) || i.byValue) part.push(h('div.row', {}, h('span.grow', {}, 'Empty at'), field('Empty at', i.low, -1e9, 1e9, v => up({ low: v }, 'low'), 'any')), h('div.row', {}, h('span.grow', {}, 'Full at'), field('Full at', i.high, -1e9, 1e9, v => up({ high: v }, 'high'), 'any')));
    if (i.kind === 'ring') part.push(sl('Thickness', 'thick', { min: .02 }), sl('Starts at', 'start', { ...deg, min: -360, max: 360 }), sl('Length', 'sweep', { min: 10, max: 360, step: 1, show: v => Math.round(v) + '°' }), i.style === 'smooth' && sw('Round ends', 'round', false, v => typeof v === 'boolean' ? +v : v > .5), sw('Other way round', 'flip'));
    if (i.kind === 'bar') part.push(sl('Round corners', 'round'), sw('Other way round', 'flip'));
    if (i.kind === 'graph') part.push(row('Shows the last', drop2(i.span, [[30, '30 seconds'], [60, 'Minute'], [120, '2 minutes']], v => up({ span: +v }))), i.style !== 'bars' && sl('Thickness', 'thick'));
    if (i.kind === 'shape' && !['line', 'glow'].includes(i.style)) part.push(sl('Only a line around it', 'thick', { show: v => v ? Math.round(v * 100) + '%' : 'Off', done: () => inspect() }), i.style === 'box' && sl('Round corners', 'round'));
    if (i.kind === 'look' && !i.motion) part.push(sl('Speed', 'speed'));

    const paint = [], uses = i.kind !== 'picture' && !(i.kind === 'look' && !S.looks.find(l => l.id === i.look)?.uses.includes('colors'));
    if (uses) {
      paint.push(sw('Use the colors of my lights', 'match', true)); const base = i.kind === 'look' && !i.colors.length ? S.looks.find(l => l.id === i.look)?.colors ?? [] : i.colors;
      if (!i.match) paint.push(colors([...base], (cs, redraw) => up({ colors: cs }, redraw ? '' : 'color', redraw), { least: 1 }), i.kind === 'look' && i.colors.length > 0 && btn('Original colors', () => { color = -1; up({ colors: [] }, '', true); }, { cls: 'sm' }));
      if (READS.includes(i.kind) && (i.colors.length > 1 || i.match)) paint.push(sw('The reading picks the color', 'byValue', true));
      if ((i.colors.length > 1 || i.match) && !i.byValue && (WORDS.includes(i.kind) || i.kind === 'shape' && i.style !== 'glow')) paint.push(sl('Direction of the fade', 'slant', deg));
    }
    if (['ring', 'bar', 'graph', 'clock'].includes(i.kind) || i.kind === 'shape' && i.thick > 0 && !['line', 'glow'].includes(i.style)) paint.push(row('Behind it', toggle(i.back !== '', v => { color = -1; up({ back: v ? '#262A33' : '' }, '', true); }, 'A color behind it')), i.back && colors([i.back], (cs, redraw) => up({ back: cs[0] }, redraw ? '' : 'back', redraw), { most: 1, first: 10 }));

    const fx = [sl('Opacity', 'opacity'), (WORDS.includes(i.kind) || ['ring', 'bar', 'graph'].includes(i.kind) || i.kind === 'shape' && i.style !== 'glow') && sl('Glow', 'glow'), WORDS.includes(i.kind) && sl('Dark edge', 'outline'), (i.kind === 'picture' || i.kind === 'look' || i.kind === 'graph' && i.back) && !i.full && sl('Round corners', 'round'),
      row('Movement', drop2(i.motion, MOTIONS, v => up({ motion: v }, '', true))), i.motion && sl('Speed', 'speed')];
    const spots = { x: ['Left, right', -4000, 4000], y: ['Up, down', -4000, 4000], w: ['Width', 1, 4000], h: ['Height', 1, 4000], angle: ['Turned', -360, 360] }, numbers = {};
    for (const [key, [label, low, high]] of Object.entries(spots)) numbers[key] = field(label, i[key], low, high, v => up({ [key]: v }, 'at' + key));
    place = () => { const x = now(); if (x) for (const key in numbers) if (document.activeElement !== numbers[key]) numbers[key].value = +(+x[key]).toFixed(1); };
    const small = (label, ic, act) => btn('', act, { ic, title: label, cls: 'sm sq' });
    return [
      h('div.row', {}, h('h2.grow.cut', {}, label(i)), btn('', () => double(i.id), { ic: 'copy', title: 'Make a copy', cls: 'quiet sm sq' }), btn('', e => options(i.id, { currentTarget: e.currentTarget }), { ic: 'more', title: 'More', cls: 'quiet sm sq' }), btn('', () => remove(i.id), { ic: 'trash', title: 'Remove', cls: 'quiet sm sq' })),
      group('', ...part), letters && group('Letters', letters.font, letters.more), group('Colors', ...paint), group('Look', ...fx),
      group('Place', row('Fill the whole screen', toggle(i.full, () => full(i.id), 'Fill the whole screen')), !i.full && h('div.spots', {}, Object.entries(spots).map(([key, [label]]) => h('label', {}, h('span', {}, label), numbers[key]))), !i.full && h('div.row', {}, small('To the middle, sideways', 'midx', () => up({ x: 0 }, '', true)), small('To the middle, up and down', 'midy', () => up({ y: 0 }, '', true)), small('Turn it straight', 'undo', () => up({ angle: 0 }, '', true))))];
  }
  const drop2 = (value, options, use) => { const s = drop1(value, [['', options]], use); s.style.width = '150px'; return s; };
  function inspect() {
    const top = side.scrollTop; place = null; const i = now();
    side.replaceChildren(...(i ? own(i) : [h('h2', {}, 'Background'), group('Colors', colors([...d.colors], (cs, redraw) => change(() => { d.colors = cs; }, redraw ? '' : 'ground', redraw)), d.colors.length > 1 && slider('Direction of the fade', d.slant, { min: -180, max: 180, step: 1, show: v => Math.round(v) + '°', input: v => change(() => { d.slant = v; }, 'slant') })),
      h('p', {}, d.items.length ? 'Pick something on the screen or in the list to change it.' : 'Nothing is on your screen yet. Add something on the left.')]).filter(Boolean)); side.scrollTop = top; names();
  }

  // ---- The page ----
  const name = h('input', { value: d.name, maxLength: 60, 'aria-label': 'Name of this screen', spellcheck: false }); name.type = 'text'; name.oninput = () => { if (name.value.trim()) change(() => { d.name = name.value.trim(); }, 'name'); }; name.onkeydown = e => { if (e.key === 'Enter') board.focus(); };
  const less = btn('', back.undo, { ic: 'undo', title: 'Undo (Ctrl+Z)', cls: 'quiet sq' }), more = btn('', back.redo, { ic: 'redo', title: 'Redo (Ctrl+Y)', cls: 'quiet sq' }), steps = () => { less.disabled = !undo.length; more.disabled = !redo.length; };
  const adds = h('div.adds', {}, ['picture', 'look', 'text', 'reading', 'ring', 'bar', 'graph', 'time', 'clock', 'shape'].map(kind => [kind, KINDS[kind]]).map(([kind, [label, ic]]) => h('button' + (kind === 'picture' || kind === 'look' ? '.long' : ''), { onclick: () => kind === 'picture' ? addPicture() : add(item(kind)) }, icon(ic), { time: 'Time', clock: 'Clock' }[kind] ?? label)));
  const all = () => { if (document.activeElement !== name) name.value = d.name; list(); inspect(); frame(); steps(); };
  const page = h('div.ed', {}, h('div.edtop', {}, btn('', close, { ic: 'back', title: 'Back to all screens', cls: 'quiet sq' }), h('div.title.grow', {}, name), less, more, btn('Share', () => call('design.export', { id: d.id }).then(p => p && toast('Saved. Anyone with MK RGB can open that file.')).catch(e => toast(e.message, 'bad')), { ic: 'save', cls: 'quiet' }), btn('Done', close, { cls: 'go' })),
    h('section.edleft', { 'aria-label': 'Parts' }, h('h3', {}, 'Add'), adds, h('h3', {}, 'On the screen'), layers), h('div.edmid', {}, board, hint), side);
  root.append(page); const size = new ResizeObserver(fit); size.observe(board); all(); if (S.screen) show(S.screen);
  const look = () => call('previews', { cooler: seen(), looks: false, editor: seen() }).catch(() => { }); look();
  const stops = [on('cooler', show), on('seen', look), on('state', () => { if (!flying && !waiting && !S.settings.designs.some(x => x.id === d.id)) close(); })];
  return () => { stops.forEach(f => f()); size.disconnect(); removeEventListener('keydown', keys); removeEventListener('paste', paste); if (S.history === back) S.history = null; page.remove(); call('previews', { editor: false }).catch(() => { }); };
}
/** Asks before a screen is deleted, because it can hold a lot of work. */
export const dropDesign = (x, then) => confirm(`Delete “${x.name}”?`, 'This removes the screen you made.', 'Delete', async () => { const s = clone(x), used = then(); await run('design.remove', { id: x.id }); toast('Deleted.', '', ['Undo', async () => { await run('design.save', { design: s }); if (used) run('screen', { look: 'own', design: s.id }); }]); }, true);
