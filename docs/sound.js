// The sound of the page. Three small songs are calculated here note by note, so there is no recording to load and nobody else's music.
// Two decks play them through a mixer with the same parts as DeckMixer.cs: trim, three bands, filter, fader, echo and reverb.

/* ---- Instruments. Each returns mono samples. */

const biquad = (sr, type, f, q = .7071) => {
  const w = 2 * Math.PI * Math.min(f, sr * .45) / sr, a = Math.sin(w) / (2 * q), c = Math.cos(w), n = 1 + a;
  const [b0, b1, b2] = type === 'low' ? [(1 - c) / 2, 1 - c, (1 - c) / 2] : type === 'high' ? [(1 + c) / 2, -1 - c, (1 + c) / 2] : [a, 0, -a];
  let z1 = 0, z2 = 0;
  return x => { const y = b0 / n * x + z1; z1 = b1 / n * x + 2 * c / n * y + z2; z2 = b2 / n * x - (1 - a) / n * y; return y; };
};
let seed = 7;
const noise = () => { seed = seed * 16807 % 2147483647; return seed / 1073741823.5 - 1; };
const make = (sr, seconds, at) => { const n = Math.floor(sr * seconds), x = new Float32Array(n); for (let i = 0; i < n; i++) x[i] = at(i / sr, i) * Math.min(1, (n - i) / (sr * .006)); return x; };
const hz = note => 440 * 2 ** ((note - 69) / 12);
const saw = p => 2 * (p % 1) - 1;

const PLAY = {
  kick: sr => { let p = 0; return make(sr, .34, t => { p += (47 + 150 * Math.exp(-t * 38)) / sr; return Math.sin(2 * Math.PI * p) * Math.exp(-t * 8.5) * Math.min(1, t * 900) + noise() * .25 * Math.exp(-t * 350); }); },
  boom: sr => { let p = 0; return make(sr, .42, t => { p += (52 + 95 * Math.exp(-t * 30)) / sr; return Math.tanh(1.6 * Math.sin(2 * Math.PI * p)) * Math.exp(-t * 7) + noise() * .3 * Math.exp(-t * 200); }); },
  hat: sr => { const f = biquad(sr, 'high', 8200); return make(sr, .06, t => f(noise()) * Math.exp(-t * 75)); },
  open: sr => { const f = biquad(sr, 'high', 7000); return make(sr, .26, t => f(noise()) * Math.exp(-t * 15)); },
  clap: sr => { const f = biquad(sr, 'band', 1500, .9), g = biquad(sr, 'high', 700); return make(sr, .26, t => g(f(noise())) * (t < .03 ? Math.exp(-(t % .01) * 260) : Math.exp(-(t - .03) * 19)) * 1.9); },
  snare: sr => { const f = biquad(sr, 'high', 1300); return make(sr, .25, t => (f(noise()) * .75 + Math.sin(2 * Math.PI * 188 * t) * Math.exp(-t * 14)) * Math.exp(-t * 13)); },
  rim: sr => make(sr, .05, t => (Math.sin(2 * Math.PI * 1720 * t) + Math.sin(2 * Math.PI * 820 * t)) * Math.exp(-t * 110)),
  // A filtered saw with a clean octave under it.
  bass: (sr, note, length) => { const f = hz(note), l1 = biquad(sr, 'low', 420, 1.1), l2 = biquad(sr, 'low', 900); return make(sr, length, t => (l2(l1(saw(f * t) * .8)) + Math.sin(2 * Math.PI * f * t) * .7) * Math.min(1, t * 250) * Math.exp(-t * 2.4)); },
  sub: (sr, note, length) => { const f = hz(note); return make(sr, length, t => Math.tanh(1.5 * Math.sin(2 * Math.PI * f * t)) * Math.min(1, t * 160) * Math.exp(-t * 1.5)); },
  stab: (sr, notes, length) => { const l = biquad(sr, 'low', 2300, 1.2), h = biquad(sr, 'high', 230); return make(sr, length, t => h(l(notes.reduce((s, n) => s + saw(hz(n) * t) + saw(hz(n) * 1.006 * t + .3), 0))) / notes.length * .55 * Math.min(1, t * 400) * Math.exp(-t * 9)); },
  // Two sines, one bending the other: a soft electric piano.
  keys: (sr, notes, length) => make(sr, length, t => notes.reduce((s, n) => { const w = 2 * Math.PI * hz(n) * t; return s + Math.sin(w + 1.3 * Math.exp(-t * 5) * Math.sin(w * 2)); }, 0) / notes.length * Math.min(1, t * 300) * Math.exp(-t * 2.1)),
  pluck: (sr, note, length) => { const f = hz(note), l = biquad(sr, 'low', 3200); return make(sr, length, t => l(Math.sign(Math.sin(2 * Math.PI * f * t))) * Math.exp(-t * 14) * Math.min(1, t * 500)); },
  // A voice: a buzz through three resonances, where the mouth moves from one vowel to another.
  voice: (sr, note, length, from, to) => {
    const V = { a: [800, 1180, 2850], o: [430, 820, 2750], e: [470, 1850, 2600] }, f = hz(note), A = V[from].map((x, i) => biquad(sr, 'band', x, 7 + 2 * i)), B = V[to].map((x, i) => biquad(sr, 'band', x, 7 + 2 * i)), G = [1, .6, .28]; let p = 0;
    return make(sr, length, t => { p += f * (1 + .011 * Math.sin(2 * Math.PI * 5.4 * t) * Math.min(1, t * 4) - .05 * Math.exp(-t * 45)) / sr; const x = saw(p) + noise() * .07, k = Math.min(1, t / length * 2);
      let y = 0; for (let i = 0; i < 3; i++) y += (A[i](x) * (1 - k) + B[i](x) * k) * G[i]; return y * 1.25 * Math.min(1, t * 45) * Math.min(1, (length - t) * 14); });
  },
  riser: (sr, seconds) => { let a = 0, b = 0; return make(sr, seconds, t => { const k = t / seconds, g = .02 + .35 * k * k; a += g * (noise() - a); b += g * (a - b); return (a - b) * 1.6 * k * k; }); },
};

