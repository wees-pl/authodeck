// Opens the viewer headless and takes stills. three.js is served from node_modules in place of the CDN.
import { chromium } from 'playwright-core'; import http from 'http'; import fs from 'fs'; import path from 'path';
const T = { '.html': 'text/html', '.js': 'text/javascript', '.glb': 'model/gltf-binary' };
const srv = http.createServer((q, r) => { const f = path.join(process.env.DIR || 'viewer', q.url === '/' ? 'index.html' : q.url.split('?')[0]); fs.readFile(f, (e, d) => { r.writeHead(e ? 404 : 200, { 'content-type': T[path.extname(f)] || 'text/plain' }); r.end(d); }); }).listen(0);
const b = await chromium.launch({ executablePath: '/usr/bin/google-chrome', args: ['--no-sandbox', '--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist'] });
export async function open(w = 1280, h = 800, scheme = 'light', extra = {}) {
  const c = await b.newContext({ viewport: { width: w, height: h }, colorScheme: scheme, ...extra }), p = await c.newPage();
  p.on('console', (m) => { if (['error', 'warning'].includes(m.type()) && !/GPU stall|fonts/.test(m.text())) console.log('[page]', m.text()); }); p.on('pageerror', (e) => console.log('[error]', e.message));
  await p.addInitScript(() => { window.__manual = true; });
  await p.route('https://cdn.jsdelivr.net/npm/three@0.187.0/**', (r) => r.fulfill({ path: 'node_modules/three/' + r.request().url().split('0.187.0/')[1], contentType: 'text/javascript' }));
  await p.route('https://fonts.googleapis.com/**', (r) => r.abort());
  await p.goto(`http://localhost:${srv.address().port}/`); await p.waitForFunction(() => window.deck, null, { timeout: 60000 }); return p;
}
export const done = async () => { await b.close(); srv.close(); };
