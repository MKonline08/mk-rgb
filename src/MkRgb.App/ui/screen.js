// The page for the screen on a cooler. It is only there when the PC has one that MK RGB can control.
import { S, on, call, run, h, icon, btn, slider, toggle, select, toast, menu, clone, seen, layerId } from './core.js';
import { wheel } from './lights.js';
import { bring, bringScreen, chooseStart, dropDesign, fromLook, halves, mountDesign } from './design.js';

/** The cooler whose screen can be changed, or nothing. */
export const cooler = () => S.rig?.cooler?.screen?.driver ? S.rig.cooler : null;
const GROUPS = ['Yours', 'Videos', 'Numbers and time', 'In your own colors'], EMPTY = { look: '', colors: [], match: false, speed: .5, brightness: 1, turn: 0, picture: '', design: '' };

export function mountScreen(root) {
  const c = cooler(), now = () => S.settings.screens[c.id] ?? EMPTY, look = id => S.looks.find(l => l.id === id); let color = 0, sheet = null, leave = null; const turned = () => { const [w, h] = halves(c.screen, now().turn); return h > w; }, mine = () => S.settings.designs;
  const put = (v, redraw) => { S.settings.screens[c.id] = { ...clone(now()), ...v }; run('screen', v); if (redraw) draw(); };
  const live = h('canvas', { width: 256, height: 256, 'aria-label': 'What the cooler shows now' }), shape = h('div.glass' + (c.screen.round ? '.round' : ''), {}, live), controls = h('div.stack'), problem = h('div');
  const lists = h('div.stack', { style: { gap: '22px' } });
  const list = h('div.page', {}, h('div.in', {}, h('div.top', {}, h('div', {}, h('h1', {}, 'Cooler screen'), h('p', {}, `Pick what the screen on your ${c.name} shows. It keeps going while MK RGB is next to the clock.`))), problem, h('div.screen', {}, h('section.card.stack', { 'aria-label': 'The screen now' }, shape, controls), lists)));
  root.append(list);

  const face = (name, i, at, ic, act, more) => h('button.look', { style: { '--n': i }, onclick: act, ...more }, h('span.face' + (c.screen.round ? '.round' : ''), {}, ic ? icon(ic) : h('canvas', { width: 132, height: 132, 'data-i': at, 'aria-hidden': true })), h('span.cut', {}, name));
  const tile = (l, i) => face(l.name, i, S.looks.indexOf(l), l.id ? '' : 'undo', () => choose(l), { 'aria-pressed': now().look === l.id, 'data-id': l.id });
  const yours = (d, i, n) => face(d.name, n, S.looks.length + i, '', () => now().look === 'own' && now().design === d.id ? open(d.id) : put({ look: 'own', design: d.id }, true), { 'aria-pressed': now().look === 'own' && now().design === d.id, 'data-id': 'own:' + d.id, title: 'Click again to edit it', oncontextmenu: e => options(d, { getBoundingClientRect: () => new DOMRect(e.clientX, e.clientY - 6, 190, 0) }) });
  const fill = () => { let n = 0; lists.replaceChildren(...GROUPS.map(g => h('section', {}, h('h3', { style: { color: 'var(--faint)', marginBottom: '11px' } }, g), h('div.lookgrid', {}, g === 'Yours' && [face('Make a new one', n++, 0, 'plus', () => chooseStart(c.screen, now().turn, start), { 'data-id': '+' }), mine().map((d, i) => yours(d, i, n++))], S.looks.filter(l => l.group === g).map(l => tile(l, n++)), g === 'Yours' && [tile({ id: '', name: 'Leave it to the cooler' }, n++), face('Open a shared one', n++, 0, 'open', bringIn, { 'data-id': '^' })])))); if (sheet) paint(); };
  function choose(l) {
    if (l.id === 'picture' && !now().picture) return own();
    // Each look comes with colors that suit it. Yours stay when you go back to the one you had.
    if (l.id !== now().look) { color = 0; put({ look: l.id, colors: [] }, true); }
  }
  async function own() { const m = await bring(turned()); if (m) { put({ look: 'picture', picture: m.file }, true); toast('That is on your cooler now.'); } }
  // ---- Screens you made yourself ----
  const start = async d => { if (await call('design.save', { design: d }).then(() => true, e => { toast(e.message, 'bad'); })) { S.settings.designs = [...S.settings.designs.filter(x => x.id !== d.id), d]; open(d.id); } };
  function open(id) { put({ look: 'own', design: id }); list.hidden = true; leave?.(); leave = mountDesign(root, { cooler: c, turn: now().turn, id, close }); }
  function close() { leave?.(); leave = null; list.hidden = false; fill(); draw(); look2(); }
  const copy = d => ({ ...clone(d), id: layerId(), name: (d.name + ' copy').slice(0, 60) });
  const options = (d, at) => menu(at, [['Edit', 'edit', () => open(d.id)], ['Make a copy', 'copy', () => start(copy(d))], ['Share as a file', 'save', () => run('design.export', { id: d.id }).then(p => p && toast('Saved. Anyone with MK RGB can open that file.'))], ['Delete', 'trash', () => dropDesign(d, () => now().design === d.id && now().look === 'own'), 'bad']]);
  async function bringIn() { const id = await bringScreen(); if (id) { put({ look: 'own', design: id }, true); toast('That screen is yours now.'); } }
  function draw() {
    const s = now(), d = s.look === 'own' && mine().find(x => x.id === s.design), l = d ? { id: 'own', name: d.name, uses: [] } : look(s.look), [W, H] = halves(c.screen, s.turn); shape.style.aspectRatio = W / H;
    for (const b of lists.querySelectorAll('.look')) b.setAttribute('aria-pressed', b.dataset.id === (d ? 'own:' + d.id : s.look));
    const out = [h('h2', {}, l?.name ?? 'Left to the cooler')];
    if (d) out.push(h('div.row', {}, btn('Edit', () => open(d.id), { ic: 'edit', cls: 'go grow' }), btn('', e => options(d, e.currentTarget), { ic: 'more', title: 'More', cls: 'sq' })));
    if (!l) out.push(h('p', {}, 'MK RGB sends nothing to the screen. The picture above is only an example. Pick a look to take over.'), h('p', {}, 'Cooler screens are new in MK RGB and yours may not have been tried yet. If it stays dark or looks wrong, come back here to give it back. The pump and fans are never touched.'));
    if (l?.id === 'picture') out.push(btn(s.picture ? 'Choose another file' : 'Choose a picture, GIF or video', own, { ic: 'open' }));
    if (l?.id === 'music') out.push(h('p', {}, S.audio ?? 'Moves with whatever your PC is playing.'));
    if (l?.uses.includes('colors')) {
      out.push(h('div.row', {}, h('span.grow', {}, 'Use the colors of my lights'), toggle(s.match, v => put({ match: v }, true), 'Use the colors of my lights')));
      if (!s.match) {
        const cs = clone(s.colors.length ? s.colors : l.colors); color = Math.min(color, cs.length - 1); const save = redraw => put({ colors: clone(cs) }, redraw);
        const list = h('div.cols', {}, cs.map((v, i) => h('button', { style: { '--c': v }, 'aria-label': `Color ${i + 1}, ${v}`, 'aria-pressed': i === color, onclick: () => { color = i; draw(); } })), cs.length < 6 && h('button.add', { title: 'Add a color', 'aria-label': 'Add a color', onclick: () => { cs.splice(color + 1, 0, cs[color]); color++; save(true); } }, icon('plus')));
        out.push(list, wheel(cs[color], v => { cs[color] = v; list.children[color].style.setProperty('--c', v); save(); }), (cs.length > 1 || s.colors.length > 0) && h('div.row', {}, h('div.grow', {}, s.colors.length > 0 && btn('Original colors', () => { color = 0; put({ colors: [] }, true); }, { cls: 'sm' })), cs.length > 1 && btn('', () => { cs.splice(color, 1); color = Math.max(0, color - 1); save(true); }, { ic: 'trash', cls: 'sm sq quiet', title: 'Remove this color' })));
      }
    }
    if (l?.uses.includes('speed')) out.push(slider('Speed', s.speed, { input: v => put({ speed: v }) }));
    if (l && !d && l.id !== 'off' && (l.id !== 'picture' || s.picture)) out.push(btn('Make it your own', async () => { try { start(await fromLook(l, s, s.turn === 90 || s.turn === 270)); } catch (e) { toast(e.message, 'bad'); } }, { ic: 'edit' }));
    if (l && l.id !== 'off') out.push(slider('Brightness', s.brightness, { min: .05, input: v => put({ brightness: v }) }));
    if (l) out.push(h('div.row', {}, h('span.grow', {}, 'Turn the picture'), select(String(s.turn), [['0', 'Not turned'], ['90', '90° right'], ['180', 'Upside down'], ['270', '90° left']], v => put({ turn: +v }, true), 'Turn the picture')), h('p', { style: { fontSize: '12.5px', color: 'var(--faint)' } }, 'For a cooler that is mounted sideways. The picture here always stays upright.'));
    if (l?.credit) out.push(h('p', { style: { fontSize: '12.5px', color: 'var(--faint)' } }, l.credit));
    controls.replaceChildren(...out.filter(Boolean));
  }
  const say = () => problem.replaceChildren(...(S.screenProblem ? [h('div.note', {}, S.screenProblem)] : []));
  const show = image => { if (live.width !== image.width || live.height !== image.height) { live.width = image.width; live.height = image.height; } live.getContext('2d').drawImage(image, 0, 0); };
  function paint() { for (const v of lists.querySelectorAll('canvas')) { const i = +v.dataset.i; v.getContext('2d').drawImage(sheet, i % 4 * 132, (i / 4 | 0) * 132, 132, 132, 0, 0, 132, 132); } }
  let key = '', had = ''; const state = () => { say(); if (!cooler() || leave) return; const m = JSON.stringify(mine().map(d => [d.id, d.name])); if (m !== had) { had = m; fill(); } const k = JSON.stringify([now(), S.audio, m]); if (k !== key && !controls.contains(document.activeElement)) draw(); key = k; };
  const look2 = () => leave || call('previews', { cooler: seen(), looks: seen(), editor: false }).catch(() => { });
  const stops = [on('state', state), on('cooler', show), on('looks', b => { sheet?.close(); sheet = b; paint(); }), on('seen', look2)];
  fill(); draw(); say(); if (S.screen) show(S.screen); look2();
  return () => { leave?.(); stops.forEach(f => f()); sheet?.close(); call('previews', { cooler: false, looks: false }).catch(() => { }); };
}
