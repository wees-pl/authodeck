import * as THREE from 'three';
import { createRoom } from './scene.js';
import { DeckRig, MovePlayer } from './deck-rig.js';
import { MOVES } from './moves.js';

const $ = (id) => document.getElementById(id), stage = $('stage');
const fail = (m) => { $('load').hidden = false; $('bar').hidden = true; $('loadt').textContent = m; };
const room = createRoom({ stage, canvas: $('gl'), tabs: $('views'), fail, progress: (k) => { $('bar').value = k; } });
const { renderer, scene, camera, orbit, frame, calm } = room;
let rig, player, lift = 0, liftTo = 0, parts = [];

// ---- picking and dragging controls
const ray = new THREE.Raycaster(), ptr = new THREE.Vector2(), plane = new THREE.Plane(), hit = new THREE.Vector3();
let drag = null, chosen = 'ch1.eq_low';
const aim = (e) => { const r = renderer.domElement.getBoundingClientRect(); ptr.set((e.clientX - r.left) / r.width * 2 - 1, 1 - (e.clientY - r.top) / r.height * 2); ray.setFromCamera(ptr, camera); };
const under = (e) => { aim(e); const h = ray.intersectObject(rig.root, true)[0]; return h?.object.userData.control ? { id: h.object.userData.control, point: h.point } : null; };
const angle = (c) => { ray.ray.intersectPlane(plane, hit); return Math.atan2(hit.z - c.node.position.z, hit.x - c.node.position.x); };
const cv = renderer.domElement;
cv.addEventListener('pointerdown', (e) => {
  if (!rig || e.button) return; const h = under(e); if (!h) return;
  e.stopImmediatePropagation(); player.stop(); room.land(); cv.setPointerCapture(e.pointerId);
  const c = rig.get(h.id); choose(c.id); rig.setHighlight([c.id]); plane.set(new THREE.Vector3(0, 1, 0), -h.point.y);
  drag = { c, id: e.pointerId, y: e.clientY, x: e.clientX, v: c.value, moved: 0 };
  if (c.kind === 'button') { rig.setControl(c.id, 1); }
  if (c.kind === 'jog' || c.kind === 'encoder') drag.a = angle(c);
  if (c.kind === 'fader' || c.kind === 'switch') { ray.ray.intersectPlane(plane, hit); drag.p = hit.clone(); }
}, true);
cv.addEventListener('pointermove', (e) => {
  if (!rig) return;
  if (!drag) { if (e.pointerType === 'mouse' && !e.buttons && !player.move) { const h = under(e); cv.style.cursor = h ? 'pointer' : 'grab'; rig.setHighlight(h ? [h.id] : []); } return; }
  if (e.pointerId !== drag.id) return; const { c } = drag; aim(e); drag.moved += Math.abs(e.clientY - drag.y);
  if (c.kind === 'knob') { let v = THREE.MathUtils.clamp(drag.v + ((drag.y - e.clientY) + (e.clientX - drag.x)) / 180, 0, 1); if (c.detent && Math.abs(v - .5) < .025) v = .5; rig.setControl(c.id, v); }
  if (c.kind === 'fader' || c.kind === 'switch') {
    if (!ray.ray.intersectPlane(plane, hit)) return; const [a, b] = c.move.mm, d = c.move.axis === 'x' ? hit.x - drag.p.x : drag.p.z - hit.z;
    let v = THREE.MathUtils.clamp(drag.v + d * 1000 / (b - a), 0, 1); if (c.detent && Math.abs(v - .5) < .02) v = .5; rig.setControl(c.id, v);
  }
  if (c.kind === 'jog' || c.kind === 'encoder') { const a = angle(c); let d = a - drag.a; if (d > Math.PI) d -= 2 * Math.PI; if (d < -Math.PI) d += 2 * Math.PI; drag.a = a; rig.setControl(c.id, c.value + d / (2 * Math.PI)); }
}, true);
const drop = (e) => { if (!drag || e.pointerId !== drag.id) return; const { c } = drag; drag = null; if (c.kind === 'button') { rig.setControl(c.id, 0); if (c.hasLight && e.type === 'pointerup') lamp(c); } if (e.pointerType !== 'mouse') rig.setHighlight([]); };
cv.addEventListener('pointerup', drop, true); cv.addEventListener('pointercancel', drop, true);
cv.addEventListener('dblclick', (e) => { const h = rig && under(e); if (h) { const c = rig.get(h.id); if (['knob', 'fader'].includes(c.kind)) rig.setControl(c.id, c.default); } });
function lamp(c) {              // pad modes: one at a time. Everything else with a lamp toggles.
  const m = c.id.match(/^(deck\d)\.mode_/);
  if (m) { for (const o of rig.controls.values()) if (o.id.startsWith(m[1] + '.mode_')) rig.setLight(o.id, o === c); } else rig.setLight(c.id, !c.lit);
}

