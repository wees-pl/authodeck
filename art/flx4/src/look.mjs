import { open, done } from './shoot.mjs';
const p = await open();
const snap = async (n) => { await p.evaluate(() => step(.001)); await p.screenshot({ path: `/tmp/s_${n}.png` }); };
console.log(await p.evaluate(() => [deck.rig.controls.size, deck.rig.leds.size]));
await snap('deck'); for (const v of ['top', 'mixer', 'deck1', 'rear']) { await p.evaluate((v) => deck.frame(v, true), v); await snap(v); }
console.log(await p.evaluate(() => deck.renderer.info.render)); await done();
