// The parts of the 3D PC. One unit is about 86 mm. Everything is made here from simple shapes; no model files.
import * as THREE from 'three';
import { RoundedBoxGeometry } from './lib/geometries/RoundedBoxGeometry.js';

export const V = (x, y, z) => new THREE.Vector3(x, y, z);
const TAU = Math.PI * 2, H = Math.PI / 2;
const random = seed => () => (seed = (seed * 16807) % 2147483647) / 2147483647;

// ---- Surfaces -------------------------------------------------------------------------------------------------
function paint(w, h, draw, { color = false, tile = 0 } = {}) {
  const c = document.createElement('canvas'); c.width = w; c.height = h; draw(c.getContext('2d'), w, h);
  const t = new THREE.CanvasTexture(c); t.anisotropy = 8;
  if (color) t.colorSpace = THREE.SRGBColorSpace;
  if (tile) { t.wrapS = t.wrapT = THREE.RepeatWrapping; t.repeat.set(tile, tile); }
  return t;
}
const noise = (g, w, h, lo, hi, seed) => { const d = g.createImageData(w, h), r = random(seed); for (let i = 0; i < d.data.length; i += 4) { d.data[i] = d.data[i + 1] = d.data[i + 2] = lo + r() * (hi - lo); d.data[i + 3] = 255; } g.putImageData(d, 0, 0); };
const powder = paint(256, 256, (g, w, h) => noise(g, w, h, 95, 160, 11), { tile: 1.6 });
const brushed = paint(512, 512, (g, w, h) => {
  g.fillStyle = '#909090'; g.fillRect(0, 0, w, h); const r = random(5);
  for (let i = 0; i < 2600; i++) { const v = r() < .5 ? 255 : 0; g.fillStyle = `rgba(${v},${v},${v},${r() * .09})`; const x = r() * w, y = r() * h, l = 60 + r() * 300; g.fillRect(x, y, l, 1); g.fillRect(x - w, y, l, 1); }
}, { tile: 1.2 });
const weave = paint(64, 64, (g, w) => {
  g.fillStyle = '#555'; g.fillRect(0, 0, w, w); g.lineWidth = 7; g.strokeStyle = '#eee';
  for (let i = -64; i <= 128; i += 16) { g.beginPath(); g.moveTo(i, 0); g.lineTo(i + 64, 64); g.stroke(); }
  g.lineWidth = 3; g.strokeStyle = '#222'; for (let i = -64; i <= 128; i += 16) { g.beginPath(); g.moveTo(i + 64, 0); g.lineTo(i, 64); g.stroke(); }
}, { tile: 1 });
const holes = paint(128, 222, (g, w, h) => {
  g.fillStyle = '#fff'; g.fillRect(0, 0, w, h); g.fillStyle = '#000';
  const hex = (x, y) => { g.beginPath(); for (let i = 0; i < 6; i++) g.lineTo(x + Math.cos(i * TAU / 6 + H) * 50, y + Math.sin(i * TAU / 6 + H) * 50); g.fill(); };
  for (const [x, y] of [[0, 0], [128, 0], [64, 111], [0, 222], [128, 222]]) hex(x, y);
}); holes.wrapS = holes.wrapT = THREE.RepeatWrapping; holes.repeat.set(14, 14 / 1.734);
const cloth = paint(128, 128, (g, w) => { noise(g, w, w, 90, 140, 3); g.fillStyle = 'rgba(0,0,0,.35)'; for (let i = 0; i < w; i += 4) { g.fillRect(i, 0, 1, w); g.fillRect(0, i, w, 1); } }, { tile: 3 });
const wood = paint(1024, 1024, (g, w, h) => {
  g.fillStyle = '#2a2220'; g.fillRect(0, 0, w, h); const r = random(21);
  for (let i = 0; i < 900; i++) {
    const y = r() * h, a = r() * .16, v = r() < .6; g.strokeStyle = v ? `rgba(8,5,4,${a})` : `rgba(110,84,70,${a * .6})`; g.lineWidth = .6 + r() * 2.4;
    const bend = Math.sin(y / 90) * 14; g.beginPath(); g.moveTo(0, y); g.bezierCurveTo(w * .3, y + bend, w * .7, y - bend, w, y); g.stroke();
  }
}, { color: true, tile: .14 });

const std = (color, metalness, roughness, more) => new THREE.MeshStandardMaterial({ color, metalness, roughness, ...more });
export const M = {
  shell: std(0x1b1a1e, .55, .52, { bumpMap: powder, bumpScale: .35 }),
  inner: std(0x121115, .35, .62, { bumpMap: powder, bumpScale: .3 }),
  plastic: std(0x17161a, .05, .5),
  matte: std(0x0c0b0d, .05, .82),
  gloss: std(0x0b0a0d, .2, .18),
  rubber: std(0x101012, 0, .95),
  alu: std(0x8b8a91, .92, .42, { roughnessMap: brushed, bumpMap: brushed, bumpScale: .3 }),
  darkAlu: std(0x3a393f, .88, .5, { roughnessMap: brushed, bumpMap: brushed, bumpScale: .3 }),
  blackAlu: std(0x222127, .8, .55, { roughnessMap: brushed, bumpMap: brushed, bumpScale: .3 }),
  steel: std(0xa3a2a8, .95, .26),
  fin: std(0x77767c, .9, .38),
  copper: std(0xb87350, .95, .28),
  gold: std(0xd0a04a, .95, .3),
  sleeve: std(0x1d1c20, .1, .75, { bumpMap: weave, bumpScale: 1.5 }),
  grey: std(0x4a494e, .3, .5),
  pale: std(0xb9b7b2, .1, .6),
  mesh: std(0x19181c, .6, .5, { alphaMap: holes, alphaTest: .4, alphaToCoverage: true, side: THREE.DoubleSide }),
  pad: std(0x131216, 0, .95, { bumpMap: cloth, bumpScale: .6 }),
  shellMouse: std(0x161519, .05, .42),
};
export const deskMaterial = std(0xffffff, .05, .55, { map: wood });

// ---- Building kit: collects shapes and joins all that share a surface into one mesh --------------------------
const cache = new Map();
const once = (key, make) => { let g = cache.get(key); if (!g) cache.set(key, g = make()); return g; };
export const box = (w, h, d, r = .02, s = 1) => { const m = Math.min(w, h, d) / 2.02; r = Math.min(r, m); return once(`b${w},${h},${d},${r},${s}`, () => r > 0 ? new RoundedBoxGeometry(w, h, d, s, r) : new THREE.BoxGeometry(w, h, d)); };
export const rod = (r, l, n = 16, r2 = r) => once(`c${r},${l},${n},${r2}`, () => new THREE.CylinderGeometry(r2, r, l, n));
const facing = (r, l, n = 16, r2 = r) => once(`f${r},${l},${n},${r2}`, () => rod(r, l, n, r2).clone().rotateX(H)); // a disc that looks at you
/** A flat outline with thickness, centered on its middle. */
export function plate(points, depth, bevel = .01, cut = []) {
  const s = Array.isArray(points) ? new THREE.Shape(points.map(p => new THREE.Vector2(...p))) : points; s.holes.push(...cut);
  const g = new THREE.ExtrudeGeometry(s, { depth: depth - bevel * 2, bevelEnabled: bevel > 0, bevelSize: bevel, bevelOffset: -bevel, bevelThickness: bevel, bevelSegments: 1, curveSegments: 28 });
  return g.translate(0, 0, -depth / 2 + bevel);
}
const rect = (x0, y0, x1, y1) => { const p = new THREE.Path(); p.moveTo(x0, y0); p.lineTo(x0, y1); p.lineTo(x1, y1); p.lineTo(x1, y0); p.closePath(); return p; };
const ring = (x, y, r) => { const p = new THREE.Path(); p.absarc(x, y, r, 0, TAU, true); return p; };
export const pipe = (points, r, n = 24, sides = 8) => new THREE.TubeGeometry(new THREE.CatmullRomCurve3(points, false, 'centripetal'), n, r, sides);

