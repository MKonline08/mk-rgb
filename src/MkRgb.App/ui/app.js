import { S, on, connect, call, run, h, icon, btn, toggle, slider, dialog, toast, deviceName } from './core.js';
import { mountLights, history, useEffect, pick } from './lights.js';
import { mountScreen, cooler } from './screen.js';
import { mountScenes, mountDevices, mountSensors, mountFans, mountRules, mountSettings, unset, setUpAll } from './pages.js';

const PAGES = [['lights', 'Lights', mountLights], ['scenes', 'Scenes', mountScenes], ['devices', 'Devices', mountDevices], ['screen', 'Screen', mountScreen], ['sensors', 'Sensors', mountSensors], ['fans', 'Fans', mountFans], ['rules', 'Rules', mountRules], ['settings', 'Settings', mountSettings]];
/** The page for a cooler's screen is only there when the PC has such a cooler. */
const pages = () => PAGES.filter(p => p[0] !== 'screen' || cooler());
const LOGO = `<svg class="mark" viewBox="12 2 40 60" aria-hidden="true"><defs><linearGradient id="a" x2="0" y2="1"><stop stop-color="#ff1f4f"/><stop offset=".3" stop-color="#ff3b1f"/><stop offset=".75" stop-color="#ff7a00"/><stop offset="1" stop-color="#ffa41f"/></linearGradient><linearGradient id="b" x2="0" y2="1"><stop stop-color="#ff8a00"/><stop offset="1" stop-color="#ffd54a"/></linearGradient></defs><path fill="url(#a)" d="M32,4 C35,12 44,17 47.5,27 C51,38 48.5,50 40.5,56 C36,59.5 28,59.5 23.5,56 C15.5,50 13.5,40 17.5,30.5 C19.5,25.5 22.5,22.5 23.5,17.5 C25.5,22.5 26.5,26 28.5,27.5 C27.5,19.5 28.5,11.5 32,4 Z"/><path fill="url(#b)" d="M32,17 C35.5,24.5 42.5,29.5 42.5,40 C42.5,49.5 37.5,55.5 32,55.5 C26.5,55.5 21.5,50.5 21.5,43 C21.5,37 25.5,33 26.5,28 C27.5,32 29.5,34 31,35 C30,29 30,23 32,17 Z"/><path fill="#fff3c4" d="M32,29 C34.5,34.5 39.5,38 39.5,44.5 C39.5,50 36.5,53.5 32,53.5 C27.5,53.5 24.5,50 24.5,45.5 C24.5,41.5 27.5,39.5 28.5,36 C29.5,38.5 30.5,39.5 31.5,40 C30.5,36.5 30.5,32.5 32,29 Z"/></svg>`;
const app = document.getElementById('app'); let main, sel, leave, here;
const small = d => { const s = document.createElementNS('http://www.w3.org/2000/svg', 'svg'); s.setAttribute('viewBox', '0 0 11 11'); s.setAttribute('class', 'i'); s.innerHTML = `<path d="${d}"/>`; return s; };

