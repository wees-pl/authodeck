import { createDeck } from './deck.js';
import { Score } from './score.js';
import { controlName, deckOf, handling } from './actions.js';
import { Booth, crossfade, sixteenth, effectAt, hands, prepare } from './sound.js';
import { KEYS, MAX_STRETCH, costs, keySteps, tempoFit } from './fit.js';

const $ = id => document.getElementById(id);
const el = (tag, props = {}, ...kids) => { const n = Object.assign(document.createElement(tag), props); n.append(...kids); return n; };
const json = path => fetch(path).then(r => r.ok ? r.json() : Promise.reject(new Error(`${path}: ${r.status}`)));
const calm = matchMedia('(prefers-reduced-motion: reduce)').matches;
const clock = s => `${Math.floor(s / 60)}:${String(Math.floor(s % 60)).padStart(2, '0')}`;

const WAYS = [
  ['long-bass-swap', 'Long bass swap', 'Both songs share 64 beats. The bass changes hands in the middle.'],
  ['bass-swap', 'Bass swap', 'The same in 32 beats. The first trick most DJs learn.'],
  ['quick-swap', 'Quick swap', 'Only 16 beats together, for keys that do not quite fit.'],
  ['echo-out', 'Echo out', 'The old song leaves in its own echo. The new one starts at any tempo.'],
  ['loop-build', 'Loop build', 'A loop gets shorter and thinner until the new song lands.'],
  ['clean-cut', 'Clean cut', 'One stops at the end of a phrase, the other starts on the next beat.'],
  ['vocal-loop-drop', 'Vocal loop drop', 'A voice repeats faster and faster, straight into the drop.'],
  ['drop-swap', 'Drop swap', 'The old song promises a drop. The new one delivers another.'],
  ['reverb-wash', 'Reverb wash', 'The bass vanishes under a rising reverb and slams back in.'],
  ['voice-over-beat', 'Voice over new beat', 'The old music stops, but its voice sings on over the new beat.'],
  ['new-voice-first', 'New voice first', 'The new voice sings over the old beat. Then its own music drops.'],
  ['bass-break-ride', 'Bass break', 'The bass leaves, the tempo slides, one beat of silence. Then the drop.'],
  ['scratch-in', 'Scratch in', 'A clear word or hit of the new song is scratched over the old beat.'],
  ['cue-drums', 'Pad drums', 'The first hit of the drop is drummed on the pads, faster and faster.'],
  ['fader-chops', 'Crossfader chops', 'Both songs run in step, and the crossfader cuts between them.'],
];
const PLAIN = ['plain-crossfade', 'Plain crossfade'];
const nameOf = Object.fromEntries([...WAYS, PLAIN]);

/* ---- The scores, made by tests/AuthoDeck.Checks from the C# planner. */

const tracks = json('tracks.json'), scores = new Map();
function load(trick) {
  if (!scores.has(trick)) scores.set(trick, Promise.all([json(`scores/${trick}.json`), tracks]).then(([raw, list]) => {
    const score = new Score(raw); score.loops = { 1: [], 2: [] };
    for (const m of score.moves) if (/\.loop_/.test(m.control)) score.loops[+m.control[4]].push(m);
    score.songs = score.tracks.map(t => list.find(x => x.id === t.audiusId)); return score;
  }));
  return scores.get(trick);
}
// In SAMPLER mode the pads switch the parts of a song: 1 is the voice, and 2, 3 and 4 together are the music. A lit pad plays.
const plays = (score, beat) => (n, part) => !score.lampAt(`deck${n}.mode_sampler`, beat) || score.lampAt(`deck${n}.pad${part === 'voice' ? 1 : 2}`, beat) !== false;
// Pale is the fader, solid is the bass that comes through.
function draw(score, svg, one, two) {
  const W = 1000, H = 100, N = 960; let s = '';
  for (const n of [1, 2]) {
    const base = n * 50 - 2, vol = [], bass = [], byHand = hands(score, n);
    for (let i = 0; i <= N; i++) {
      const b = i / N * score.beats, on = score.running(n, Math.min(b, score.beats - .001)) || byHand.some(m => b >= m.beat && b < m.beat + m.length * .8), v = on ? score.valueAt(`ch${n}.fader`, b) * crossfade(n, score.valueAt('crossfader', b)) : 0, song = score.songs[n - 1], t = score.tracks[n - 1];
      const has = song.parts[Math.floor((t.startSeconds * t.bpm / 60 + b - t.fromBeat) / 16) % 32] !== 'b' && plays(score, b)(n, 'music'), thin = 1 - Math.max(0, score.valueAt(`ch${n}.cfx`, b) * 2 - 1);
      vol.push(`${i / N * W},${(base - v * 45).toFixed(1)}`); bass.push(`${i / N * W},${(base - v * (has ? 1 : 0) * thin * Math.min(1, score.valueAt(`ch${n}.eq_low`, b) * 2) * 24).toFixed(1)}`);
    }
    for (const [line, o] of [[vol, .36], [bass, 1]]) s += `<polygon points="0,${base} ${line.join(' ')} ${W},${base}" fill="${n === 1 ? one : two}" opacity="${o}"/>`;
  }
  svg.setAttribute('viewBox', `0 0 ${W} ${H}`); svg.setAttribute('preserveAspectRatio', 'none'); svg.innerHTML = s;
}

