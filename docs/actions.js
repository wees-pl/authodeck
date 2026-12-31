// Puts the moves of a mix into words: which control, on which channel, from where to where. Used by the actions log and the timeline tip.
const EQ = { eq_hi: 'HI knob', eq_mid: 'MID knob', eq_low: 'LOW knob', trim: 'TRIM knob', cfx: 'CFX knob', fader: 'fader', cue: 'headphone CUE button' };
const DECK = { loop_4beat: '4 BEAT/EXIT button', loop_half: '1/2X loop button', loop_double: '2X loop button', loop_in: 'loop IN button', loop_out: 'loop OUT button', tempo: 'TEMPO slider', play: 'PLAY/PAUSE button', cue: 'CUE button', sync: 'BEAT SYNC button', jog: 'jog wheel' };
const near = (v, to) => Math.abs(v - to) < .005, pc = (v) => `${Math.round(v * 100)}%`;
// Which deck a control belongs to: 1, 2, or 0 for the shared ones.
export const deckOf = (id) => +(/^(?:deck|ch)([12])\./.exec(id)?.[1] ?? 0);
export function controlName(id, label = id) {
  const [, side, n, what] = /^(deck|ch)([12])\.(.+)$/.exec(id) || [];
  if (!side) return id === 'fx.channel' ? 'Beat FX channel switch' : label;
  return `${side === 'ch' ? 'Channel' : 'Deck'} ${n} ${(side === 'ch' ? EQ : DECK)[what] ?? label}`;
}
export function place(id, v) {
  if (id === 'fx.channel') return near(v, 0) ? 'channel 1' : near(v, .5) ? 'channel 2' : 'both channels';
  if (id === 'crossfader') return near(v, 0) ? 'left' : near(v, 1) ? 'right' : near(v, .5) ? 'middle' : pc(v);
  if (near(v, .5) && /eq_|cfx|trim|tempo/.test(id)) return 'middle';
  if (/fader$/.test(id)) return near(v, 0) ? 'closed' : near(v, 1) ? 'open' : pc(v);
  if (/tempo$/.test(id)) return v > .5 ? `${pc((v - .5) * 2)} toward faster` : `${pc((.5 - v) * 2)} toward slower`;
  return near(v, 0) ? 'minimum' : near(v, 1) ? 'maximum' : pc(v);
}
export function handling(m, control) {
  const name = controlName(m.control, control?.label), beats = +m.length.toFixed(1);
  if (control?.kind === 'button') return `${name}: press`;
  return `${name}: ${place(m.control, m.from)} to ${place(m.control, m.to)}${beats > 1 ? ` over ${beats} beats` : ''}`;
}