export class Kit {
  sets = new Map(); base = new THREE.Matrix4();
  add(material, geometry, x = 0, y = 0, z = 0, rx = 0, ry = 0, rz = 0, size = 1) {
    const m = new THREE.Matrix4().compose(V(x, y, z), new THREE.Quaternion().setFromEuler(new THREE.Euler(rx, ry, rz)), V(size, size, size));
    return this.put(material, geometry, m);
  }
  put(material, geometry, matrix) { let s = this.sets.get(material); if (!s) this.sets.set(material, s = []); s.push([geometry, matrix.premultiply(this.base)]); return this; }
  within(matrix, work) { const b = this.base; this.base = b.clone().multiply(matrix); work(this); this.base = b; return this; }
  build(group) {
    for (const [material, list] of this.sets) {
      let n = 0, k = 0; for (const [g] of list) { n += g.attributes.position.count; k += g.index ? g.index.count : g.attributes.position.count; }
      const P = new Float32Array(n * 3), N = new Float32Array(n * 3), U = new Float32Array(n * 2), I = new Uint32Array(k), nm = new THREE.Matrix3(); let v = 0, i = 0;
      const tube = material === M.sleeve;
      for (const [g, m] of list) {
        const p = g.attributes.position.array, q = g.attributes.normal.array, uv = g.attributes.uv.array, c = p.length / 3, e = m.elements, w = nm.getNormalMatrix(m).elements;
        for (let j = 0; j < c; j++) {
          const x = p[j * 3], y = p[j * 3 + 1], z = p[j * 3 + 2], a = q[j * 3], b = q[j * 3 + 1], d = q[j * 3 + 2], o = (v + j) * 3, t = (v + j) * 2;
          P[o] = e[0] * x + e[4] * y + e[8] * z + e[12]; P[o + 1] = e[1] * x + e[5] * y + e[9] * z + e[13]; P[o + 2] = e[2] * x + e[6] * y + e[10] * z + e[14];
          const A = w[0] * a + w[3] * b + w[6] * d, B = w[1] * a + w[4] * b + w[7] * d, C = w[2] * a + w[5] * b + w[8] * d, l = Math.hypot(A, B, C) || 1; N[o] = A / l; N[o + 1] = B / l; N[o + 2] = C / l;
          // Surface patterns keep the same real size on every part.
          if (tube) { U[t] = uv[j * 2] * 14; U[t + 1] = uv[j * 2 + 1] * 2; }
          else { const X = Math.abs(a), Y = Math.abs(b), Z = Math.abs(d); if (Z >= X && Z >= Y) { U[t] = x; U[t + 1] = y; } else if (Y >= X) { U[t] = x; U[t + 1] = z; } else { U[t] = z; U[t + 1] = y; } }
        }
        if (g.index) for (const j of g.index.array) I[i++] = v + j; else for (let j = 0; j < c; j++) I[i++] = v + j;
        v += c;
      }
      const g = new THREE.BufferGeometry(); g.setAttribute('position', new THREE.BufferAttribute(P, 3)); g.setAttribute('normal', new THREE.BufferAttribute(N, 3)); g.setAttribute('uv', new THREE.BufferAttribute(U, 2)); g.setIndex(new THREE.BufferAttribute(I, 1));
      const mesh = new THREE.Mesh(g, material); mesh.castShadow = material !== M.mesh; mesh.receiveShadow = true; mesh.userData.own = true; group.add(mesh);
    }
    this.sets.clear();
  }
  screw(x, y, z, r = .035, rx = 0, ry = 0) {
    const m = new THREE.Matrix4().compose(V(x, y, z), new THREE.Quaternion().setFromEuler(new THREE.Euler(rx, ry, 0)), V(1, 1, 1));
    return this.within(m, k => k.add(M.steel, facing(r, .02, 14, r * .82)).add(M.matte, facing(r * .48, .004, 6), 0, 0, .0105));
  }
}
/** Printing on a surface. */
export function print(group, text, w, h, x, y, z, { size = .5, color = '#8f8c92', rx = 0, ry = 0, rz = 0, align = 'left', weight = 600 } = {}) {
  const scale = 420, t = paint(Math.ceil(w * scale), Math.ceil(h * scale), (g, W, T) => { g.fillStyle = color; g.textBaseline = 'middle'; g.textAlign = align; g.font = `${weight} ${T * size}px Bahnschrift, "Segoe UI", sans-serif`; const L = text.split('\n'); L.forEach((s, i) => g.fillText(s, align === 'center' ? W / 2 : 2, T * (i + .5) / L.length, W - 4)); }, { color: true });
  const m = new THREE.Mesh(new THREE.PlaneGeometry(w, h), new THREE.MeshStandardMaterial({ map: t, transparent: true, roughness: .5, metalness: .2, depthWrite: false, polygonOffset: true, polygonOffsetFactor: -2 }));
  m.position.set(x, y, z); m.rotation.set(rx, ry, rz); m.receiveShadow = true; m.userData.own = true; group.add(m);
}

// ---- Fans -----------------------------------------------------------------------------------------------------
const bladeGeometry = (() => {
  // A real fan blade: swept forward, wider at the tip and twisted flatter towards it.
  const rows = 9, cols = 7, p = [], uv = [], idx = [];
  for (let i = 0; i <= rows; i++) for (let j = 0; j <= cols; j++) {
    const t = i / rows, c = j / cols - .5, r = .15 + t * .345, a = -.55 * t * t + c * (.62 + .2 * t), tilt = .15 - .055 * t;
    const round = 1 - Math.max(0, t - .86) * 1.3 * Math.abs(c) * 2; p.push(Math.cos(a) * r * round, Math.sin(a) * r * round, -c * tilt + .022 * Math.cos(c * Math.PI)); uv.push(t, c);
  }
  for (let i = 0; i < rows; i++) for (let j = 0; j < cols; j++) { const a = i * (cols + 1) + j, b = a + cols + 1; idx.push(a, b, a + 1, b, b + 1, a + 1); }
  const g = new THREE.BufferGeometry(); g.setAttribute('position', new THREE.Float32BufferAttribute(p, 3)); g.setAttribute('uv', new THREE.Float32BufferAttribute(uv, 2)); g.setIndex(idx); g.computeVertexNormals(); return g;
})();
const roundSquare = (size, r) => { const s = new THREE.Shape(), h = size / 2; s.moveTo(-h + r, -h); s.lineTo(h - r, -h); s.quadraticCurveTo(h, -h, h, -h + r); s.lineTo(h, h - r); s.quadraticCurveTo(h, h, h - r, h); s.lineTo(-h + r, h); s.quadraticCurveTo(-h, h, -h, h - r); s.lineTo(-h, -h + r); s.quadraticCurveTo(-h, -h, -h + r, -h); return s; };
const fanFrame = plate(roundSquare(1.24, .09), .2, .012, [ring(0, 0, .565), ...[-1, 1].flatMap(x => [-1, 1].map(y => ring(x * .535, y * .535, .03)))]);
const fanRim = new THREE.TorusGeometry(.585, .013, 6, 72);
const hubCap = new THREE.LatheGeometry([[0, .062], [.1, .061], [.135, .052], [.152, .03], [.155, -.05]].map(p => new THREE.Vector2(...p)), 36).rotateX(H);
export const bladeGlow = () => new THREE.MeshStandardMaterial({ color: 0x4a484e, roughness: .38, metalness: 0, transparent: true, opacity: .82, emissive: 0, side: THREE.DoubleSide });
const bladeDark = std(0x1c1b1f, .05, .45, { side: THREE.DoubleSide });
export function blades(material = bladeDark, n = 9) {
  const g = new THREE.Group(), m = new THREE.InstancedMesh(bladeGeometry, material, n), q = new THREE.Matrix4();
  for (let i = 0; i < n; i++) m.setMatrixAt(i, q.makeRotationZ(i / n * TAU));
  m.receiveShadow = true; const hub = new THREE.Mesh(hubCap, M.plastic), dot = new THREE.Mesh(facing(.105, .006, 36), M.blackAlu); dot.position.z = .063; g.add(m, hub, dot); g.userData.spin = 1; return g;
}
export function fanBody(kit, matrix) {
  kit.within(matrix, k => {
    k.add(M.plastic, fanFrame).add(M.gloss, fanRim, 0, 0, .1);
    for (const x of [-1, 1]) for (const y of [-1, 1]) k.add(M.rubber, box(.15, .15, .215, .03), x * .535, y * .535, 0).screw(x * .535, y * .535, .108, .034);
    for (let i = 0; i < 4; i++) k.add(M.plastic, box(.44, .035, .03, .008), Math.cos(i * H + .5) * .36, Math.sin(i * H + .5) * .36, -.075, 0, 0, i * H + .5 + .18);
    k.add(M.plastic, facing(.17, .05, 32), 0, 0, -.075);
  });
}

