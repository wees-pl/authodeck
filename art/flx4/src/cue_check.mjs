// Checks the CUE, PLAY and pad mode lamps, also while a person practises: node src/cue_check.mjs <deck index.html> <score from /score> [picture.png]
import { chromium } from 'playwright-core'; import http from 'http'; import fs from 'fs';
const page = process.argv[2], score = JSON.parse(fs.readFileSync(process.argv[3], 'utf8')); let beat = 0, practise = false, hands = null, errors = 0, wrong = 0;
const srv = http.createServer((q, r) => { const p = new URL(q.url, 'http://x').pathname; const push = (f) => { r.setHeader('content-type', 'text/event-stream'); const t = setInterval(() => { const d = f(); if (d) r.write(`data: ${JSON.stringify(d)}\n\n`); }, 40); q.on('close', () => clearInterval(t)); };
  if (p === '/') { r.setHeader('content-type', 'text/html'); r.end(fs.readFileSync(page)); } else if (p === '/score') r.end(JSON.stringify(score)); else if (p === '/events') push(() => ({ id: 'a', beat, playing: false, practise })); else if (p === '/hands') push(() => hands); else { r.statusCode = 204; r.end(); } }).listen(0);
const b = await chromium.launch({ executablePath: process.env.CHROME || '/usr/bin/google-chrome', args: ['--no-sandbox', '--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist'] });
const p = await b.newPage({ viewport: { width: 1280, height: 800 } }); p.on('pageerror', (e) => { errors++; console.log('ERR', e.message); });
await p.goto(`http://localhost:${srv.address().port}/`); await p.waitForFunction(() => window.live?.score, null, { timeout: 40000 });
const lit = () => p.evaluate(() => Object.fromEntries([...live.rig.controls.values()].filter((c) => c.hasLight).map((c) => [c.id, c.lit])));
const at = async (x) => { beat = x; await p.waitForFunction((x) => Math.abs(live.beat - x) < .01, x); await p.waitForTimeout(150); return lit(); };
const expect = (name, got, want) => { if (got !== want) { wrong++; console.log('WRONG', beat.toFixed(1), name, got); } };
let looks = 0; const beats = [...new Set([...score.tracks.flatMap((t) => [t.fromBeat - 4, t.fromBeat + 1, t.toBeat - 1, t.toBeat + 1]), ...score.lamps.filter((l) => l.control.includes('mode_')).map((l) => l.beat + .3)])].filter((x) => x >= 0 && x <= score.beats).sort((a, c) => a - c);
const all = {}; for (const x of beats) {
  const l = all[x] = await at(x); looks++;
  for (const c of ['ch1.cue', 'ch2.cue', 'master.cue']) expect(c, l[c], false);
  for (const n of [1, 2]) {
    const mine = score.tracks.filter((t) => t.deck === n), now = mine.find((t) => x >= t.fromBeat && x < t.toBeat), stop = now && score.moves.some((m) => m.control === `deck${n}.play` && m.beat >= now.fromBeat && m.beat <= x);
    expect(`deck${n}.cue`, l[`deck${n}.cue`], !now && mine.some((t) => t.fromBeat > x)); expect(`deck${n}.play`, l[`deck${n}.play`], !!now && !stop);
    const modes = Object.keys(l).filter((c) => c.startsWith(`deck${n}.mode_`) && l[c]); if (modes.length !== 1) { wrong++; console.log('WRONG', x, 'modes', modes); }
  }
}
// The same moments after a person has pressed every button once: the lamps must not freeze.
practise = true; hands = Object.fromEntries(Object.keys(all[beats[0]]).map((c) => [c, 0])); await p.waitForFunction(() => Object.keys(live.hands).length > 10, null, { timeout: 5000 }).catch(() => { wrong++; console.log('WRONG no practice mode'); });
for (const x of beats) { const l = await at(x); looks++; for (const c in l) if (!/loop_(in|out)|fx\.on/.test(c)) expect(`practising ${c}`, l[c], all[x][c]); }
if (process.argv[4]) await p.screenshot({ path: process.argv[4] });
console.log(looks, 'looks,', wrong, 'wrong,', errors, 'page errors'); await b.close(); srv.close(); process.exit(wrong || errors ? 1 : 0);
