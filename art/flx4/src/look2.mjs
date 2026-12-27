// Stills and state checks. Usage: node src/look2.mjs a|b|c   (time is stepped without drawing, only the stills are rendered)
import { open, done } from './shoot.mjs';
const part = process.argv[2]; let p;
const run = (s) => p.evaluate((s) => { const r = deck.renderer, f = r.render; r.render = () => {}; for (let i = 0; i < s * 30; i++) step(1 / 30); r.render = f; deck.rig.onchange(); }, s);
const snap = async (n) => { await p.evaluate(() => { deck.rig.onchange(); step(0); }); await p.screenshot({ path: `/tmp/s_${n}.png` }); };
const vals = () => p.evaluate(() => ['ch1.eq_low', 'ch2.eq_low', 'ch1.fader', 'ch2.fader'].map((i) => deck.rig.get(i).value.toFixed(2)).join(' '));
if (part === 'a') {
  p = await open(); await snap('deck');
  await p.click('#moves button:nth-child(1)'); await run(5.9); await snap('move'); console.log('mid swap', await vals());
  await run(6); console.log('end', await vals(), await p.getAttribute('#moves button:nth-child(1)', 'aria-pressed'));
}
if (part === 'b') {
  p = await open(); await p.click('label.c'); await run(2); await snap('lift'); await p.context().close();
  p = await open(1280, 800, 'dark'); await p.evaluate(() => { deck.rig.showMarker(true); deck.frame('deck2', true); deck.rig.setHighlight(['deck2.jog', 'deck2.pad3', 'deck2.play']); }); await snap('dark');
}
if (part === 'c') {
  p = await open(390, 844, 'light', { hasTouch: true, isMobile: true, deviceScaleFactor: 1 }); await snap('phone'); console.log('width', await p.evaluate(() => document.documentElement.scrollWidth));
}
if (part === 'd') {   // real mouse on real controls
  p = await open(); await p.evaluate(() => deck.frame('top', true)); await snap('t');
  const at = (id) => p.evaluate((id) => { const c = deck.rig.get(id), v = c.node.position.clone(); v.y += .012; v.project(deck.camera); const r = document.getElementById('gl').getBoundingClientRect(); return [r.left + (v.x + 1) / 2 * r.width, r.top + (1 - v.y) / 2 * r.height]; }, id);
  const val = (id) => p.evaluate((id) => { const c = deck.rig.get(id); return [+c.value.toFixed(2), c.lit]; }, id);
  const cam = () => p.evaluate(() => deck.camera.position.toArray().map((x) => x.toFixed(3)).join());
  const c0 = await cam();
  for (const [id, dx, dy] of [['ch1.eq_low', 0, 60], ['crossfader', 40, 0], ['ch2.fader', 0, -60], ['deck1.tempo', 0, 30], ['deck1.play', 0, 0], ['deck2.mode_sampler', 0, 0], ['fx.channel', 12, 0]]) {
    const [x, y] = await at(id), a = await val(id); await p.mouse.move(x, y); await p.mouse.down(); await p.mouse.move(x + dx, y + dy, { steps: 3 }); await p.mouse.up(); console.log(id, a.join(), '->', (await val(id)).join());
  }
  const [x, y] = await at('deck1.jog'); await p.mouse.move(x + 50, y); await p.mouse.down(); await p.mouse.move(x, y + 50, { steps: 4 }); await p.mouse.up(); console.log('jog quarter turn', await val('deck1.jog'));
  console.log('camera still', c0 === await cam()); await p.mouse.move(60, 680); await p.mouse.down(); await p.mouse.move(160, 640, { steps: 3 }); await p.mouse.up(); await p.evaluate(() => step(.03)); console.log('camera orbits', c0 !== await cam());
}
await done();