// ---- Case -----------------------------------------------------------------------------------------------------
export function buildCase(k, group) {
  const W = 4.9, T = 4.55, D = 2.3, y0 = .22, top = y0 + T, mid = y0 + T / 2;
  // Floor, ceiling and three posts. The front corner is glass against glass.
  k.add(M.shell, box(W, .1, D, .035, 3), 0, y0, 0).add(M.shell, box(W - .1, .03, D - .1, .01), 0, y0 - .06, 0);
  for (const z of [-1, 1]) k.add(M.shell, box(W, .1, .2, .035, 3), 0, top, z * (D / 2 - .1));
  for (const x of [-1, 1]) k.add(M.shell, box(.34, .1, D, .035, 3), x * (W / 2 - .17), top, 0);
  k.add(M.mesh, box(W - .6, .012, D - .3, 0), 0, top + .025, 0).add(M.shell, box(.05, .03, D - .3, .01), -.75, top + .025, 0).add(M.shell, box(.05, .03, D - .3, .01), .75, top + .025, 0);
  for (const [x, z] of [[-1, -1], [-1, 1], [1, -1]]) k.add(M.shell, box(.09, T, .09, .025, 2), x * (W / 2 - .045), mid, z * (D / 2 - .045));
  k.add(M.inner, box(W - .1, T - .06, .05, .01), 0, mid, -1.1);
  // Cable chamber behind the board, with its own cover.
  k.add(M.shell, box(W, T + .06, .62, .04, 3), 0, mid, -1.47).add(M.mesh, box(1.5, 2.9, .012, 0), 1.45, mid + .2, -1.79).add(M.mesh, box(2.2, .5, .012, 0), -1, .85, -1.79);
  for (const y of [.55, 4.45]) for (const x of [-2.25, 2.25]) k.screw(x, y, -1.79, .05, 0, Math.PI);
  // Feet
  for (const x of [-1.95, 1.95]) for (const z of [-1.3, .8]) k.add(M.shell, box(.62, .13, .24, .05, 3), x, .115, z).add(M.steel, box(.64, .02, .26, .01), x, .06, z).add(M.rubber, box(.56, .05, .2, .02), x, .028, z);
  // Buttons and sockets along the top edge
  const io = (x, w, m) => k.add(M.gloss, box(w + .03, .012, .075, .005), x, top + .05, 1.05).add(m, box(w, .014, .05, .004), x, top + .052, 1.05);
  k.add(M.steel, rod(.07, .03, 32), 2.12, top + .055, 1.03).add(M.gloss, rod(.055, .034, 32), 2.12, top + .056, 1.03);
  io(1.86, .1, M.matte); io(1.64, .14, M.matte); io(1.44, .14, M.matte); k.add(M.steel, rod(.03, .012, 20), 1.27, top + .052, 1.05).add(M.matte, rod(.018, .016, 16), 1.27, top + .052, 1.05);
  // Power supply cover
  k.add(M.shell, box(W - .16, .06, 1.72, .02, 2), 0, .87, -.24).add(M.shell, box(W - .16, .6, .05, .015, 2), 0, .58, .6);
  for (const x of [-1.6, -.3, 1]) k.add(M.mesh, box(1.05, .01, 1.05, 0), x, .904, -.2);
  for (let i = 0; i < 16; i++) k.add(M.matte, box(.05, .3, .012, .004), -2.15 + i * .1, .58, .626, 0, 0, -.35);
  k.add(M.blackAlu, box(1.26, .3, .03, .012), 1.55, .58, .63).screw(.99, .58, .648, .022).screw(2.11, .58, .648, .022); print(group, 'MK RGB', .9, .2, 1.55, .58, .647, { size: .8, align: 'center', color: '#a9a5ad' });
  // A drive on top of the cover
  k.add(M.darkAlu, box(.82, .07, 1.0, .02, 2), 1.72, .94, .16); for (const x of [-.35, .35]) for (const z of [-.42, .42]) k.screw(1.72 + x, .977, .16 + z, .022, -H);
  print(group, 'SOLID STATE\nDRIVE', .5, .22, 1.62, .978, .24, { rx: -H, size: .34 });
  // The wall that holds the side fans
  k.add(M.inner, plate([[1.04, .9], [2.38, .9], [2.38, 4.7], [1.04, 4.7]], .04, .006, [0, 1, 2].map(i => ring(1.72, 4.07 - i * 1.27, .56))), 0, 0, -.72).add(M.mesh, box(1.3, 3.75, .01, 0), 1.72, 2.8, -.78).add(M.inner, box(.04, 3.8, .4, .01), 1.04, 2.8, -.92);
  // Rear panel: ports, expansion slots, outlet for the rear fan and the power supply.
  const slots = Array.from({ length: 7 }, (_, i) => rect(-.8, 2.2 - i * .19, .5, 2.31 - i * .19));
  const turn = new THREE.Matrix4().makeRotationY(-H).setPosition(-W / 2 + .03, 0, 0);
  k.put(M.shell, plate([[-1.1, .27], [1.1, .27], [1.1, 4.72], [-1.1, 4.72]], .05, .008, [ring(.38, 3.72, .56), rect(-.9, 2.95, -.42, 4.45), ...slots, rect(-.75, .34, .75, .86)]), turn.clone());
  k.within(turn, r => {
    r.add(M.mesh, box(1.12, 1.12, .01, 0), .38, 3.72, .01).add(M.alu, box(.48, 1.5, .01, 0), -.66, 3.7, 0).add(M.grey, box(1.5, .52, .02, .005), 0, .6, 0);
    for (let i = 0; i < 7; i++) if (i < 1 || i > 3) { r.add(M.blackAlu, box(1.32, .125, .02, .006), -.15, 2.255 - i * .19, 0); for (let j = 0; j < 12; j++) r.add(M.matte, box(.055, .06, .024, .004), -.68 + j * .1, 2.255 - i * .19, 0); }
    // Sockets on the board: looking at the outside, so depth goes outwards.
    const port = (z, y, w, h, m = M.steel) => r.add(m, box(w, h, .05, .008), z, y, .02).add(M.matte, box(w * .78, h * .7, .056, .004), z, y, .02);
    for (let i = 0; i < 4; i++) { port(-.76, 3.05 + i * .11, .13, .07); port(-.57, 3.05 + i * .11, .13, .07); }
    port(-.76, 3.62, .17, .15); port(-.56, 3.62, .15, .07); port(-.76, 3.86, .16, .07); port(-.56, 3.86, .12, .05);
    for (let i = 0; i < 6; i++) r.add(M.gold, facing(.036, .04, 20), -.76 + (i % 2) * .16, 4.06 + (i >> 1) * .1, .02).add(M.matte, facing(.02, .044, 16), -.76 + (i % 2) * .16, 4.06 + (i >> 1) * .1, .02);
    r.add(M.matte, box(.3, .24, .05, .01), .5, .6, .02).add(M.gloss, box(.1, .18, .06, .01), .22, .6, .02).add(M.mesh, box(.75, .44, .012, 0), -.32, .6, .02);
  });
}
/** Two glass sides with the dark printed border real ones have. */
export function buildGlass(group) {
  const W = 4.9, T = 4.45, y = .22 + 4.55 / 2, glass = new THREE.MeshPhysicalMaterial({ color: 0xdfe6ea, metalness: 0, roughness: .04, transparent: true, opacity: .05, envMapIntensity: 4, depthWrite: false });
  const kit = new Kit(), pane = (w, x, z, ry, flip) => {
    const g = new THREE.Mesh(new THREE.PlaneGeometry(w, T), glass); g.position.set(x, y, z); g.rotation.y = ry; g.renderOrder = 5; g.userData.own = true; group.add(g);
    const b = .07, o = new THREE.Shape([[-w / 2, -T / 2], [w / 2, -T / 2], [w / 2, T / 2], [-w / 2, T / 2]].map(p => new THREE.Vector2(...p)));
    kit.add(M.gloss, plate(o, .03, .004, [flip ? rect(-w / 2 + .012, -T / 2 + b, w / 2 - b, T / 2 - b) : rect(-w / 2 + b, -T / 2 + b, w / 2 - .012, T / 2 - b)]), x, y, z, 0, ry, 0);
  };
  pane(W, 0, 1.15, 0); pane(2.26, W / 2 + .01, 0, H, true);
  for (const h of [.42, 4.58]) kit.screw(-W / 2 + .09, h, 1.17, .045);
  kit.build(group);
}

