// Connection to the engine, shared state and small building blocks.
export const S = { ready: false, sensors: [], devices: [], fans: [], values: [], trail: [], settings: null, effects: [] };
const listeners = new Map();
export const on = (name, fn) => { (listeners.get(name) ?? listeners.set(name, new Set()).get(name)).add(fn); return () => listeners.get(name).delete(fn); };
export const emit = (name, v) => listeners.get(name)?.forEach(f => f(v));
/** False while nobody can see the window, because it is minimized, covered by others or the PC is locked. Raises 'seen' when it changes. */
export const seen = () => !document.hidden && !S.covered;
document.addEventListener('visibilitychange', () => emit('seen'));

let next = 1, send; const calls = new Map();
export const call = (m, a = {}) => new Promise((ok, bad) => { const id = next++; calls.set(id, { ok, bad }); send(JSON.stringify({ id, m, a })); });
/** Like call, but shows a problem instead of throwing. Returns undefined when it failed. */
export const run = (m, a) => call(m, a).catch(e => { toast(e.message, 'bad'); });

let hold = 0;
export const editing = () => { hold = performance.now() + 900; };
function receive(text) {
  const body = text.slice(1);
  switch (text[0]) {
    case 'F': S.rgb = bytes(body); emit('frame', S.rgb); break;
    case 'N': emit('scenes', bytes(body)); break;
    case 'P': emit('preview', bytes(body)); break;
    case 'S': { const d = JSON.parse(body); S.values = d.v; S.trail.push(d); if (S.trail.length > 90) S.trail.shift(); emit('values', d); break; }
    case 'C': picture(bytes(body), 'cooler'); break;
    case 'L': picture(bytes(body), 'looks'); break;
    case 'G': emit('media', JSON.parse(body)); break;
    case 'V': S.covered = body === '0'; emit('seen'); break;
    case 'E': toast(JSON.parse(body), 'bad'); break;
    case 'R': { const d = JSON.parse(body), c = calls.get(d.id); calls.delete(d.id); d.e != null ? c?.bad(new Error(d.e)) : c?.ok(d.r); break; }
    case 'T': accept(JSON.parse(body)); break;
  }
}
/** Pictures of the cooler's screen arrive as small JPEGs. One that took longer to unpack than the next is dropped. */
const turns = { cooler: 0, looks: 0 }, shown = { cooler: 0, looks: 0 };
async function picture(data, name) {
  const turn = ++turns[name], image = await createImageBitmap(new Blob([data], { type: 'image/jpeg' })).catch(() => null); if (!image) return; if (turn < shown[name]) return image.close(); shown[name] = turn;
  if (name === 'cooler') { const old = S.screen; S.screen = image; emit(name, image); old?.close(); } else if (listeners.get(name)?.size) emit(name, image); else image.close();
}
const bytes = Uint8Array.fromBase64 ? b => Uint8Array.fromBase64(b) : b => { const s = atob(b), to = new Uint8Array(s.length); for (let i = 0; i < to.length; i++) to[i] = s.charCodeAt(i); return to; };
export function accept(d) {
  // While you drag a slider, your copy of the scenes is newer than the engine's reply.
  if (performance.now() < hold && S.settings) { d.settings.scenes = S.settings.scenes; d.settings.designs = S.settings.designs; }
  const { devices, ...rest } = d; Object.assign(S, rest);
  let start = 0; const by = new Map(devices.map(x => [x.id, x]));
  S.devices = d.lit.map(id => { const x = { ...by.get(id), start }; start += x.ledCount; by.delete(id); return x; });
  S.unlit = [...by.values()];
  S.index = new Map(S.sensors.map((s, i) => [s.id, i])); S.ready = true;
  document.body.classList.toggle('calm', S.settings.reducedMotion);
  emit('state');
}
export async function connect() {
  if (window.chrome?.webview) { const w = window.chrome.webview; w.addEventListener('message', e => receive(e.data)); send = t => w.postMessage(t); }
  else await new Promise((ok, bad) => { const w = new WebSocket(`ws://${location.host}/ws`); w.onopen = ok; w.onerror = bad; w.onmessage = e => receive(e.data); send = t => w.send(t); w.onclose = () => toast('Lost contact with MK RGB.', 'bad'); });
  [S.effects, S.looks] = await Promise.all([call('effects'), call('looks')]); accept(JSON.parse(await call('state')));
}