/* ---- Playing. With sound the audio clock leads, without it the page's own. */

let score = null, trick = '', beat = 0, playing = false, booth = null, loud = false, deck = null, anchor = null, step = 0, cut = 0, shown = '', picking = 0;
const held = new Map(); // controls the visitor has taken over
const value = id => held.get(id) ?? score.valueAt(id, beat);
const clockNow = () => loud ? booth.ctx.currentTime : performance.now() / 1000;
const beatAt = seconds => { let a = 0, b = score.beats; for (let i = 0; i < 26; i++) { const m = (a + b) / 2; if (score.secondsAt(m) < seconds) a = m; else b = m; } return (a + b) / 2; };

function run(from = beat) { beat = from; step = Math.ceil(from * 4 - .001); cut = from; anchor = { time: clockNow() + (loud ? .08 : 0), seconds: score.secondsAt(from), beat: from }; playing = true; pump(); label(); }
function halt() { playing = false; booth?.hush(); label(); }
function pump() {
  if (!playing || !loud) return;
  const now = booth.ctx.currentTime, at = beatAt(anchor.seconds + Math.max(0, now - anchor.time));
  const fx = held.has('fx.on') ? (held.get('fx.on') ? 'echo' : null) : effectAt(score, at);
  booth.mix(id => held.get(id) ?? score.valueAt(id, at), fx, score.bpmAt(at), now, plays(score, at));
  const time = b => anchor.time + score.secondsAt(b) - anchor.seconds;
  // The crossfader: every place it goes to in the next moment, a long way in small steps.
  const ahead = Math.min(score.beats, beatAt(anchor.seconds + now + .14 - anchor.time));
  if (held.has('crossfader')) { booth.cross(held.get('crossfader'), now, true); cut = -1; }
  else {
    if (cut < 0 || cut === anchor.beat) { booth.cross(score.valueAt('crossfader', at), now, true); cut = at; }
    for (const m of score.moves) if (m.control === 'crossfader') for (let k = 1, n = Math.ceil(m.length / .1); k <= n; k++) { const b = m.beat + m.length * (k - .5) / n; if (b >= cut && b < ahead) booth.cross(k === n ? m.to : m.from + (m.to - m.from) * k / n, time(b)); }
    cut = Math.max(cut, ahead);
  }
  while (step < score.beats * 4 && time(step / 4) < now + .14) sixteenth(booth, score, score.songs, step++, time);
}
setInterval(pump, 25);

