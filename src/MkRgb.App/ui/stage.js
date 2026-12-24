// The live 3D view. Every glowing part shows the exact colors the engine is sending to that LED.
import * as THREE from 'three';
import { S } from './core.js';
import { EffectComposer } from './lib/postprocessing/EffectComposer.js';
import { RenderPass } from './lib/postprocessing/RenderPass.js';
import { UnrealBloomPass } from './lib/postprocessing/UnrealBloomPass.js';
import { OutputPass } from './lib/postprocessing/OutputPass.js';
import { V, M, Kit, box, rod, blades, bladeGlow, fanBody, buildCase, buildGlass, buildBoard, buildCooler, buildLiquid, PUMP, RADIATOR, panelSize, buildHeadset, buildSpeaker, buildMicrophone, buildStick, buildCard, cardStrip, buildMouse, MouseEdge, buildKeyboard, deskMaterial, print } from './pc.js';

const LIN = new Float32Array(256).map((_, i) => { const c = i / 255; return c <= .04045 ? c / 12.92 : ((c + .055) / 1.055) ** 2.4; });
const damp = (a, b, k, dt) => a + (b - a) * (1 - Math.exp(-k * dt));

/** A diffused light tube along a curve. `leds` are positions in the device's own LED list. */
class Tube {
  constructor(curve, leds, radius, closed = false, detail = 64) {
    const n = Math.max(detail, leds.length * 3), sides = 10;
    this.leds = leds; this.closed = closed; this.rows = n + 1; this.sides = sides + 1;
    const geo = new THREE.TubeGeometry(curve, n, radius, sides, closed);
    this.color = new THREE.BufferAttribute(new Float32Array(geo.attributes.position.count * 3), 3).setUsage(THREE.DynamicDrawUsage);
    geo.setAttribute('color', this.color);
    this.mesh = new THREE.Mesh(geo, new THREE.MeshBasicMaterial({ vertexColors: true }));
    this.mean = new THREE.Color();
    this.middle = new THREE.Vector3(); geo.computeBoundingSphere(); this.middle.copy(geo.boundingSphere.center);
  }
  paint(rgb, start, gain) {
    const a = this.color.array, L = this.leds.length; let p = 0, R = 0, G = 0, B = 0;
    for (let i = 0; i < this.rows; i++) {
      let u = this.closed ? (i / (this.rows - 1)) * L : (i / (this.rows - 1)) * L - .5, k = Math.floor(u), f = u - k;
      const i0 = this.leds[this.closed ? (k % L + L) % L : Math.max(0, Math.min(L - 1, k))], i1 = this.leds[this.closed ? (k + 1) % L : Math.max(0, Math.min(L - 1, k + 1))];
      const o = (start + i0) * 3, q = (start + i1) * 3;
      const r = LIN[rgb[o]] * (1 - f) + LIN[rgb[q]] * f, g = LIN[rgb[o + 1]] * (1 - f) + LIN[rgb[q + 1]] * f, b = LIN[rgb[o + 2]] * (1 - f) + LIN[rgb[q + 2]] * f;
      R += r; G += g; B += b;
      // An unlit tube still looks like frosted plastic.
      for (let s = 0; s < this.sides; s++) { a[p++] = r * gain + .012; a[p++] = g * gain + .012; a[p++] = b * gain + .013; }
    }
    this.color.needsUpdate = true;
    this.mean.setRGB(R / this.rows, G / this.rows, B / this.rows);
  }
}
class Circle extends THREE.Curve {
  constructor(r, ry = r, plane = 'xy') { super(); Object.assign(this, { r, ry, plane }); }
  getPoint(t, o = new THREE.Vector3()) { const a = Math.PI / 2 - t * Math.PI * 2, x = Math.cos(a) * this.r, y = Math.sin(a) * this.ry; return this.plane === 'xy' ? o.set(x, y, 0) : o.set(x, 0, -y); }
}
/** A square with soft corners, for coolers with a square screen. */
class Frame extends THREE.Curve {
  constructor(r, ry = r) { super(); Object.assign(this, { r, ry }); }
  getPoint(t, o = new THREE.Vector3()) { const a = Math.PI / 2 - t * Math.PI * 2, c = Math.cos(a), s = Math.sin(a), k = (Math.abs(c) ** 9 + Math.abs(s) ** 9) ** (-1 / 9); return o.set(c * k * this.r, s * k * this.ry, 0); }
}
const line = (...p) => p.length === 2 ? new THREE.LineCurve3(...p) : new THREE.CatmullRomCurve3(p);

const FLIP = new THREE.Matrix4().makeScale(1, -1, 1), HALF = new THREE.Matrix4().set(.5, 0, 0, .5, 0, .5, 0, .5, 0, 0, .5, .5, 0, 0, 0, 1);
const HOME = { yaw: .5, pitch: .15, dist: 11.6 };

/** Lights that sit on fans, not on the cooler itself. Many fan hubs call themselves a cooler. */
const onFans = z => /fan|header|channel|external/i.test(z.name ?? '') && !/pump|block|logo|ring/i.test(z.name ?? '');
/** The part's own name, short enough to be printed on it. */
const label = d => (d?.name ?? '').replace(/\(.*?\)|gaming|motherboard|graphics card|oc\b/gi, '').replace(/\s+/g, ' ').trim().slice(0, 26).toUpperCase();