/* ---- The songs. step counts sixteenths of the song, part is a letter from tracks.json. Each entry: [level, instrument, ...notes]. */

const on = (list, s) => list.includes(s), phrase = (s, map) => map[s];
const SONGS = {
  tram(step, part) {
    const s = step % 16, bar = Math.floor(step / 16) % 4, b = part === 'b', out = [];
    const chord = [[57, 60, 64, 67], [53, 57, 60, 64], [50, 57, 60, 65], [52, 55, 59, 62]][bar], root = [33, 29, 38, 40][bar];
    if (!b && s % 4 === 0) out.push([.95, 'kick']);
    if (!b && (s === 4 || s === 12)) out.push([.5, 'clap']);
    if (s % 4 === 2) out.push([b ? .16 : .24, 'open']); else out.push([s % 2 ? .07 : .12, 'hat']);
    if (on([0, 3, 6, 10, 13], s)) out.push([b ? .34 : .42, 'stab', chord.map(n => n + 12), .3]);
    if (!b && on([2, 5, 7, 10, 14, 15], s)) out.push([.62, 'bass', root + (s === 7 || s === 15 ? 12 : 0), .22]);
    if (part === 'v') { const v = phrase(step % 64, { 0: [69, .42, 'o', 'a'], 4: [72, .3, 'a', 'e'], 8: [74, .42, 'e', 'a'], 14: [72, .5, 'a', 'o'], 24: [69, .3, 'o', 'e'], 28: [67, .4, 'e', 'o'], 32: [69, .42, 'o', 'a'], 36: [72, .3, 'a', 'e'], 40: [76, .7, 'e', 'a'], 52: [74, .3, 'a', 'o'], 56: [72, .6, 'o', 'a'] }); if (v) out.push([.6, 'voice', ...v]); }
    return out;
  },
  tide(step, part) {
    const s = step % 16, bar = Math.floor(step / 16) % 4, b = part === 'b', out = [], turn = bar === 3;
    if (!b && s % 4 === 0) out.push([1, 'kick']);
    if (s % 4 === 2) out.push([.2, 'open']); if (s % 2) out.push([.07, 'hat']);
    if (!b && on([4, 12], s)) out.push([.3, 'clap']); if (on([3, 9, 14], s)) out.push([.16, 'rim']);
    if (!b && s % 4) out.push([s % 4 === 2 ? .66 : .42, 'bass', (turn && s > 8 ? 31 : 28), .16]);
    if (on([0, 3, 6, 11], s)) out.push([.4, 'stab', turn ? [62, 67, 71] : [64, 67, 71], .26]);
    out.push([(b ? .1 : .085) * (s % 3 ? .6 : 1), 'pluck', [76, 79, 83, 88, 86, 83, 79, 74][(step * 3) % 8], .2]);
    return out;
  },
  shop(step, part) {
    const s = step % 16, bar = Math.floor(step / 16) % 4, b = part === 'b', out = [];
    const chord = [[62, 65, 69, 72, 76], [58, 65, 69, 74], [55, 62, 65, 70, 69], [57, 61, 67, 70]][bar], root = [38, 34, 31, 33][bar];
    if (!b && on([0, 7, 10], s)) out.push([s ? .75 : .95, 'boom']);
    if (!b && (s === 4 || s === 12)) out.push([.62, 'snare']);
    if (s % 2 === 0) out.push([s % 4 ? .2 : .13, 'hat']); else if (s === 11) out.push([.09, 'hat']);
    if (s === 0 || s === 10) out.push([s ? .34 : .5, 'keys', chord, s ? .7 : 1.3]);
    if (!b && on([0, 7, 10, 14], s)) out.push([.6, 'sub', root + (s === 14 ? 12 : 0), s ? .28 : .55]);
    if (part === 'v') { const v = phrase(step % 32, { 0: [62, .3, 'e', 'a'], 3: [65, .22, 'a', 'o'], 6: [67, .5, 'o', 'a'], 16: [69, .24, 'a', 'e'], 19: [67, .24, 'e', 'o'], 22: [65, .3, 'o', 'a'], 26: [62, .5, 'a', 'o'] }); if (v) out.push([.58, 'voice', ...v]); }
    return out;
  },
};
const SWING = { shop: .17 }; // how late the off steps are, in steps