async function choose(name, { sound = loud, from = 16, start = true } = {}) {
  const mine = ++picking, next = await load(name); if (mine !== picking) return;
  booth?.hush(); held.clear(); free(); score = next; trick = name; loud = sound; shown = '';
  for (const b of $('picker').children) { const on = b.dataset.t === name; b.setAttribute('aria-pressed', on); if (on) $('picker').scrollTo({ left: b.offsetLeft - 16, behavior: calm ? 'auto' : 'smooth' }); }
  draw(score, $('lanes').querySelector('svg'), 'var(--orange)', 'var(--blue)'); dots(); $('lanes').setAttribute('aria-valuemax', score.beats);
  for (const [i, id] of ['one', 'two'].entries()) { const s = score.songs[i]; $(id).textContent = `${s.name}, ${s.genre.toLowerCase()}, ${s.bpm} BPM`; }
  beat = from; if (loud) await ready(); if (mine !== picking) return;
  if (start) run(from); else { halt(); apply(); }
}
async function ready() {
  booth ??= new Booth(); if (booth.ctx.state !== 'running') await booth.ctx.resume();
  for (const s of score.songs) await prepare(s);
}
const quiet = e => { console.error(e); loud = false; halt(); $('say').textContent = 'Sound is blocked here. The deck still moves without it.'; };
async function toggle() {
  if (!score) return;
  try {
    if (playing && loud) return halt();
    const over = beat >= score.beats - .1, first = !loud; loud = true; booth ??= new Booth(); // made inside the click, or browsers keep it silent
    $('play').textContent = 'Starting'; playing = false; await ready(); run(over || first ? 16 : beat);
  } catch (e) { quiet(e); }
}
function label() { $('play').textContent = playing && loud ? 'Pause' : score && beat >= score.beats - .1 ? 'Play again' : loud ? 'Play' : 'Play with sound'; }
$('play').onclick = toggle;
$('start').onclick = () => { $('booth').scrollIntoView({ block: 'start' }); if (!(playing && loud)) toggle(); };
document.addEventListener('visibilitychange', () => { if (document.hidden && playing) { if (loud) halt(); else playing = false; } else if (!document.hidden && !loud && score && !calm) run(beat); });

const seek = b => { if (!score) return; const was = playing; booth?.hush(); beat = Math.max(0, Math.min(score.beats - .5, b)); if (was) run(beat); else { apply(); label(); } };

// A dotted line for each action, as in the app: point at one to read it, press it to go exactly there.
function dots() { tip(null); $('lanes').querySelector('svg').insertAdjacentHTML('beforeend', score.cues.map(c => { const x = c.beat / score.beats * 1000; return `<line x1="${x}" x2="${x}" y1="0" y2="100"/>`; }).join('')); }
function actionAt(e, reach) {
  if (!score) return null; const r = $('lanes').getBoundingClientRect(), far = c => Math.abs(c.beat / score.beats * r.width - (e.clientX - r.left));
  const best = score.cues.reduce((a, c) => !a || far(c) < far(a) ? c : a, null); return best && far(best) <= reach ? best : null;
}
let tipped = null, tipTimer = 0;
function tip(c) {
  clearTimeout(tipTimer); if (c === tipped) return; tipped = c; $('tip').hidden = $('mark').hidden = !c; if (!c) return;
  $('tip').replaceChildren(el('b', { textContent: clock(score.secondsAt(c.beat)) }), ...c.moves.map(m => {
    const how = m.control.endsWith('.jog') && m.beats != null ? `${controlName(m.control)}: ${m.beats > 0 ? 'push' : 'pull back'}` : handling(m, deck?.rig.controls.get(m.control)), n = deckOf(m.control), row = el('span', { className: n ? `c${n}` : '' }, m.say || how); if (m.say) row.append(el('small', { textContent: how })); return row;
  }));
  const all = $('lanes').clientWidth, x = c.beat / score.beats * all, w = $('tip').offsetWidth; $('mark').style.left = `${x}px`; $('tip').style.left = `${Math.max(0, Math.min(all - w, x - w / 2))}px`;
}
$('lanes').onpointermove = e => { if (e.pointerType !== 'touch') tip(actionAt(e, 8)); };
$('lanes').onpointerleave = e => { if (e.pointerType !== 'touch') tip(null); };
$('lanes').onpointerdown = e => {
  if (e.button || !score) return; const touch = e.pointerType === 'touch', c = actionAt(e, touch ? 16 : 8), r = $('lanes').getBoundingClientRect();
  seek(c ? c.beat : (e.clientX - r.left) / r.width * score.beats); tip(c); if (touch && c) tipTimer = setTimeout(() => tip(null), 4000);
};
$('lanes').onkeydown = e => { const d = { ArrowRight: 4, ArrowLeft: -4, PageUp: 16, PageDown: -16 }[e.key]; if (d) { e.preventDefault(); seek(beat + d); } };

