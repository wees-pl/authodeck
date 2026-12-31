// The deck follows a mix that AuthoDeck plays. The C# program owns the sound and the position, this page only shows it.
//   GET /score          the moves, MixScore.ToJson()
//   GET /lamps          how many level lamps are lit: channel 1, channel 2, channel 1..., 50 times a second. Older players lack it
//   GET /events         {id, beat, playing} about 20 times a second. A guide also sends {speed, practise}
//   GET /hands          only while practising: what the person moves, {control: value}. POST /app/touch sends what the mouse moves
//   POST /play, /pause, /seek?beat=N
import * as THREE from 'three';
import { createRoom } from './scene.js';
import { DeckRig } from './deck-rig.js';
import { Score } from './score.js';
import { controlName, deckOf, handling, place } from './actions.js';

const $ = (id) => document.getElementById(id), fail = (m) => { $('load').hidden = false; $('bar').hidden = true; $('loadt').textContent = m; };
const room = createRoom({ stage: $('stage'), canvas: $('gl'), tabs: $('views'), first: 'mixer', fail, progress: (k) => { $('bar').value = k; } });
let rig, score = null, id = null, beat = 0, playing = false, heard = 0, lost = false, shown = '';
let speed = 1, practising = false, hands = {};
const post = (path) => fetch(path, { method: 'POST' }).catch(() => {});
const mmss = (s) => `${Math.floor(s / 60)}:${String(Math.floor(s % 60)).padStart(2, '0')}`;

// ---- link to the player
async function fetchScore(next) {
  id = next; const r = await fetch('/score', { cache: 'no-store' }); if (!r.ok) { id = null; return; }
  score = new Score(await r.json()); lamps = null; shown = ''; views(); $('logb').hidden = !!score.lesson; document.body.classList.toggle('lesson', !!score.lesson); if (score.lesson && !$('log').hidden) $('logb').click(); titles(); lanes(); log(); apply(); $('go').hidden = false;
  const l = await fetch('/lamps', { cache: 'no-store' }).catch(() => null); if (l?.ok && id === next) lamps = new Uint8Array(await l.arrayBuffer());
}
function listen() {
  const es = new EventSource('/events');
  es.onmessage = (e) => {
    const m = JSON.parse(e.data); heard = performance.now(); if (lost) { lost = false; shown = ''; }
    if (m.id !== id) fetchScore(m.id).catch(() => { id = null; });
    const was = beat, gap = m.beat - beat; if (!m.playing || !playing || Math.abs(gap) > .5) beat = m.beat; else beat += gap * .12;
    speed = m.speed ?? 1; if (!!m.practise !== practising && performance.now() - claimed > 800) practise(!!m.practise);
    playing = m.playing; if (!playing && beat !== was) apply(); room.redraw(); button();
  };
}
const button = () => { const t = playing ? 'Pause' : score && beat >= score.beats - .1 ? 'Play again' : 'Play'; if ($('go').textContent !== t) $('go').textContent = t; };
$('go').onclick = () => post(playing ? '/pause' : '/play');