// Everything one deck starts on one sixteenth of its song.
export function notes(track, step) {
  const at = i => track.parts[Math.floor(i / 64) % track.parts.length], part = at(step), list = SONGS[track.id](step, part);
  if (part === 'b') {                                    // the last four bars before the drop
    const left = 64 - step % 64;
    if (at(step + 64) !== 'b') { if (left === 64) list.push([.55, 'riser', 16 * 60 / track.bpm]); if (left <= 16 && (left > 8 ? left % 2 === 0 : true)) list.push([.12 + .02 * (16 - left), 'snare']); }
  }
  return list;
}

// Calculated once for each different note, a little at a time while the page is quiet.
const SR = 44100, cache = new Map();
function wave([, name, ...args]) {
  const id = name + args.join('|'); if (!cache.has(id)) cache.set(id, PLAY[name](SR, ...args)); return cache.get(id);
}
export async function prepare(track) {
  let since = performance.now();
  for (const part of new Set(track.parts)) for (let i = 0; i < 64; i++) for (const e of SONGS[track.id](i, part)) {
    wave(e); if (performance.now() - since > 12) { await new Promise(r => setTimeout(r)); since = performance.now(); }
  }
}

/* ---- The mixer. */

const EQ = v => v <= .5 ? (v * 2) ** 2 : v * 2;
// How loud each instrument is in the mix, set by measuring the bands.
const LEVEL = { kick: .74, boom: .78, bass: .66, sub: .6, stab: 1.75, keys: 1.35, pluck: 2.4, hat: 3, open: 2.5, clap: 1.5, snare: 1.4, rim: 1.6, voice: 1.15, riser: 1.2 };

