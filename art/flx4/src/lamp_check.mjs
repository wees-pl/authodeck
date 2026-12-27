// Checks the level lamps against a running player (start it with --deck --silent): node src/lamp_check.mjs [port]
import { chromium } from 'playwright-core'; import assert from 'assert';
const base = `http://localhost:${process.argv[2] ?? 5177}/`, b = await chromium.launch({ executablePath: '/usr/bin/google-chrome', args: ['--no-sandbox', '--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist'] });
const p = await b.newPage({ viewport: { width: 1280, height: 800 } }), errors = []; p.on('pageerror', (e) => errors.push(e.message)); await p.addInitScript(() => { window.__manual = true; });
await p.goto(base); await p.waitForFunction(() => window.live?.score, null, { timeout: 60000 }); const lamps = new Uint8Array(await (await fetch(base + 'lamps')).arrayBuffer());
await p.evaluate(() => { live.room.renderer.render = ((f) => function (...a) { if (window.draw) f.apply(this, a); })(live.room.renderer.render); window.count = () => [1, 2].map((c) => [1, 2, 3, 4, 5].filter((i) => live.rig.leds.get(`ch${c}.meter${i}`).mats[0][0].emissiveIntensity > 0).length);
  window.seen = []; let l = performance.now(); setInterval(() => { const n = performance.now(); step((n - l) / 1000); l = n; if (live.playing) seen.push([live.score.secondsAt(live.beat), ...count()]); }, 16); });
assert.deepEqual(await p.evaluate(() => count()), [0, 0], 'dark before Play'); await p.click('#go'); await p.waitForTimeout(5000);
const seek = async (beat) => { await p.evaluate((x) => fetch(`/seek?beat=${x}`, { method: 'POST' }), beat); await p.waitForTimeout(4000); }; const t = await p.evaluate(() => live.score.transitions[0]); await seek(t.enter); await seek(t.gone);
const seen = await p.evaluate(() => seen); let wrong = 0, blinks = 0, last;
for (const [s, a, c] of seen) { const i = Math.floor(s * 50) * 2; if (![0, 2, -2].some((d) => a === lamps[i + d] && c === lamps[i + d + 1])) wrong++; if (last && (a !== last[0] || c !== last[1])) blinks++; last = [a, c]; }
console.log(`${seen.length} looks, ${wrong} wrong, ${blinks} changes`); assert(wrong < seen.length * .01 && blinks > 30);
await p.evaluate(() => { window.draw = true; live.room.redraw(); step(0); window.draw = false; }); await p.screenshot({ path: '/tmp/lamps.png' });
await p.click('#go'); await p.waitForTimeout(700); assert.deepEqual(await p.evaluate(() => count()), [0, 0], 'dark after Pause'); assert.deepEqual(errors, []); console.log('all good'); await b.close();
