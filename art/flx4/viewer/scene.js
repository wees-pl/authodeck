// The room around the deck: renderer, light, shadow, named cameras and the draw loop. Used by the viewer and the live mix page.
import * as THREE from 'three';
import { OrbitControls } from 'three/addons/controls/OrbitControls.js';
import { GLTFLoader } from 'three/addons/loaders/GLTFLoader.js';
import { RoomEnvironment } from 'three/addons/environments/RoomEnvironment.js';
import { loadModel } from './model.js';

export function createRoom({ stage, canvas, tabs, first = 'deck', fail, progress = () => {} }) {
  const calm = matchMedia('(prefers-reduced-motion:reduce)').matches, room = { calm, onstep: () => {}, before: () => {}, after: () => {} };
  let renderer;
  try { renderer = new THREE.WebGLRenderer({ canvas: canvas, antialias: true, alpha: true }); }
  catch (e) { fail('This browser could not start 3D graphics (WebGL). Try another browser or turn on hardware acceleration.'); throw e; }
  renderer.toneMapping = THREE.NeutralToneMapping; renderer.toneMappingExposure = 1.05;
  renderer.shadowMap.enabled = true; renderer.shadowMap.type = THREE.PCFShadowMap;
  const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera(27, 1, .02, 8), orbit = new OrbitControls(camera, renderer.domElement);
  orbit.enableDamping = !calm; orbit.dampingFactor = .09; orbit.minDistance = .16; orbit.maxDistance = 3.2; orbit.maxPolarAngle = Math.PI * .53;
  const pm = new THREE.PMREMGenerator(renderer); scene.environment = pm.fromScene(new RoomEnvironment(), .03).texture; scene.environmentIntensity = .62;
  const key = new THREE.DirectionalLight('#fff', 2.5); key.position.set(-.45, .95, -.35); key.castShadow = true; key.shadow.mapSize.set(2048, 2048);
  Object.assign(key.shadow.camera, { left: -.34, right: .34, top: .3, bottom: -.3, near: .3, far: 2 }); key.shadow.bias = -.0004; key.shadow.normalBias = .0006; key.shadow.radius = 4;
  const rim = new THREE.DirectionalLight('#fff', .9); rim.position.set(.8, .5, .7); scene.add(key, rim);
  const ground = new THREE.Mesh(new THREE.PlaneGeometry(6, 6), new THREE.ShadowMaterial({ opacity: .34 })); ground.rotation.x = -Math.PI / 2; ground.receiveShadow = true; scene.add(ground);

  // Named cameras: what to look at (metres), from which direction, and how much must fit.
  const VIEWS = {
    deck: ['Whole deck', [0, .03, .0], [-.32, .82, 1], .55, .36], top: ['From above', [0, .04, 0], [0, 1, .0001], .5, .3],
    front: ['Practice', [0, .035, -.022], [0, 1, .55], .53, .315],
    deck1: ['Deck 1', [-.158, .04, 0], [-.12, 1, .62], .19, .27], mixer: ['Mixer', [0, .04, .005], [0, 1, .55], .17, .27],
    deck2: ['Deck 2', [.158, .04, 0], [.12, 1, .62], .19, .27], rear: ['Sockets', [0, .03, -.1], [-.18, .35, -1], .5, .14] };
  let dirty = true, view = first, fly = null;
  function frame(name, now) {
    const [, at, dir, w, h] = VIEWS[name], tv = Math.tan(THREE.MathUtils.degToRad(camera.fov / 2)), room = stage.clientWidth < 700 ? 1.04 : 1.1;
    const dist = Math.max(w / (2 * tv * camera.aspect), h / (2 * tv)) * room, t = new THREE.Vector3(...at), p = new THREE.Vector3(...dir).normalize().multiplyScalar(dist).add(t);
    view = name; for (const b of tabs.children) b.setAttribute('aria-pressed', b.dataset.v === name);
    if (now || calm) { camera.position.copy(p); orbit.target.copy(t); fly = null; } else fly = { k: 0, p0: camera.position.clone(), t0: orbit.target.clone(), p, t };
    dirty = true;
  }
  tabs.innerHTML = Object.entries(VIEWS).map(([k, v]) => `<button data-v="${k}">${v[0]}</button>`).join('');
  tabs.onclick = (e) => { if (e.target.dataset.v) frame(e.target.dataset.v); };
  // Where the camera is now, to come back to it later: a named view, or the place that a person has turned it to.
  const look = () => ({ view, p: camera.position.clone(), t: orbit.target.clone() });
  function lookAgain(l) { if (l.view) return frame(l.view); fly = { k: calm ? 1 : 0, p0: camera.position.clone(), t0: orbit.target.clone(), p: l.p, t: l.t }; view = null; for (const b of tabs.children) b.setAttribute('aria-pressed', false); dirty = true; }
  let sized = false;
  new ResizeObserver(() => { const w = stage.clientWidth, h = stage.clientHeight; if (!w || !h) return; renderer.setPixelRatio(Math.min(devicePixelRatio, 2)); renderer.setSize(w, h, false); camera.aspect = w / h; camera.updateProjectionMatrix(); if (!sized || view) frame(view || first, true); sized = true; dirty = true; }).observe(stage);
  orbit.addEventListener('change', () => { dirty = true; });
  orbit.addEventListener('start', () => { fly = null; view = null; for (const b of tabs.children) b.setAttribute('aria-pressed', false); });

  async function loadDeck() {
    const { scene: deck } = await new GLTFLoader().parseAsync(await loadModel(progress), ''), an = renderer.capabilities.getMaxAnisotropy();
    deck.traverse((o) => { if (!o.isMesh) return; const m = o.material, flat = /^print_|_hub|_top$/.test(o.name); o.castShadow = !flat && !/panel_floor/.test(o.name); o.receiveShadow = true; if (m.map) m.map.anisotropy = an; if (m.transparent) m.depthWrite = false; });
    scene.add(deck); scene.updateMatrixWorld(true); dirty = true; return deck;
  }
  // onstep(dt) moves things and calls redraw() when something changed. Nothing is drawn while nothing changes.
  function step(dt) {
    room.onstep(dt);
    if (fly) { fly.k = Math.min(1, fly.k + dt / .8); const e = fly.k * fly.k * (3 - 2 * fly.k); camera.position.lerpVectors(fly.p0, fly.p, e); orbit.target.lerpVectors(fly.t0, fly.t, e); if (fly.k === 1) fly = null; dirty = true; }
    orbit.update();
    if (!dirty || document.hidden) return; dirty = false;
    room.before(); renderer.render(scene, camera); room.after();
  }
  let last = performance.now();
  window.step = step; if (!window.__manual) renderer.setAnimationLoop((now) => { const dt = Math.min(.05, (now - last) / 1000); last = now; step(dt); });
  return Object.assign(room, { renderer, scene, camera, orbit, frame, look, lookAgain, loadDeck, redraw: () => { dirty = true; }, land: () => { fly = null; } });
}