// The sharp curve that chops and scratches need, as in DeckMixer.cs: both songs are fully open in the middle, and one closes near each end.
export const crossfade = (n, at) => Math.max(0, Math.min(1, (.95 - (n === 1 ? at : 1 - at)) / .2));

export class Booth {
  constructor(ctx = new AudioContext({ latencyHint: 'interactive' })) {
    this.ctx = ctx; this.sounds = new Map(); this.live = new Set(); this.position = null;
    const gain = (v, ...to) => { const g = ctx.createGain(); g.gain.value = v; for (const t of to) g.connect(t); return g; };
    const filter = (type, f, to) => { const b = ctx.createBiquadFilter(); b.type = type; b.frequency.value = f; b.Q.value = -3.01; b.connect(to); return b; };
    const twice = (type, f, to) => filter(type, f, filter(type, f, to)); // 24 dB per octave, and the bands add up again
    const limit = ctx.createDynamicsCompressor(); Object.entries({ threshold: -5, knee: 4, ratio: 14, attack: .002, release: .12 }).forEach(([k, v]) => { limit[k].value = v; });
    this.volume = gain(1, ctx.destination); limit.connect(this.volume); this.master = gain(.62, limit);
    const room = ctx.createConvolver(); room.buffer = this.room(); room.connect(gain(.9, this.master));
    this.deck = [1, 2].map(n => {
      const side = gain(1, this.master), fader = gain(0, side), low = gain(1, fader), mid = gain(1, fader), high = gain(1, fader);
      const input = gain(1), voice = gain(1, input), music = gain(1, input), top = gain(1), after = gain(1);
      top.connect(twice('lowpass', 220, low)); const upper = gain(1); top.connect(twice('highpass', 220, upper)); upper.connect(twice('lowpass', 4000, mid)); upper.connect(twice('highpass', 4000, high));
      const dark = filter('lowpass', 20000, top), thin = filter('highpass', 10, dark); input.connect(thin);
      // Echo: half a beat apart, without bass, changing sides with each repeat.
      const send = gain(0), out = gain(0, this.master), sides = ctx.createChannelMerger(2), l = ctx.createDelay(1), r = ctx.createDelay(1);
      side.connect(after); after.connect(filter('highpass', 300, send)); send.connect(l); l.connect(gain(.8, r)); r.connect(gain(.8, l)); l.connect(sides, 0, 0); r.connect(sides, 0, 1); sides.connect(out);
      const wet = gain(0); after.connect(filter('highpass', 300, wet)); wet.connect(room);
      const meter = ctx.createAnalyser(); meter.fftSize = 1024; top.connect(meter); // before the fader, like the lamps on the deck
      return { n, voice, music, side, fader, low, mid, high, dark, thin, send, out, l, r, wet, meter, on: false };
    });
    this.scope = new Float32Array(1024);
  }

  room() {
    const { ctx } = this, n = Math.floor(ctx.sampleRate * 2.4), b = ctx.createBuffer(2, n, ctx.sampleRate);
    for (let c = 0; c < 2; c++) { const x = b.getChannelData(c); let dull = 0; for (let i = 0; i < n; i++) { const t = i / ctx.sampleRate; dull += (.75 - .24 * t) * (noise() - dull); x[i] = dull * Math.exp(-t * 2.6) * Math.min(1, t * 90) * .11; } }
    return b;
  }

  sound(entry) {
    const x = wave(entry); let b = this.sounds.get(x);
    if (!b) { b = this.ctx.createBuffer(1, x.length, SR); b.copyToChannel(x, 0); this.sounds.set(x, b); }
    return b;
  }

