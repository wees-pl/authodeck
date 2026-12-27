// Makes the pictures of the web page in docs/img from the page's own 3D deck. Run it again after changing the model or the scores.
//   cd scripts && npm install && npm run site        needs Chrome and ffmpeg. Set CHROME if Chrome is somewhere else
import { chromium } from 'playwright-core';
import { execFileSync } from 'node:child_process';
import { createServer } from 'node:http';
import { copyFileSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { extname, join, normalize } from 'node:path';

const docs = new URL('../docs', import.meta.url).pathname, temp = mkdtempSync(join(tmpdir(), 'authodeck-'));
const TYPES = { '.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css', '.json': 'application/json', '.svg': 'image/svg+xml', '.webp': 'image/webp', '.png': 'image/png' };
const server = createServer((q, r) => {
  const asked = normalize(new URL(q.url, 'http://x').pathname), path = asked === '/' ? '/index.html' : asked;
  try { const data = readFileSync(join(docs, path)); r.setHeader('content-type', TYPES[extname(path)] ?? 'application/octet-stream'); r.end(data); } catch { r.statusCode = 404; r.end(); }
}).listen(0);
const browser = await chromium.launch({ executablePath: process.env.CHROME ?? '/usr/bin/google-chrome', args: ['--no-sandbox', '--use-angle=swiftshader', '--enable-unsafe-swiftshader'] });
const ffmpeg = (...args) => execFileSync('ffmpeg', ['-v', 'error', '-y', ...args]);

// The page shares these files with the deck in art/flx4. Only the place of three.js differs.
const viewer = new URL('../art/flx4/viewer/', import.meta.url).pathname;
for (const name of ['score.js', 'actions.js', 'ddj-flx4.glb']) copyFileSync(viewer + name, join(docs, name));
writeFileSync(join(docs, 'deck-rig.js'), readFileSync(viewer + 'deck-rig.js', 'utf8').replace("from 'three'", "from './lib/three.js'"));

// The page draws only when it is told to.
async function open(width, height) {
  const page = await browser.newPage({ viewport: { width, height }, reducedMotion: 'reduce' });
  page.on('pageerror', e => console.error(e));
  await page.addInitScript(() => { window.stepped = true; });
  await page.goto(`http://localhost:${server.address().port}/`); await page.waitForFunction('window.authodeck');
  await page.addStyleTag({ content: `#stage{position:fixed!important;inset:0;z-index:9;width:${width}px;height:${height}px!important;background:none!important}#stage>:not(canvas){display:none!important}` });
  await page.waitForTimeout(200); return page;
}
const still = (page, beat, type = 'image/webp') => page.evaluate(([b, type]) => {
  const a = window.authodeck; if (b !== null) a.seek(b); a.deck.look('deck', true); a.deck.redraw(); a.deck.step(0); return document.getElementById('gl').toDataURL(type, .9).split(',')[1];
}, [beat, type]);
const save = (name, base64) => { const path = join(temp, name); writeFileSync(path, Buffer.from(base64, 'base64')); return path; };

async function poster() { const p = await open(1600, 900); writeFileSync(join(docs, 'img/poster.webp'), Buffer.from(await still(p, 48), 'base64')); await p.close(); }

// 24 steps of lifting every part off the deck, in one picture of 4 by 6.
async function apart() {
  const p = await open(960, 800);
  await p.evaluate(() => {
    const { deck } = window.authodeck, up = { jog: .05, knob: .08, encoder: .08, fader: .062, switch: .05, button: .034, led: .02 }, parts = [];
    deck.rig.setHighlight([]); deck.rig.root.traverse(o => { const h = up[o.userData.kind] ?? (o.name === 'panel' ? .012 : 0); if (h) parts.push([o, h, o.position.y]); });
    deck.camera.position.set(-.42, .74, .98).multiplyScalar(.84); deck.orbit = null; deck.camera.lookAt(.004, .02, 0);
    window.lift = k => { const e = k * k * (3 - 2 * k); for (const [o, h, y] of parts) o.position.y = y + h * e; deck.renderer.render(deck.scene, deck.camera); return document.getElementById('gl').toDataURL('image/png').split(',')[1]; };
  });
  for (let i = 0; i < 24; i++) save(`apart-${String(i).padStart(2, '0')}.png`, await p.evaluate(k => window.lift(k), i / 23));
  ffmpeg('-i', join(temp, 'apart-%02d.png'), '-vf', 'tile=4x6', '-frames:v', '1', '-quality', '80', join(docs, 'img/apart.webp')); await p.close();
}

// The bass swap from beat 28 to 68, for the README, and the picture that links show.
async function readme() {
  const p = await open(960, 540), n = 100;
  for (let i = 0; i < n; i++) save(`mix-${String(i).padStart(3, '0')}.jpg`, await p.evaluate(b => {
    const a = window.authodeck; a.seek(b); a.deck.look('deck', true); for (const d of [1, 2]) a.deck.rig.setControl(`deck${d}.jog`, b * .27); a.deck.redraw(); a.deck.step(0);
    const c = Object.assign(document.createElement('canvas'), { width: 960, height: 540 }), x = c.getContext('2d'); x.fillStyle = '#1cb4f0'; x.fillRect(0, 0, 960, 540); x.drawImage(document.getElementById('gl'), 0, 0, 960, 540); return c.toDataURL('image/jpeg', .92).split(',')[1];
  }, 28 + i * 40 / n));
  ffmpeg('-framerate', '12', '-i', join(temp, 'mix-%03d.jpg'), '-c:v', 'libwebp_anim', '-loop', '0', '-quality', '68', join(docs, 'img/readme.webp')); await p.close();
}
async function social() {
  const p = await browser.newPage({ viewport: { width: 1200, height: 630 } }), name = readFileSync(join(docs, 'index.html'), 'utf8').match(/<h1[^>]*>(.*?)<\/h1>/s)[1], picture = readFileSync(join(docs, 'img/poster.webp')).toString('base64');
  await p.setContent(`<style>body{margin:0;background:#1cb4f0;height:630px;overflow:hidden;--blue:#1cb4f0;color:#fff}div{background:#0b0f14;padding:44px 60px 40px}svg{height:128px;width:auto;display:block}img{position:absolute;left:150px;top:166px;width:900px}</style><div>${name}</div><img src="data:image/webp;base64,${picture}">`);
  await p.waitForTimeout(200); await p.screenshot({ path: join(docs, 'img/social.jpg'), type: 'jpeg', quality: 88 }); await p.close();
}
try { await poster(); await Promise.all([apart(), readme(), social()]); } finally { await browser.close(); server.close(); rmSync(temp, { recursive: true }); }
