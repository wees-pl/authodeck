import { open, done } from './shoot.mjs';
const p = await open();
console.log(await p.evaluate(() => { deck.renderer.render = () => {}; return deck.MOVES.map((m) => { deck.player.play(m); let n = 0; while (deck.player.move && n++ < 2000) deck.player.tick(1 / 60); const stuck = [...deck.rig.controls.values()].filter((c) => c.kind === 'button' && c.value !== 0).map((c) => c.id); return `${m.name}: ${(n / 60).toFixed(1)} s, buttons left down: ${stuck.length}`; }); }));
await done();