  hit(deck, entry, time, until = 0) { this.emit(this.deck[deck - 1][entry[1] === 'voice' ? 'voice' : 'music'], this.sound(entry), entry[0] * LEVEL[entry[1]], time, until); }
  emit(to, buffer, loud, time, until = 0) {
    const s = this.ctx.createBufferSource(), g = this.ctx.createGain(); s.buffer = buffer; g.gain.value = loud; s.connect(g); g.connect(to);
    s.start(Math.max(time, this.ctx.currentTime)); if (until) { g.gain.setTargetAtTime(0, until, .004); s.stop(until + .04); }
    this.live.add(s); s.onended = () => { this.live.delete(s); g.disconnect(); };
  }
  hush() { for (const s of this.live) try { s.stop(); } catch { /* it has not started */ } this.live.clear(); for (const d of this.deck) d.side.gain.cancelScheduledValues(0); }

  // The crossfader is planned ahead like the notes, because cuts four times a beat would be uneven otherwise.
  cross(value, time, clear) { for (const d of this.deck) { const g = d.side.gain; if (clear) g.cancelScheduledValues(0); g.setTargetAtTime(crossfade(d.n, value), time, .002); } }

  // Sets both channels. value(id) gives 0..1, effect is 'echo', 'reverb' or nothing. plays(deck, part) tells if the voice or the music of a song is on.
  mix(value, effect, bpm, time, plays = () => true, smooth = .012) {
    const to = (p, v, k = smooth) => { if (k) p.setTargetAtTime(v, time, k); else p.setValueAtTime(v, time); };
    for (const d of this.deck) {
      const sings = plays(d.n, 'voice'), band = plays(d.n, 'music'); to(d.voice.gain, sings ? band ? 1 : 1.6 : 0, .004); to(d.music.gain, band ? 1 : 0, .004); // a voice alone has to hold against the other song
      const v = k => value(`ch${d.n}.${k}`), cfx = v('cfx') * 2 - 1, high = Math.max(0, cfx), low = Math.max(0, -cfx);
      to(d.fader.gain, v('fader') ** 1.5 * EQ(v('trim'))); to(d.low.gain, EQ(v('eq_low'))); to(d.mid.gain, EQ(v('eq_mid'))); to(d.high.gain, EQ(v('eq_hi')));
      to(d.thin.frequency, high > .01 ? 20 * 150 ** high : 10, .02); to(d.dark.frequency, low > .01 ? 20000 * .008 ** low : 20000, .02);
      const where = value('fx.channel'), mine = d.n === 1 ? where !== .5 : where > .25, echo = mine && effect === 'echo';
      if (echo && !d.on) for (const x of [d.l, d.r]) x.delayTime.setValueAtTime(30 / bpm, time);
      d.on = echo; to(d.send.gain, echo ? value('fx.depth') : 0, .006); to(d.out.gain, echo ? 1 : 0, echo ? .003 : .06); to(d.wet.gain, mine && effect === 'reverb' ? value('fx.depth') : 0, .03);
    }
  }
  level(n) { this.deck[n - 1].meter.getFloatTimeDomainData(this.scope); let p = 0; for (const x of this.scope) p = Math.max(p, Math.abs(x)); return p; }
}

/* ---- A score on the two decks. */

// The beat of the song that a deck plays. It differs from the beat of the mix only inside a loop, as in MixScore.LoopedBeat.
export function songBeat(score, track, beat) {
  let start = 0, length = 0;
  for (const m of score.loops[track.deck]) {
    if (m.beat > beat || m.beat >= track.toBeat) break;
    if (m.beat < track.fromBeat) continue;
    if (m.control.endsWith('loop_half')) length /= 2; else [start, length] = length > 0 ? [0, 0] : [m.beat, 4 / track.beatsPerBeat];
  }
  const b = length > 0 ? start + (beat - start) % length : beat;
  return track.startSeconds * track.bpm / 60 + (b - track.fromBeat) * track.beatsPerBeat;
}
export const effectAt = (score, beat) => score.presses('fx.on', beat) % 2 ? (score.presses('fx.select', beat) % 2 ? 'reverb' : 'echo') : null;