// ---- Motherboard ----------------------------------------------------------------------------------------------
const boardFace = () => once('board', () => paint(2048, 2384, (g, w, h) => {
  g.fillStyle = '#141318'; g.fillRect(0, 0, w, h); const r = random(7);
  // Bundles of copper lines with 45 degree turns
  for (let b = 0; b < 95; b++) {
    const n = 3 + Math.floor(r() * 11), gap = 5 + r() * 3; let x = r() * w, y = r() * h, d = Math.floor(r() * 8); const path = [[x, y]];
    for (let s = 0; s < 4; s++) { const l = 60 + r() * 330; x += Math.cos(d * Math.PI / 4) * l; y += Math.sin(d * Math.PI / 4) * l; path.push([x, y]); d += r() < .5 ? 1 : -1; }
    g.lineWidth = 1.7; g.strokeStyle = `rgba(${150 + r() * 40},${135 + r() * 30},${120 + r() * 40},${.08 + r() * .13})`;
    for (let i = 0; i < n; i++) { const o = (i - n / 2) * gap; g.beginPath(); path.forEach(([a, c], j) => { const q = path[Math.min(j + 1, path.length - 1)], z = path[Math.max(0, j - 1)], t = Math.atan2(q[1] - z[1], q[0] - z[0]) + H; g.lineTo(a + Math.cos(t) * o, c + Math.sin(t) * o); }); g.stroke(); const [ex, ey] = path[0]; g.beginPath(); g.arc(ex + o, ey, 2.2, 0, 7); g.stroke(); }
  }
  for (let i = 0; i < 1500; i++) { g.fillStyle = `rgba(190,170,130,${.1 + r() * .25})`; g.beginPath(); g.arc(r() * w, r() * h, 1.2 + r() * 1.6, 0, 7); g.fill(); }
  // Printed outlines and part names
  g.strokeStyle = 'rgba(200,198,205,.32)'; g.fillStyle = 'rgba(200,198,205,.45)'; g.lineWidth = 2; g.font = '600 17px Bahnschrift, "Segoe UI"';
  const names = ['C', 'R', 'U', 'Q', 'L', 'D']; for (let i = 0; i < 210; i++) { const x = r() * w, y = r() * h, a = 14 + r() * 26, b = 10 + r() * 18; g.strokeRect(x, y, a, b); if (i % 3 === 0) g.fillText(names[i % 6] + (100 + Math.floor(r() * 800)), x, y - 5); }
  g.lineWidth = 5; g.strokeStyle = 'rgba(190,186,196,.16)'; for (let i = 0; i < 7; i++) { g.beginPath(); g.moveTo(1180 + i * 60, h); g.lineTo(1560 + i * 60, h - 700); g.stroke(); }
}, { color: true }));
export function buildBoard(k, group, name) {
  const F = -.925, r = random(77);
  const pcb = new THREE.Mesh(new THREE.BoxGeometry(3.05, 3.55, .05), new THREE.MeshStandardMaterial({ map: boardFace(), metalness: .25, roughness: .48 })); pcb.position.set(-.72, 2.85, -.95); pcb.receiveShadow = true; pcb.userData.own = true; group.add(pcb);
  for (const x of [-2.16, -.75, .7]) for (const y of [1.2, 2.72, 4.52]) k.add(M.gold, facing(.06, .008, 20), x, y, F).screw(x, y, F + .012, .042);
  // Cover over the rear sockets, with cut corners and grooves
  k.add(M.blackAlu, plate([[-2.24, 2.92], [-1.92, 2.92], [-1.74, 3.12], [-1.74, 4.3], [-1.84, 4.56], [-2.24, 4.56]], .56, .02), 0, 0, F + .28);
  for (let i = 0; i < 6; i++) k.add(M.matte, box(.3, .022, .01, .004), -2.05, 3.05 + i * .07, F + .562, 0, 0, .5);
  print(group, name, 1.0, .13, -2.04, 3.98, F + .564, { rz: H, size: .72, color: '#b5b1ba' });
  // Power stage coolers: real cut fins
  k.add(M.darkAlu, box(.27, 1.16, .1, .015), -1.56, 3.55, F + .07); for (let i = 0; i < 13; i++) k.add(M.darkAlu, box(.27, .045, .3, .008), -1.56, 3.02 + i * .088, F + .25);
  k.add(M.darkAlu, box(1.3, .25, .1, .015), -.8, 4.42, F + .07); for (let i = 0; i < 15; i++) k.add(M.darkAlu, box(.045, .25, .28, .008), -1.4 + i * .086, 4.42, F + .24);
  k.add(M.copper, pipe([V(-1.56, 4.05, F + .1), V(-1.56, 4.35, F + .1), V(-1.42, 4.42, F + .1), V(-1.2, 4.42, F + .1)], .03, 14));
  for (let i = 0; i < 9; i++) k.add(M.grey, box(.1, .1, .08, .015), -1.33, 2.98 + i * .125, F + .04).add(M.grey, box(.1, .1, .08, .015), -1.27 + i * .125, 4.21, F + .04);
  const cap = (x, y, s = 1) => k.add(M.plastic, facing(.038 * s, .1 * s, 16), x, y, F + .05 * s).add(M.steel, facing(.034 * s, .004, 16), x, y, F + .1 * s + .002);
  for (let i = 0; i < 8; i++) { cap(-1.19, 2.98 + i * .14); cap(-1.1 + i * .13, 4.1); } for (let i = 0; i < 5; i++) { cap(-2.1 + i * .1, 1.32, .9); cap(.0 + i * .09, 2.62, .8); }
  for (let i = 0; i < 4; i++) k.add(M.gold, facing(.036, .11, 16), -2.1 + i * .1, 1.5, F + .055);
  // Memory slots
  for (let i = 0; i < 4; i++) { const x = .24 + i * .11; k.add(i % 2 ? M.grey : M.plastic, box(.07, 1.62, .1, .01), x, 3.35, F + .05).add(M.matte, box(.02, 1.5, .104, 0), x, 3.35, F + .05).add(M.pale, box(.06, .08, .15, .015), x, 4.19, F + .08).add(M.pale, box(.06, .08, .15, .015), x, 2.51, F + .08); }
  // Card slots, drive coolers and the chipset cooler
  for (const [y, l, m] of [[1.78, 1.2, M.steel], [1.55, .36, M.plastic], [1.26, 1.2, M.steel]]) { const x = -1.72 + l / 2; k.add(m, box(l + .04, .1, .13, .015), x, y, F + .065).add(M.plastic, box(l, .06, .136, .004), x, y, F + .065).add(M.matte, box(l - .06, .016, .14, 0), x, y, F + .065); if (l > 1) k.add(M.pale, box(.08, .09, .1, .015), x + l / 2 + .06, y, F + .06); }
  k.add(M.blackAlu, plate([[-1.65, 2.18], [-.02, 2.18], [.1, 2.3], [.1, 2.5], [-1.53, 2.5], [-1.65, 2.38]], .14, .015), 0, 0, F + .08); for (let i = 0; i < 9; i++) k.add(M.matte, box(.015, .34, .01, .003), -.95 + i * .07, 2.34, F + .151, 0, 0, -.6); k.screw(-1.55, 2.27, F + .155, .025).screw(.02, 2.42, F + .155, .025); print(group, 'M.2 COOLER', .5, .1, -.2, 2.33, F + .152, { size: .6 });
  k.add(M.blackAlu, plate([[-.12, 1.12], [.5, 1.12], [.62, 1.24], [.62, 1.72], [.04, 1.72], [-.12, 1.56]], .16, .02), 0, 0, F + .09); for (let i = 0; i < 6; i++) k.add(M.matte, box(.42, .02, .01, .003), .25, 1.22 + i * .08, F + .172, 0, 0, .7);
  k.add(M.blackAlu, box(.9, .2, .12, .015), -.72, 1.41, F + .07);
  // Edge connectors
  for (let i = 0; i < 3; i++) k.add(M.plastic, box(.12, .18, .2, .012), .73, 1.55 + i * .2, F + .1).add(M.matte, box(.02, .13, .13, 0), .792, 1.55 + i * .2, F + .1);
  k.add(M.plastic, box(.13, .22, .14, .01), .73, 2.62, F + .07).add(M.steel, box(.03, .16, .1, 0), .782, 2.62, F + .07);
  for (let i = 0; i < 22; i++) k.add(M.plastic, box(.035, .035, .04, 0), -1.9 + i * .1, 1.12, F + .02).add(M.gold, box(.01, .01, .12, 0), -1.9 + i * .1, 1.12, F + .06);
  for (const [x, y] of [[-.1, 4.55], [.05, 4.55], [.6, 4.5], [.73, 2.25], [-1.1, 2.68]]) { k.add(M.pale, box(.12, .04, .08, .005), x, y, F + .04); for (let i = 0; i < 4; i++) k.add(M.gold, box(.01, .01, .09, 0), x - .04 + i * .027, y + .025, F + .05); }
  k.add(M.steel, facing(.11, .03, 32), -.72, 1.62, F + .02).add(M.plastic, facing(.125, .015, 32), -.72, 1.62, F + .01);
  // Chips and hundreds of tiny parts, kept off the big ones
  for (const [x, y, s] of [[-1.95, 2.55, .16], [-1.9, 1.95, .14], [.55, 2.32, .13], [-1.95, 2.25, .1], [.35, 4.42, .12], [-1.3, 1.95, .1]]) { k.add(M.matte, box(s, s, .025, .003), x, y, F + .013); for (let i = 0; i < 8; i++) for (const e of [-1, 1]) k.add(M.steel, box(.006, .02, .006, 0), x - s / 2 + (i + .5) * s / 8, y + e * (s / 2 + .008), F + .004); }
  const tiny = [box(.022, .012, .01, 0), box(.012, .022, .01, 0), box(.034, .018, .014, 0)];
  for (let i = 0; i < 620; i++) { const x = -2.2 + r() * 2.96, y = 1.1 + r() * 3.48; k.add([M.pale, M.grey, M.matte, M.grey][i & 3], tiny[i % 3], x, y, F + .006); }
  // Main power: 24 sleeved wires that bend back through the tray
  k.add(M.plastic, box(.15, .7, .2, .012), .73, 3.35, F + .1).add(M.rubber, box(.17, .84, .03, .012), .93, 3.35, -1.07);
  for (let i = 0; i < 24; i++) { const c = i % 2, y = 3.05 + (i >> 1) * .0545, x = .7 + c * .055; k.add(M.sleeve, pipe([V(x, y, F + .18), V(x, y, F + .34 - c * .06), V(x + .1 - c * .03, y, F + .45 - c * .09), V(.95 - c * .04, y, F + .3 - c * .06), V(.96 - c * .05, y, -1.08)], .024, 14, 7)); }
  k.add(M.gloss, box(.09, .66, .03, .01), .725, 3.35, F + .27);
  // Processor power at the top
  for (let c = 0; c < 2; c++) { const x0 = -1.95 + c * .34; k.add(M.plastic, box(.26, .14, .18, .012), x0, 4.52, F + .09); for (let i = 0; i < 8; i++) { const x = x0 - .09 + (i >> 1) * .06, d = (i & 1) * .05; k.add(M.sleeve, pipe([V(x, 4.5 + d, F + .16), V(x, 4.52 + d, F + .3), V(x, 4.62 + d * .6, F + .34), V(x, 4.72, F + .2), V(x, 4.74, -1.05)], .023, 12, 7)); } }
}