// ---- Page building ----
export function h(tag, props, ...kids) {
  const [name, ...cls] = tag.split('.'), e = document.createElement(name || 'div'); if (cls.length) e.className = cls.join(' ');
  for (const [k, v] of Object.entries(props ?? {})) {
    if (v == null) continue;
    if (k.startsWith('on')) e.addEventListener(k.slice(2), v); else if (k === 'style') for (const [a, b] of Object.entries(v)) a.startsWith('--') ? e.style.setProperty(a, b) : e.style[a] = b;
    else if (k in e && !['list', 'type', 'role'].includes(k)) e[k] = v; else e.setAttribute(k, v);
  }
  e.append(...kids.flat(9).filter(x => x != null && x !== false)); return e;
}
const P = {
  lights: 'M12 3a6 6 0 0 0-3.6 10.8c.7.6 1.1 1.3 1.1 2.2h5c0-.9.4-1.6 1.1-2.2A6 6 0 0 0 12 3zM10 19h4M10.8 21.5h2.4', scenes: 'M4 5h7v7H4zM13 5h7v4h-7zM13 11h7v8h-7zM4 14h7v5H4z', devices: 'M5 3h10a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2zM10 8.5a2.5 2.5 0 1 0 0 .01M10 16.5a1.8 1.8 0 1 0 0 .01M20 8v8',
  screen: 'M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18zM12 7.200a4.800 4.800 0 1 0 4.800 4.800M12 12l2.600-2.600', sensors: 'M3 13h4l2.5-7 4 12 2.5-7H21', fans: 'M12 10.2a1.8 1.8 0 1 0 0 3.6 1.8 1.8 0 0 0 0-3.6zM12 10c-3-3-2-7 1-7s4 3 0 7zM14 12c3-3 7-2 7 1s-3 4-7 0zM12 14c3 3 2 7-1 7s-4-3 0-7zM10 12c-3 3-7 2-7-1s3-4 7 0z', rules: 'M13 2 5 13.5h6L10 22l9-12.5h-6.5z', settings: 'M4 7h9M17 7h3M4 17h3M11 17h9M15 4.8a2.2 2.2 0 1 0 0 4.4 2.2 2.2 0 0 0 0-4.4zM9 14.8a2.2 2.2 0 1 0 0 4.4 2.2 2.2 0 0 0 0-4.4z',
  text: 'M5 7V5h14v2M12 5v14M9 19h6', ring: 'M6.300 17.700a8 8 0 1 1 11.400 0M12 12l3.500-4', bar: 'M3 9h18v6H3zM3 12h10', graph: 'M4 4v16h16M7.500 15l3.500-5 3 3 5-7', time: 'M3 6h18v12H3zM8 9.500v5M12 10.500h.01M12 13.500h.01M16 9.500v5', clock: 'M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18zM12 7v5l3.500 2', picture: 'M4 5h16v14H4zM4 16l5-5 4 4 2.500-2.500L20 17M15.500 8.700a.8.8 0 1 0 0 .01', spark: 'M12 3l2.200 6.800L21 12l-6.800 2.200L12 21l-2.200-6.800L3 12l6.800-2.200z', shape: 'M4 10h10v10H4zM10 10a6 6 0 1 1 4 5.700', lock: 'M6 11h12v9H6zM8.500 11V8a3.500 3.500 0 0 1 7 0v3', free: 'M6 11h12v9H6zM8.500 11V8a3.500 3.500 0 0 1 6.700-1.400', back: 'M15 5l-7 7 7 7', midx: 'M12 3v18M7 8h10v8H7z', midy: 'M3 12h18M8 7h8v10H8z', full: 'M4 9V4h5M15 4h5v5M20 15v5h-5M9 20H4v-5', left: 'M4 6h16M4 12h9M4 18h13', center: 'M4 6h16M7.500 12h9M5.500 18h13', right: 'M4 6h16M11 12h9M7 18h13',
  plus: 'M12 5v14M5 12h14', x: 'M6 6l12 12M18 6 6 18', undo: 'M9 14 4 9l5-5M4 9h10a6 6 0 0 1 0 12h-3', redo: 'm15 14 5-5-5-5M20 9H10a6 6 0 0 0 0 12h3', more: 'M5 12h.01M12 12h.01M19 12h.01', search: 'M11 4a7 7 0 1 0 0 14 7 7 0 0 0 0-14zM20.5 20.5 16 16', copy: 'M9 9h11v11H9zM5 15H4V4h11v1', trash: 'M4 7h16M9 7V4h6v3M6 7l1 13h10l1-13', save: 'M12 3v12M7 10l5 5 5-5M4 20h16', open: 'M12 15V3M7 8l5-5 5 5M4 20h16', edit: 'M4 20l1-4L16 5l3 3L8 19z', up: 'm6 15 6-6 6 6', down: 'm6 9 6 6 6-6', eye: 'M2 12s4-7 10-7 10 7 10 7-4 7-10 7S2 12 2 12zM12 9.2a2.8 2.8 0 1 0 0 5.6 2.8 2.8 0 0 0 0-5.6z', hide: 'M4 4l16 16M9.5 5.4A10 10 0 0 1 12 5c6 0 10 7 10 7a17 17 0 0 1-3 3.6M6.3 6.8A17 17 0 0 0 2 12s4 7 10 7a9.600 9.600 0 0 0 4.500-1.100', pin: 'M9 4h6l-1 6 3 3H7l3-3zM12 13v7', bell: 'M6 16V11a6 6 0 0 1 12 0v5l1.500 2h-15zM10 21h4', find: 'M4 12a8 8 0 1 1 2.300 5.700M4 20v-3.500h3.500', flash: 'M12 2v3M12 19v3M2 12h3M19 12h3M5 5l2 2M17 17l2 2M19 5l-2 2M7 17l-2 2M12 9a3 3 0 1 0 0 6 3 3 0 0 0 0-6z', check: 'm5 12.500 4.500 4.500L19 7.500', shuffle: 'M3 7h4l10 10h4M3 17h4l3-3M14 10l3-3h4M18 4l3 3-3 3M18 14l3 3-3 3', power: 'M12 3v9M6.500 6.500a8 8 0 1 0 11 0'
};
export const icon = n => { const s = document.createElementNS('http://www.w3.org/2000/svg', 'svg'); s.setAttribute('viewBox', '0 0 24 24'); s.setAttribute('class', 'i'); s.setAttribute('aria-hidden', 'true'); s.innerHTML = `<path d="${P[n]}"${n === 'more' ? ' stroke-width="3"' : ''}/>`; return s; };
export const btn = (label, onclick, { ic, cls = '', title, disabled } = {}) => h('button.btn' + (cls && '.' + cls.replaceAll(' ', '.')), { onclick, title, 'aria-label': label || title, disabled }, ic && icon(ic), label);
export const toggle = (value, change, label) => { const b = h('button.sw', { role: 'switch', 'aria-checked': !!value, 'aria-label': label, onclick: () => { const v = b.getAttribute('aria-checked') !== 'true'; b.setAttribute('aria-checked', v); change(v); } }); b.set = v => b.setAttribute('aria-checked', !!v); return b; };
export function slider(label, value, { min = 0, max = 1, step = .01, show = v => Math.round(v * 100) + '%', input, done }) {
  const out = h('output', {}, show(value)), i = h('input', { type: 'range', min, max, step, 'aria-label': label });
  i.type = 'range'; i.min = min; i.max = max; i.step = step; i.value = value;
  const fill = () => { i.style.setProperty('--p', (i.value - min) / (max - min) * 100 + '%'); out.textContent = show(+i.value); i.setAttribute('aria-valuetext', out.textContent); };
  i.addEventListener('input', () => { fill(); input?.(+i.value); }); i.addEventListener('change', () => done?.(+i.value)); fill();
  return h('label.sl', {}, h('span', {}, label), out, i);
}
export const select = (value, options, change, label) => { const s = h('select', { 'aria-label': label, onchange: () => change(s.value) }, options.map(([v, t]) => h('option', { value: v, selected: v === value }, t))); return s; };
export function toast(text, kind = '', action) {
  const t = h('div.toast' + (kind && '.' + kind), {}, text, action && h('button', { onclick: () => { action[1](); t.remove(); } }, action[0]));
  const box = document.getElementById('toasts'); while (box.children.length > 2) box.firstChild.remove(); box.append(t); setTimeout(() => { t.classList.add('out'); setTimeout(() => t.remove(), 300); }, action ? 7000 : 3200 + text.length * 25);
}
/** closed is called however the dialog goes away. */
export function dialog(build, cls = '', closed) {
  const before = document.activeElement, v = h('div.veil', { onpointerdown: e => e.target === v && close() }), close = () => { if (!v.isConnected) return; v.remove(); removeEventListener('keydown', key, true); before?.focus?.(); closed?.(); };
  const key = e => { if (e.key === 'Escape') { e.stopPropagation(); close(); } if (e.key === 'Tab') { const f = [...v.querySelectorAll('button,input,select')].filter(x => !x.disabled); if (f.length && (e.shiftKey ? document.activeElement === f[0] : document.activeElement === f.at(-1))) { e.preventDefault(); (e.shiftKey ? f.at(-1) : f[0]).focus(); } } };
  const d = h('div.dlg' + cls, { role: 'dialog', 'aria-modal': 'true' }); d.append(...[build(close)].flat()); v.append(d); document.getElementById('over').append(v); addEventListener('keydown', key, true); (d.querySelector('input,.go') ?? d.querySelector('button'))?.focus(); return close;
}
export const confirm = (title, text, yes, act, bad) => dialog(close => [h('h2', {}, title), h('p', {}, text), h('div.acts', {}, btn('Cancel', close), btn(yes, () => { close(); act(); }, { cls: bad ? 'bad' : 'go' }))]);
export function menu(anchor, items) {
  document.querySelector('.menu')?.remove(); const r = anchor.getBoundingClientRect();
  const m = h('div.menu', { role: 'menu' }, items.filter(Boolean).map(([t, ic, act, cls]) => h('button' + (cls ? '.' + cls : ''), { role: 'menuitem', onclick: () => { m.remove(); act(); } }, icon(ic), t)));
  document.getElementById('over').append(m); m.style.left = Math.max(8, r.right - m.offsetWidth) + 'px'; m.style.top = Math.min(innerHeight - m.offsetHeight - 8, r.bottom + 6) + 'px'; m.firstChild.focus({ focusVisible: false });
  const away = e => { if (e.type === 'keydown' ? e.key === 'Escape' : !m.contains(e.target)) { m.remove(); removeEventListener('pointerdown', away, true); removeEventListener('keydown', away, true); } }; addEventListener('pointerdown', away, true); addEventListener('keydown', away, true);
}
export function pickFile(accept) { return new Promise(ok => { const i = h('input', { accept }); i.type = 'file'; i.onchange = async () => ok(i.files[0] && await i.files[0].text()); i.click(); }); }

