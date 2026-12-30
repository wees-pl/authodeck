// The deck follows a mix that AuthoDeck plays. The C# program owns the sound and the position, this page only shows it.
//   GET /score          the moves, MixScore.ToJson()
//   GET /lamps          how many level lamps are lit: channel 1, channel 2, channel 1..., 50 times a second. Older players lack it
//   GET /events         {id, beat, playing} about 20 times a second
//   POST /play, /pause, /seek?beat=N
import { createRoom } from './scene.js';
import { DeckRig } from './deck-rig.js';
import { Score } from './score.js';
import { deckOf, handling } from './actions.js';

const $ = (id) => document.getElementById(id), fail = (m) => { $('load').hidden = false; $('bar').hidden = true; $('loadt').textContent = m; };
const room = createRoom({ stage: $('stage'), canvas: $('gl'), tabs: $('views'), first: 'mixer', fail, progress: (k) => { $('bar').value = k; } });
let rig, score = null, id = null, beat = 0, playing = false, heard = 0, lost = false, shown = '';
const post = (path) => fetch(path, { method: 'POST' }).catch(() => {});
const mmss = (s) => `${Math.floor(s / 60)}:${String(Math.floor(s % 60)).padStart(2, '0')}`;

// ---- link to the player
async function fetchScore(next) {
  id = next; const r = await fetch('/score', { cache: 'no-store' }); if (!r.ok) { id = null; return; }
  score = new Score(await r.json()); lamps = null; shown = ''; titles(); lanes(); log(); apply(); $('go').hidden = false;
  const l = await fetch('/lamps', { cache: 'no-store' }).catch(() => null); if (l?.ok && id === next) lamps = new Uint8Array(await l.arrayBuffer());
}
function listen() {
  const es = new EventSource('/events');
  es.onmessage = (e) => {
    const m = JSON.parse(e.data); heard = performance.now(); if (lost) { lost = false; shown = ''; }
    if (m.id !== id) fetchScore(m.id).catch(() => { id = null; });
    const was = beat, gap = m.beat - beat; if (!m.playing || !playing || Math.abs(gap) > .5) beat = m.beat; else beat += gap * .12;
    playing = m.playing; if (!playing && beat !== was) apply(); room.redraw(); button();
  };
}
const button = () => { const t = playing ? 'Pause' : score && beat >= score.beats - .1 ? 'Play again' : 'Play'; if ($('go').textContent !== t) $('go').textContent = t; };
$('go').onclick = () => post(playing ? '/pause' : '/play');