// ---- Processor cooler: a tower of fins on six heat pipes ------------------------------------------------------
export function buildCooler(k) {
  const x = -.86, y = 3.42, edge = []; for (let i = 0; i <= 10; i++) edge.push([.39 + (i % 2) * .03, -.66 + i * .132]);
  const fin = plate([[-.36, -.7], [.36, -.7], ...edge, [.36, .7], [-.36, .7], ...edge.map(([a, b]) => [-a, -b])], .009, 0);
  for (let i = 0; i < 36; i++) k.add(M.fin, fin, x, y, -.38 + i * .0335);
  k.add(M.blackAlu, plate([[-.4, -.72], [.32, -.72], [.41, -.62], [.41, .72], [-.32, .72], [-.41, .62]], .045, .012), x, y, .845);
  for (let i = 0; i < 5; i++) k.add(M.matte, box(.5, .014, .008, .002), x, y - .12 + i * .06, .869, 0, 0, .75);
  for (let i = 0; i < 6; i++) {
    const s = i % 2 ? 1 : -1, px = x - .27 + (i >> 1) * .27, oy = s * (.42 + (i >> 1 === 1 ? .1 : 0));
    k.add(M.steel, pipe([V(px, y, -.8), V(px, y + oy * .6, -.79), V(px, y + oy, -.68), V(px, y + oy, -.5), V(px, y + oy, .8), V(px, y + oy, .87)], .037, 34, 12)).add(M.steel, facing(.036, .05, 16, .012), px, y + oy, .89);
  }
  k.add(M.copper, box(.5, .5, .1, .015), x + .05, y, -.82).add(M.steel, box(.9, .16, .05, .015), x + .05, y, -.74).add(M.blackAlu, box(.16, 1.2, .05, .015), x - .36, y, -.86).add(M.blackAlu, box(.16, 1.2, .05, .015), x + .46, y, -.86);
  for (const a of [-.38, .48]) k.add(M.steel, facing(.045, .16, 14), x + a, y, -.72).screw(x + a, y, -.63, .05);
  const m = new THREE.Matrix4().makeRotationY(H).setPosition(-.31, y, .24), f = new THREE.Group(); f.applyMatrix4(m); fanBody(k, m);
  for (const s of [-1, 1]) k.add(M.steel, pipe([V(-.2, y + s * .5, .85), V(-.2, y + s * .66, .7), V(-.2, y + s * .66, -.2), V(-.2, y + s * .5, -.34)], .01, 20, 6)).add(M.steel, pipe([V(-.2, y + s * .66, .25), V(-.4, y + s * .72, .25), V(-.7, y + s * .7, .25)], .01, 12, 6));
  return f;
}