$('picker').append(...[...WAYS, PLAIN].map(([id, name]) => el('button', { type: 'button', textContent: name, onclick: () => choose(id).catch(quiet) })));
[...WAYS, PLAIN].forEach(([id], i) => { $('picker').children[i].dataset.t = id; $('picker').children[i].setAttribute('aria-pressed', false); });
// On a phone the transitions are one row to swipe. A button at its edge says how many are still out of sight.
function rest() {
  const p = $('picker'), edge = p.scrollLeft + p.clientWidth, hidden = [...p.children].filter(b => b.offsetLeft + b.offsetWidth * .6 > edge).length;
  $('more').hidden = !hidden || p.scrollWidth <= p.clientWidth + 1; $('more').textContent = `${hidden} more`; p.classList.toggle('cut', !$('more').hidden);
}
$('more').onclick = () => $('picker').scrollBy({ left: $('picker').clientWidth * .7, behavior: calm ? 'auto' : 'smooth' });
$('picker').addEventListener('scroll', rest, { passive: true }); new ResizeObserver(rest).observe($('picker')); document.fonts?.ready.then(rest);

/* ---- What the deck shows. */

const lamps = new Map(), lamp = (id, on) => { if (lamps.get(id) !== on) { lamps.set(id, on); deck.rig.setLight(id, on); } };
let peak = [0, 0], jog = [0, 0];
function apply() {
  if (!score) return;
  const now = score.cueAt(beat), next = score.nextCue(beat), wait = next ? Math.max(1, Math.ceil(score.secondsAt(next.beat) - score.secondsAt(beat))) : 0;
  const text = [beat >= score.beats - .1 ? `That was the ${nameOf[trick].toLowerCase()}.` : now ? now.says.join(' ').replaceAll('... ...', '... ') : `${score.songs[0].name} plays alone.`, next ? `In ${wait} s: ${next.says[0]}` : ''];
  if (text.join('\n') !== shown) { shown = text.join('\n'); [$('say').textContent, $('next').textContent] = text; }
  $('head').style.left = `${beat / score.beats * 100}%`; $('lanes').setAttribute('aria-valuenow', Math.round(beat));
  const time = `${clock(score.secondsAt(beat))} of ${clock(score.secondsAt(score.beats))}, ${score.bpmAt(beat).toFixed(1)} BPM`; if ($('clock').textContent !== time) $('clock').textContent = time;
  if (!deck) return;
  const { rig } = deck;
  for (const id of score.controls) {
    const c = rig.controls.get(id); if (!c || deck.held === id || id.endsWith('.jog') && score.running(+id[4], beat)) continue;
    if (c.kind === 'button') { rig.setControl(id, score.pressed(id, beat) ? 1 : 0); if (c.hasLight) lamp(id, held.has(id) ? !!held.get(id) : score.lampAt(id, beat) ?? (c.toggle ? score.presses(id, beat) % 2 === 1 && (id !== 'fx.on' || score.blink(beat)) : score.pressed(id, beat))); } else rig.setControl(id, value(id));
  }
  for (const n of [1, 2]) lamp(`deck${n}.play`, score.running(n, beat) && playing);
  const touched = score.touched(beat).filter(id => rig.controls.has(id) && !held.has(id)); if (deck.hover) touched.push(deck.hover); rig.setHighlight(touched);
}
function frame(dt) {
  if (score && playing) {
    const seconds = anchor.seconds + Math.max(0, clockNow() - anchor.time - (loud ? booth.ctx.outputLatency || 0 : 0)), end = seconds >= score.secondsAt(score.beats);
    beat = end ? score.beats : beatAt(seconds);
    if (end) { if (loud) halt(); else run(16); }
    if (deck) for (const n of [1, 2]) {
      const on = score.running(n, beat); if (on) deck.rig.setControl(`deck${n}.jog`, jog[n - 1] += dt * .55);
      // Without sound the lamps follow the beat, with it the level.
      const level = !on ? 0 : loud ? Math.min(1, booth.level(n) * .95) : .9 - .5 * (beat % 1); peak[n - 1] = Math.max(level, peak[n - 1] - dt * 2.2);
      for (let i = 1; i <= 5; i++) lamp(`ch${n}.meter${i}`, peak[n - 1] > i * .17);
    }
  } else if (deck) for (const n of [1, 2]) for (let i = 1; i <= 5; i++) lamp(`ch${n}.meter${i}`, false);
  apply();
}
function free() {
  const ids = [...held.keys()], box = $('free'); box.hidden = !ids.length;
  if (ids.length) box.querySelector('span').textContent = `You hold ${ids.length > 2 ? `${ids.length} controls` : ids.map(id => controlName(id, deck.rig.get(id).label).replace(/^[A-Z](?=[a-z])/, c => c.toLowerCase())).join(' and ')}`;
}
$('release').onclick = () => { held.clear(); free(); };
const PADS = [['kick'], ['clap'], ['hat'], ['open'], ['snare'], ['voice', 69, .4, 'o', 'a'], ['voice', 72, .3, 'a', 'e'], ['voice', 76, .6, 'e', 'a']];
function press(id) {
  const pad = /^deck([12])\.pad(\d)$/.exec(id);
  if (pad && loud && booth.ctx.state === 'running') booth.hit(+pad[1], [.8, ...PADS[pad[2] - 1]], booth.ctx.currentTime);
  if (/^deck[12]\.play$/.test(id)) toggle();
  if (id === 'fx.on' && score) { held.set(id, held.has(id) ? 1 - held.get(id) : effectAt(score, beat) ? 0 : 1); free(); }
}