// ---- what the page shows
const nice = (t) => t.name || 'Unknown track', trick = (t) => { const s = (t.trick || 'mix').replace(/-/g, ' '); return s[0].toUpperCase() + s.slice(1); };
const isSet = () => !score.lesson && (score.tracks.length > 2 || score.beats > 200);
let onDeck = {}, width = 1;               // width: timeline pixels per beat
function titles() {
  onDeck = {}; $('time').setAttribute('aria-valuemax', Math.round(score.beats)); const over = $('over'); over.replaceChildren(); over.hidden = !isSet(); if (!isSet()) return;
  const pc = (b) => `${b / score.beats * 100}%`, el = (tag, cls, left) => { const e = document.createElement(tag); if (cls) e.className = cls; e.style.left = left; over.append(e); return e; };
  for (const t of score.tracks) { const e = el('div', `t d${t.deck}`, pc(t.fromBeat)); e.style.width = pc(t.toBeat - t.fromBeat); e.textContent = nice(t); }
  score.view = el('i', '', '0'); score.dot = el('b', '', '0');
  score.jumps = score.transitions.map((t, i) => { const e = el('button', '', pc((t.enter + t.gone) / 2)), n = document.createElement('span'); n.textContent = i + 1; e.append(n); e.title = `${trick(t)}: ${nice(score.tracks[t.from])} into ${nice(score.tracks[t.to])}`; e.setAttribute('aria-label', `Go to transition ${i + 1}. ${e.title}`); e.onclick = () => seekTo(t.enter - 16); return e; });
}
// Names, PLAY and CUE lamps and the reason for this moment. Text is only written when it changes.
function decks() {
  for (const n of [1, 2]) {
    const t = score.trackOn(n, beat), on = score.running(n, beat), key = t && `${score.tracks.indexOf(t)}${beat < t.fromBeat ? 'next' : on}`;
    // PLAY is lit until the song ends or a press stops it. CUE is lit while a song waits at its cue point and dark while the deck plays, as in Mixxx.
    const goes = on && !score.moves.some((m) => m.control === `deck${n}.play` && m.beat >= t.fromBeat && m.beat <= beat);
    for (const [id, lit] of [[`deck${n}.play`, goes], [`deck${n}.cue`, !!t && beat < t.fromBeat]]) if (rig.get(id).lit !== lit) rig.setLight(id, lit);
    if (!t || onDeck[n] === key) continue; onDeck[n] = key; const [a, b] = $('d' + n).children, dot = document.createElement('span'); dot.className = 'd';
    a.textContent = nice(t); b.replaceChildren(dot, `${!on && beat < t.fromBeat ? 'Next on deck' : 'Deck'} ${n}${t.bpm ? `, ${t.bpm.toFixed(1)} BPM` : ''}`); $('d' + n).className = `${n === 2 ? 'r' : ''} ${on ? '' : 'off'}`;
  }
  const t = score.transitionAt(beat), i = score.transitions.indexOf(t); if (onDeck.why === i) return; onDeck.why = i;
  $('why').textContent = isSet() ? `Transition ${i + 1} of ${score.transitions.length}, ${trick(t).toLowerCase()}. ${t.reason || ''}` : t.reason || ''; score.jumps?.forEach((e, k) => e.setAttribute('aria-current', k === i));
}
// Two lanes: how loud each deck is over the mix, with the solid part showing its bass. A set scrolls past, about a minute at a time.
function lanes() {
  if (!score) return; const box = $('time').clientWidth, H = $('time').clientHeight, span = isSet() ? 160 : score.beats, W = box * score.beats / span, h = H / 2 - 3, N = Math.round(Math.max(400, score.beats * 2)), x = (b) => (b * width).toFixed(1); width = box / span; let s = '';
  for (const n of [1, 2]) {
    const y0 = n * H / 2 - 1, col = `var(--${n === 1 ? 'a' : 'b'})`, vol = [], bass = [];
    for (let i = 0; i <= N; i++) { const b = i / N * score.beats, v = score.running(n, Math.min(b, score.beats - .001)) ? score.valueAt(`ch${n}.fader`, b) : 0, low = Math.min(1, score.valueAt(`ch${n}.eq_low`, b) * 2); vol.push(`${x(b)},${(y0 - v * h).toFixed(1)}`); bass.push(`${x(b)},${(y0 - v * low * h * .5).toFixed(1)}`); }
    s += `<rect x="0" y="${y0 - h}" width="${W}" height="${h}" fill="var(--bg)" opacity=".6"/><polygon points="0,${y0} ${vol.join(' ')} ${W},${y0}" fill="${col}" opacity=".38"/><polygon points="0,${y0} ${bass.join(' ')} ${W},${y0}" fill="${col}"/>`;
  }
  for (const c of score.cues) s += `<line x1="${x(c.beat)}" x2="${x(c.beat)}" y1="0" y2="${H}" stroke="var(--ink)" stroke-width="1" opacity=".5" stroke-dasharray="2 3"/>`;
  const svg = $('lanes'); svg.setAttribute('viewBox', `0 0 ${W} ${H}`); svg.style.width = `${W}px`; svg.innerHTML = s; if (rig) apply();
}
// Left edge of the visible stretch, in beats. The playhead sits a third of the way in, except near both ends.
const edge = () => { const span = $('time').clientWidth / width; return Math.max(0, Math.min(score.beats - span, beat - span / 3)); };
new ResizeObserver(lanes).observe($('time'));

