// Checks the live page against a running player: node src/live_check.mjs [port] [outdir]
import { chromium } from 'playwright-core'; import fs from 'fs';
const [port = 5177, out = '/tmp'] = process.argv.slice(2), base = `http://localhost:${port}/`;
const b = await chromium.launch({ executablePath: '/usr/bin/google-chrome', args: ['--no-sandbox', '--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist'] });
const p = await b.newPage({ viewport: { width: 1280, height: 800 } }); p.on('pageerror', (e) => console.log('ERR', e.message)); p.on('console', (m) => m.type() === 'error' && console.log('[page]', m.text()));
await p.addInitScript(() => { window.__manual = true; });
await p.goto(base); await p.waitForFunction(() => window.live?.score, null, { timeout: 40000 });
await p.evaluate(() => { live.room.renderer.render = ((f) => function (...a) { if (window.draw) f.apply(this, a); })(live.room.renderer.render); let l = performance.now(); window.log = []; setInterval(() => { const n = performance.now(); step((n - l) / 1000); l = n; if (live.playing) log.push([Date.now(), live.beat]); }, 16); });
const snap = async (n) => { await p.evaluate(() => { window.draw = true; live.room.redraw(); step(0); window.draw = false; }); await p.screenshot({ path: `${out}/l_${n}.png` }); };
const vals = () => p.evaluate(() => `beat ${live.beat.toFixed(1)} ` + ['ch1.fader', 'ch2.fader', 'ch1.eq_low', 'ch2.eq_low'].map((c) => `${c} ${live.rig.get(c).value.toFixed(2)}`).join(', '));
await snap('ready'); await p.click('#go'); await p.waitForTimeout(12000); fs.writeFileSync(`${out}/log.json`, JSON.stringify(await p.evaluate(() => log)));
console.log('playing', await vals());
const box = await p.locator('#time').boundingBox(), seek = async (f) => { await p.mouse.click(box.x + box.width * f, box.y + 40); await p.waitForTimeout(700); };
await seek(.497); console.log('swap   ', await vals()); await snap('swap'); await seek(.7); console.log('late   ', await vals()); await seek(.05); console.log('back   ', await vals());
await p.click('#go'); await p.waitForTimeout(500); const a = await vals(); await p.waitForTimeout(800); console.log('paused holds', a === await vals(), await p.textContent('#go'));
await p.click('#go'); await seek(.985); await p.waitForTimeout(2500); console.log('end', await vals(), await p.textContent('#go')); await p.click('#go'); await p.waitForTimeout(700); console.log('again', await vals());
for (const [n, o] of [['foreign origin', { method: 'POST', headers: { origin: 'https://evil.example' } }], ['no origin', { method: 'POST' }]]) console.log(n, (await fetch(base + 'play', o)).status);
await b.close();
