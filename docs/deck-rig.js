// DeckRig: moves the parts of the DDJ-FLX4 model. No UI and no camera in here, so the guide can reuse it as is.
//
//   const rig = new DeckRig(gltf.scene)
//   rig.setControl('ch1.eq_low', 0)       // 0..1. Knobs: 0 = fully left. Channel faders: 1 = up. Crossfader: 0 = left.
//   rig.setControl('deck1.jog', 0.25)     // jog wheels and the browse knob take turns, clockwise, without limits
//   rig.setLight('deck1.play', true)
//   rig.setHighlight(['ch1.eq_low'])      // blue ring and tint around these controls, [] clears
import * as THREE from './lib/three.js';

const HILITE = new THREE.Color('#12b5ff');
const clamp = (v) => Math.min(1, Math.max(0, v));

export class DeckRig {
  constructor(root) {
    this.root = root; this.controls = new Map(); this.leds = new Map(); this.onchange = () => {};
    const nodes = []; root.traverse((o) => { if (o.userData.id) nodes.push(o); });
    for (const o of nodes) {
      const d = o.userData;
      if (d.kind === 'led') { this.leds.set(d.id, this.#led(o)); continue; }
      if (!d.move) continue;
      const c = { id: d.id, label: d.label, kind: d.kind, section: d.section, help: d.help, steps: d.steps, detent: !!d.detent, toggle: !!d.toggle,
        hasLight: !!d.led, move: JSON.parse(d.move), node: o, rest: o.position.clone(), value: 0, default: d.default ?? 0, lit: false, mats: [] };
      o.traverse((m) => {
        m.userData.control = d.id;
        if (m.isMesh && !m.name.endsWith('_marker')) {
          m.material = m.material.clone(); c.mats.push(m.material);
          if (c.hasLight) m.material.emissiveMap = m.material.map;
        }
      });
      c.ring = this.#ring(c); this.controls.set(d.id, c);
    }
    for (const c of this.controls.values()) { this.setControl(c.id, c.default); this.setLight(c.id, c.hasLight); }
    for (const id of this.leds.keys()) this.setLight(id, true);
  }

  #led(node) {
    const mats = []; node.traverse((m) => { if (m.isMesh) { m.material = m.material.clone(); m.material.emissive.copy(m.material.color); mats.push([m.material, m.material.color.clone()]); } });
    return { node, mats };
  }

  // A flat outline on the panel around the control, from its own size. Hidden until highlighted.
  #ring(c) {
    const box = new THREE.Box3().setFromObject(c.node), s = box.getSize(new THREE.Vector3()), m = c.node.getWorldPosition(new THREE.Vector3());
    const pad = 0.0016, w = s.x / 2 + pad, h = s.z / 2 + pad, t = 0.0011;
    const r = ['knob', 'jog', 'encoder'].includes(c.kind) || (c.kind === 'button' && Math.abs(w - h) < 1e-4 && !/pad|shift/.test(c.id)) ? Math.min(w, h) : 0.0022;
    const path = (P, w, h, r) => { const p = new P(); p.moveTo(-w + r, -h); p.lineTo(w - r, -h); p.absarc(w - r, -h + r, r, -Math.PI / 2, 0); p.lineTo(w, h - r); p.absarc(w - r, h - r, r, 0, Math.PI / 2); p.lineTo(-w + r, h); p.absarc(-w + r, h - r, r, Math.PI / 2, Math.PI); p.lineTo(-w, -h + r); p.absarc(-w + r, -h + r, r, Math.PI, Math.PI * 1.5); return p; };
    const shape = path(THREE.Shape, w + t, h + t, r + t); shape.holes.push(path(THREE.Path, w, h, r));
    const mesh = new THREE.Mesh(new THREE.ShapeGeometry(shape, 24), new THREE.MeshBasicMaterial({ color: HILITE, toneMapped: false, side: THREE.DoubleSide }));
    mesh.rotation.x = -Math.PI / 2; mesh.visible = false; mesh.renderOrder = 2; mesh.raycast = () => {};
    this.root.add(mesh); mesh.position.set(m.x, c.rest.y + 0.0004, m.z); c.size = { r: Math.max(s.x, s.z) / 2, top: box.max.y, x: m.x, z: m.z }; return mesh;
  }