// ---- all actions: the log (hidden until asked for) and the tip on each dotted line
const make = (tag, text = '', cls = '') => { const e = document.createElement(tag); e.textContent = text; e.className = cls; return e; };
const when = (c) => mmss(score.secondsAt(c.beat));
// One line per move: a dot in the deck's colour, what it does to the mix, then the control and how far it goes.
function acts(cue) {
  return cue.moves.map((m) => { const e = make('span', '', 'act'), how = handling(m, rig?.controls.get(m.control)), n = deckOf(m.control); e.append(make('i', '', n ? `c${n}` : ''), m.say || how); if (m.say) e.append(make('small', how)); return e; });
}
let rows = [], row = -1;
function log() {
  if (!score || !rig) return; $('logb').hidden = !!score.lesson; $('list').replaceChildren(); row = -1; let part;
  rows = score.cues.map((c) => {
    const k = score.transitionOf(c.beat), t = score.transitions[k];
    if (isSet() && k !== part) $('list').append(make('h3', t ? `${k + 1}. ${trick(t)}: ${nice(score.tracks[t.from])} into ${nice(score.tracks[t.to])}` : 'End of the set')); part = k;
    const b = make('button'), all = make('span'); all.append(...acts(c)); b.append(make('time', when(c)), all); b.onclick = () => seekTo(c.beat); $('list').append(b); return b;
  });
}
// Marks the action at the playhead and keeps it in sight, unless the list is being read.
function follow(force) {
  if ($('log').hidden) return; const k = score.cues.findLastIndex((c) => c.beat <= beat + .001); if (k === row && !force) return;
  rows[row]?.removeAttribute('aria-current'); row = k; const r = rows[k]; r?.setAttribute('aria-current', true); const l = $('list');
  if (force || !l.matches(':hover, :focus-within')) l.scrollTop = r ? r.offsetTop - l.clientHeight / 3 : 0;
}
$('logb').onclick = () => { const open = $('log').hidden; $('log').hidden = !open; $('logb').textContent = open ? 'Hide actions' : 'Show all actions'; $('logb').setAttribute('aria-expanded', open); if (open) follow(true); };
let mouse = null, tipped = null, held = null, tipTimer;                    // mouse: pointer x over the timeline
const cueNear = (px, reach) => { const at = edge() + px / width; let best = null; for (const c of score.cues) if (Math.abs(c.beat - at) * width <= reach && (!best || Math.abs(c.beat - at) < Math.abs(best.beat - at))) best = c; return best; };
function tip(c = held ?? (mouse === null || !score ? null : cueNear(mouse, 8))) {
  if (c !== tipped) { tipped = c; $('tip').hidden = $('mark').hidden = !c; if (c) $('tip').replaceChildren(make('b', when(c)), ...acts(c)); }
  if (!c) return; const px = (c.beat - edge()) * width, w = $('tip').offsetWidth, all = $('time').clientWidth; $('mark').style.left = `${px}px`; $('tip').style.left = `${Math.max(0, Math.min(all - w, px - w / 2))}px`;
}
$('time').onpointermove = (e) => { if (e.pointerType === 'touch') return; mouse = e.clientX - $('time').getBoundingClientRect().left; tip(); };
$('time').onpointerleave = (e) => { if (e.pointerType !== 'touch') { mouse = null; tip(); } };
const seekTo = (b) => { if (score) { b = Math.max(0, Math.min(score.beats - 1, b)); beat = b; apply(); post(`/seek?beat=${b.toFixed(2)}`); } };
$('time').onpointerdown = (e) => { if (e.button) return; if (!score) return; const px = e.clientX - $('time').getBoundingClientRect().left, touch = e.pointerType === 'touch', c = cueNear(px, touch ? 16 : 8);
  seekTo(c ? c.beat : edge() + px / width);       // on a dotted line: exactly to that action
  if (touch) { clearTimeout(tipTimer); mouse = null; tip(c); if (c) { held = c; tipTimer = setTimeout(() => { held = null; tip(); }, 4000); } else held = null; }
};
$('over').onclick = (e) => { if (e.target.closest('button') || !score) return; const r = $('over').getBoundingClientRect(); seekTo((e.clientX - r.left) / r.width * score.beats); };
$('time').onkeydown = (e) => { const d = { ArrowRight: 4, ArrowLeft: -4, PageUp: 32, PageDown: -32 }[e.key]; if (d) { e.preventDefault(); seekTo(beat + d); } };
addEventListener('keydown', (e) => { if (e.key === ' ' && e.target.tagName !== 'BUTTON') { e.preventDefault(); $('go').click(); } });

// The five level lamps of each channel show the sound at the playhead. When the sound stops they drop to dark, one by one.
let lamps = null, drop = 0; const lit = [0, 0];
function meters(dt) {
  const at = lamps && playing ? Math.floor(score.secondsAt(beat) * 50) * 2 : -1; drop = at < 0 ? drop + dt : 0; const fall = drop > .06; if (fall) drop = 0;
  for (const c of [0, 1]) {
    const n = at < 0 ? Math.max(0, lit[c] - (fall ? 1 : 0)) : lamps[Math.min(at, lamps.length - 2) + c]; if (n === lit[c]) continue;
    for (let i = Math.min(n, lit[c]); i < Math.max(n, lit[c]); i++) rig.setLight(`ch${c + 1}.meter${i + 1}`, i < n);
    lit[c] = n; room.redraw();
  }
}

