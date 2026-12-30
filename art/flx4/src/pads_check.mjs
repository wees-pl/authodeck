// Prints the lamps of the pad modes and pads of both decks through a set, and saves pictures: node src/pads_check.mjs <deck index.html> (score in /tmp/s.json)
import fs from 'fs'; let src = fs.readFileSync(new URL('./hands_check.mjs', import.meta.url), 'utf8');
src = src.slice(0, src.indexOf('const T=score.transitions'));
src += `const T=score.transitions; const at=[[10,'start'],[T[0].swap-7.75,'scratch'],[T[1].swap-9.8,'pad roll'],[T[1].swap+8,'after pads'],[T[2].swap-9,'before keyboard'],[T[2].swap-7.8,'word plays'],[T[2].swap+20,'after word'],[T[3].swap+20,'end']];
for(const [x,n] of at){beat=x;await p.waitForTimeout(500);console.log(n.padEnd(16),await p.evaluate(()=>[1,2].map(d=>'deck'+d+' '+['mode_hotcue','mode_sampler','play','shift'].map(c=>c+':'+(live.rig.get('deck'+d+'.'+c).hasLight?+live.rig.get('deck'+d+'.'+c).lit:'no lamp')).join(' ')+' pads '+[1,2,3,4,5,6,7,8].map(i=>+live.rig.get('deck'+d+'.pad'+i).lit).join('')).join(' | '))); if(/word plays|pad roll/.test(n)) await p.screenshot({path:'/tmp/'+n.replace(' ','')+'.png'});}
await b.close(); srv.close(); process.exit(0);`;
const f = new URL('./.pads_tmp.mjs', import.meta.url); fs.writeFileSync(f, src); process.on('exit', () => fs.rmSync(f)); await import(f);