  // Shows on the deck where a control should be, for a person who moves it: a white frame around the cap of a fader, or a white mark
  // beside a knob, next to a coloured mark where the knob is. near goes from 0 to 1 while the move comes closer, and an outline closes in.
  setAim(id, aim) {
    const c = this.get(id); if (!aim) { if (c.aim) { c.aim.group.visible = false; this.onchange(); } return; }
    if (!c.aim) {
      const flat = (color) => new THREE.MeshBasicMaterial({ color, toneMapped: false, side: THREE.DoubleSide, depthTest: false, transparent: true }), group = new THREE.Group(); c.aim = { group }; this.root.add(group);
      const add = (geometry, color, order) => { const m = new THREE.Mesh(geometry, flat(color)); m.renderOrder = order; m.raycast = () => {}; group.add(m); return m; };
      c.aim.near = add(c.ring.geometry, HILITE, 5); c.aim.near.rotation.x = -Math.PI / 2;
      if (c.move.type === 'slide') { c.aim.want = add(c.ring.geometry, '#ffffff', 6); c.aim.want.rotation.x = -Math.PI / 2; }
      if (c.move.type === 'rotate') { const needle = (l, w) => new THREE.BoxGeometry(w, .0004, l).translate(0, c.size.top, -c.size.r - .001 - l / 2); c.aim.want = add(needle(.0085, .0026), '#ffffff', 6); c.aim.have = add(needle(.0045, .0026), aim.color, 7); for (const m of [c.aim.want, c.aim.have]) m.position.set(c.size.x, 0, c.size.z); }
    }
    if (c.move.type === 'spin' && aim.hi != null) this.#track(c, aim);
    const { group, near, want, have } = c.aim; group.visible = true; near.visible = aim.near > 0 && aim.near < 1; near.position.copy(c.ring.position); near.scale.setScalar(1 + (1 - aim.near) * (c.kind === 'jog' ? .35 : 1.1)); near.material.opacity = .25 + .75 * aim.near;
    if (c.move.type === 'rotate') { const { deg } = c.move, turn = (v) => -THREE.MathUtils.degToRad(deg[0] + (deg[1] - deg[0]) * v); want.rotation.y = turn(aim.value); have.rotation.y = turn(c.value); }
    if (c.move.type === 'slide') { const { mm, axis } = c.move, d = (mm[0] + (mm[1] - mm[0]) * aim.value) / 1000, was = (mm[0] + (mm[1] - mm[0]) * c.value) / 1000; want.position.copy(c.ring.position); if (axis === 'x') want.position.x += d - was; else want.position.z -= d - was; }
    this.onchange();
  }

  // A jog wheel gets a track on its top, as long as the hand's way, with an arrow at both ends: the lit one is the way to go now.
  // Zero is at the top of the wheel, clockwise is forward.
  #track(c, aim) {
    const { r, x, z } = c.size, y = c.size.top + .0004, turn = (v) => -v * Math.PI * 2, key = `${aim.lo.toFixed(3)} ${aim.hi.toFixed(3)}`, a = c.aim;
    const add = (geometry, color, order, opacity = 1) => { const m = new THREE.Mesh(geometry, new THREE.MeshBasicMaterial({ color, toneMapped: false, side: THREE.DoubleSide, depthTest: false, transparent: true, opacity })); m.rotation.x = -Math.PI / 2; m.position.set(x, y, z); m.renderOrder = order; m.raycast = () => {}; a.group.add(m); return m; };
    if (a.key !== key) {
      for (const m of a.track ?? []) { a.group.remove(m); m.geometry.dispose(); m.material.dispose(); } a.key = key; const lo = Math.max(aim.lo, -.98), hi = Math.min(aim.hi, lo + .98), from = Math.PI / 2 - hi * Math.PI * 2;
      const head = (v, way) => { const s = new THREE.Shape(), w = r * .1, at = Math.PI / 2 - v * Math.PI * 2, R = r * .83, out = [Math.cos(at), Math.sin(at)], on = [out[1] * way, -out[0] * way], p = (o, f) => [out[0] * (R + o) + on[0] * f, out[1] * (R + o) + on[1] * f]; s.moveTo(...p(-w, 0)); s.lineTo(...p(w, 0)); s.lineTo(...p(0, w * 1.7)); return new THREE.ShapeGeometry(s); };
      a.track = [add(new THREE.RingGeometry(r * .8, r * .86, 96, 1, from, (hi - lo) * Math.PI * 2), '#ffffff', 5, .35), add(head(hi, 1), '#ffffff', 5), add(head(lo, -1), '#ffffff', 5)];
    }
    if (!a.want) { const mark = (inner, outer, w) => { const s = new THREE.PlaneGeometry(w * r, (outer - inner) * r); s.translate(0, (inner + outer) / 2 * r, 0); return s; }; a.want = add(mark(.62, 1, .075), '#ffffff', 6); a.have = add(mark(.68, .94, .04), aim.color, 7); }
    [[a.track[1], 1], [a.track[2], -1]].forEach(([m, way]) => { const lit = aim.dir === way; m.material.color.set(lit ? aim.color : '#ffffff'); m.material.opacity = lit ? 1 : .35; m.scale.setScalar(1); });
    a.want.rotation.z = turn(aim.value); a.have.rotation.z = turn(aim.have);
  }

  get(id) { const c = this.controls.get(id); if (!c) throw new Error(`No control named "${id}"`); return c; }

  setControl(id, value) {
    const c = this.get(id), { type, axis, mm, deg } = c.move;
    if (type !== 'spin') value = clamp(value);
    if (c.steps) value = Math.round(value * (c.steps - 1)) / (c.steps - 1);
    c.value = value;
    if (type === 'press') c.node.position.y = c.rest.y - value * mm / 1000;
    if (type === 'rotate') c.node.rotation.y = -THREE.MathUtils.degToRad(deg[0] + (deg[1] - deg[0]) * value);
    if (type === 'spin') c.node.rotation.y = -value * Math.PI * 2;
    if (type === 'slide') {
      const d = (mm[0] + (mm[1] - mm[0]) * value) / 1000;
      if (axis === 'x') c.node.position.x = c.rest.x + d; else c.node.position.z = c.rest.z - d;
      c.ring.position.x = c.node.position.x; c.ring.position.z = c.node.position.z;
    }
    this.onchange(id, value); return value;
  }

  // Buttons with a lamp, plus the level meters: 'ch1.meter1'..'ch1.meter5' and 'led.midi'
  setLight(id, on) {
    const l = this.leds.get(id);
    if (l) for (const [m, col] of l.mats) { m.color.copy(col).multiplyScalar(on ? 0.5 : 0.05); m.emissiveIntensity = on ? 0.95 : 0; }
    else { const c = this.get(id); c.lit = on; this.#paint(c); }
    this.onchange(id, on);
  }

  setHighlight(ids = []) {
    for (const c of this.controls.values()) {
      const on = ids.includes(c.id); if (c.ring.visible === on) continue;
      c.ring.visible = on; this.#paint(c);
    }
    this.onchange();
  }

  #paint(c) {
    for (const m of c.mats) {
      if (c.hasLight) { m.color.setScalar(c.lit ? 0.6 : 0.2); m.emissive.set(0xffffff); m.emissiveIntensity = c.lit ? 0.42 : 0; }
      else { m.emissive.copy(HILITE); m.emissiveIntensity = c.ring.visible ? (c.kind === 'jog' ? 0.05 : 0.16) : 0; }
    }
  }

  showMarker(on) { for (const n of ['deck1_jog_marker', 'deck2_jog_marker']) { const o = this.root.getObjectByName(n); if (o) o.visible = on; } this.onchange(); }

  state() { return Object.fromEntries([...this.controls.values()].map((c) => [c.id, [c.value, c.lit]])); }
  restore(s) { for (const [id, [v, l]] of Object.entries(s)) if (this.controls.has(id)) { this.setControl(id, v); this.setLight(id, l); } }
}