// What the deck does itself while a person practises, such as the fast crossfader of a scratch.
const helps = (c) => !!score.lesson?.helps?.includes(c);
// Sets every control from the score at the current beat. No history is kept, so jumping anywhere is safe.
function apply() {
  if (!rig || !score) return;
  for (const c of score.controls) {
    if (!rig.controls.has(c)) continue; const k = rig.get(c), held = practising && c in hands && !helps(c); if (held && k.kind !== 'button') continue;
    // The lamps follow the mix also for a button that a person has pressed, because that is what sounds.
    if (k.kind === 'button') { if (!held) rig.setControl(c, !practising && score.pressed(c, beat) ? 1 : 0); if (k.hasLight) { const on = !!score.start[c], n = score.presses(c, beat); const lit = score.lampAt(c, beat) ?? (k.toggle ? on !== (n % 2 === 1) : on || score.pressed(c, beat)); rig.setLight(c, lit && (c !== 'fx.on' || score.blink(beat))); } }
    else rig.setControl(c, score.valueAt(c, practising && !helps(c) ? 0 : beat));   // while a person practises, nothing moves by itself
  }
  if (practising) for (const [c, v] of Object.entries(hands)) if (rig.controls.has(c) && !helps(c)) rig.setControl(c, v);
  decks();
  const now = score.cueAt(beat), next = score.nextCue(beat), touched = score.touched(beat), left4 = next ? next.beat - beat : 99;
  rig.setHighlight((score.lesson && next && (left4 < .1 || !touched.length && left4 <= 4) ? next.ids : touched).filter((c) => rig.controls.has(c)));
  if (score.lesson || marked.size) { rebase(); aims(); }
  const wait = next ? Math.ceil(score.secondsAt(next.beat) - score.secondsAt(beat)) : 0;
  const solo = score.tracks.filter((k) => beat >= k.fromBeat && beat < k.toBeat), alone = solo.length === 1 && (!now || (isSet() && beat > now.end + 16));
  const text = [beat >= score.beats - .1 ? 'The mix has ended.' : alone ? (isSet() || score.lesson ? `${nice(solo[0])} plays alone.` : 'Track 1 plays alone.') : now ? now.says.join(' ').replace(/\.{3} \.{3}/g, '... ') : '', next ? score.lesson ? `${left4 < .1 ? 'Now' : left4 <= 1 ? 'On the next beat' : `In ${Math.ceil(left4)} beats`}: ${next.says[0]}` : `In ${wait < 60 ? `${wait} s` : mmss(wait)}: ${next.says[0]}` : ''];
  if (text.join('\n') !== shown) { shown = text.join('\n');[$('say').textContent, $('next').textContent] = text; }
  const left = edge(); $('lanes').style.transform = `translateX(${-left * width}px)`; $('head').style.left = `${(beat - left) * width}px`;
  if (score.dot) { score.dot.style.left = `${beat / score.beats * 100}%`; score.view.style.left = `${left / score.beats * 100}%`; score.view.style.width = `${$('time').clientWidth / width / score.beats * 100}%`; } $('time').setAttribute('aria-valuenow', Math.round(beat));
  follow(); tip();
  $('clock').textContent = `${mmss(score.secondsAt(beat))} of ${mmss(score.secondsAt(score.beats))}, beat ${Math.floor(beat)}, ${score.bpmAt(beat).toFixed(1)} BPM`;
}
room.onstep = (dt) => {
  if (!rig) return; const quiet = heard && performance.now() - heard > 2500;
  if (quiet && !lost) { lost = true; playing = false; $('go').hidden = true; shown = ''; $('say').textContent = 'The player has stopped.'; $('next').textContent = 'Start a mix with --deck in the terminal, and this page picks it up again.'; }
  if (!score) return; if (pressed.size) keysMove(); if (playing) beat = Math.min(score.beats, beat + dt * speed * score.bpmAt(beat) / 60); meters(dt); if (!playing) return; apply(); room.redraw();
};

