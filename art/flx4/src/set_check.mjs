// Checks the live page with a stand-in player: node src/set_check.mjs [score.json]   (no file: a made-up five track set)
import { chromium } from 'playwright-core'; import http from 'http'; import fs from 'fs';
let score;
if (process.argv[2]) score = JSON.parse(fs.readFileSync(process.argv[2], 'utf8'));
else {
  const names = ['Alpha - One', 'Beta - Two with a very long name that goes on', 'Gamma - <b>Three</b>', 'Delta - Four', 'Echo - Five'], bpm = [124, 126, 100, 102, 128], tracks = [], transitions = [], moves = [];
  names.forEach((name, i) => tracks.push({ deck: i % 2 + 1, audiusId: 'x' + i, name, bpm: bpm[i], startSeconds: 10, fromBeat: i * 176, toBeat: i < 4 ? i * 176 + 240 : 960, beatsPerBeat: 1 }));
  const start = { 'ch1.fader': 1, 'ch2.fader': 0, 'ch1.eq_low': .5, 'ch2.eq_low': .5, 'fx.channel': 0, 'fx.on': 0, 'fx.depth': .7 };
  for (let i = 0; i < 4; i++) { const e = (i + 1) * 176, o = i % 2 + 1, n = 3 - o; transitions.push({ trick: i === 2 ? 'echo-out' : 'bass-swap', enter: e, swap: e + 32, gone: e + 64, from: i, to: i + 1, reason: `Reason ${i + 1}.` });
    const m = (control, beat, length, from, to, say) => moves.push({ control, beat, length, from, to, say });
    m(`ch${n}.eq_low`, e - 8, 2, .5, 0, 'Cut the new bass.'); m(`ch${n}.fader`, e, 16, 0, 1, `Bring deck ${n} up.`); m(`ch${o}.eq_low`, e + 31, 1, .5, 0, 'Swap: old bass out...'); m(`ch${n}.eq_low`, e + 31, 1, 0, .5, '...new bass in.'); m(`ch${o}.fader`, e + 40, 24, 1, 0, 'Fade the old track out.');
    if (i === 2) { m('fx.on', e + 38, .5, 0, 1, 'Echo on.'); m('fx.on', e + 64, .5, 0, 1, 'Echo off.'); } m('fx.channel', e + 70, 1, o === 1 ? 0 : .5, n === 1 ? 0 : .5, ''); m(`ch${o}.eq_low`, e + 72, 1, 0, .5, ''); }
  score = { trick: 'bass-swap', bpm: 124, beats: 960, enter: 176, swap: 208, gone: 240, deck1: tracks[0], deck2: tracks[1], tempo: [{ beat: 0, bpm: 124 }, { beat: 960, bpm: 128 }], start, moves, reason: 'First', tracks, transitions };
}
let beat = 0, playing = false; const seeks = [];
const srv = http.createServer((q, r) => { const u = new URL(q.url, 'http://x');
  if (u.pathname === '/') { r.setHeader('content-type', 'text/html'); r.end(fs.readFileSync('dist/live.html')); } else if (u.pathname === '/score') r.end(JSON.stringify(score));
  else if (u.pathname === '/events') { r.setHeader('content-type', 'text/event-stream'); const t = setInterval(() => r.write(`data: ${JSON.stringify({ id: 'a', beat, playing })}\n\n`), 50); q.on('close', () => clearInterval(t)); }
  else { if (u.pathname === '/seek') { beat = +u.searchParams.get('beat'); seeks.push(beat); } else playing = u.pathname === '/play'; r.statusCode = 204; r.end(); } }).listen(0);
const b = await chromium.launch({ executablePath: '/usr/bin/google-chrome', args: ['--no-sandbox', '--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist'] });
const p = await b.newPage({ viewport: { width: 1280, height: 800 } }); p.on('pageerror', (e) => console.log('ERR', e.message)); p.on('console', (m) => m.type() === 'error' && console.log('[page]', m.text()));
await p.addInitScript(() => { window.__manual = true; }); await p.goto(`http://localhost:${srv.address().port}/`); await p.waitForFunction(() => window.live?.score, null, { timeout: 40000 });
await p.evaluate(() => { live.room.renderer.render = ((f) => function (...a) { if (window.draw) f.apply(this, a); })(live.room.renderer.render); setInterval(() => step(.016), 16); });
const snap = async (n) => { await p.evaluate(() => { window.draw = true; live.room.redraw(); step(0); window.draw = false; }); await p.screenshot({ path: `/tmp/set_${n}.png` }); };
const T = score.transitions || [], pts = [0, ...T.flatMap((t) => [t.enter - 10, (t.enter + t.swap) / 2, t.gone + 25])]; if (!T.length) pts.push(40, 65, 100);
const state = () => p.evaluate(() => { live.rig; const g = (i) => document.getElementById(i), k = (c) => live.rig.get(c); return [live.beat.toFixed(0), g('d1').innerText.replace(/\n/g, ' | '), g('d2').innerText.replace(/\n/g, ' | '), 'PLAY ' + [1, 2].filter((n) => k(`deck${n}.play`).lit), 'fx ' + k('fx.channel').value + (k('fx.on').lit ? ' on' : ''), g('why').textContent.slice(0, 60), g('say').textContent, g('next').textContent].join(' ~ '); });
for (const x of pts) { beat = x; await p.waitForTimeout(160); console.log(await state()); }
if (T.length > 1) {
  beat = T[1].enter + 20; await p.waitForTimeout(160); await snap('mid'); await p.click('#over button:last-of-type'); await p.waitForTimeout(200); console.log('jump', seeks.at(-1), 'expected', T.at(-1).enter - 16);
  const h = await p.evaluate(() => [document.getElementById('head').getBoundingClientRect().left, document.getElementById('time').getBoundingClientRect().top]); await p.mouse.click(h[0] + 100, h[1] + 30); await p.waitForTimeout(200); console.log('click 100 px ahead', (seeks.at(-1) - seeks.at(-2)).toFixed(1), 'expected', (100 / (1232 / 160)).toFixed(1));
  beat = score.beats; await p.waitForTimeout(200); await p.setViewportSize({ width: 420, height: 800 }); await p.waitForTimeout(300); await snap('phone'); console.log('width', await p.evaluate(() => document.documentElement.scrollWidth));
} else { beat = 64; await p.waitForTimeout(200); await snap('pair'); }
await b.close(); srv.closeAllConnections(); srv.close();
