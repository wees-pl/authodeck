// Compares the page's rules in docs/fit.js with the answers of Planner.cs in tests/fit.json. Run: node tests/fit.mjs
import { readFileSync } from 'node:fs';
import { costs } from '../docs/fit.js';
const cases = JSON.parse(readFileSync(new URL('fit.json', import.meta.url))); let wrong = 0;
for (const c of cases) {
  const best = costs(c).filter(x => x.cost !== null).reduce((a, b) => b.cost < a.cost ? b : a);
  if (best.trick !== c.trick || Math.abs(best.cost - c.cost) > 1e-4) { wrong++; console.log(`${c.b} BPM, ${c.keyB}, voices ${c.voiceA}/${c.voiceB}: page ${best.trick} ${best.cost.toFixed(3)}, planner ${c.trick} ${c.cost}`); }
}
console.log(wrong ? `${wrong} of ${cases.length} differ.` : `All ${cases.length} cases agree.`); process.exitCode = wrong ? 1 : 0;
