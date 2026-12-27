// Renders the legend SVGs to PNG with Chrome (fonts and sizes are fixed by the SVG).
import { chromium } from 'playwright-core'; import fs from 'fs';
const b = await chromium.launch({ executablePath: process.env.CHROME || '/usr/bin/google-chrome', args: ['--no-sandbox'] });
for (const n of ['panel', 'caps', 'rear', 'front']) {
  const svg = fs.readFileSync(`build/${n}.svg`, 'utf8'); const [, w, h] = svg.match(/width="(\d+)" height="(\d+)"/).map(Number);
  const p = await b.newPage({ viewport: { width: w, height: h } });
  await p.setContent(`<style>*{margin:0}svg{display:block}</style>${svg}`); await p.evaluate(() => document.fonts.ready);
  await p.screenshot({ path: `build/${n}.png`, omitBackground: true }); await p.close();
}
await b.close();