// ---- Liquid cooler: a pump with or without a screen, two tubes and a radiator under the ceiling ---------------------
export const PUMP = V(-.86, 3.42, -.25), RADIATOR = 4.29;
const roundBox = (w, h, r) => { const s = new THREE.Shape(), a = w / 2, b = h / 2; s.moveTo(-a + r, -b); s.lineTo(a - r, -b); s.absarc(a - r, -b + r, r, -H, 0); s.lineTo(a, b - r); s.absarc(a - r, b - r, r, 0, H); s.lineTo(-a + r, b); s.absarc(-a + r, b - r, r, H, Math.PI); s.lineTo(-a, -b + r); s.absarc(-a + r, -b + r, r, Math.PI, H * 3); return s; };
/** Half the width and height of a cooler's screen. `ratio` is its width divided by its height. */
export const panelSize = (round, ratio = 1) => round ? [.365, .365] : ratio > 1.05 ? [Math.min(.34 * ratio, .62), Math.min(.34 * ratio, .62) / ratio] : [.35, .35];
/** What the screen shows, on a flat shape in its own outline. */
function display(round, a, b) {
  const g = new THREE.ShapeGeometry(round ? new THREE.Shape().absarc(0, 0, a, 0, TAU) : roundBox(a * 2, b * 2, .05), 48), p = g.attributes.position, uv = g.attributes.uv;
  for (let i = 0; i < p.count; i++) uv.setXY(i, p.getX(i) / a / 2 + .5, p.getY(i) / b / 2 + .5); return g;
}
export function buildLiquid(k, group, { screen, round = true, ratio = 1, name = '' }) {
  const { x, y, z } = PUMP, [a, b] = panelSize(round, ratio), shape = (grow, d, e = .02) => round ? facing(.365 + grow, d, 72) : plate(roundBox((a + grow) * 2, (b + grow) * 2, .11), d, e);
  // Cold plate, bracket and pump housing
  k.add(M.copper, box(.52, .52, .06, .01), x, y, -.86).add(M.blackAlu, plate([[-.62, -.1], [-.48, -.24], [.48, -.24], [.62, -.1], [.62, .1], [.48, .24], [-.48, .24], [-.62, .1]], .05, .01), x, y, -.8);
  for (const s of [-.53, .53]) k.add(M.steel, facing(.05, .12, 14), x + s, y, -.74).screw(x + s, y, -.67, .05);
  k.add(M.plastic, round ? facing(.43, .3, 72) : plate(roundBox(.86, .86, .11), .3, .02), x, y, -.64).add(M.blackAlu, shape(.085, .16), x, y, -.42).add(M.gloss, shape(.075, .05, .01), x, y, z - .035);
  if (round) for (let i = 0; i < 28; i++) { const t = i / 28 * TAU; k.add(M.matte, box(.012, .02, .24, .003), x + Math.cos(t) * .432, y + Math.sin(t) * .432, -.64, 0, 0, t); }
  let panel;
  if (screen) {
    k.add(M.matte, round ? new THREE.TorusGeometry(.385, .014, 8, 72) : plate(roundBox(a * 2 + .09, b * 2 + .09, .07), .012, .003, [new THREE.Path(roundBox(a * 2, b * 2, .05).getPoints(12))]), x, y, z - .006);
    panel = new THREE.Mesh(display(round, a, b), new THREE.MeshBasicMaterial({ color: 0xc8c8c8 })); panel.position.set(x, y, z - .003); panel.userData.own = true; group.add(panel);
  } else k.add(M.darkAlu, facing(.31, .02, 64), x, y, z - .004).add(M.gloss, facing(.18, .012, 48), x, y, z + .008);
  // Radiator: core, two tanks and side rails with the name on them
  const top = 4.565, z0 = .38, left = -2.24, right = 1.64, mid = (left + right) / 2, w = right - left;
  for (let i = 0; i < 96; i++) k.add(M.fin, box(.006, .2, 1.08, 0), left + .02 + i * (w - .04) / 95, top, z0);
  for (let i = 0; i < 9; i++) k.add(M.matte, box(w, .2, .022, 0), mid, top, z0 - .52 + i * .13);
  for (const s of [-1, 1]) k.add(M.blackAlu, box(w + .02, .27, .035, .008), mid, top, z0 + s * .592);
  k.add(M.blackAlu, box(.13, .27, 1.2, .03, 3), left - .06, top, z0).add(M.blackAlu, box(.2, .27, 1.2, .04, 3), right + .1, top, z0);
  for (let i = 0; i < 6; i++) k.screw(left + .12 + i * (w - .24) / 5, top + .08, z0 + .612, .022);
  if (name) print(group, name, 1.5, .15, mid - 1, top - .02, z0 + .6115, { size: .8, color: '#b5b1ba' });
  // Fittings and sleeved tubes
  for (const [dy, end, bend] of [[.14, .56, .44], [-.14, .3, .2]]) {
    k.add(M.steel, once('fit', () => rod(.066, .1, 24).clone().rotateZ(H)), x + .46, y + dy, -.52).add(M.steel, rod(.066, .08, 24), right + .1, top - .165, end).add(M.gloss, rod(.075, .05, 24), right + .1, top - .22, end);
    k.add(M.sleeve, pipe([V(x + .5, y + dy, -.52), V(x + .68, y + dy + .01, -.46), V(.18, y + dy + .1, -.04), V(.75, y + dy + .24, bend), V(1.36, y + .5 + dy * .5, end + .04), V(right + .08, top - .34, end), V(right + .1, top - .2, end)], .058, 72, 14));
  }
  return panel;
}

// ---- Things that stand on the desk ------------------------------------------------------------------------------
/** A headset on its stand. Returns where the lights of each ear cup go. */
export function buildHeadset(k) {
  k.add(M.blackAlu, rod(.4, .05, 56), 0, .035, 0).add(M.rubber, rod(.37, .02, 48), 0, .01, 0).add(M.steel, rod(.03, 1.28, 20), 0, .68, -.02).add(M.blackAlu, box(.34, .06, .2, .028, 3), 0, 1.33, 0);
  const band = (r, t, m, from = 0) => k.add(m, once(`arc${r}${t}${from}`, () => new THREE.TorusGeometry(r, t, 12, 56, Math.PI - from * 2).rotateZ(from)), 0, .98, 0);
  band(.44, .034, M.plastic); band(.405, .036, M.rubber, .5);
  for (const s of [-1, 1]) {
    k.add(M.darkAlu, box(.035, .26, .07, .012), s * .445, .92, 0).add(M.plastic, once('cup', () => rod(.215, .1, 48).clone().rotateZ(H)), s * .455, .74, 0).add(M.gloss, once('cupface', () => rod(.18, .012, 48).clone().rotateZ(H)), s * .508, .74, 0)
      .add(M.rubber, once('cushion', () => new THREE.TorusGeometry(.155, .058, 12, 40).rotateY(H)), s * .375, .74, 0);
    if (s < 0) k.add(M.sleeve, pipe([V(-.45, .56, .06), V(-.47, .5, .22), V(-.5, .44, .42), V(-.44, .42, .52)], .013, 20, 8)).add(M.rubber, box(.07, .05, .05, .02, 3), -.42, .42, .54);
  }
  return [-1, 1].map(s => new THREE.Matrix4().makeRotationY(s * H).setPosition(s * .518, .74, 0));
}
export function buildSpeaker(k) {
  k.add(M.shell, box(.62, 1.16, .62, .04, 3), 0, .62, 0).add(M.gloss, box(.56, 1.09, .02, .03, 2), 0, .625, .308).add(M.rubber, box(.5, .04, .5, .01), 0, .022, 0);
  for (const [y, r] of [[.42, .215], [.89, .115]]) k.add(M.darkAlu, new THREE.TorusGeometry(r, .018, 10, 56), 0, y, .322).add(M.rubber, new THREE.TorusGeometry(r * .82, r * .13, 10, 48), 0, y, .318).add(M.matte, facing(r * .74, .012, 48), 0, y, .316).add(M.plastic, once('dome' + r, () => new THREE.SphereGeometry(r * .3, 28, 14, 0, TAU, 0, H).rotateX(H)), 0, y, .32);
  for (const x of [-.24, .24]) for (const y of [.13, 1.12]) k.screw(x, y, .32, .018);
}
export function buildMicrophone(k) {
  k.add(M.blackAlu, rod(.24, .05, 48), 0, .035, 0).add(M.rubber, rod(.22, .02, 40), 0, .01, 0).add(M.steel, rod(.022, .3, 16), 0, .2, 0).add(M.plastic, rod(.13, .3, 48), 0, .5, 0).add(M.blackAlu, rod(.134, .035, 48), 0, .665, 0);
  k.add(M.mesh, rod(.127, .2, 48), 0, .775, 0).add(M.matte, rod(.1, .2, 32), 0, .775, 0).add(M.mesh, once('grille', () => new THREE.SphereGeometry(.127, 40, 14, 0, TAU, 0, H)), 0, .875, 0).add(M.matte, once('core', () => new THREE.SphereGeometry(.1, 24, 10, 0, TAU, 0, H)), 0, .875, 0);
  k.add(M.steel, facing(.03, .02, 24), 0, .52, .13); for (const s of [-1, 1]) k.add(M.darkAlu, once('hinge', () => rod(.035, .05, 20).clone().rotateZ(H)), s * .15, .48, 0);
}