export class Stage {
  constructor(canvas, { onPick, onHover, bare = false }) {
    this.canvas = canvas; this.onPick = onPick; this.onHover = onHover;
    const r = this.renderer = new THREE.WebGLRenderer({ canvas, antialias: false, powerPreference: 'high-performance' });
    r.toneMapping = THREE.NeutralToneMapping; r.toneMappingExposure = 1.05;
    this.scene = new THREE.Scene();
    this.scene.background = new THREE.Color(0x09080a);
    this.scene.fog = new THREE.Fog(0x09080a, 13, 30);
    r.shadowMap.enabled = true; r.shadowMap.type = THREE.PCFShadowMap; r.shadowMap.autoUpdate = false;
    this.studio();
    this.camera = new THREE.PerspectiveCamera(31, 1, .1, 60);
    this.composer = new EffectComposer(r, new THREE.WebGLRenderTarget(1, 1, { type: THREE.HalfFloatType, samples: 4 }));
    this.composer.addPass(new RenderPass(this.scene, this.camera));
    this.bloom = new UnrealBloomPass(new THREE.Vector2(1, 1), .55, .6, .3); this.composer.addPass(this.bloom);
    this.composer.addPass(new OutputPass());
    const key = this.key = new THREE.DirectionalLight(0xfff1e8, 2.3); key.position.set(5, 8.5, 6.5); key.target.position.set(0, 2, 0); this.scene.add(key, key.target);
    key.castShadow = true; key.shadow.mapSize.set(2048, 2048); Object.assign(key.shadow.camera, { left: -5.5, right: 5.5, top: 5, bottom: -5, near: 1, far: 22 }); key.shadow.normalBias = .02; key.shadow.bias = -.0004;
    const rim = new THREE.DirectionalLight(0xd8dcff, .4); rim.position.set(-6, 5, 3); this.scene.add(rim);

    this.view = { ...HOME, to: V(.35, 2.1, 0), nowYaw: 1.5, nowPitch: .35, nowDist: 17, now: V(0, 2.2, 0), px: 0, py: 0 };
    this.parts = new Map(); this.spin = 1; this.lit = 0; this.running = false; this.still = false; this.pad = { right: 0, bottom: 0, left: 0 };
    this.lights = Array.from({ length: 8 }, (_, i) => {
      // Lamps never move, so their shadows are drawn once and cost almost nothing afterwards.
      const l = new THREE.PointLight(0, 0, 7, 1.7); if (i < 6) { l.castShadow = true; l.shadow.mapSize.set(256, 256); l.shadow.camera.near = .03; l.shadow.camera.far = 7; l.shadow.normalBias = .02; l.shadow.bias = -.002; } this.scene.add(l); return l;
    });
    this.wash = [-1.6, 1.6].map(x => { const l = new THREE.PointLight(0, 0, 9, 1.5); l.position.set(x, 3.2, -2.35); this.scene.add(l); return l; });
    this.room();
    this.ray = new THREE.Raycaster();
    canvas.addEventListener('webglcontextlost', e => { e.preventDefault(); this.dead = true; });
    // The graphics driver was restarted. Reflections and shadows are drawn only once, so they have to be made again.
    canvas.addEventListener('webglcontextrestored', () => { this.sky.dispose(); this.studio(); this.renderer.shadowMap.needsUpdate = true; this.dead = false; this.fresh = true; });
    if (!bare) { this.input(); this.observer = new ResizeObserver(() => this.resize()); this.observer.observe(canvas.parentElement); }
    this.loop = this.loop.bind(this);
  }
  /** Soft boxes around the desk: only seen as highlights on metal and glass. */
  studio() {
    const s = new THREE.Scene(), pane = (w, h, x, y, z, v, tint = 0xffffff) => { const m = new THREE.Mesh(new THREE.PlaneGeometry(w, h), new THREE.MeshBasicMaterial({ color: new THREE.Color(tint).multiplyScalar(v), side: THREE.DoubleSide })); m.position.set(x, y, z); m.lookAt(0, 0, 0); s.add(m); };
    s.background = new THREE.Color(0x0b0b0f); pane(5, 1.1, 0, 7, 3, 16, 0xfff3ea); pane(1, 6, 7, 2, 3.5, 7, 0xffeadd); pane(.7, 6, -7, 2, 4, 6, 0xdde6ff); pane(9, .5, 0, 4, 8, 3); pane(3, 3, 3, 6, -6, 2, 0xdfe6ff);
    const pm = new THREE.PMREMGenerator(this.renderer); this.sky = pm.fromScene(s, .015); pm.dispose(); this.scene.environment = this.sky.texture; this.scene.environmentIntensity = .75;
    s.traverse(o => { if (o.isMesh) { o.geometry.dispose(); o.material.dispose(); } });
  }
  room() {
    // The desk really mirrors the scene: the picture is drawn from below its surface, then blurred by the wood.
    this.below = new THREE.PerspectiveCamera(); this.below.matrixAutoUpdate = false;
    this.glassy = new THREE.WebGLRenderTarget(2, 2, { type: THREE.HalfFloatType, samples: 2, generateMipmaps: true, minFilter: THREE.LinearMipmapLinearFilter });
    this.mirror = { tMirror: { value: this.glassy.texture }, uMirror: { value: new THREE.Matrix4() } };
    deskMaterial.onBeforeCompile = s => {
      Object.assign(s.uniforms, this.mirror);
      s.vertexShader = 'uniform mat4 uMirror; varying vec4 vMirror;\n' + s.vertexShader.replace('#include <project_vertex>', '#include <project_vertex>\nvMirror = uMirror * modelMatrix * vec4(transformed, 1.);');
      s.fragmentShader = 'uniform sampler2D tMirror; varying vec4 vMirror;\n' + s.fragmentShader.replace('#include <opaque_fragment>', `
        vec2 at = vMirror.xy / vMirror.w; vec3 sum = vec3(0.); float turn = 6.2832 * fract(52.9829189 * fract(dot(gl_FragCoord.xy, vec2(.06711056, .00583715))));
        for (int i = 0; i < 12; i++) { float r = sqrt((float(i) + .5) / 12.) * .011, a = float(i) * 2.39996 + turn; sum += min(textureLod(tMirror, at + vec2(cos(a), sin(a) * 1.6) * r, 1.5).rgb, vec3(3.)); }
        float edge = pow(1. - clamp(dot(normalize(vViewPosition), normal), 0., 1.), 4.);
        outgoingLight += sum / 12. * mix(.07, .75, edge) * (.55 + 6. * diffuseColor.g);
        #include <opaque_fragment>`);
    };
    const desk = this.desk = new THREE.Mesh(new THREE.CircleGeometry(26, 64), deskMaterial); desk.rotation.x = -Math.PI / 2; desk.receiveShadow = true; this.scene.add(desk);
    // Slatted wall that catches the glow behind the case. It vanishes when you look from behind.
    this.wall = new THREE.Group(); const slat = new THREE.InstancedMesh(box(.2, 11, .16, .02), new THREE.MeshStandardMaterial({ color: 0x2c2522, roughness: .72 }), 84), m = new THREE.Matrix4();
    for (let i = 0; i < 84; i++) slat.setMatrixAt(i, m.setPosition((i - 41.5) * .32, 5.5, 0));
    const back = new THREE.Mesh(new THREE.PlaneGeometry(40, 12), new THREE.MeshStandardMaterial({ color: 0x0b0a0c, roughness: 1 })); back.position.set(0, 6, -.09); this.wall.add(slat, back); this.wall.position.z = -3.5; this.scene.add(this.wall);
    this.real = new THREE.Group(); this.scene.add(this.real);
  }
  reflect() {
    const c = this.camera, b = this.below, e = b.matrixWorld.copy(c.matrixWorld).premultiply(FLIP).elements; e[0] *= -1; e[1] *= -1; e[2] *= -1;
    b.matrixWorldInverse.copy(b.matrixWorld).invert(); b.projectionMatrix.copy(c.projectionMatrix); b.projectionMatrix.elements[8] *= -1; b.projectionMatrixInverse.copy(b.projectionMatrix).invert(); b.matrixWorldAutoUpdate = false;
    this.mirror.uMirror.value.copy(HALF).multiply(b.projectionMatrix).multiply(b.matrixWorldInverse);
    this.desk.visible = false; const r = this.renderer; r.setRenderTarget(this.glassy); r.clear(); r.render(this.scene, b); r.setRenderTarget(null); this.desk.visible = true;
  }
  /**
   * devices: [{id,type,ledCount,zones,start}], fans: {id:{zone:count}}
   * rig: what else is known about this PC, {board,card,noCard,sticks,cooler:{name,liquid,screen:{round}}}. Whatever is missing gets a plain part.
   */
  build(devices, fans, rig = {}) {
    const code = JSON.stringify([devices, fans, rig]);
    if (code === this.code) return; this.code = code;
    this.clear(this.real); this.real.clear(); this.parts.clear(); this.tubes = []; this.spinners = []; this.boxes = []; this.fansUsed = 0; this.slots = new Set(); this.panel = null; const cool = rig.cooler ?? {}; this.ceiling = cool.liquid ? RADIATOR : 4.6;
    const pc = new THREE.Group(); this.real.add(pc); const kits = [], kit = g => {
      // Parts that sit straight in the picture are joined into one mesh per material, which is far less work to draw.
      if (!g.position.lengthSq() && g.quaternion.w === 1 && g.scale.x === 1) g = pc; let k = kits.find(k => k[0] === g); if (!k) kits.push(k = [g, new Kit()]); return k[1]; };
    const solid = (d, x0, y0, z0, x1, y1, z1) => { if (d) this.boxes.push({ id: d.id, box: new THREE.Box3(V(x0, y0, z0), V(x1, y1, z1)) }); };
    this.kit = kit; this.solid = solid;
    buildCase(kit(pc), pc); buildGlass(pc);
    const of = t => devices.filter(d => d.type === t);
    const range = (a, n) => Array.from({ length: n }, (_, i) => a + i);
    const part = (d, focus, dist, yaw = .42, pitch = .15) => { const g = new THREE.Group(); g.userData.device = d.id; this.parts.set(d.id, { group: g, focus, dist, yaw, pitch, start: d.start }); return g; };
    const glow = (group, d, tube, x = 0, y = 0, z = 0, power = 1) => { tube.mesh.position.set(x, y, z); tube.mesh.userData.own = true; group.add(tube.mesh); this.tubes.push({ tube, start: d.start, group, power }); return tube; };

    const ring = (g, d, z, slots) => {
      const n = Math.max(1, fans?.[d.id]?.[z.id] || (z.count <= 30 ? 1 : Math.round(z.count / 16))), each = z.count / n;
      for (let i = 0; i < n; i++) { const a = Math.round(i * each), b = Math.round((i + 1) * each); if (b > a) this.fan(g, d, range(z.start + a, b - a), glow, null, slots); }
    };
    // Motherboard: its own LEDs edge the cover, and each header lights the fans plugged into it.
    const boards = of(0); buildBoard(kit(pc), pc, label(boards[0]) || label({ name: rig.board }) || 'MAINBOARD');
    for (const d of boards) {
      const g = part(d, V(.35, 2.75, 0), 8, .4, .08); pc.add(g); solid(d, -2.25, 1.08, -1, .8, 4.62, -.85);
      let fixed = 0;
      for (const z of d.zones) {
        if (!z.count) continue;
        if (!z.resizable) { glow(g, d, new Tube(line(V(0, 0, 0), V(0, .92, 0)), range(z.start, z.count), .02), -1.79 - fixed * .06, 3.24, -.352, .7); fixed++; continue; }
        ring(g, d, z);
      }
    }
    // Hubs that only run fans light the fans in the case.
    const hubs = of(3).filter(d => d.zones.length && d.zones.every(onFans)), coolers = of(3).filter(d => !hubs.includes(d));
    for (const d of hubs) { const g = part(d, V(.35, 2.75, 0), 8, .4, .08); pc.add(g); for (const z of d.zones) if (z.count) ring(g, d, z); }
    while (this.fansUsed < 3) this.fan(pc, null, [], glow);
    this.fan(pc, null, [], glow, new THREE.Matrix4().makeRotationY(Math.PI / 2).setPosition(-2.28, 3.72, .38));

    const sticks = of(1), slotted = Math.min(8, Math.max(sticks.length, rig.sticks ?? 0) || 2);
    sticks.slice(0, 8).forEach((d, i) => {
      // Two sticks sit in the second and fourth slot, as board makers ask for.
      const x = .24 + (slotted <= 2 ? i * 2 + 1 : i) * .11, g = part(d, V(.4, 3.3, 0), 5, .5, .1); pc.add(g);
      buildStick(kit(g), g, x); solid(d, x - .05, 2.55, -.9, x + .05, 4.15, -.2);
      glow(g, d, new Tube(line(V(0, .73, 0), V(0, -.73, 0)), range(0, d.ledCount), .038), x, 3.35, -.258, .8);
    });
    // Memory without lights is still in the PC.
    for (let i = sticks.length; i < slotted; i++) buildStick(kit(pc), pc, .24 + (slotted <= 2 ? i * 2 + 1 : i) * .11);
    const cards = of(2);
    for (let i = 0; i < Math.max(rig.noCard ? 0 : 1, Math.min(2, cards.length)); i++) {
      const d = cards[i], g = d ? part(d, V(-.5, 1.85, .2), 6, .3, .16) : new THREE.Group(), y = 1.78 - i * .56; pc.add(g);
      buildCard(kit(g), g, y, label(d) || label({ name: rig.card }) || 'GRAPHICS'); solid(d, -2.4, y - .27, -.85, 1, y + .28, .6);
      if (d) glow(g, d, new Tube(line(...cardStrip(y)), range(0, d.ledCount), .028), 0, 0, 0, 1.1);
    }
    if (cool.liquid) {
      const d = coolers[0], g = d ? part(d, V(-.62, 3.5, .1), 5, .46, .1) : new THREE.Group(), round = cool.screen?.round ?? true, ratio = cool.screen ? cool.screen.width / cool.screen.height : 1, [w, h] = panelSize(round, ratio); pc.add(g);
      this.panel = buildLiquid(kit(g), g, { screen: !!cool.screen, round, ratio, name: label(cool) }); solid(d ?? { id: 'cooler' }, -1.34, 2.94, -.86, -.38, 3.9, -.2);
      // The pump keeps its own lights; the rest are on the fans under the radiator.
      const own = d ? d.zones.filter(z => z.count && !onFans(z)).flatMap(z => range(z.start, z.count)) : [];
      if (own.length) glow(g, d, new Tube(round ? new Circle(.462) : new Frame(w + .1, h + .1), own, .022, true, 96), PUMP.x, PUMP.y, PUMP.z - .05, 1.1);
      for (const z of d?.zones ?? []) if (z.count && onFans(z)) ring(g, d, z, [6, 7, 8]);
      for (const s of [6, 7, 8]) if (!this.slots.has(s)) this.fan(pc, null, [], glow, null, [s]);
    } else {
      const d = coolers[0], g = d ? part(d, V(-.6, 3.4, .2), 5.4, .6) : new THREE.Group(); pc.add(g);
      const f = buildCooler(kit(g)); f.add(blades()); g.add(f); solid(d, -1.3, 2.7, -.85, -.15, 4.15, .9);
      if (d) glow(f, d, new Tube(new Circle(.555), range(0, d.ledCount), .04, true, 96), 0, 0, .1, 1.2);
    }

    // Things on the desk.
    for (const [i, d] of of(6).entries()) {
      const x = 3.7 + i * 1.5, z = 1.7, g = part(d, V(x, .25, z), 4.2, .55, .5); this.real.add(g);
      const m = new THREE.Group(); m.position.set(x, .02, z); m.rotation.y = -.16; m.scale.setScalar(1.12); buildMouse(kit(m)); g.add(m); solid(d, x - .45, 0, z - .75, x + .45, .45, z + .75);
      const k = kit(g); k.add(M.pad, box(2.1, .025, 2.1, .01, 2), x, .012, z);
      for (const s of [-1, 1]) k.add(M.grey, box(2.08, .008, .012, .003), x, .024, z + s * 1.03).add(M.grey, box(.012, .008, 2.08, .003), x + s * 1.03, .024, z);
      k.add(M.sleeve, new THREE.TubeGeometry(new THREE.CatmullRomCurve3([V(x + .11, .13, z - .7), V(x + .16, .06, z - .95), V(x + .1, .045, z - 1.4), V(x - .35, .03, z - 2.2), V(x - .3, .03, z - 3.1), V(1.9, .03, -2.4)]), 70, .022, 8));
      glow(m, d, new Tube(new MouseEdge(), range(0, d.ledCount), .02, true, 96), 0, 0, 0, .3);
    }
    for (const [i, d] of of(5).entries()) {
      const g = part(d, V(.2, .1, 2.6), 5.6, 0, .62); this.real.add(g);
      const rows = Math.min(6, Math.max(1, Math.round(Math.sqrt(d.ledCount / 3.4)))), per = Math.ceil(d.ledCount / rows), z0 = 2.5 + i * 1.5, zs = buildKeyboard(kit(g), g, .2, z0, rows);
      solid(d, -1.45, 0, z0 - .7, 1.85, .3, z0 + .7);
      for (let r = 0; r < rows; r++) { const n = Math.min(per, d.ledCount - r * per); if (n > 0) glow(g, d, new Tube(line(V(-1.5, 0, 0), V(1.5, 0, 0)), range(r * per, n), .052), .2, .135, zs[r], .5); }
    }
    // Beside the keyboard, from left to right: a headset, speakers, a microphone and a second pad with keys.
    const desk = [[8, V(-2.6, 0, 2.55), .5, buildHeadset], [12, V(-3.35, 0, .35), .3, buildSpeaker], [16, V(3.25, 0, -.35), .5, buildMicrophone]], shown = new Set([0, 1, 2, 3, 5, 6]);
    for (const [type, at, turn, make] of desk) {
      const d = of(type)[0]; if (!d) continue; shown.add(type);
      const g = part(d, V(at.x, .65, at.z), 4.4, turn * .6, .16), m = new THREE.Group(); this.real.add(g); g.add(m); m.position.copy(at); m.rotation.y = turn; const cups = make(kit(m)); solid(d, at.x - .6, 0, at.z - .4, at.x + .6, 1.4, at.z + .4);
      if (cups) { const n = d.ledCount >> 1 || 1; cups.forEach((c, i) => { const leds = d.ledCount > 1 ? range(i ? n : 0, i ? d.ledCount - n : n) : range(0, d.ledCount); if (!leds.length) return; const t = glow(m, d, new Tube(new Circle(.15), leds, .016, true, 64), 0, 0, 0, .5); t.mesh.applyMatrix4(c); }); }
      else if (type === 12) glow(m, d, new Tube(new Circle(.255), range(0, d.ledCount), .02, true, 96), 0, .42, .325, .8);
      else glow(m, d, new Tube(new Circle(.143, .143, 'xz'), range(0, d.ledCount), .014, true, 72), 0, .665, 0, .5);
    }
    for (const d of of(7).slice(0, 1)) {
      // A lit mouse pad lies under the mouse, or by itself where the mouse would be.
      shown.add(7); const x = 3.7, z = 1.7, g = part(d, V(x, .1, z), 4.6, .4, .62); this.real.add(g); if (!of(6).length) { solid(d, x - 1.1, 0, z - 1.1, x + 1.1, .06, z + 1.1); kit(g).add(M.pad, box(2.1, .025, 2.1, .01, 2), x, .012, z); }
      const t = glow(g, d, new Tube(new Frame(1.075), range(0, d.ledCount), .02, true, 160), x, .022, z, .6); t.mesh.rotation.x = -Math.PI / 2;
    }
    for (const d of of(18).slice(0, 1)) {
      shown.add(18); const x = 2.3, z0 = 3.4, rows = 4, g = part(d, V(x, .1, z0), 4.2, .1, .62); this.real.add(g); const k = kit(g); solid(d, x - .5, 0, z0 - .5, x + .5, .3, z0 + .5);
      k.add(M.blackAlu, box(.92, .12, .96, .035, 3), x, .09, z0).add(M.matte, box(.84, .02, .86, .01), x, .15, z0); for (let r = 0; r < rows; r++) for (let c = 0; c < 4; c++) k.add(M.plastic, box(.165, .1, .165, .02, 2), x - .3 + c * .2, .215, z0 - .3 + r * .2);
      const per = Math.ceil(d.ledCount / rows); for (let r = 0; r < rows; r++) { const n = Math.min(per, d.ledCount - r * per); if (n > 0) glow(g, d, new Tube(line(V(-.4, 0, 0), V(.4, 0, 0)), range(r * per, n), .05), x, .135, z0 - .3 + r * .2, .4); }
    }
    // Anything else becomes a light bar standing behind the PC, so no device is ever missing from the picture.
    const seconds = devices.filter((d, i) => [7, 8, 12, 16, 18].includes(d.type) && devices.findIndex(x => x.type === d.type) !== i);
    [...devices.filter(d => !shown.has(d.type)), ...seconds, ...coolers.slice(1), ...cards.slice(2), ...sticks.slice(8)].forEach((d, i) => {
      const g = part(d, V(-3.4 - i * .55, 1.6, -.6), 6.5, .1, .1); this.real.add(g); const x = -3.3 - i * .55;
      kit(g).add(M.blackAlu, box(.16, 3, .1, .03, 2), x, 1.55, -.7).add(M.shell, rod(.3, .05, 40), x, .03, -.7).add(M.steel, rod(.06, .1, 24), x, .08, -.7); solid(d, x - .2, 0, -.9, x + .2, 3.1, -.5);
      glow(g, d, new Tube(line(V(0, 0, 0), V(0, 2.8, 0)), range(0, d.ledCount), .05), x, .15, -.6, 1.2);
    });

    for (const [g, k] of kits) k.build(g);
    this.real.traverse(o => { if (o.userData.spin) this.spinners.push(o); else { o.updateMatrix(); o.matrixAutoUpdate = false; } });
    // The strongest lamps are the largest groups; eight is plenty and keeps older graphics cards quick.
    this.real.updateMatrixWorld(true);
    this.lamps = this.tubes.slice().sort((x, y) => y.power - x.power).slice(0, 8).map(t => ({ t, p: t.tube.middle.clone().add(V(0, 0, t.tube.closed ? .62 : 0)).applyMatrix4(t.tube.mesh.matrixWorld).add(V(0, t.tube.closed ? 0 : .08, t.tube.closed ? 0 : .4)) }));
    this.lights.forEach((l, i) => { l.intensity = 0; if (this.lamps[i]) l.position.copy(this.lamps[i].p); });
    this.renderer.shadowMap.needsUpdate = true;
    if (this.last) this.show(this.last);
  }
  fan(group, d, leds, glow, place, slots) {
    // Three beside the motherboard facing you, then the floor, then the ceiling. Fans of a radiator ask for a place under it.
    const f = new THREE.Group(), m = place ?? new THREE.Matrix4();
    if (!place) {
      let i = slots?.find(s => !this.slots.has(s)); if (i == null) { while (this.fansUsed < 9 && this.slots.has(this.fansUsed)) this.fansUsed++; i = this.fansUsed++; } this.slots.add(i); const k = (i - 3) % 6; if (i < 3) m.setPosition(1.72, 4.07 - i * 1.27, -.55); else m.makeRotationX(k < 3 ? -Math.PI / 2 : Math.PI / 2).setPosition(-1.6 + (k % 3) * 1.3, k < 3 ? 1.02 : this.ceiling, .38);
    }
    f.applyMatrix4(m); group.add(f); fanBody(this.kit(group), m);
    const tint = d ? bladeGlow() : undefined; f.add(blades(tint));
    if (d) { glow(f, d, new Tube(new Circle(.555), leds, .042, true, 96), 0, 0, .1, 1.3); this.tubes.at(-1).tint = tint; const b = new THREE.Box3(V(-.62, -.62, -.1), V(.62, .62, .14)).applyMatrix4(m); this.boxes.push({ id: d.id, box: b }); }
  }
  clear(g) { g.traverse(o => { if (!o.isMesh) return; if (o.isInstancedMesh) o.dispose(); o.geometry.dispose(); o.material.map?.dispose(); o.material.dispose(); }); }
  /** Gives everything on the graphics card back. */
  dispose() {
    this.stop(); this.observer?.disconnect(); this.clear(this.scene); for (const m of Object.values(M)) for (const t of [m.map, m.bumpMap, m.roughnessMap, m.alphaMap]) t?.dispose();
    for (const l of [...this.lights, this.key]) l.dispose(); this.sky.dispose(); this.glassy.dispose(); this.composer.passes.forEach(p => p.dispose?.()); this.composer.dispose(); this.renderer.dispose(); this.renderer.forceContextLoss();
  }

