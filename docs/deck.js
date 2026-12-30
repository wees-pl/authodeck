// The 3D deck on the page: light, camera, and moving a control by hand. The parts themselves are moved by deck-rig.js.
import * as THREE from './lib/three.js';
import { DeckRig } from './deck-rig.js';

const VIEWS = { // what to look at in metres, from which direction, and the width and depth that must fit
  deck: [[0, 0, 0], [-.3, .92, 1], .485, .27], mixer: [[0, 0, .005], [0, 1, .5], .2, .25], top: [[0, 0, 0], [0, 1, .0001], .49, .275] };

export async function createDeck({ stage, canvas, progress, ongrab, onpress, onstep }) {
  const calm = matchMedia('(prefers-reduced-motion: reduce)').matches;
  const renderer = new THREE.WebGLRenderer({ canvas, antialias: true, alpha: true });
  renderer.toneMapping = THREE.NeutralToneMapping; renderer.toneMappingExposure = 1.12;
  renderer.shadowMap.enabled = true; renderer.shadowMap.type = THREE.PCFShadowMap;
  const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera(27, 1, .02, 8), orbit = new THREE.OrbitControls(camera, canvas);
  Object.assign(orbit, { enableDamping: !calm, dampingFactor: .09, enableZoom: false, enablePan: false, maxPolarAngle: Math.PI * .5 });
  canvas.style.touchAction = 'pan-y'; // a finger beside the deck still scrolls the page
  scene.environment = new THREE.PMREMGenerator(renderer).fromScene(new THREE.RoomEnvironment(), .03).texture; scene.environmentIntensity = .7;
  const key = new THREE.DirectionalLight('#fff', 2.7); key.position.set(-.45, .95, -.35); key.castShadow = true; key.shadow.mapSize.set(2048, 2048);
  Object.assign(key.shadow.camera, { left: -.36, right: .36, top: .32, bottom: -.32, near: .3, far: 2 }); Object.assign(key.shadow, { bias: -.0004, normalBias: .0006, radius: 4 });
  const rim = new THREE.DirectionalLight('#fff', 1); rim.position.set(.8, .5, .7); scene.add(key, rim);
  const ground = new THREE.Mesh(new THREE.PlaneGeometry(6, 6), new THREE.ShadowMaterial({ opacity: .42 })); ground.rotation.x = -Math.PI / 2; ground.receiveShadow = true; scene.add(ground);

  let dirty = true, view = 'deck', fly = null, seen = true;
  const redraw = () => { dirty = true; };
  // Finds the distance at which the box around the deck, or a part of it, just fits. low: pixels kept free below it.
  function look(name, now) {
    const [at, dir, w, d] = VIEWS[name], W = stage.clientWidth, H = stage.clientHeight, low = name === 'deck' ? (W < 700 ? 56 : 0) : 0, tall = 1 - low / H;
    const middle = new THREE.Vector3(...at), way = new THREE.Vector3(...dir).normalize(), eye = camera.clone(), p = new THREE.Vector3(); eye.clearViewOffset(); eye.aspect = W / H; eye.updateProjectionMatrix();
    let far = 1, target = middle.clone(), place;
    for (let i = 0; i < 6; i++) {
      place = way.clone().multiplyScalar(far).add(target); eye.position.copy(place); eye.lookAt(target); eye.updateMatrixWorld(true);
      let l = 9, r = -9, t = -9, b = 9; for (const x of [-w / 2, w / 2]) for (const y of [0, .05]) for (const z of [-d / 2, d / 2]) { p.set(x + middle.x, y, z + middle.z).project(eye); l = Math.min(l, p.x); r = Math.max(r, p.x); b = Math.min(b, p.y); t = Math.max(t, p.y); }
      const half = Math.tan(THREE.MathUtils.degToRad(eye.fov / 2)) * far; p.set((l + r) / 2 * half * eye.aspect, (t + b) / 2 * half, 0).applyQuaternion(eye.quaternion); target.add(p);
      far *= Math.max((r - l) / 1.88, (t - b) / (1.86 * tall));
    }
    place = way.clone().multiplyScalar(far).add(target); view = name;
    if (low) camera.setViewOffset(W, H, 0, low / 2, W, H); else camera.clearViewOffset();
    if (now || calm) { camera.position.copy(place); orbit.target.copy(target); fly = null; } else fly = { k: 0, from: camera.position.clone(), was: orbit.target.clone(), place, target };
    redraw();
  }
  new ResizeObserver(() => { const w = stage.clientWidth, h = stage.clientHeight; if (!w || !h) return; renderer.setPixelRatio(Math.min(devicePixelRatio, 2)); renderer.setSize(w, h, false); camera.aspect = w / h; camera.updateProjectionMatrix(); look(view, true); }).observe(stage);
  new IntersectionObserver(([e]) => { seen = e.isIntersecting; redraw(); }).observe(stage);
  orbit.addEventListener('change', redraw); orbit.addEventListener('start', () => { fly = null; });

  const response = await fetch('ddj-flx4.glb'); if (!response.ok) throw new Error(`model ${response.status}`);
  const total = 3371296, reader = response.body.getReader(), parts = []; let got = 0;
  for (;;) { const { done, value } = await reader.read(); if (done) break; parts.push(value); got += value.length; progress(Math.min(1, got / total)); }
  const { scene: model } = await new THREE.GLTFLoader().parseAsync(await new Blob(parts).arrayBuffer(), '');
  model.traverse(o => { if (!o.isMesh) return; const flat = /^print_|_hub|_top$/.test(o.name); o.castShadow = !flat && !/panel_floor/.test(o.name); o.receiveShadow = true; if (o.material.map) o.material.map.anisotropy = renderer.capabilities.getMaxAnisotropy(); if (o.material.transparent) o.material.depthWrite = false; });
  scene.add(model); scene.updateMatrixWorld(true);
  const rig = new DeckRig(model); rig.showMarker(true); rig.onchange = redraw;
  for (const c of rig.controls.values()) if (c.hasLight && !/\.(loop_in|loop_out|cue|mode_hotcue)$/.test(c.id)) rig.setLight(c.id, false);
  for (const id of rig.leds.keys()) rig.setLight(id, false); // the MIDI lamp is for Bluetooth and stays dark over USB

  // Moving a control: knobs follow the pointer up and to the right, faders follow it along their track, buttons are pressed.
  const ray = new THREE.Raycaster(), point = new THREE.Vector2(), plane = new THREE.Plane(), hit = new THREE.Vector3(); let drag = null, hover = null;
  const aim = e => { const r = canvas.getBoundingClientRect(); point.set((e.clientX - r.left) / r.width * 2 - 1, 1 - (e.clientY - r.top) / r.height * 2); ray.setFromCamera(point, camera); };
  const under = e => { aim(e); const h = ray.intersectObject(model, true)[0]; return h?.object.userData.control ? { control: rig.get(h.object.userData.control), at: h.point } : null; };
  const turn = c => { ray.ray.intersectPlane(plane, hit); return Math.atan2(hit.z - c.node.position.z, hit.x - c.node.position.x); };
  canvas.addEventListener('touchstart', e => { if (e.touches.length === 1 && under(e.touches[0])) e.preventDefault(); }, { passive: false });
  canvas.addEventListener('pointerdown', e => {
    const h = !e.button && under(e); if (!h) return;
    e.stopImmediatePropagation(); canvas.setPointerCapture(e.pointerId); fly = null;
    const c = h.control; plane.set(new THREE.Vector3(0, 1, 0), -h.at.y); drag = { c, id: e.pointerId, x: e.clientX, y: e.clientY, value: c.value };
    if (c.kind === 'button') { rig.setControl(c.id, 1); onpress(c.id); } else if (c.move.type === 'spin') drag.angle = turn(c); else { ray.ray.intersectPlane(plane, hit); drag.at = hit.clone(); ongrab(c.id, c.value); }
  }, true);
  let waiting = null;
  canvas.addEventListener('pointermove', e => {
    if (!drag) { if (e.pointerType === 'mouse' && !e.buttons) { waiting ??= requestAnimationFrame(() => { waiting = null; const h = under(e); hover = h?.control.id ?? null; canvas.style.cursor = h ? 'pointer' : 'grab'; }); } return; }
    if (e.pointerId !== drag.id) return; const { c } = drag; aim(e);
    if (c.move.type === 'rotate') { let v = THREE.MathUtils.clamp(drag.value + (drag.y - e.clientY + e.clientX - drag.x) / 170, 0, 1); if (c.detent && Math.abs(v - .5) < .03) v = .5; ongrab(c.id, rig.setControl(c.id, v)); }
    else if (c.move.type === 'slide') { if (!ray.ray.intersectPlane(plane, hit)) return; const [a, b] = c.move.mm, d = c.move.axis === 'x' ? hit.x - drag.at.x : drag.at.z - hit.z; let v = THREE.MathUtils.clamp(drag.value + d * 1000 / (b - a), 0, 1); if (c.detent && Math.abs(v - .5) < .03) v = .5; ongrab(c.id, rig.setControl(c.id, v)); }
    else if (c.move.type === 'spin') { const a = turn(c); let d = a - drag.angle; d -= Math.round(d / (2 * Math.PI)) * 2 * Math.PI; drag.angle = a; rig.setControl(c.id, c.value + d / (2 * Math.PI)); }
  }, true);
  const drop = e => { if (!drag || e.pointerId !== drag.id) return; if (drag.c.kind === 'button') rig.setControl(drag.c.id, 0); drag = null; };
  canvas.addEventListener('pointerup', drop, true); canvas.addEventListener('pointercancel', drop, true); canvas.addEventListener('pointerleave', () => { hover = null; });

  function step(dt) {
    onstep(dt); if (!seen) return;
    if (fly) { fly.k = Math.min(1, fly.k + dt / .8); const k = fly.k * fly.k * (3 - 2 * fly.k); camera.position.lerpVectors(fly.from, fly.place, k); orbit.target.lerpVectors(fly.was, fly.target, k); if (fly.k === 1) fly = null; redraw(); }
    orbit.update(); if (dirty) { dirty = false; renderer.render(scene, camera); }
  }
  const deck = { rig, look, redraw, step, renderer, scene, camera, get held() { return drag?.c.id; }, get hover() { return drag?.c.id ?? hover; } };
  let last = performance.now(); deck.start = () => renderer.setAnimationLoop(now => { const dt = Math.min(.1, (now - last) / 1000); last = now; step(dt); });
  return deck;
}