// ---- Memory and graphics card ---------------------------------------------------------------------------------
const spreader = plate([[-.77, 0], [.77, 0], [.77, .36], [.7, .46], [.34, .46], [.27, .4], [-.2, .4], [-.3, .5], [-.77, .5]], .078, .008);
const stickFrame = new THREE.Matrix4().makeBasis(V(0, 1, 0), V(0, 0, 1), V(1, 0, 0));
export function buildStick(k, group, x) {
  k.put(M.blackAlu, spreader, stickFrame.clone().setPosition(x, 3.35, -.8)); k.add(M.gold, box(.012, 1.5, .06, 0), x, 3.35, -.83);
  for (const s of [-1, 1]) { k.add(M.darkAlu, box(.008, .62, .16, .003), x + s * .041, 3.7, -.5); for (let i = 0; i < 7; i++) k.add(M.matte, box(.006, .012, .24, 0), x + s * .04, 2.72 + i * .07, -.55, .6, 0, 0); }
  k.add(M.gloss, box(.082, 1.5, .03, .008), x, 3.35, -.285);
  print(group, 'DDR MEMORY', .5, .09, x + .0465, 3.7, -.5, { ry: H, rz: H, size: .75 });
}
export function buildCard(k, group, y, name) {
  const x0 = -2.32, x1 = .98, mid = (x0 + x1) / 2, z = -.14;
  // Heatsink seen through the gaps, circuit board and metal backplate
  for (let i = 0; i < 88; i++) k.add(M.fin, box(.008, .3, 1.16, 0), x0 + .2 + i * .034, y - .03, z);
  for (const d of [-.36, -.12, .12, .36]) k.add(M.copper, pipe([V(x0 + .2, y - .05, z + d), V(x1 - .2, y - .05, z + d), V(x1 - .07, y + .02, z + d), V(x1 - .16, y + .1, z + d)], .03, 20, 8));
  k.add(M.matte, box(2.95, .03, 1.3, .004), x0 + 1.55, y + .19, z).add(M.gold, box(1.05, .02, .1, 0), -1.16, y + .19, -.84);
  const flow = [0, 1, 2, 3, 4, 5, 6, 7].map(i => { const p = new THREE.Path(), a = .28 + i * .085; p.moveTo(a, -.42); p.lineTo(a + .24, .42); p.lineTo(a + .285, .42); p.lineTo(a + .045, -.42); p.closePath(); return p; });
  k.put(M.blackAlu, plate([[-1.64, -.66], [1.5, -.66], [1.64, -.5], [1.64, .66], [-1.5, .66], [-1.64, .52]], .035, .008, flow), new THREE.Matrix4().makeRotationX(-H).setPosition(mid, y + .24, z));
  for (const [a, b] of [[-1.5, -.5], [-1.5, .5], [-.5, .5], [-.5, -.5], [.15, .55], [1.45, .5], [1.45, -.5]]) k.screw(mid + a, y + .262, z + b, .026, -H);
  k.add(M.darkAlu, box(.34, .02, .34, .006), mid - .72, y + .262, z); for (const a of [-.13, .13]) for (const b of [-.13, .13]) k.screw(mid - .72 + a, y + .275, z + b, .02, -H);
  print(group, name, 1.1, .16, mid - .95, y + .26, z + .42, { rx: -H, size: .8, color: '#a29ea8' });
  // Shroud: layered, with cut corners. This is the side you look at.
  const side = [[-1.64, -.26], [1.46, -.26], [1.64, -.1], [1.64, .13], [1.02, .13], [.94, .2], [.34, .2], [.24, .13], [-1.5, .13], [-1.64, .02]];
  k.add(M.plastic, plate(side, .07, .014), mid, y, .5).add(M.darkAlu, plate([[-1.58, -.22], [-.42, -.22], [-.26, -.07], [-1.42, -.07], [-1.58, -.13]], .03, .008), mid, y, .545).add(M.darkAlu, plate([[.5, -.22], [1.42, -.22], [1.57, -.08], [1.57, .07], [1.05, .07], [.78, -.07], [.62, -.07]], .03, .008), mid, y, .545);
  k.add(M.gloss, box(2.02, .075, .02, .008), mid - .5, y + .02, .533);
  for (let i = 0; i < 6; i++) k.add(M.matte, box(.02, .11, .012, .003), mid + 1.16 + i * .055, y - .02, .562, 0, 0, -.45); k.screw(mid - 1.52, y - .18, .562, .02).screw(mid + 1.49, y - .15, .562, .02);
  print(group, name, .95, .11, mid - .97, y - .145, .5615, { size: .8, color: '#c3bfc9' });
  k.add(M.plastic, box(3.26, .05, 1.3, .015, 2), mid, y - .24, z).add(M.plastic, box(.05, .4, 1.28, .015), x1 - .02, y - .04, z);
  for (const a of [-1.08, 0, 1.08]) k.add(M.gloss, new THREE.TorusGeometry(.5, .022, 8, 56), mid + a, y - .265, z, H).add(M.matte, rod(.49, .01, 48), mid + a, y - .268, z);
  // Bracket with display sockets, outside the case
  k.add(M.steel, box(.025, .5, 1.34, .005), x0 - .07, y, -.18); for (const d of [-.52, -.24, .04, .3]) k.add(M.steel, box(.06, .08, .2, .008), x0 - .1, y + .12, d).add(M.matte, box(.066, .05, .15, .004), x0 - .1, y + .12, d);
  // Two power plugs with sleeved wires that fall behind the cover
  for (let c = 0; c < 2; c++) {
    const px = .1 + c * .33; k.add(M.plastic, box(.27, .15, .16, .012), px, y + .2, .5).add(M.matte, box(.29, .17, .05, .01), px, y + .2, .59);
    for (let i = 0; i < 8; i++) { const wx = px - .095 + (i >> 1) * .063, u = (i & 1) * .062; k.add(M.sleeve, pipe([V(wx, y + .17 + u, .56), V(wx, y + .17 + u, .72 + u * .8), V(wx + .02, y + .02 + u * .5, .86 + u), V(wx + .05, y - .45, .84 + u), V(wx + .07, y - .8, .72 + u), V(wx + .07, y - 1.0, .55)], .025, 26, 7)); }
    k.add(M.gloss, box(.27, .035, .13, .01), px + .035, y - .28, .885, .06).add(M.gloss, box(.27, .035, .13, .01), px + .02, y + .07, .85, .5);
  }
}
/** Path of the light strip on the shroud. */
export const cardStrip = y => [V(-2.17, y + .02, .55), V(-1.4, y + .02, .55), V(-.17, y + .02, .55)];