(async () => {
  try {
    const d = await createDeck({ stage: $('stage'), canvas: $('gl'), progress: k => { $('load').textContent = `Loading the deck, ${Math.round(k * 100)}%`; },
      ongrab: (id, v) => { if (!held.has(id) || held.get(id) !== v) { held.set(id, v); free(); } }, onpress: press, onstep: frame });
    deck = d; $('load').hidden = $('poster').hidden = true; $('views').hidden = false; apply(); if (!window.stepped) d.start(); window.authodeck = { deck, get beat() { return beat; }, seek, choose, held, get booth() { return booth; } };
    $('views').onclick = e => { const b = e.target.closest('button'); if (!b) return; for (const x of $('views').children) x.setAttribute('aria-pressed', x === b); d.look(b.dataset.v); };
  } catch (e) {
    console.error(e); $('load').textContent = 'This browser cannot show the 3D deck, but the mix still plays.'; let last = performance.now();
    (function loop(now) { frame((now - last) / 1000); last = now; requestAnimationFrame(loop); })(last);
  }
})();
choose('bass-swap', { start: !calm }).catch(e => { console.error(e); $('say').textContent = 'The mix did not load. Reload the page to try again.'; });

tracks.then(async list => { for (const t of list) await prepare(t); }).catch(() => {}); // so that pressing play is quick

/* ---- The transitions. */

$('ways').append(...WAYS.map(([id, name, about]) => {
  const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg'); svg.setAttribute('aria-hidden', true); load(id).then(s => draw(s, svg, 'var(--rust)', 'var(--deep)')).catch(() => {});
  return el('button', { type: 'button', onclick: async () => { $('booth').scrollIntoView({ block: 'start' }); try { booth ??= new Booth(); await choose(id, { sound: true }); } catch (e) { quiet(e); } } }, svg, el('b', { textContent: name }), el('span', { textContent: about }), el('em', { textContent: 'Play it on the deck' }));
}));

/* ---- Pairing. */