// ---- lessons
// A lesson has its own view, and the camera never moves by itself. Afterwards the set gets the view back that it had.
let before = null, locked = true; try { locked = localStorage.getItem('lockview') !== 'no'; } catch { }
function views() {
  if (score.lesson && !before) { before = room.look(); room.frame('front'); } else if (!score.lesson && before) { room.lookAgain(before); before = null; }
  lock();
}
// Locked, a drag that misses a knob does not turn the deck. The named views still work.
function lock() { const on = locked && !!score?.lesson; room.orbit.enabled = !on; $('lock').hidden = !score?.lesson; $('lock').setAttribute('aria-pressed', locked); $('lock').textContent = locked ? 'View locked' : 'Lock view'; if (on) cv.style.cursor = ''; }
$('lock').onclick = () => { locked = !locked; try { localStorage.setItem('lockview', locked ? 'yes' : 'no'); } catch { } lock(); };

// The controls of the next moves get a card each, with keys by their place on the deck: left hand for deck 1,
// the middle of the keyboard for what both share, right hand for deck 2. On a knob or fader the ring is where it should be now
// and the dot is where the person has it. On a button a bar grows until it is time to press.
const KEYS = [['W', 'S', 1], ['E', 'D', 1], ['T', 'G', 0], ['Y', 'H', 0], ['I', 'K', 2], ['O', 'L', 2]], slots = Array(6).fill(null);
const slides = (c) => /fader|trim|eq_|cfx|tempo|depth|fx\.channel/.test(c), end = (m) => m.beat + (m.length || 0), counts = (m) => rig.controls.has(m.control) && !helps(m.control) && (!slides(m.control) || Math.abs(m.to - m.from) > .01);
const due = (c) => score.moves.filter((m) => m.control === c && counts(m) && beat < end(m) + 1);
function aims() {
  const list = score.lesson ? [...new Set(score.moves.filter((m) => counts(m) && beat >= m.beat - 4 && beat < end(m) + 1).map((m) => m.control))] : [];
  let changed = false; slots.forEach((c, i) => { if (c && !list.includes(c)) { slots[i] = null; changed = true; letKeys(i); } });
  for (const c of list) { if (slots.includes(c)) continue; const free = (side) => KEYS.findIndex((k, n) => k[2] === side && !slots[n]), own = free(deckOf(c) || 0), i = own < 0 ? free(0) : own; /* a third control of a deck borrows keys in the middle */ if (i >= 0) { slots[i] = c; changed = true; } }
  $('aims').hidden = !slots.some(Boolean);
  if (changed) $('aims').replaceChildren(...[1, 0, 2].map((side) => { const g = make('section'); g.append(...slots.flatMap((c, i) => c && KEYS[i][2] === side ? [card(c, i)] : [])); return g; }));
  for (const c of marked) if (!slots.includes(c)) { rig.setAim(c, null); marked.delete(c); }
  slots.forEach((c, i) => {
    if (!c) return; const d = $(`aim${i}`), all = due(c), m = all.find((x) => end(x) > beat - .25) ?? all[0]; if (!m) return; const wait = m.beat - beat, when = wait > .25 ? `in ${Math.ceil(wait - .05)}` : 'now', t = d.querySelector('p');
    if (c.endsWith('.jog')) { spin(c, d, t, wait, when); return; }
    const text = slides(c) ? `to ${place(c, m.to)}, ${when}` : `press, ${when}`; if (t.textContent !== text) t.textContent = text; d.classList.toggle('now', wait <= .25);
    if (slides(c)) { d.style.setProperty('--want', score.valueAt(c, beat)); d.style.setProperty('--have', rig.get(c).value); } else d.style.setProperty('--want', Math.max(0, Math.min(1, 1 - wait / 4)));
    marked.add(c); rig.setAim(c, { value: slides(c) ? score.valueAt(c, beat) : 0, near: 1 - wait / 4, color: COLOR[deckOf(c) || 0] });
  });
}
// A scratch is a line that runs to the left: up is forward, down is back, and flat is a hand that holds the record still. The white
// ring is where the hand should be now and the dot is where it is. The key to hold lights up. The wheel on the deck shows the same.
const PX = 66, HIGH = 52, NOWX = 46;
const lineY = (g, v) => 8 + (HIGH - 16) * (g.hi - v) / Math.max(.01, g.hi - g.lo);
function spin(c, d, t, wait, when) {
  const g = score.scratchAt(c, beat), pic = d.querySelector('svg'), on = wait <= .25, off = g.moves.find((m) => beat >= m.beat - .04 && beat < end(m) - .02), dir = off ? Math.sign(off.to - off.from) : 0;
  const text = g.spinback ? `throw it back, ${when}` : on ? 'follow the line' : `${g.moves[0].to > g.moves[0].from ? 'push' : 'pull back'} first, ${when}`; if (t.textContent !== text) t.textContent = text; d.classList.toggle('now', on);
  if (pic.scratch !== g) {
    pic.scratch = g; let p = `M${(g.beat - 9) * PX} ${lineY(g, g.home)}`, back = ''; for (const m of g.moves) { const a = `${m.beat * PX} ${lineY(g, m.from)}`, b = `${end(m) * PX} ${lineY(g, m.to)}`; p += `L${a}L${b}`; if (m.to < m.from) back += `M${a}L${b}`; } p += `H${(g.end + 9) * PX}`;
    pic.querySelector('.path').setAttribute('d', p); pic.querySelector('.back').setAttribute('d', back);
  }
  const want = score.valueAt(c, beat), have = rig.get(c).value - (base.get(c) ?? 0), y = (v) => Math.max(5, Math.min(HIGH - 5, lineY(g, v)));
  pic.querySelector('g').setAttribute('transform', `translate(${NOWX - beat * PX})`); pic.querySelector('.want').setAttribute('cy', y(want)); pic.querySelector('.have').setAttribute('cy', y(have));
  d.querySelectorAll('kbd').forEach((k, n) => k.classList.toggle('go', dir === (n ? -1 : 1)));
  marked.add(c); rig.setAim(c, { value: want - g.home, have: have - g.home, lo: g.lo - g.home, hi: g.hi - g.home, dir, near: 1 - wait / 4, color: COLOR[deckOf(c)] });
}
// A wheel has no fixed places. While the hand rests between strokes, the next one starts from wherever the wheel stands.
const base = new Map(); let baseBeat = 0;
function rebase() {
  const jump = Math.abs(beat - baseBeat) > .5; baseBeat = beat; if (!practising) { base.clear(); return; }
  for (const c of score.controls) if (c.endsWith('.jog') && rig.controls.has(c) && (jump || !base.has(c) || !score.moves.some((m) => m.control === c && beat >= m.beat - .02 && beat < end(m) + .15))) base.set(c, rig.get(c).value - score.valueAt(c, beat));
}
const marked = new Set(), COLOR = ['#f4f6f8', '#ff8a1f', '#2fb4ff'];
function card(c, i) {
  const d = make('div'), h = make('b', controlName(c, rig.controls.get(c)?.label)), k = make('span'), [up, down] = KEYS[i]; d.id = `aim${i}`; d.className = slides(c) ? 'slide' : c.endsWith('.jog') ? 'spin' : 'press';
  const cap = (key, sign) => { const e = make('kbd', key); e.dataset.key = key; if (sign) k.append(e, make('small', sign)); else k.append(e); };
  if (c === 'crossfader' || c === 'fx.channel') { cap(down, 'left'); cap(up, 'right'); } else if (slides(c)) { cap(up, 'up'); cap(down, 'down'); } else if (c.endsWith('.jog')) { cap(up, 'forward'); cap(down, 'back'); } else cap(down, 'press');
  let pic = make('i'); if (d.className === 'spin') { const s = document.createElement('template'); s.innerHTML = `<svg height="${HIGH}" aria-hidden="true"><line x1="${NOWX}" x2="${NOWX}" y1="0" y2="${HIGH}"/><g><path class="path"/><path class="back"/></g><circle class="want" cx="${NOWX}" r="6.5"/><circle class="have" cx="${NOWX}" r="3.5"/></svg>`; pic = s.content.firstChild; }
  d.append(h, make('p', ''), pic, k); d.style.setProperty('--mine', deckOf(c) === 2 ? 'var(--b)' : deckOf(c) ? 'var(--a)' : 'var(--ink)'); return d;
}