// ---- side panel
const range = $('val'), num = $('num');
function choose(id) { chosen = id; const c = rig.get(id); $('pick').value = id; $('help').textContent = c.help; const b = c.kind === 'button'; range.hidden = num.hidden = b; $('press').hidden = !b;
  const free = c.move.type === 'spin'; range.min = free ? -2 : 0; range.max = free ? 2 : 1; range.step = c.steps ? 1 / (c.steps - 1) : .01; show(); }
function show() { const c = rig.get(chosen); if (document.activeElement !== range || +range.value !== c.value) range.value = c.value; num.textContent = c.value.toFixed(2); $('code').textContent = `rig.setControl('${c.id}', ${+c.value.toFixed(2)})`; }
$('pick').onchange = () => { player.stop(); choose($('pick').value); rig.setHighlight([chosen]); };
range.oninput = () => { player.stop(); rig.setControl(chosen, +range.value); rig.setHighlight([chosen]); };
$('press').onclick = () => { player.stop(); const c = rig.get(chosen); rig.setHighlight([chosen]); rig.setControl(chosen, 1); setTimeout(() => { rig.setControl(chosen === c.id ? chosen : c.id, 0); if (c.hasLight) lamp(c); }, 160); };
$('apart').onchange = () => { liftTo = $('apart').checked ? 1 : 0; room.redraw(); };
$('tape').onchange = () => rig.showMarker($('tape').checked);
$('moves').innerHTML = MOVES.map((m, i) => `<button data-i="${i}" aria-pressed="false">${m.name}</button>`).join('');
$('moves').onclick = (e) => {
  const b = e.target.closest('button'); if (!b || !rig) return; const was = b.getAttribute('aria-pressed') === 'true'; player.stop(); if (was) return;
  const m = MOVES[b.dataset.i]; b.setAttribute('aria-pressed', true); frame(m.view); player.play(m); if (stage.getBoundingClientRect().top < -80) stage.scrollIntoView({ behavior: calm ? 'auto' : 'smooth', block: 'center' });
};

// ---- start
room.loadDeck().then((deck) => {
  rig = new DeckRig(deck); player = new MovePlayer(rig);
  rig.showMarker(false); rig.onchange = (id) => { room.redraw(); if (id === chosen) show(); };
  const idle = $('say').textContent, say = (s) => { $('say').textContent = s || idle; $('say').className = s ? '' : 'idle'; };
  player.onstep = say; player.onend = () => { say(''); for (const b of $('moves').children) b.setAttribute('aria-pressed', false); };
  const by = {}; for (const c of rig.controls.values()) (by[c.section] ??= []).push(c);
  for (const [s, list] of Object.entries(by)) { const g = document.createElement('optgroup'); g.label = s; for (const c of list) g.append(new Option(`${s}: ${c.label}`, c.id)); $('pick').append(g); }
  const saved = window.claude?.hot?.data; if (saved?.rig) rig.restore(saved.rig);
  window.claude?.hot?.snapshot?.(() => ({ rig: rig.state() }));
  // Lifting: jogs, knobs, caps and buttons rise by kind; body and panel separate too.
  const H = { jog: .05, knob: .075, encoder: .075, fader: .06, switch: .05, button: .032, led: .02 };
  for (const o of deck.children[0]?.name === 'ddj_flx4' ? deck.children[0].children : deck.children) { const h = o.userData.kind ? H[o.userData.kind] ?? 0 : /^(panel)$/.test(o.name) ? .012 : 0; if (h) parts.push([o, h]); }
  choose(chosen); $('load').hidden = true; room.redraw(); window.deck = { rig, player, frame, camera, orbit, renderer, scene, MOVES };
}).catch((e) => { console.error(e); fail('The 3D model did not load. Reload the page to try again.'); });

room.onstep = (dt) => {
  if (player?.move) { player.tick(dt); room.redraw(); }
  if (lift !== liftTo) { lift = calm ? liftTo : THREE.MathUtils.clamp(lift + Math.sign(liftTo - lift) * dt * 1.6, 0, 1); room.redraw(); }
};
const raise = (sign) => { const e = lift * lift * (3 - 2 * lift) * sign; for (const [o, h] of parts) o.position.y += h * e; };
room.before = () => raise(1); room.after = () => raise(-1);
