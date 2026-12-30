import { chromium } from 'playwright-core'; import http from 'http'; import fs from 'fs';
const score=JSON.parse(fs.readFileSync('/tmp/s.json')); let beat=0; const page=process.argv[2];
const srv=http.createServer((q,r)=>{const u=new URL(q.url,'http://x'); if(u.pathname==='/'){r.setHeader('content-type','text/html');r.end(fs.readFileSync(page));} else if(u.pathname==='/score')r.end(JSON.stringify(score)); else if(u.pathname==='/events'){r.setHeader('content-type','text/event-stream');const t=setInterval(()=>r.write(`data: ${JSON.stringify({id:'a',beat,playing:false})}\n\n`),50);q.on('close',()=>clearInterval(t));} else {r.statusCode=204;r.end();}}).listen(0);
const b=await chromium.launch({executablePath:'/usr/bin/google-chrome',args:['--no-sandbox','--use-angle=swiftshader','--enable-unsafe-swiftshader','--ignore-gpu-blocklist']});
const p=await b.newPage({viewport:{width:1280,height:800}}); p.on('pageerror',e=>console.log('ERR',e.message));
await p.goto(`http://localhost:${srv.address().port}/`); await p.waitForFunction(()=>window.live?.score,null,{timeout:40000});
const T=score.transitions; const at=[[T[0].swap-7.75,'deck2.jog'],[T[0].swap-1.6,'crossfader'],[T[1].swap-3.9,'deck1.pad1'],[T[2].swap-7.8,'deck1.pad1'],[T[2].swap-6.3,'deck1.pad3'],[T[3].swap-28.5,'crossfader'],[T[3].swap-27,'crossfader']];
for(const [x,c] of at){beat=x;await p.waitForTimeout(400);console.log((x).toFixed(2),c,await p.evaluate(c=>{const k=live.rig.get(c);return JSON.stringify([k.value,k.lit])+' ~ '+document.getElementById('say').textContent+' ~ '+document.getElementById('next').textContent},c));}
await p.click('#logb'); await p.waitForTimeout(500); await p.screenshot({path:'/tmp/deck.png'}); await b.close(); srv.close(); process.exit(0);