// ---- what the page shows
const nice = (t) => t.name || 'Unknown track', trick = (t) => { const s = (t.trick || 'mix').replace(/-/g, ' '); return s[0].toUpperCase() + s.slice(1); };
const isSet = () => score.tracks.length > 2 || score.beats > 200;
let onDeck = {}, width = 1;               // width: timeline pixels per beat
function titles() {
  onDeck = {}; $('time').setAttribute('aria-valuemax', Math.round(score.beats)); const over = $('over'); over.replaceChildren(); over.hidden = !isSet(); if (!isSet()) return;
  const pc = (b) => `${b / score.beats * 100}%`, el = (tag, cls, left) => { const e = document.createElement(tag); if (cls) e.className = cls; e.style.left = left; over.append(e); return e; };
  for (const t of score.tracks) { const e = el('div', `t d${t.deck}`, pc(t.fromBeat)); e.style.width = pc(t.toBeat - t.fromBeat); e.textContent = nice(t); }
  score.view = el('i', '', '0'); score.dot = el('b', '', '0');
  score.jumps = score.transitions.map((t, i) => { const e = el('button', '', pc((t.enter + t.gone) / 2)), n = document.createElement('span'); n.textContent = i + 1; e.append(n); e.title = `${trick(t)}: ${nice(score.tracks[t.from])} into ${nice(score.tracks[t.to])}`; e.setAttribute('aria-label', `Go to transition ${i + 1}. ${e.title}`); e.onclick = () => seekTo(t.enter - 16); return e; });
}
// Names, PLAY lamps and the reason for this moment. Text is only written when it changes.
function decks() {
  for (const n of [1, 2]) {
    const t = score.trackOn(n, beat), on = score.running(n, beat), key = t && `${score.tracks.indexOf(t)}${beat < t.fromBeat ? 'next' : on}`; if (!score.controls.includes(`deck${n}.play`)) rig.setLight(`deck${n}.play`, on);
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
  if (!score || !rig) return; $('logb').hidden = false; $('list').replaceChildren(); row = -1; let part;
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

// Sets every control from the score at the current beat. No history is kept, so jumping anywhere is safe.
function apply() {
  if (!rig || !score) return;
  for (const c of score.controls) {
    if (!rig.controls.has(c)) continue; const k = rig.get(c);
    if (k.kind === 'button') { rig.setControl(c, score.pressed(c, beat) ? 1 : 0); if (k.hasLight) { const on = !!score.start[c], n = score.presses(c, beat); const lit = score.lampAt(c, beat) ?? (k.toggle ? on !== (n % 2 === 1) : on || score.pressed(c, beat)); rig.setLight(c, lit && (c !== 'fx.on' || score.blink(beat))); } }
    else rig.setControl(c, score.valueAt(c, beat));
  }
  decks();
  rig.setHighlight(score.touched(beat).filter((c) => rig.controls.has(c)));
  const now = score.cueAt(beat), next = score.nextCue(beat), wait = next ? Math.ceil(score.secondsAt(next.beat) - score.secondsAt(beat)) : 0;
  const solo = score.tracks.filter((k) => beat >= k.fromBeat && beat < k.toBeat), alone = solo.length === 1 && (!now || (isSet() && beat > now.end + 16));
  const text = [beat >= score.beats - .1 ? 'The mix has ended.' : alone ? (isSet() ? `${nice(solo[0])} plays alone.` : 'Track 1 plays alone.') : now ? now.says.join(' ').replace(/\.{3} \.{3}/g, '... ') : '', next ? `In ${wait < 60 ? `${wait} s` : mmss(wait)}: ${next.says[0]}` : ''];
  if (text.join('\n') !== shown) { shown = text.join('\n');[$('say').textContent, $('next').textContent] = text; }
  const left = edge(); $('lanes').style.transform = `translateX(${-left * width}px)`; $('head').style.left = `${(beat - left) * width}px`;
  if (score.dot) { score.dot.style.left = `${beat / score.beats * 100}%`; score.view.style.left = `${left / score.beats * 100}%`; score.view.style.width = `${$('time').clientWidth / width / score.beats * 100}%`; } $('time').setAttribute('aria-valuenow', Math.round(beat));
  follow(); tip();
  $('clock').textContent = `${mmss(score.secondsAt(beat))} of ${mmss(score.secondsAt(score.beats))}, beat ${Math.floor(beat)}, ${score.bpmAt(beat).toFixed(1)} BPM`;
}
room.onstep = (dt) => {
  if (!rig) return; const quiet = heard && performance.now() - heard > 2500;
  if (quiet && !lost) { lost = true; playing = false; $('go').hidden = true; shown = ''; $('say').textContent = 'The player has stopped.'; $('next').textContent = 'Start a mix with --deck in the terminal, and this page picks it up again.'; }
  if (!score) return; if (playing) beat = Math.min(score.beats, beat + dt * score.bpmAt(beat) / 60); meters(dt); if (!playing) return; apply(); room.redraw();
};
document.addEventListener('visibilitychange', () => room.redraw());

room.loadDeck().then((deck) => {
  rig = new DeckRig(deck); rig.showMarker(false); rig.onchange = room.redraw;
  for (const c of rig.controls.values()) if (c.hasLight && !/\.(loop_in|loop_out|cue|mode_hotcue)$/.test(c.id)) rig.setLight(c.id, false);
  for (const l of rig.leds.keys()) rig.setLight(l, false);        // the MIDI lamp is for Bluetooth and stays dark over USB
  $('load').hidden = true; if (!score) $('say').textContent = 'Waiting for a mix.'; log(); apply(); room.redraw(); listen();
  window.live = { rig, room, get beat() { return beat; }, get score() { return score; }, get playing() { return playing; } };
}).catch((e) => { console.error(e); fail('The 3D deck did not load. Reload the page to try again.'); });