function shell() {
  const mark = h('span'); mark.innerHTML = LOGO; const state = h('div.state'), power = toggle(S.settings.lightsOn, v => { S.settings.lightsOn = v; run('set', { lightsOn: v }); }, 'Lights'), bright = slider('Brightness', S.settings.brightness, { input: v => { S.settings.brightness = v; later(v); } }); bright.classList.add('nodrag'); bright.title = 'Overall brightness'; Object.assign(bright.style, { width: '130px', gridTemplateColumns: '1fr' }); bright.children[0].remove(); bright.children[0].hidden = true;
  let t; const later = v => { clearTimeout(t); t = setTimeout(() => run('set', { brightness: v }), 30); };
  const web = !!window.chrome?.webview, win = (d, c, l) => h('button', { 'aria-label': l, onclick: () => run('window', { do: c }) }, small(d));
  app.append(h('header.bar', { ondblclick: e => e.target.closest('button,input') || !web || run('window', { do: 'max' }) }, mark, h('b', {}, 'MK RGB'), state, h('div.sp'), h('button.search', { onclick: palette }, icon('search'), 'Find anything', h('kbd', {}, 'Ctrl K')), h('div.sp'), bright, power, web ? h('div.win', {}, win('M1 5.500h9', 'min', 'Minimize'), win('M1.500 1.500h8v8h-8z', 'max', 'Maximize'), win('M1 1l9 9M10 1 1 10', 'close', 'Close to tray')) : h('span', { style: { width: '14px' } })));
  sel = h('div.sel'); const nav = h('nav', { 'aria-label': 'Pages' }); app.append(nav); let listed = '';
  const list = () => { const ps = pages(), k = ps.map(p => p[0]).join(); if (k === listed) return; listed = k; nav.replaceChildren(sel, ...ps.map(([id, name]) => h('button' + (id === 'settings' ? '.end' : ''), { 'data-id': id, onclick: () => location.hash = id }, icon(id), name))); if (here) go(); }; on('state', list); list(); main = h('main'); app.append(main);
  const say = () => { state.replaceChildren(h('span.dot' + (S.phase === 'ready' ? S.devices.length ? '' : '.bad' : S.phase === 'problem' ? '.bad' : '.wait')), S.message); if (S.settings) power.set(S.settings.lightsOn); }; on('state', say); say();
}
function go() {
  const id = pages().some(p => p[0] === location.hash.slice(1)) ? location.hash.slice(1) : 'lights';
  for (const b of app.querySelectorAll('nav button')) { const at = b.dataset.id === id; at ? b.setAttribute('aria-current', 'page') : b.removeAttribute('aria-current'); if (at) sel.style.transform = `translateY(${b.offsetTop - 0}px)`; }
  if (id === here) return; here = id; leave?.(); main.replaceChildren();
  leave = PAGES.find(p => p[0] === id)[2](main);
}
/** The interface takes its accent from the light your PC is giving off. */
const tone = [255, 122, 46], goal = [255, 122, 46]; let toneTimer = 0;
on('frame', p => {
  if (toneTimer) return; let r = 0, g = 0, b = 0, w = 0, vivid = 0, light = 1;
  for (let i = 0; i < p.length; i += 3) { const m = Math.max(p[i], p[i + 1], p[i + 2]), k = m * (m - Math.min(p[i], p[i + 1], p[i + 2]) + 4); vivid += m - Math.min(p[i], p[i + 1], p[i + 2]); light += m; r += p[i] * k; g += p[i + 1] * k; b += p[i + 2] * k; w += k; }
  const top = Math.max(r, g, b) / (w || 1); // Many colors at once average to gray, so then the last clear color stays.
  const mixed = vivid / light > .5 && Math.min(r, g, b) / (w || 1) > top * .55; if (top >= 6 && !mixed) [r, g, b].forEach((v, i) => goal[i] = v / w / top * 255);
  // A still picture sends no more frames, so this keeps going on its own until the color is reached.
  toneTimer = setTimeout(ease, 250);
});
// Every change makes the browser style and paint the whole window again, so it only happens when you could see it.
const worn = [...tone];
function ease() {
  toneTimer = 0; let far = 0, seen = 0; tone.forEach((v, i) => { tone[i] += (goal[i] - v) * .45; far = Math.max(far, Math.abs(goal[i] - tone[i])); seen = Math.max(seen, Math.abs(tone[i] - worn[i])); });
  if (seen > 7 || far <= 1.5 && seen > .5) { tone.forEach((v, i) => worn[i] = v); document.documentElement.style.setProperty('--glow', tone.map(v => Math.round(v)).join(' ')); }
  if (far > 1.5) toneTimer = setTimeout(ease, 250);
}
/** Another program is in front: the pictures here can be slower. */
const calm = () => { S.calm = !document.hasFocus(); call('previews', { calm: S.calm }).catch(() => { }); };
addEventListener('focus', calm); addEventListener('blur', calm);
function palette() {
  dialog(close => {
    const all = [...pages().map(([id, n]) => [n, 'Page', id, () => location.hash = id]), ...S.settings.scenes.map(s => [s.name, 'Scene', 'scenes', () => run('scene.use', { id: s.id })]), ...S.effects.map(e => [e.name, 'Effect', 'lights', () => { location.hash = 'lights'; requestAnimationFrame(() => { pick(''); useEffect(e.id); }); }]), ...S.devices.map(d => [deviceName(d), 'Device', 'devices', () => { location.hash = 'lights'; setTimeout(() => pick(d.id), 50); }]), ...(cooler() ? S.looks.map(l => [l.name, 'Cooler screen', 'screen', () => { location.hash = 'screen'; if (l.id !== 'picture' || S.settings.screens[cooler().id]?.picture) run('screen', { look: l.id, colors: [] }); }]) : []), [S.settings.lightsOn ? 'Turn the lights off' : 'Turn the lights on', 'Action', 'power', () => run('set', { lightsOn: !S.settings.lightsOn })], ['Look for devices', 'Action', 'find', () => run('scan')]];
    let hits = all, at = 0; const res = h('div.res', { role: 'listbox' }), use = x => { close(); x[3](); };
    const draw = () => { res.replaceChildren(...hits.slice(0, 40).map((x, i) => h('button' + (i === at ? '.at' : ''), { role: 'option', tabIndex: -1, 'aria-selected': i === at, onclick: () => use(x), onpointermove: () => { if (at !== i) { at = i; for (const [k, b] of [...res.children].entries()) b.classList.toggle('at', k === at); } } }, icon(x[2]), x[0], h('small', {}, x[1])))); if (!hits.length) res.append(h('p', { style: { padding: '14px' } }, 'Nothing matches that.')); res.children[at]?.scrollIntoView({ block: 'nearest' }); };
    const i = h('input', { placeholder: 'Find a scene, effect, device or page', 'aria-label': 'Find anything', oninput: () => { const q = i.value.toLowerCase().split(/\s+/).filter(Boolean); hits = all.filter(x => q.every(w => (x[0] + ' ' + x[1]).toLowerCase().includes(w))); at = 0; draw(); }, onkeydown: e => { if (e.key === 'ArrowDown' || e.key === 'ArrowUp') { e.preventDefault(); const n = Math.min(40, hits.length); if (n) at = (at + (e.key === 'ArrowDown' ? 1 : n - 1)) % n; draw(); } if (e.key === 'Enter' && hits[at]) use(hits[at]); } }); i.type = 'text'; draw(); return [i, res];
  }, '.pal');
}
addEventListener('keydown', e => { if (!e.ctrlKey || e.altKey) return; const k = e.key.toLowerCase(); if (k === 'k') { e.preventDefault(); if (!document.querySelector('.veil')) palette(); } if (e.target.tagName === 'TEXTAREA' || e.target.tagName === 'INPUT' && e.target.type === 'text') return; const h = S.history ?? history; if (k === 'z' && !e.shiftKey) { e.preventDefault(); h.undo(); } if (k === 'y' || k === 'z' && e.shiftKey) { e.preventDefault(); h.redo(); } });
addEventListener('hashchange', go);
addEventListener('contextmenu', e => e.preventDefault());
/** Once, on the first start: ask what is plugged into the motherboard. Afterwards the Lights page keeps a small reminder. */
let asked = false;
const welcome = () => { if (asked || S.phase !== 'ready' || S.settings.askedForLights || !unset().length || document.querySelector('.veil')) return; asked = true; setUpAll(); };
connect().then(() => { shell(); go(); calm(); on('state', welcome); welcome(); }).catch(e => { app.replaceChildren(h('p', { style: { padding: '40px' } }, 'MK RGB could not start its interface. ' + (e.message ?? ''))); });