// ---- Mouse and keyboard ---------------------------------------------------------------------------------------
const width = t => .35 * Math.pow(Math.max(0, 1 - Math.pow(Math.abs(t), 3.4)), .42) * (1 - .075 * Math.exp(-((t + .1) ** 2) / .16) + .05 * t);
const height = t => (.15 + .17 * Math.exp(-((t - .28) ** 2) / .3)) * Math.pow(Math.max(0, 1 - Math.pow(Math.abs(t), 5)), .4);
const skin = (t, a, out = 0) => { const c = Math.cos(a), s = Math.sin(a), w = width(t) + out, h = height(t) + out; return V(Math.sign(c) * Math.abs(c) ** .72 * w * (1 + .07 * (1 - s)), .05 + Math.abs(s) ** .78 * h, t * (.64 + out)); };
function patch(t0, t1, a0, a1, out, n = 24, m = 14, ease = false) {
  const p = [], uv = [], idx = [];
  for (let i = 0; i <= n; i++) for (let j = 0; j <= m; j++) { const u = i / n, t = ease ? Math.sin((t0 + (t1 - t0) * u) * H) : t0 + (t1 - t0) * u, e = out * Math.min(1, 6 * Math.min(u, 1 - u, j / m, 1 - j / m) + .2); p.push(...skin(t, a0 + (a1 - a0) * j / m, e).toArray()); uv.push(u, j / m); }
  for (let i = 0; i < n; i++) for (let j = 0; j < m; j++) { const a = i * (m + 1) + j, b = a + m + 1; idx.push(a, a + 1, b, b, a + 1, b + 1); }
  const g = new THREE.BufferGeometry(); g.setAttribute('position', new THREE.Float32BufferAttribute(p, 3)); g.setAttribute('uv', new THREE.Float32BufferAttribute(uv, 2)); g.setIndex(idx); g.computeVertexNormals();
  // Whichever way the surface was walked, its front must look outwards.
  const q = g.attributes.position, v = g.attributes.normal, mid = (n >> 1) * (m + 1) + (m >> 1); if (v.getX(mid) * q.getX(mid) + v.getY(mid) * (q.getY(mid) - .05) < 0) { for (let i = 0; i < idx.length; i += 3) [idx[i], idx[i + 1]] = [idx[i + 1], idx[i]]; g.setIndex(idx); g.computeVertexNormals(); } return g;
}
export function buildMouse(k) {
  k.add(M.shellMouse, patch(-1, 1, 0, Math.PI, 0, 64, 40, true)).add(M.matte, patch(-1, 1, 0, Math.PI, .004, 48, 4, true).scale(1, .02, 1), 0, .02, 0);
  k.add(M.plastic, patch(-.96, -.02, .1 * Math.PI, .455 * Math.PI, .014)).add(M.plastic, patch(-.96, -.02, .545 * Math.PI, .9 * Math.PI, .014)).add(M.gloss, patch(-.93, .05, .462 * Math.PI, .538 * Math.PI, .004, 24, 4));
  k.add(M.gloss, patch(-.16, .12, .86 * Math.PI, .95 * Math.PI, .02, 12, 6)).add(M.gloss, patch(.15, .42, .86 * Math.PI, .95 * Math.PI, .02, 12, 6));
  for (const s of [0, 1]) for (let i = 0; i < 7; i++) k.add(M.rubber, patch(-.25 + i * .09, -.2 + i * .09, s ? .965 * Math.PI : .005 * Math.PI, s ? .995 * Math.PI : .035 * Math.PI, .008, 3, 3));
  const wy = .05 + height(-.5) - .015, wz = -.5 * .64; k.within(new THREE.Matrix4().makeRotationZ(H).setPosition(0, wy, wz), w => { w.add(M.rubber, rod(.07, .05, 32)); for (let i = 0; i < 26; i++) w.add(M.rubber, box(.008, .05, .008, 0), Math.cos(i / 26 * TAU) * .071, 0, Math.sin(i / 26 * TAU) * .071); });
  k.add(M.gloss, box(.05, .02, .09, .008), 0, .05 + height(-.12) + .006, -.12 * .64, .1);
}
export class MouseEdge extends THREE.Curve { getPoint(t, o = V(0, 0, 0)) { const a = t * TAU, u = -Math.cos(a), s = Math.sin(a), T = Math.sign(u) * Math.abs(u) ** .8; return o.set(Math.sign(s) * (width(T) * 1.075 + .006) * Math.min(1, Math.abs(s) * 8), .058, T * .648); } }

const keyRows = [
  ['Esc|1', ...Array.from({ length: 12 }, (_, i) => `F${i + 1}|1`), 'Prt|1', 'Del|1'],
  ...['` 1 2 3 4 5 6 7 8 9 0 - = Back|2 Home', 'Tab|1.5 Q W E R T Y U I O P [ ] \\|1.5 PgU', 'Caps|1.75 A S D F G H J K L ; \' Enter|2.25 PgD', 'Shift|2.25 Z X C V B N M , . / Shift|1.75 ↑ End', 'Ctrl|1.25 Win|1.25 Alt|1.25 |6.25 Alt Fn Ctrl ← ↓ →'].map(r => r.split(' ')),
].map(r => r.map(k => { const [t, w] = k.split('|'); return [t, +(w || 1)]; }));
const cap = w => once('key' + w, () => { const g = new RoundedBoxGeometry(w, .1, .155, 2, .018).clone(), p = g.attributes.position; for (let i = 0; i < p.count; i++) if (p.getY(i) > 0) { p.setX(i, p.getX(i) - Math.sign(p.getX(i)) * .016); p.setZ(i, p.getZ(i) * .82 - .004); } g.computeVertexNormals(); return g; });
/** Returns the height of every row so the lights can sit under the keys. */
export function buildKeyboard(k, group, cx, z0, rows) {
  const u = .2, W = 15.1 * u; k.add(M.blackAlu, box(W + .22, .12, rows * .19 + .2, .035, 3), cx, .09, z0).add(M.matte, box(W + .06, .02, rows * .19 + .05, .01), cx, .15, z0);
  const used = keyRows.slice(-rows), at = used.map((_, r) => z0 + (r - (rows - 1) / 2) * .19), letters = [];
  used.forEach((row, r) => { let x = cx - W / 2; for (const [t, w] of row) { const l = w * u * (15.1 / row.reduce((a, b) => a + b[1], 0)); k.add(M.plastic, cap(+(l - .035).toFixed(3)), x + l / 2, .215, at[r]); letters.push([t, x + l / 2, at[r]]); x += l; } });
  const h = rows * .19, t = paint(2048, Math.round(2048 * h / W), (g, w, e) => { g.fillStyle = '#b9b6bf'; g.textAlign = 'center'; g.textBaseline = 'middle'; for (const [s, x, z] of letters) { g.font = `600 ${s.length > 1 ? 22 : 40}px Bahnschrift, "Segoe UI"`; g.fillText(s, (x - cx + W / 2) / W * w, (z - z0 + h / 2) / h * e); } }, { color: true });
  const m = new THREE.Mesh(new THREE.PlaneGeometry(W, h), new THREE.MeshStandardMaterial({ map: t, transparent: true, depthWrite: false, roughness: .6 })); m.rotation.x = -H; m.position.set(cx, .268, z0); m.userData.own = true; group.add(m);
  return at;
}
export { bladeDark };
