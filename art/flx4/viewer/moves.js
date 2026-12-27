// Sample moves that prove the parts can be driven by data. Times are seconds, values are the same 0..1 as setControl.
const mixed = { 'ch1.fader': 1, 'ch2.fader': 1, 'ch1.eq_low': .5, 'ch2.eq_low': .5, 'ch1.cfx': .5, 'ch2.cfx': .5, crossfader: .5 };
const scratch = [];
for (let i = 0; i < 8; i++) scratch.push({ at: 1.8 + i * .42, dur: .38, to: { 'deck1.jog': i % 2 ? -.09 : .09 }, ...(i === 0 && { say: 'Push forward and pull back by the same amount, in time with the beat. The crossfader stays open.' }) });
export const MOVES = [
  { name: 'Bass swap', view: 'mixer', from: { ...mixed, 'ch2.fader': 0 }, steps: [
    { at: .3, dur: 1.2, to: { 'ch2.eq_low': 0 }, say: 'Cut the bass on the incoming track before anyone hears it.' },
    { at: 2.4, dur: 2.4, to: { 'ch2.fader': 1 }, say: 'Bring channel 2 up. Two tracks play, with only one bass line.' },
    { at: 5.6, dur: .7, to: { 'ch1.eq_low': 0, 'ch2.eq_low': .5 }, say: 'On the first beat of a phrase, swap the bass in one motion.' },
    { at: 7.6, dur: 2.4, to: { 'ch1.fader': 0 }, say: 'Fade channel 1 out. Channel 2 carries the floor.' }] },
  { name: 'Filter fade', view: 'mixer', from: { ...mixed, 'ch2.fader': 0 }, steps: [
    { at: .3, dur: 3, to: { 'ch1.cfx': .92 }, say: 'Turn CFX to the right. The high pass filter thins out track 1.' },
    { at: 2.6, dur: 2.2, to: { 'ch2.fader': 1 }, say: 'Raise channel 2 while track 1 gets thinner.', show: ['ch1.cfx', 'ch2.fader'] },
    { at: 5.4, dur: 1.4, to: { 'ch1.fader': 0 }, say: 'Take channel 1 out.' },
    { at: 7.2, dur: .8, to: { 'ch1.cfx': .5 }, say: 'Set CFX back to the centre click for the next track.' }] },
  { name: 'Echo out', view: 'mixer', from: { ...mixed, 'ch2.fader': 0, 'fx.channel': 0, 'fx.depth': .3 }, lights: { 'fx.on': false }, steps: [
    { at: .3, dur: 1.1, to: { 'fx.depth': .65 }, show: ['fx.channel', 'fx.depth'], say: 'With echo selected and sent to channel 1, set the depth.' },
    { at: 2.4, dur: .35, to: { 'fx.on': 1 }, lights: { 'fx.on': true }, say: 'Switch Beat FX on at the last beat of the phrase.' },
    { at: 3.3, dur: .5, to: { 'ch1.fader': 0 }, say: 'Drop channel 1. The echo keeps ringing and fades by itself.' },
    { at: 4.6, dur: .5, to: { 'ch2.fader': 1 }, say: 'Bring channel 2 in under the tail.' },
    { at: 7, dur: .35, to: { 'fx.on': 1 }, lights: { 'fx.on': false }, say: 'Switch the effect off.' }] },
  { name: 'Loop roll', view: 'deck1', from: mixed, steps: [
    { at: .3, dur: .35, to: { 'deck1.loop_4beat': 1 }, say: 'Catch a 4 beat loop.' },
    { at: 2.6, dur: .3, to: { 'deck1.loop_half': 1 }, say: 'Halve it to 2 beats. The tension builds.' },
    { at: 4, dur: .3, to: { 'deck1.loop_half': 1 }, say: 'Halve it again to 1 beat.' },
    { at: 5.6, dur: .35, to: { 'deck1.loop_4beat': 1 }, say: 'Leave the loop on the drop.' }] },
  { name: 'Baby scratch', view: 'deck1', from: mixed, steps: [
    { at: .2, dur: .3, to: { 'deck1.pad1': 1 }, say: 'Jump to a hot cue on a short, clean sound.' }, ...scratch,
    { at: 5.6, dur: .3, to: { 'deck1.pad1': 1 }, say: 'Hit the cue again to land back on the beat.' }] },
];
