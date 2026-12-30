// Checks what the two manuals say about lamps and pads on the live page: node src/manual_check.mjs <deck index.html> <score from /score>
import { chromium } from 'playwright-core'; import http from 'http'; import fs from 'fs';
const page = process.argv[2], score = JSON.parse(fs.readFileSync(process.argv[3], 'utf8')); let beat = 0;
const srv = http.createServer((q, r) => { const p = new URL(q.url, 'http://x').pathname; if (p === '/') { r.setHeader('content-type', 'text/html'); r.end(fs.readFileSync(page)); } else if (p === '/score') r.end(JSON.stringify(score)); else if (p === '/events') { r.setHeader('content-type', 'text/event-stream'); const t = setInterval(() => r.write(`data: ${JSON.stringify({ id: 'a', beat, playing: false })}\n\n`), 40); q.on('close', () => clearInterval(t)); } else { r.statusCode = 204; r.end(); } }).listen(0);
const b = await chromium.launch({ executablePath: process.env.CHROME || '/usr/bin/google-chrome', args: ['--no-sandbox', '--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist'] });
const p = await b.newPage({ viewport: { width: 1280, height: 800 } }); let errors = 0; p.on('pageerror', (e) => { errors++; console.log('ERR', e.message); });
await p.goto(`http://localhost:${srv.address().port}/`); await p.waitForFunction(() => window.live?.score, null, { timeout: 40000 });
// Lamps read straight from the page's own rules, at eight moments over two seconds.
const seen = (id, at) => p.evaluate(([id, at]) => { const s = live.score; let o = ''; for (let i = 0; i < 8; i++) { const x = at + i * .25 * s.bpmAt(at) / 60; const n = s.presses(id, x); o += +(id === 'fx.on' ? n % 2 === 1 && s.blink(x) : !!s.lampAt(id, x)); } return o; }, [id, at]);
const show = async (at, name) => { beat = at; await p.waitForTimeout(350); const r = await p.evaluate(() => [1, 2].map((d) => `deck${d} ` + ['mode_hotcue', 'mode_beatjump', 'mode_sampler'].filter((m) => live.rig.get(`deck${d}.${m}`).lit).join('+') + ' pads ' + [1, 2, 3, 4, 5, 6, 7, 8].map((i) => +live.rig.get(`deck${d}.pad${i}`).lit).join('')).join(' | ') + ' ~ ' + document.getElementById('say').textContent); console.log(at.toFixed(1), name, r); };
for (const l of score.lamps.filter((l) => l.flash && l.control.endsWith('loop_in'))) { console.log(l.control, 'during loop', await seen(l.control, l.beat + .2), 'before', await seen(l.control, l.beat - 8)); await show(l.beat + .3, 'loop'); }
const on = score.moves.find((m) => m.control === 'fx.on'); if (on) console.log('fx.on', await seen('fx.on', on.beat + .1), 'before', await seen('fx.on', on.beat - 5));
const note = score.moves.find((m) => m.semitones != null); if (note) { await show(note.beat - 2.3, 'shift'); await show(note.beat + .2, 'note'); await p.screenshot({ path: '/tmp/note.png' }); }
const loop = score.moves.find((m) => /\.pad/.test(m.control) && /[Ll]oop/.test(m.say)); if (loop) { await show(loop.beat + .1, 'loop pad'); await p.screenshot({ path: '/tmp/loop.png' }); }
console.log('midi lamp', await p.evaluate(() => live.rig.leds.get('led.midi').mats[0][0].emissiveIntensity), errors, 'page errors');
await b.close(); srv.close(); process.exit(errors ? 1 : 0);
