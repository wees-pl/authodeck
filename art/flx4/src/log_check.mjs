// Checks the actions log and the timeline tips: node src/log_check.mjs score.json
import { chromium } from 'playwright-core'; import http from 'http'; import fs from 'fs'; import assert from 'assert';
const score = JSON.parse(fs.readFileSync(process.argv[2], 'utf8')), tag = process.argv[3] || 'set'; let beat = 0, playing = false; const seeks = [], set = score.beats > 200;
const srv = http.createServer((q, r) => { const u = new URL(q.url, 'http://x');
  if (u.pathname === '/') { r.setHeader('content-type', 'text/html'); r.end(fs.readFileSync('dist/live.html')); } else if (u.pathname === '/score') r.end(JSON.stringify(score));
  else if (u.pathname === '/events') { r.setHeader('content-type', 'text/event-stream'); const t = setInterval(() => r.write(`data: ${JSON.stringify({ id: 'a', beat, playing })}\n\n`), 50); q.on('close', () => clearInterval(t)); }
  else { if (u.pathname === '/seek') seeks.push(beat = +u.searchParams.get('beat')); r.statusCode = 204; r.end(); } }).listen(0);
const b = await chromium.launch({ executablePath: '/usr/bin/google-chrome', args: ['--no-sandbox', '--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist'] });
const errors = [], open = async (o) => { const p = await b.newPage(o); p.on('pageerror', (e) => errors.push(e.message)); await p.addInitScript(() => { window.__manual = true; }); await p.goto(`http://localhost:${srv.address().port}/`); await p.waitForFunction(() => window.live?.score, null, { timeout: 60000 });
  await p.evaluate(() => { live.room.renderer.render = ((f) => function (...a) { if (window.draw) f.apply(this, a); })(live.room.renderer.render); setInterval(() => step(.016), 16); }); return p; };
const snap = async (p, n) => { await p.evaluate(() => { window.draw = true; live.room.redraw(); step(0); window.draw = false; }); await p.screenshot({ path: `/tmp/log_${tag}_${n}.png` }); };
const beats = [...new Set(score.moves.map((m) => m.beat))].sort((x, y) => x - y);
let p = await open({ viewport: { width: 1280, height: 800 } });
assert(!await p.isVisible('#log'), 'hidden at start'); await p.click('#logb'); assert(await p.isVisible('#log'));
assert.equal(await p.locator('#list button').count(), beats.length); assert.equal(await p.locator('#list .act').count(), score.moves.length);
console.log(await p.locator('#list').innerText());
const k = Math.floor(beats.length * .7); await p.locator('#list button').nth(k).click(); await p.waitForTimeout(200); assert.equal(seeks.at(-1), beats[k]); assert.equal(await p.locator('#list [aria-current]').count(), 1);
await p.mouse.move(300, 200); await p.evaluate(() => document.activeElement.blur());
for (const i of [beats.length - 1, 0, k]) { beat = beats[i]; await p.waitForTimeout(200); assert(await p.evaluate(() => { const r = document.querySelector('#list [aria-current]').getBoundingClientRect(), l = document.getElementById('list').getBoundingClientRect(); return r.top >= l.top && r.bottom <= l.bottom; }), 'current row in sight'); }
await snap(p, 'open');
// Every dotted line has a tip that names its actions and stays on the page; clicking it goes exactly there.
const says = (at) => score.moves.filter((m) => m.beat === at && m.say).map((m) => m.say); let n = 0;
for (const at of beats) {
  beat = Math.max(0, at - 3); await p.waitForTimeout(110); const x = await p.evaluate((a) => { const t = document.getElementById('time').getBoundingClientRect(), span = live.score.beats > 200 ? 160 : live.score.beats, w = t.width / span; return t.left + (a - Math.max(0, Math.min(live.score.beats - span, live.beat - span / 3))) * w; }, at);
  const y = (await p.locator('#time').boundingBox()).y + 30; await p.mouse.move(x, y); const text = await p.locator('#tip').innerText(), box = await p.locator('#tip').boundingBox();
  for (const s of says(at)) assert(text.includes(s), `${at}: ${text}`); assert(box.x >= 0 && box.x + box.width <= 1280 && box.y >= 0); if (at === beats[k]) await snap(p, 'tip'); await p.mouse.down(); await p.mouse.up(); assert.equal(seeks.at(-1), at); n++;
}
console.log('tips checked', n); await p.mouse.move(300, 200); assert(!await p.isVisible('#tip'), 'tip goes away');
await p.click('#logb'); assert(!await p.isVisible('#log')); await snap(p, 'closed'); await p.close();
p = await open({ viewport: { width: 390, height: 780 }, hasTouch: true, isMobile: true }); beat = beats[k]; await p.waitForTimeout(200);
const hb = await p.locator('#head').boundingBox(); await p.touchscreen.tap(hb.x + 3, hb.y + 30); await p.waitForTimeout(150); assert(await p.isVisible('#tip'), 'tap shows tip'); await snap(p, 'phonetip');
await p.tap('#logb'); await p.waitForTimeout(100); await snap(p, 'phone'); console.log('phone width', await p.evaluate(() => document.documentElement.scrollWidth)); assert.deepEqual(errors, []); console.log('all good');
await b.close(); srv.closeAllConnections(); srv.close();