// ---- Values ----
export const clone = v => structuredClone(v);
/** Your own name for a device, or its real one. Identical devices are numbered. */
export const deviceName = d => { const own = S.settings.devices[d.id]?.name; if (own) return own; const same = S.devices.filter(x => x.name === d.name); return same.length > 1 ? `${d.name} ${same.findIndex(x => x.id === d.id) + 1}` : d.name; };
export const sensorName = s => S.settings.sensorNames[s.id] || s.name;
export const real = id => S.aliases[id] ?? id;
export const reading = id => S.values[S.index?.get(real(id))];
export function format(s, v) {
  if (v == null) return '–';
  if (s.kind === 'temperature') return S.settings.fahrenheit ? Math.round(v * 1.8 + 32) + ' °F' : (v >= 100 ? Math.round(v) : v.toFixed(1)) + ' °C';
  if (s.kind === 'voltage') return v.toFixed(3) + ' V'; if (s.kind === 'power') return v.toFixed(1) + ' W';
  const u = { load: '%', control: '%', clock: 'MHz', fan: 'RPM' }[s.kind]; if (u) return Math.round(v).toLocaleString('en') + ' ' + u;
  const names = { Data: 'GB', SmallData: 'MB', Throughput: 'B/s' }; return (Math.abs(v) >= 100 ? Math.round(v).toLocaleString('en') : +v.toFixed(2)) + ' ' + (names[s.unit] ?? '');
}
export const effect = id => S.effects.find(e => e.id === id);
export const layerId = () => Math.random().toString(16).slice(2, 14).padEnd(12, '0');
export const sceneNow = () => S.settings.scenes.find(s => s.id === S.active) ?? S.settings.scenes[0];
export const gradient = cs => cs.length ? cs.length === 1 ? cs[0] : `linear-gradient(90deg,${cs.join(',')})` : 'linear-gradient(90deg,red,#ff0,#0f0,#0ff,#00f,#f0f)';
export const reduced = () => S.settings?.reducedMotion || matchMedia('(prefers-reduced-motion:reduce)').matches;
export function canvas2d(c) { const r = c.getBoundingClientRect(), k = devicePixelRatio; if (c.width !== Math.round(r.width * k) || c.height !== Math.round(r.height * k)) { c.width = Math.round(r.width * k); c.height = Math.round(r.height * k); } const g = c.getContext('2d'); g.setTransform(k, 0, 0, k, 0, 0); g.clearRect(0, 0, r.width, r.height); return [g, r.width, r.height]; }
