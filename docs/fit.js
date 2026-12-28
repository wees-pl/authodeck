// The planner's rules for tempo, key and voices, with everything else equal. The same as Planner.cs, and tests/fit.mjs compares the two.
const MAJOR = ['B', 'G flat', 'D flat', 'A flat', 'E flat', 'B flat', 'F', 'C', 'G', 'D', 'A', 'E'], MINOR = ['A flat', 'E flat', 'B flat', 'F', 'C', 'G', 'D', 'A', 'E', 'B', 'G flat', 'D flat'];
export const KEYS = [...MINOR].sort().map(k => `${k} minor`).concat([...MAJOR].sort().map(k => `${k} major`));
export const MAX_STRETCH = .08;

export function keySteps(a, b) {
  const place = k => { const major = k.endsWith('major'); return [(major ? MAJOR : MINOR).indexOf(k.replace(/ (major|minor)$/, '')), major]; };
  const [na, ma] = place(a), [nb, mb] = place(b);
  return Math.min((na - nb + 12) % 12, (nb - na + 12) % 12) + (ma === mb || na === nb ? 0 : 1);
}
export function tempoFit(a, b) {
  const all = [1, 2, .5].map(ratio => ({ ratio, stretch: a * ratio / b - 1 })), weight = x => Math.abs(x.stretch) + (x.ratio === 1 ? 0 : .01);
  return all.reduce((best, x) => weight(x) < weight(best) ? x : best);
}
const clamp = (x, a, b) => Math.min(b, Math.max(a, x));
const TRICKS = [['long-bass-swap', 64, 0], ['bass-swap', 32, 1.5], ['quick-swap', 16, 3], ['echo-out', 0, 7], ['loop-build', 0, 7.5], ['clean-cut', 0, 8.5], ['vocal-loop-drop', 32, 3], ['drop-swap', 32, 3], ['reverb-wash', 32, 3.5], ['voice-over-beat', 32, 2.5], ['new-voice-first', 32, 2.5]];

// Cost of each transition, or null where the tempos cannot be matched. The lowest one wins.
export function costs({ a, b, keyA, keyB, voiceA, voiceB }) {
  const { ratio, stretch } = tempoFit(a, b), key = keySteps(keyA, keyB), v1 = voiceA ? 1 : 0, v2 = voiceB ? 1 : 0;
  return TRICKS.map(([trick, overlap, basis]) => {
    if (overlap && Math.abs(stretch) > MAX_STRETCH) return { trick, overlap, cost: null };
    const drop = trick === 'vocal-loop-drop' || trick === 'drop-swap' || trick === 'reverb-wash';
    let cost = basis, clash = 0;
    if (trick === 'echo-out') cost += 2 * v1;
    if (trick === 'vocal-loop-drop') cost += 5 * Math.max(0, .6 - v1) / .6;
    if (trick === 'drop-swap' || trick === 'reverb-wash') cost += 5 * v1;
    const alone = trick === 'voice-over-beat' ? [v1, v2] : trick === 'new-voice-first' ? [v2, v1] : null; // the voice that sings, and the one that must not
    if (alone) cost += 10 * Math.max(0, .7 - alone[0]) / .7 + 10 * Math.max(0, alone[1] - .1) + 4 * clamp(key - 1, 0, 3);
    if (drop) cost += 4.8 + (trick === 'reverb-wash' ? 5 * v2 : 0); // no real drop to land on
    if (overlap) {
      for (let i = 0; i < overlap; i++) {
        const [one, two] = alone ? [1, i ? 1 : 0] : drop ? [1, Math.min(1, i / 8)] : [clamp((overlap - i) / (overlap * 3 / 8), 0, 1), clamp(i / (overlap / 4), 0, 1)];
        clash += v1 * v2 * Math.min(1, 1.5 * Math.min(one, two));
      }
      cost += Math.abs(stretch) * 40 + .06 * overlap * clamp(key - 1, 0, 3) + (ratio === 1 ? 0 : .5);
      cost += drop || alone ? clash * .8 : Math.min(clash * .8, clash * .3 + 1);
    }
    return { trick, overlap, cost };
  });
}