// What a hand does on a deck that stands still, as in HandPlay.cs: pads that jump to a saved place, and scratches.
export const hands = (score, n) => score.moves.filter(m => m.control.startsWith(`deck${n}.`) && (/\.pad\d$/.test(m.control) && m.cue != null || m.control.endsWith('.jog') && m.beats != null));
const place = (track, beat) => track.startSeconds * track.bpm / 60 + (beat - track.fromBeat) * track.beatsPerBeat;

// A bit more than one beat of a song as plain samples, to pull back and forth under the hand.
function strip(song, from) {
  const x = new Float32Array(Math.ceil(SR * 75 / song.bpm)), first = Math.round(from * 4);
  for (let s = Math.max(0, first - 2); s < first + 5; s++) for (const e of notes(song, s)) {
    const w = wave(e), at = Math.round(((s - first) + (s % 2 ? SWING[song.id] ?? 0 : 0)) * 15 / song.bpm * SR), g = e[0] * LEVEL[e[1]];
    for (let i = Math.max(0, -at); i < w.length && i + at < x.length; i++) x[i + at] += w[i] * g;
  }
  return x;
}
// One stroke, as in HandPlay.cs: a hand rocks a record like a pendulum, so the pitch rises and dives. Only the first push of a word or hit is even.
function stroke(ctx, tape, from, way, seconds) {
  const n = Math.ceil(seconds * SR), b = ctx.createBuffer(1, n, SR), y = b.getChannelData(0), even = Math.abs(way) / seconds < 1.1, v = new Float32Array(n); let sum = 0, p = from * SR;
  for (let i = 0; i < n; i++) sum += v[i] = even ? (.5 - .5 * Math.cos(Math.PI * Math.min(1, i / SR / Math.min(.045, .3 * seconds), (n - i) / SR / Math.min(.07, .4 * seconds)))) * (1.12 - .24 * i / n) : Math.sin(Math.PI * i / n);
  for (let i = 0; i < n; i++) {
    p += v[i] * way * SR / sum; const q = Math.max(0, p), k = Math.floor(q), speed = v[i] * Math.abs(way) * SR / sum;
    y[i] = ((tape[k] ?? 0) * (1 - q + k) + (tape[k + 1] ?? 0) * (q - k)) * 1.4 * Math.min(1, 1.15 * speed / (speed + .15));
  }
  return b;
}
function played(booth, score, track, song, beat, timeOf) {
  const all = hands(score, track.deck), now = all.filter(m => m.beat >= beat - .001 && m.beat < beat + .249); if (!now.length) return;
  for (const m of now) {
    const at = timeOf(m.beat), end = timeOf(m.beat + m.length);
    if (m.control.endsWith('.jog')) {
      const start = all.find(x => x.cue != null).cue, beats = all.slice(0, all.indexOf(m)).reduce((sum, x) => sum + x.beats, 0), sec = 60 / song.bpm * track.beatsPerBeat;
      booth.emit(booth.deck[track.deck - 1].music, stroke(booth.ctx, track.tape ??= strip(song, place(track, start)), beats * sec, m.beats * sec, end - at), 1, at);
    } else for (let s = Math.round(place(track, m.cue) * 4), t = at; t < end - .005; s++, t += 15 / song.bpm) for (const e of notes(song, s)) booth.hit(track.deck, e, t, end);
  }
}

// Starts what both decks play on one sixteenth of the mix. songs: the track of tracks.json for each entry in score.tracks.
export function sixteenth(booth, score, songs, step, timeOf) {
  const beat = step / 4;
  score.tracks.forEach((t, i) => {
    if (beat < t.fromBeat) played(booth, score, t, songs[i], beat, timeOf);
    if (beat < t.fromBeat || beat >= t.toBeat - .001) return;
    const s = Math.round(songBeat(score, t, beat) * 4), late = s % 2 ? SWING[songs[i].id] ?? 0 : 0;
    for (const e of notes(songs[i], s)) booth.hit(t.deck, e, timeOf(beat + late / 4));
  });
}