for (const [id, key] of [['keyA', 'A minor'], ['keyB', 'E minor']]) { $(id).append(...KEYS.map(k => new Option(k.replace(' flat', '-flat'), k))); $(id).value = key; }
function judge() {
  const pair = { a: +$('bpmA').value, b: +$('bpmB').value, keyA: $('keyA').value, keyB: $('keyB').value, voiceA: $('voiceA').checked, voiceB: $('voiceB').checked };
  const list = costs(pair), best = list.filter(x => x.cost !== null).reduce((a, b) => b.cost < a.cost ? b : a), { ratio, stretch } = tempoFit(pair.a, pair.b), keys = keySteps(pair.keyA, pair.keyB), far = Math.abs(stretch) > MAX_STRETCH;
  $('outA').textContent = `${pair.a} BPM`; $('outB').textContent = `${pair.b} BPM`; $('won').textContent = nameOf[best.trick];
  const pc = `${(Math.abs(stretch) * 100).toFixed(1)}%`, say = [];
  if (far) say.push(`The tempos are too far apart to match. The new song would have to play ${pc} ${stretch > 0 ? 'faster' : 'slower'}.`);
  else say.push(`${ratio === 1 ? '' : 'One tempo is about double the other. '}${Math.abs(stretch) < .0005 ? 'The beats line up as they are.' : `The new song starts ${pc} ${stretch > 0 ? 'faster' : 'slower'}, and the beats line up.`}`);
  if (!best.overlap) { if (!far) say.push('But every overlap would sound worse than none.'); say.push(best.trick === 'echo-out' ? 'So the old one leaves in an echo.' : 'An echo would smear the voice, so a loop does the job.'); }
  else { say.push(keys <= 1 ? 'The keys fit.' : keys === 2 ? 'The keys are close, but a shorter overlap is safer.' : 'The keys clash, so the overlap is short.'); if (pair.voiceA && pair.voiceB) say.push('Two voices would sing at once, which costs extra.'); }
  $('why').textContent = say.join(' ');
  const top = Math.max(16, ...list.map(x => x.cost ?? 0));
  $('bars').replaceChildren(...list.map(x => { const row = el('div', { className: x === best ? 'best' : x.cost === null ? 'off' : '' }, el('span', { textContent: nameOf[x.trick] }), el('span', {}, el('i', { style: '' })), el('u', { textContent: x.cost === null ? 'not possible' : x.cost.toFixed(1) })); const bar = row.querySelector('i'); bar.style.display = 'block'; bar.style.setProperty('--w', (x.cost ?? 0) / top * 100); return row; }));
}
for (const id of ['bpmA', 'bpmB', 'keyA', 'keyB', 'voiceA', 'voiceB']) $(id).addEventListener('input', judge);
judge();

/* ---- The deck in parts: 24 pictures in one strip. */

const strip = new Image(), pen = $('apart').getContext('2d'), lift = () => { const i = +$('lift').value; pen.clearRect(0, 0, 960, 800); pen.drawImage(strip, i % 4 * 960, Math.floor(i / 4) * 800, 960, 800, 0, 0, 960, 800); };
strip.onload = lift; strip.src = 'img/apart.webp'; $('lift').addEventListener('input', lift);

/* ---- A real set: sample from SetBuilder.cs. */

const SET = { beats: 640, tracks: [[1, 0, 160, 130], [2, 128, 320, 130], [1, 256, 432, 127], [2, 416, 544, 130], [1, 544, 640, 93]], cuts: [[144, 'Bass swap'], [288, 'Long bass swap'], [424, 'Quick swap'], [544, 'Loop build']] };
const pc = b => `${b / SET.beats * 100}%`;
$('set').append(...SET.tracks.map(([d, a, b, bpm]) => { const e = el('div', { className: `d${d}`, textContent: bpm }); e.style.left = pc(a); e.style.width = `calc(${pc(b - a)} - 3px)`; return e; }), ...SET.cuts.map(([b, name]) => { const e = el('span', { textContent: name }); e.style.left = pc(b); return e; }));

$('copy').onclick = async () => { try { await navigator.clipboard.writeText($('cmd').textContent); $('copy').textContent = 'Copied'; } catch { getSelection().selectAllChildren($('cmd')); $('copy').textContent = 'Selected'; } setTimeout(() => { $('copy').textContent = 'Copy'; }, 1800); };
