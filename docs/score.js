// Reads a mix score at any beat. Pure functions, so seeking works in both directions. Same rules as MixScore.ValueAt in C#.
const byBeat = (a, b) => a.beat - b.beat;
export class Score {
  constructor(s) {
    Object.assign(this, s); this.start = s.start || {}; 
    // A jog move without a number of beats is a spinback: the hand throws the record back.
    this.moves = (s.moves || []).map((m) => m.control.endsWith('.jog') && m.beats == null ? { ...m, to: m.from - Math.abs(m.to - m.from) } : m); this.lamps = [...(s.lamps || [])].sort(byBeat);
    this.tempo = s.tempo?.length ? [...s.tempo].sort(byBeat) : [{ beat: 0, bpm: s.bpm }];
    // A set lists its tracks and transitions. A single mix gets the same shape from deck1 and deck2.
    this.tracks = s.tracks?.length ? s.tracks : [1, 2].filter((n) => s['deck' + n]).map((n) => ({ fromBeat: 0, toBeat: s.beats, ...s['deck' + n], deck: n }));
    this.transitions = s.transitions?.length ? s.transitions : [{ trick: s.trick, enter: s.enter ?? s.deck2?.fromBeat ?? 0, swap: s.swap ?? s.deck2?.fromBeat ?? 0, gone: s.gone ?? s.deck1?.toBeat ?? s.beats, from: 0, to: 1, reason: s.reason }];
    this.controls = [...new Set([...Object.keys(this.start), ...this.moves.map((m) => m.control), ...this.lamps.map((l) => l.control)])];
    const groups = new Map();
    for (const m of [...this.moves].sort(byBeat)) { const g = groups.get(m.beat) || { beat: m.beat, end: 0, says: [], ids: [], moves: [] }; g.moves.push(m); g.end = Math.max(g.end, m.beat + m.length); if (m.say && !g.says.includes(m.say)) g.says.push(m.say); if (!g.ids.includes(m.control)) g.ids.push(m.control); groups.set(m.beat, g); }
    this.cues = [...groups.values()];
  }
  valueAt(id, beat) {
    let v = this.start[id] ?? (/eq_|cfx|trim|tempo/.test(id) ? .5 : 0);     // left out: neutral
    for (const m of this.moves) { if (m.control !== id || beat < m.beat) continue; v = beat >= m.beat + m.length ? m.to : m.from + (m.to - m.from) * (beat - m.beat) / m.length; }
    return v;
  }
  // The scratch at a beat: strokes of one jog wheel with less than two beats between them, and how far the wheel goes in them.
  scratchAt(id, beat) {
    this.scratches ??= new Map();
    if (!this.scratches.has(id)) { const all = []; for (const m of this.moves.filter((x) => x.control === id).sort(byBeat)) { const g = all.at(-1), end = m.beat + m.length, lo = Math.min(m.from, m.to), hi = Math.max(m.from, m.to); if (g && m.beat - g.end < 2) { g.moves.push(m); g.end = Math.max(g.end, end); g.lo = Math.min(g.lo, lo); g.hi = Math.max(g.hi, hi); } else all.push({ beat: m.beat, end, lo, hi, home: m.from, moves: [m], spinback: m.beats == null }); } this.scratches.set(id, all); }
    const all = this.scratches.get(id); return all.find((g) => beat < g.end + 1) ?? all.at(-1);
  }
  pressed(id, beat) { return this.moves.some((m) => m.control === id && m.to > 0 && beat >= m.beat && beat < m.beat + Math.max(m.length, .25)); }
  presses(id, beat) { return this.moves.filter((m) => m.control === id && m.to > 0 && beat >= m.beat).length; }
  // Lamps that say more than "pressed": on, off, or undefined when the score has nothing about this lamp.
  lampAt(id, beat) { let at; for (const l of this.lamps) if (l.control === id && beat >= l.beat) at = l; return at && at.on && (!at.flash || this.blink(beat)); }
  // Flashing lamps change every half second, as in Mixxx's FLX4 driver.
  blink(beat) { return Math.floor(this.secondsAt(beat) * 2) % 2 === 0; }
  bpmAt(beat) {
    const t = this.tempo; let i = 0; while (i + 1 < t.length && t[i + 1].beat <= beat) i++;
    const a = t[i], b = t[i + 1]; return b && beat > a.beat ? a.bpm + (b.bpm - a.bpm) * (beat - a.beat) / (b.beat - a.beat) : a.bpm;
  }
  // Seconds for a beat: tempo is linear in beats, so each stretch integrates to a logarithm.
  secondsAt(beat) {
    const t = this.tempo; let s = 60 * Math.min(beat, t[0].beat) / t[0].bpm;
    for (let i = 0; i < t.length && t[i].beat < beat; i++) {
      const a = t[i], b = t[i + 1], to = Math.min(beat, b ? b.beat : beat), n = to - a.beat; if (n <= 0) continue;
      const k = b ? (b.bpm - a.bpm) / (b.beat - a.beat) : 0; s += 60 * (Math.abs(k) < 1e-9 ? n / a.bpm : Math.log(1 + k * n / a.bpm) / k);
    }
    return s;
  }
  running(deck, beat) { return this.tracks.some((t) => t.deck === deck && beat >= t.fromBeat && beat < t.toBeat); }
  // The track on a deck: the one playing, else the next one waiting there, else the last one it had.
  trackOn(deck, beat) { const all = this.tracks.filter((t) => t.deck === deck); return all.find((t) => beat < t.toBeat) ?? all.at(-1); }
  // The transition that is happening or comes next, else the last one.
  transitionAt(beat) { return this.transitions.find((t) => beat < Math.max(t.gone, t.swap)) ?? this.transitions.at(-1); }
  cueAt(beat) { let c = null; for (const g of this.cues) if (g.beat <= beat && g.says.length) c = g; return c; }
  nextCue(beat) { return this.cues.find((g) => g.beat > beat && g.says.length); }
  // Index of the transition an action belongs to: the one it is closest to in time. Past the last one by more than a phrase: -1.
  transitionOf(beat) {
    const far = (t) => Math.max(t.enter - beat, beat - Math.max(t.gone, t.swap), 0); let k = 0; this.transitions.forEach((t, i) => { if (far(t) < far(this.transitions[k])) k = i; });
    const last = this.transitions.at(-1); return this.tracks.length > 2 && beat > Math.max(last.gone, last.swap) + 32 ? -1 : k;
  }
  touched(beat) { const s = new Set(); for (const g of this.cues) if (beat >= g.beat && beat < g.end + 1) for (const m of this.moves) if (m.beat === g.beat && beat < m.beat + m.length + 1) s.add(m.control); return [...s]; }
}