// The keys. Up and down are equally fast. On the way to the target a held key catches the white mark and follows it to the end of
// the move, so the hand has to start on time and hold on. Another press goes on from there.
const pressed = new Map();
function key(e, down) {
  const k = e.code?.startsWith('Key') ? e.code[3] : '', i = KEYS.findIndex((x) => x[0] === k || x[1] === k); if (!score?.lesson || i < 0) return false;
  if (!down) { release(k); return true; } if (e.metaKey || e.ctrlKey || e.altKey) return false; if (e.repeat || pressed.has(k)) return true;
  const c = slots[i]; if (!c) return true; claim(); const dir = KEYS[i][0] === k ? 1 : -1, r = rig.get(c); $(`aim${i}`)?.querySelector(`[data-key="${k}"]`)?.classList.add('down');
  if (r.kind === 'button') { pressed.set(k, { c, i }); move(r, 1, true); } else if (r.steps) { pressed.set(k, { c, i }); move(r, r.value + dir / (r.steps - 1), true); } else { if (r.move.type === 'spin') for (const h of pressed.values()) if (h.c === c) h.done = true; /* fast hands overlap: the newer key wins */ pressed.set(k, { c, i, dir, since: performance.now(), at: performance.now() }); cut(c, dir, r); tell(c, r.value); keysMove(); } // told also when it has not moved yet, because a lesson that waits goes on with it
  return true;
}
function release(k) { if (!pressed.has(k)) return; keysMove(); const h = pressed.get(k); pressed.delete(k); $(`aim${h.i}`)?.querySelector(`[data-key="${k}"]`)?.classList.remove('down'); const r = rig.get(h.c); move(r, r.kind === 'button' ? 0 : r.value, true); }
const letKeys = (i) => { for (const [k, h] of [...pressed]) if (h.i === i) release(k); };
const letAll = () => { for (const k of [...pressed.keys()]) release(k); };
const asked = (c) => due(c).filter((m) => beat >= m.beat - .75);
// A cut goes to its end at once, and the other key takes it back as fast.
function cut(c, dir, r) { if (r.move.type === 'spin') return; const m = asked(c)[0]; if (!m || m.length > .25) return; const to = dir > 0 ? Math.max(m.from, m.to) : Math.min(m.from, m.to); if ((to - r.value) * dir > .004) { move(r, to); for (const h of pressed.values()) if (h.c === c && h.dir === dir) h.done = true; } }
function keysMove() {
  if (practising && !playing) rebase();
  const at = performance.now();
  for (const h of pressed.values()) {
    if (!h.dir || h.done) continue; const dt = (at - h.at) / 1000; h.at = at; const r = rig.get(h.c), v = r.value, zero = r.move.type === 'spin' ? base.get(h.c) ?? 0 : 0, turns = r.move.type === 'spin';
    // The same speed up and down, slower for a control that is only asked for small moves.
    const next = due(h.c)[0], pace = turns ? .5 : next ? Math.max(.3, Math.min(1.2, Math.abs(next.to - next.from) * 2.5)) : 1.2; h.m ??= asked(h.c).find((m) => Math.sign(m.to - m.from) === h.dir && (m.to + zero - v) * h.dir > .004);
    let to = v + h.dir * dt * pace; const { m } = h;
    if (m) {
      // On its way to where it should be: catch the white mark, then ride along with it. While the music rests there is nothing to wait for.
      const rides = playing || at - h.since < 300, goal = m.to + zero, mark = rides ? score.valueAt(h.c, beat) + zero : goal, rate = m.length ? Math.abs(m.to - m.from) / (m.length * 60 / score.bpmAt(m.beat) / speed) : 0;
      to = v + h.dir * dt * Math.max(pace, rate * 1.5); const end = (mark - v) * h.dir >= -.004 ? mark : goal; if ((to - end) * h.dir > 0) to = (end - v) * h.dir > 0 ? end : v;
    }
    if (to !== v) move(r, to);
  }
}
addEventListener('keydown', (e) => { if (key(e, true)) e.preventDefault(); }); addEventListener('keyup', (e) => key(e, false)); addEventListener('blur', letAll);
let source = null, claimed = 0;
// The first touch makes the moves the person's. The program hears it with that touch, and this page does not wait for its answer.
function claim() { if (practising) return; const now = Object.fromEntries(score.controls.filter((c) => slides(c) && rig.controls.has(c)).map((c) => [c, rig.get(c).value])); practise(true); Object.assign(hands, now); apply(); claimed = performance.now(); }
function practise(on) {
  letAll(); practising = on; hands = {}; source?.close(); source = null; shown = ''; apply(); room.redraw(); if (!on) return;
  source = new EventSource('/hands'); source.onmessage = (e) => { for (const [c, v] of Object.entries(JSON.parse(e.data))) if (drag?.c.id !== c && ![...pressed.values()].some((h) => h.c === c)) hands[c] = v; apply(); room.redraw(); };
}
// The mouse can play the 3D deck too, one control at a time.
const ray = new THREE.Raycaster(), ptr = new THREE.Vector2(), plane = new THREE.Plane(), hit = new THREE.Vector3(), cv = room.renderer.domElement; let drag = null;
const aim = (e) => { const r = cv.getBoundingClientRect(); ptr.set((e.clientX - r.left) / r.width * 2 - 1, 1 - (e.clientY - r.top) / r.height * 2); ray.setFromCamera(ptr, room.camera); };
const under = (e) => { aim(e); const h = ray.intersectObject(rig.root, true)[0]; return h?.object.userData.control ? { id: h.object.userData.control, point: h.point } : null; };
const angle = (c) => { ray.ray.intersectPlane(plane, hit); return Math.atan2(hit.z - c.node.position.z, hit.x - c.node.position.x); };
// One message at a time, so that nothing overtakes. What happens meanwhile goes together in the next one: every press, and the last place of each knob.
let line = [], telling = false;
function tell(control, value, press) {
  if (!press) line = line.filter((m) => m.control !== control); line.push({ control, value }); if (telling) return; telling = true;
  (async () => { while (line.length) { const moves = line; line = []; await fetch('/app/touch', { method: 'POST', body: JSON.stringify({ moves }) }).catch(() => {}); } telling = false; })();
}
function move(c, v) {
  v = c.move.type === 'spin' ? v : Math.max(0, Math.min(1, v)); if (c.steps) v = Math.round(v * (c.steps - 1)) / (c.steps - 1); hands[c.id] = v; rig.setControl(c.id, v); room.redraw();
  tell(c.id, hands[c.id], c.kind === 'button');
}
cv.addEventListener('pointerdown', (e) => {
  if (!score?.lesson || !rig || e.button || drag) return; const h = under(e); if (!h || helps(h.id)) return; claim(); e.stopImmediatePropagation(); room.land(); cv.setPointerCapture(e.pointerId);
  const c = rig.get(h.id); plane.set(new THREE.Vector3(0, 1, 0), -h.point.y); drag = { c, id: e.pointerId, y: e.clientY, x: e.clientX, v: c.value };
  if (c.kind === 'button') move(c, 1, true); if (c.move.type === 'spin') drag.a = angle(c); if (c.move.type === 'slide') { ray.ray.intersectPlane(plane, hit); drag.p = hit.clone(); }
}, true);
cv.addEventListener('pointermove', (e) => {
  if (!score?.lesson || !rig) return; if (!drag) { if (e.pointerType === 'mouse' && !e.buttons) cv.style.cursor = under(e) ? 'pointer' : locked ? '' : 'grab'; return; }
  if (e.pointerId !== drag.id) return; const { c } = drag; aim(e); const snap = (v) => c.detent && Math.abs(v - .5) < .025 ? .5 : v;
  if (c.move.type === 'rotate') move(c, snap(drag.v + (drag.y - e.clientY + e.clientX - drag.x) / 180));
  if (c.move.type === 'slide' && ray.ray.intersectPlane(plane, hit)) { const [a, b] = c.move.mm; move(c, snap(drag.v + (c.move.axis === 'x' ? hit.x - drag.p.x : drag.p.z - hit.z) * 1000 / (b - a))); }
  if (c.move.type === 'spin') { const a = angle(c); let d = a - drag.a; if (d > Math.PI) d -= 2 * Math.PI; if (d < -Math.PI) d += 2 * Math.PI; drag.a = a; move(c, c.value + d / (2 * Math.PI)); }
}, true);
const letGo = (e) => { if (!drag || e.pointerId !== drag.id) return; const { c } = drag; drag = null; move(c, c.kind === 'button' ? 0 : c.value, true); };
cv.addEventListener("pointerup", letGo, true); cv.addEventListener("pointercancel", letGo, true);

document.addEventListener('visibilitychange', () => room.redraw());

room.loadDeck().then((deck) => {
  rig = new DeckRig(deck); rig.showMarker(false); rig.onchange = room.redraw;
  // The headphone CUE buttons light when somebody turns them on. No mix does that, so they stay dark.
  for (const c of rig.controls.values()) if (c.hasLight && !/\.(loop_in|loop_out|mode_hotcue)$/.test(c.id)) rig.setLight(c.id, false);
  for (const l of rig.leds.keys()) rig.setLight(l, false);        // the MIDI lamp is for Bluetooth and stays dark over USB
  $('load').hidden = true; if (!score) $('say').textContent = 'Waiting for a mix.'; log(); apply(); room.redraw(); listen();
  window.live = { rig, room, words: { name: (id) => controlName(id, rig.controls.get(id)?.label), place, handling: (m) => handling(m, rig.controls.get(m.control)) }, key, letAll, get slots() { return slots; }, get hands() { return hands; }, get beat() { return beat; }, get score() { return score; }, get playing() { return playing; } };
}).catch((e) => { console.error(e); fail('The 3D deck did not load. Reload the page to try again.'); });