// Plays a timed list of moves on a rig. A move: { from: {id: value}, steps: [{ at, dur, say, to: {id: value} }] }, times in seconds.
// `to` on a button presses it and lets go again. Jog values are turns, added to where the wheel is.
export class MovePlayer {
  constructor(rig) { this.rig = rig; this.move = null; this.onstep = () => {}; this.onend = () => {}; }
  play(move) {
    this.move = move; this.t = 0; this.i = -1; this.active = [];
    for (const [id, v] of Object.entries(move.from || {})) this.rig.setControl(id, v);
    for (const [id, v] of Object.entries(move.lights || {})) this.rig.setLight(id, v);
    this.end = Math.max(...move.steps.map((s) => s.at + s.dur)) + 0.6;
  }
  stop() { if (!this.move) return; for (const a of this.active) this.#apply(a, 1); this.move = null; this.rig.setHighlight([]); this.onend(); }
  #apply(a, k) {
    const c = this.rig.get(a.id);
    if (c.kind === 'button') return this.rig.setControl(a.id, k < 1 ? Math.sin(Math.PI * Math.min(1, k)) ** 0.6 : 0);
    this.rig.setControl(a.id, a.a + (a.b - a.a) * (k * k * (3 - 2 * k)));
  }
  tick(dt) {
    if (!this.move) return; this.t += dt; const steps = this.move.steps;
    while (this.i + 1 < steps.length && steps[this.i + 1].at <= this.t) {
      const s = steps[++this.i], ids = Object.keys(s.to || {});
      for (const id of ids) {
        const old = this.active.findIndex((a) => a.id === id); if (old >= 0) { this.#apply(this.active[old], 1); this.active.splice(old, 1); }
        const c = this.rig.get(id); this.active.push({ id, at: s.at, dur: s.dur, a: c.value, b: c.move.type === 'spin' ? c.value + s.to[id] : s.to[id] });
      }
      for (const [id, v] of Object.entries(s.lights || {})) this.rig.setLight(id, v);
      this.rig.setHighlight(s.show || ids); if (s.say) this.onstep(s.say, this.i);
    }
    this.active = this.active.filter((a) => { const k = Math.min(1, (this.t - a.at) / a.dur); this.#apply(a, k); return k < 1; });
    if (this.t >= this.end) this.stop();
  }
}