  show(rgb) {
    if (rgb !== this.last) this.lightAt = performance.now(); this.last = rgb; if (!this.tubes) return;
    for (const { tube, start, tint } of this.tubes) {
      tube.paint(rgb, start, 1.25 * this.lit);
      if (tint) { tint.emissive.copy(tube.mean); tint.emissiveIntensity = .5 * this.lit; }
    }
    this.lamps.forEach(({ t }, i) => { const l = this.lights[i], c = t.tube.mean, m = Math.max(c.r, c.g, c.b, 1e-4); l.color.setRGB(c.r / m, c.g / m, c.b / m); l.intensity = m * 3.4 * t.power * this.lit; });
    let R = 0, G = 0, B = 0, W = 0; for (const { tube: { mean: c }, power: p } of this.tubes) { R += c.r * p; G += c.g * p; B += c.b * p; W += p; }
    const m = Math.max(R, G, B, 1e-4); for (const l of this.wash) { l.color.setRGB(R / m, G / m, B / m); l.intensity = W ? m / W * 7 * (this.glow ?? 1) * this.lit : 0; }
    this.fresh = true;
  }
  /** What the screen of the cooler shows right now. */
  picture(image) {
    if (!this.panel) return; const m = this.panel.material;
    if (!m.map || m.map.image.width !== image.width) { m.map?.dispose(); const c = document.createElement('canvas'); c.width = image.width; c.height = image.height; m.map = new THREE.CanvasTexture(c); m.map.colorSpace = THREE.SRGBColorSpace; m.map.anisotropy = 4; m.needsUpdate = true; }
    m.map.image.getContext('2d').drawImage(image, 0, 0); m.map.needsUpdate = true; this.fresh = true;
  }
  select(id) { this.selected = id; const p = this.parts.get(id), v = this.view; const to = p ?? { ...HOME, focus: V(.35, 2.1, 0) };
    // Turns the short way round when you have been looking from behind.
    Object.assign(v, { yaw: to.yaw + Math.round((v.nowYaw - to.yaw) / (Math.PI * 2)) * Math.PI * 2, pitch: to.pitch, dist: to.dist, to: to.focus }); this.active(); }
  active() { this.busy = performance.now() + 1600; if (this.timer) this.ask(); }
  input() {
    const c = this.canvas; let down = null;
    c.addEventListener('pointerdown', e => { down = { x: e.clientX, y: e.clientY, yaw: this.view.yaw, pitch: this.view.pitch, moved: false }; c.setPointerCapture(e.pointerId); });
    c.addEventListener('pointermove', e => {
      const r = c.getBoundingClientRect(); this.view.px = (e.clientX - r.left) / r.width - .5; this.view.py = (e.clientY - r.top) / r.height - .5; this.active();
      if (down) { const dx = e.clientX - down.x, dy = e.clientY - down.y; if (Math.hypot(dx, dy) > 5) down.moved = true; if (down.moved) { this.view.yaw = down.yaw - dx * .005; this.view.pitch = Math.max(-.02, Math.min(1.1, down.pitch + dy * .004)); } }
      else { const id = this.hit(e); if (id !== this.hovered) { this.hovered = id; c.style.cursor = id ? 'pointer' : 'grab'; } this.onHover(id, e.clientX, e.clientY); }
    });
    c.addEventListener('pointerup', e => { if (down && !down.moved) this.onPick(this.hit(e)); down = null; });
    c.addEventListener('pointercancel', () => down = null);
    c.addEventListener('pointerleave', () => { this.hovered = null; this.onHover(null); });
    c.addEventListener('wheel', e => { e.preventDefault(); this.view.dist = Math.max(2.4, Math.min(17, this.view.dist * Math.exp(e.deltaY * .0009))); this.active(); }, { passive: false });
  }
  hit(e) {
    const r = this.canvas.getBoundingClientRect(), w = r.width, h = r.height;
    this.ray.setFromCamera(new THREE.Vector2((e.clientX - r.left) / w * 2 - 1, 1 - (e.clientY - r.top) / h * 2), this.camera);
    let best = null, near = Infinity; const p = V(0, 0, 0); for (const { id, box } of this.boxes ?? []) if (this.ray.ray.intersectBox(box, p)) { const d = p.distanceTo(this.ray.ray.origin); if (d < near) { near = d; best = id; } }
    return best;
  }
  resize() {
    const p = this.canvas.parentElement, w = p.clientWidth, h = p.clientHeight; if (!w || !h) return;
    const ratio = Math.min(devicePixelRatio, this.quality ?? 1.5);
    this.renderer.setPixelRatio(ratio); this.renderer.setSize(w, h, false); this.composer.setPixelRatio(ratio); this.composer.setSize(w, h); this.glassy.setSize(Math.ceil(w * ratio / 2), Math.ceil(h * ratio / 2));
    this.camera.aspect = w / h; this.frameUp(w, h); this.active();
  }
  frameUp(w, h) {
    // Centers the PC in the space the panels leave free.
    const { left, right, bottom, top = 0 } = this.pad, fw = w - left - right, fh = h - bottom - top;
    this.camera.setViewOffset(w, h, (right - left) / 2, (bottom - (this.pad.top ?? 0)) / 2, w, h);
    this.zoom = Math.max(1, h / Math.max(200, fh) * 1.08, .96 * h / Math.max(200, fw));
  }
  /** For pictures of a fixed size, taken one at a time with shoot(). */
  size(w, h) {
    this.renderer.setPixelRatio(1); this.renderer.setSize(w, h, false); this.composer.setPixelRatio(1); this.composer.setSize(w, h); this.glassy.setSize(w >> 1, h >> 1);
    this.camera.aspect = w / h; this.camera.updateProjectionMatrix(); this.lit = 1;
    this.glow = 3.2; this.renderer.toneMappingExposure = 1.15; // Small pictures need stronger colors to tell them apart.
  }
  shoot(rgb, yaw, pitch, dist, turn) {
    this.show(rgb); for (const s of this.spinners) s.rotation.z = turn;
    this.place(V(.3, 2.22, 0), yaw, pitch, dist); this.reflect(); this.composer.render(.016); return this.canvas;
  }
  place(to, yaw, pitch, dist) {
    const c = Math.cos(pitch); this.camera.position.set(to.x + Math.sin(yaw) * c * dist, Math.max(.25, to.y + Math.sin(pitch) * dist), to.z + Math.cos(yaw) * c * dist);
    this.camera.lookAt(to); this.scene.fog.near = dist + 2; this.scene.fog.far = dist + 19; // the fog keeps its distance, however far the camera is
    this.camera.updateMatrixWorld(); this.wall.visible = this.camera.position.z > -3.3;
  }
  start() { if (!this.running) { this.running = true; this.t = 0; this.due = 0; this.fresh = true; this.ask(); } }
  // A hidden page keeps its next frame waiting, so it has to be taken back or every return would add another loop.
  stop() { this.running = false; cancelAnimationFrame(this.frame); clearTimeout(this.timer); this.timer = 0; }
  /** Asks for the next picture. For a slow one it sleeps first, because asking keeps the whole browser busy at the speed of the screen. */
  ask(wait = 0) {
    cancelAnimationFrame(this.frame); clearTimeout(this.timer); this.timer = 0;
    if (wait > 12) this.timer = setTimeout(() => { this.timer = 0; this.frame = requestAnimationFrame(this.loop); }, wait - 6); else this.frame = requestAnimationFrame(this.loop);
  }
  loop(now) {
    if (!this.running) return;
    // Fast while you move the view, but never above 175 pictures a second, which nobody can see. Otherwise no faster than the lights themselves.
    const gap = now - (this.t || now - 16), moving = now <= (this.busy ?? 0);
    // Steps of a fixed length, so 60 pictures a second stay 60 on a 144 or 210 Hz screen.
    const step = S.calm ? 1000 / 20 : now - (this.lightAt ?? 0) > 700 ? 1000 / 30 : 1000 / 60;
    const late = moving ? gap >= 5.7 : now >= this.due - 1; if (late) this.due = moving ? now : Math.max(this.due + step, now); this.ask(moving || step < 20 ? 0 : this.due - now); if (!late) return;
    if (this.dead || (this.still && !this.fresh && now > (this.busy ?? 0))) return;
    this.t = now; this.fresh = false; this.draws = (this.draws ?? 0) + 1;
    const dt = Math.min(gap / 1000, .05), v = this.view, k = this.still ? 60 : 3.6;
    if (this.lit < 1 && this.last) { this.lit = this.still ? 1 : Math.min(1, this.lit + dt * 1.1); this.show(this.last); }
    const sway = this.still ? 0 : Math.sin(now / 5200) * .035;
    v.nowYaw = damp(v.nowYaw, v.yaw + sway + (this.still ? 0 : v.px * .1), k, dt); v.nowPitch = damp(v.nowPitch, v.pitch + (this.still ? 0 : v.py * .05), k, dt); v.nowDist = damp(v.nowDist, v.dist * (this.zoom ?? 1), k * .8, dt);
    v.now.lerp(v.to, 1 - Math.exp(-k * dt));
    this.place(v.now, v.nowYaw, v.nowPitch, v.nowDist);
    if (!this.still) for (const a of this.spinners ?? []) a.rotation.z -= dt * this.spin * 7;
    // The reflection is blurred by the wood, so every second picture is enough until you turn the view.
    if (!this.plain && (moving || this.draws & 1)) this.reflect(); this.composer.render(dt); if (moving || step < 17) this.adapt(gap);
  }
  /** Lowers the sharpness on slower graphics cards until movement is smooth. */
  adapt(gap) {
    this.slow = (this.slow ?? 0) * .97 + (gap > 24 && gap < 200 ? 1 : 0) * .03;
    if (this.slow > .6 && (this.quality ?? 1.5) > .75) { this.quality = Math.max(.75, (this.quality ?? 1.5) - .25); this.slow = 0; this.resize(); }
    else if (this.slow > .6 && !this.plain) { this.plain = true; this.slow = 0; const r = this.renderer; r.setRenderTarget(this.glassy); r.clear(); r.setRenderTarget(null); }
  }
}
