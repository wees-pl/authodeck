// A scratch lesson that stops before each step: never at a step the deck makes itself, and the jog key goes on. node src/scratch_wait_check.mjs place
import { chromium } from 'playwright-core'; import fs from 'fs';
const exe = ['/usr/bin/google-chrome', ...fs.readdirSync('/opt/pw-browsers').flatMap((d) => [`/opt/pw-browsers/${d}/chrome-linux/chrome`, `/opt/pw-browsers/${d}/chrome-linux64/chrome`])].find((f) => fs.existsSync(f));
const b = await chromium.launch({ executablePath: exe, args: ['--no-sandbox', '--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist'] }), p = await b.newPage();
p.on('pageerror', (e) => console.log('ERR', e.message));
await p.addInitScript(() => { window.__manual = true; if (window === top) new EventSource('/app/events').onmessage = (e) => { window.st = JSON.parse(e.data).lesson; }; });
await p.goto('http://localhost:5190/'); const f = () => p.frames().find((x) => x.url().includes('/deck')), wait = (n) => p.waitForTimeout(n), post = (a, d = {}) => p.evaluate(([a, d]) => fetch(a, { method: 'POST', body: JSON.stringify(d) }).then((r) => r.status), [a, d]);
for (let i = 0; i < 40 && !(f() && await f().evaluate(() => !!window.live?.score).catch(() => 0)); i++) await wait(300);
await f().evaluate(() => { live.room.renderer.render = () => {}; let l = performance.now(); setInterval(() => { const n = performance.now(); step((n - l) / 1000); l = n; }, 16); });
await post('/app/learn', { place: +(process.argv[2] ?? 1) }); await post('/app/lesson-speed', { speed: 1 }); await post('/app/lesson-stops', { on: true }); await post('/app/practise', { on: false }); await wait(400);
const stops = []; for (let i = 0; i < 110; i++) { const w = await p.evaluate(() => [st.waiting, st.steps[st.waiting]?.moves.map((m) => m.control)]); if (w[0] != null && !stops.includes(w[0])) { stops.push(w[0]); if (stops.length === 4) { console.log('waits at step', w[0] + 1, w[1].join()); const s = await f().evaluate(() => { const i = live.slots.findIndex((c) => c?.endsWith('.jog')); const k = ['WS', 'ED', 'TG', 'YH', 'IK', 'OL'][i][0]; live.key({ code: 'Key' + k }, true); setTimeout(() => live.key({ code: 'Key' + k }, false), 200); return k; }); await wait(500); console.log('key', s, 'goes on', await p.evaluate(() => st.waiting === null)); break; } }
  if (w[0] != null || !await f().evaluate(() => live.playing)) await post('/play'); await wait(200); }
console.log('stopped at', stops.map((x) => x + 1).join()); await post('/app/lesson-stops', { on: false }); await b.close(); process.exit();
