// Plays lessons of the running desktop app with the keyboard, and checks the view: node src/keys_check.mjs [outdir] [place]
import { chromium } from 'playwright-core'; import fs from 'fs';
const [out = '/tmp', place = '5'] = process.argv.slice(2), base = 'http://localhost:5190/';
const exe = ['/usr/bin/google-chrome', '/opt/pw-browsers/chromium/chrome-linux/chrome', ...fs.readdirSync('/opt/pw-browsers').flatMap((d) => [`/opt/pw-browsers/${d}/chrome-linux/chrome`, `/opt/pw-browsers/${d}/chrome-linux64/chrome`])].find((f) => fs.existsSync(f));
const b = await chromium.launch({ executablePath: exe, args: ['--no-sandbox', '--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist'] });
const p = await b.newPage({ viewport: { width: 1440, height: 900 } }); p.on('pageerror', (e) => console.log('ERR', e.message)); p.on('console', (m) => (m.type() === 'error' || m.text().startsWith('POST')) && console.log('[page]', m.text()));
await p.addInitScript(() => { window.__manual = true; if (window === top) { new EventSource('/app/events').onmessage = (e) => { window.state = JSON.parse(e.data); }; window.post = (a, d) => fetch(a, { method: 'POST', body: JSON.stringify(d) }).then(async (r) => { if (!r.ok) console.log('POST', a, r.status, await r.text()); }); } });
if (process.env.FRESH) { // take the pages from the sources, not from the running app
  const ui = '../../dev/AuthoDeckApp/ui/'; await p.route('**/deck', (r) => r.fulfill({ contentType: 'text/html', body: fs.readFileSync('dist/live.html', 'utf8').replace(/<\/head>/, '<link rel="stylesheet" href="/deck.css"></head>') }));
  for (const n of ['app.js', 'app.css', 'deck.css']) await p.route('**/' + n, (r) => r.fulfill({ contentType: n.endsWith('js') ? 'text/javascript' : 'text/css', body: fs.readFileSync(ui + n, 'utf8') }));
}
await p.goto(base); const f = () => p.frames().find((x) => x.url().includes('/deck'));
for (let i = 0; i < 60 && !(f() && await f().evaluate(() => !!window.live?.score).catch(() => 0)); i++) await p.waitForTimeout(500);
await f().evaluate(() => { const r = live.room.renderer, o = r.render; r.render = function (...a) { if (window.draw) o.apply(r, a); }; let l = performance.now(); setInterval(() => { const n = performance.now(); step((n - l) / 1000); l = n; }, 16); });
const snap = async (n) => { await f().evaluate(() => { window.draw = true; live.room.redraw(); step(0); window.draw = false; }); await p.screenshot({ path: `${out}/${n}.png` }); };
const state = () => p.evaluate(() => { const l = state.lesson; return l && { speed: l.speed, stops: l.stops, practise: l.practise, waiting: l.waiting, steps: l.steps.map((s) => [s.beat, s.says, s.result?.score ?? null]) }; });
const beat = () => f().evaluate(() => +live.beat.toFixed(2)), post = (a, d = {}) => p.evaluate(([a, d]) => post(a, d), [a, d]);
const only = process.argv[4], look = () => f().evaluate(() => live.room.camera.position.toArray().map((x) => +x.toFixed(2)).join()), wait = (ms) => p.waitForTimeout(ms);
if (!only || only === 'view') {
  const box = await p.locator('iframe').boundingBox(), turn = async () => { await p.mouse.move(box.x + 60, box.y + 440); await p.mouse.down(); await p.mouse.move(box.x + 200, box.y + 380, { steps: 6 }); await p.mouse.up(); await wait(900); };
  await turn(); const set = await look(); await post('/app/learn', { place: +place }); await post('/app/practise', { on: true }); await wait(2000); const start = await look();
  for (const x of [.2, .6, .9, .1]) { await f().locator('#time').click({ position: { x: 900 * x, y: 40 } }); await wait(700); } console.log('after clicks on the timeline, same view:', start === await look());
  await turn(); console.log('locked, same view after a drag:', start === await look(), await f().locator('#lock').textContent()); await f().locator('#lock').click(); await turn(); console.log('open, view turns:', start !== await look()); await snap('v-turned'); await f().locator('#lock').click();
  await p.click('#leave'); await wait(1800); console.log('back in the set, same view:', set === await look(), set, 'lock hidden', await f().locator('#lock').isHidden()); await f().locator('[data-v=front]').click(); await wait(1200); await snap('v-front'); console.log('practice view', start === await look(), start, await look());
}
if (!only || only === 'keys') for (const at of place.split(',')) {
  await post('/app/lesson-stops', { on: false }); await post('/app/learn', { place: +at }); await wait(500); await post('/app/lesson-speed', { speed: +(process.env.SPEED ?? 1) }); await post('/app/practise', { on: false }); await wait(800);
  await f().evaluate((WRONG) => { clearInterval(window.bot); const done = new Set(), K = [['W', 'S'], ['E', 'D'], ['T', 'G'], ['Y', 'H'], ['I', 'K'], ['O', 'L']], s = live.score, state = { speed: +parent.state.lesson.speed }; window.lost = []; window.wrong = WRONG;
    window.bot = setInterval(() => { s.moves.forEach((m, n) => { const slide = /fader|trim|eq_|cfx|tempo|depth|fx.channel/.test(m.control); if (done.has(n) || s.lesson.helps.includes(m.control) || live.beat < m.beat - .05 || !live.rig.controls.has(m.control) || slide && Math.abs(m.to - m.from) < .01) return; done.add(n); const i = live.slots.indexOf(m.control); if (i < 0) { lost.push(m.control + '@' + m.beat); return; }
      const up = slide ? m.to > m.from : /jog/.test(m.control) && (m.beats > 0) !== !!window.wrong, code = 'Key' + K[i][up ? 0 : 1]; live.key({ code }, true); setTimeout(() => live.key({ code }, false), m.length > .25 ? m.length * 60000 / s.bpmAt(m.beat) / state.speed + 60 : 50); }); }, 10); }, !!process.env.WRONG);
  await p.click('#ltitle', { timeout: 4000 }); await p.keyboard.press('Space'); const end = await f().evaluate(() => live.score.secondsAt(live.score.beats)) / +(process.env.SPEED ?? 1), most = []; let peak = 0;
  for (let t = 0; t < end + 1.5; t += .4) { await wait(400); const n = await f().evaluate(() => live.slots.filter(Boolean).length); if (n > peak) { peak = n; if (process.argv[5]) await snap('k-' + at); } }
  console.log('lesson', at, 'cards at once', peak, 'without a card', JSON.stringify(await f().evaluate(() => lost)), JSON.stringify(await p.evaluate(() => state.lesson.steps.map((s) => +(s.result?.score ?? -1).toFixed(2)))), JSON.stringify(await p.evaluate(() => state.lesson.steps.flatMap((s) => s.result?.parts.filter((q) => q.score < .85) ?? []))).slice(0, 700));
}
if (!only || only === 'hands') {
  await post('/app/lesson-stops', { on: false }); await post('/app/learn', { place: +place }); await post('/app/lesson-speed', { speed: 1 }); await post('/app/practise', { on: false }); await wait(700); const who = () => p.evaluate(() => state.lesson.practise);
  const go = (b) => f().evaluate((b) => fetch('/seek?beat=' + b, { method: 'POST' }), b), val = (c) => f().evaluate((c) => +live.rig.get(c).value.toFixed(2), c);
  await go(22); await wait(300); await snap('h-wait'); await p.click('#ltitle'); await go(27); await p.keyboard.press('Space'); await wait(300); console.log('the deck plays', !await who(), 'fader', await val('ch1.fader'));
  await p.keyboard.down('w'); await wait(400); const v = await val('ch1.fader'); await p.keyboard.up('w'); console.log('after a key it is mine', await who(), 'fader', v); await wait(200); const w = await val('ch1.fader'); await wait(300); console.log('and the fader rests', w === await val('ch1.fader')); await p.keyboard.press('Space'); await wait(200); await snap('h-mine');
  await p.click('#handback'); await wait(1200); console.log('given back', !await who(), await f().evaluate(() => [live.rig.get('ch1.fader').value, live.score.valueAt('ch1.fader', live.beat)].map((x) => x.toFixed(2)).join()));
}
if (only === 'both') for (const at of place.split(',')) { // every slider of a lesson, both keys, music resting: 0.4 s each from the middle, right before its move
  await post('/app/learn', { place: +at }); await post('/app/lesson-stops', { on: false }); await post('/app/lesson-speed', { speed: .5 }); await wait(500);
  console.log('lesson', at, JSON.stringify(await f().evaluate(async () => { const K = [['W', 'S'], ['E', 'D'], ['T', 'G'], ['Y', 'H'], ['I', 'K'], ['O', 'L']], nap = (n) => new Promise((r) => setTimeout(r, n)), out = [];
    for (const c of new Set(live.score.moves.map((m) => m.control))) { const m = live.score.moves.find((x) => x.control === c && Math.abs(x.to - x.from) > .01); if (!m || !/fader|trim|eq_|cfx|tempo|depth/.test(c) || !live.rig.controls.has(c)) continue;
      for (const [when, b] of [['before', m.beat - 2], ['at', m.beat + .1]]) { const row = [c, when, +(m.to - m.from).toFixed(2), m.length]; for (const n of [0, 1]) { await fetch('/seek?beat=' + Math.max(0, b), { method: 'POST' }); await nap(250); const i = live.slots.indexOf(c), code = 'Key' + K[i]?.[n], v = live.rig.get(c).value; if (i < 0) { row.push('no card'); continue; } live.key({ code }, true); await nap(800); live.key({ code }, false); row.push(+(live.rig.get(c).value - v).toFixed(3)); await nap(50); } row.push('from ' + live.rig.get(c).value.toFixed(2)); out.push(row.join(' ')); } }
    return out; }), null, 1)); }
if (only === 'look') for (const at of place.split(',')) { const [n, beat] = at.split(':'); await post('/app/learn', { place: +n }); await wait(600); await post('/app/practise', { on: false }); await f().evaluate((b) => fetch('/seek?beat=' + b, { method: 'POST' }), beat); await wait(500); await snap(`look-${n}-${beat}`); }
await b.close(); process.exit();
