// One HTML file per page that works offline: three.js, the code and the model inside.
import { build } from 'esbuild'; import fs from 'fs';
const glb = fs.readFileSync('viewer/ddj-flx4.glb').toString('base64'); fs.mkdirSync('dist', { recursive: true });
for (const [page, entry, out] of [['index.html', 'app.js', 'dist/ddj-flx4-offline.html'], ['live.html', 'live.js', 'dist/live.html']]) {
  const r = await build({ entryPoints: [`viewer/${entry}`], bundle: true, minify: true, format: 'esm', write: false, alias: { 'three/addons': './node_modules/three/examples/jsm' },
    plugins: [{ name: 'inline-model', setup(b) { b.onLoad({ filter: /viewer\/model\.js$/ }, () => ({ contents: `export async function loadModel(p){p(1);return Uint8Array.from(atob("${glb}"),c=>c.charCodeAt(0)).buffer}` })); } }] });
  const js = r.outputFiles[0].text.replace(/<\/script/g, '<\\/script');
  let h = fs.readFileSync(`viewer/${page}`, 'utf8').replace(/<script type="importmap">.*?<\/script>\n/s, '').replace(/<link rel="stylesheet"[^>]*>\n/, '');
  h = h.replace(`<script type="module" src="./${entry}"></script>`, () => `<script type="module">${js}</script>`); fs.writeFileSync(out, h); console.log(out, (h.length / 1e6).toFixed(1), 'MB');
}
