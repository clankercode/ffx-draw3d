// Run against a static server for site/: PLAYWRIGHT_MODULE=/path/to/playwright/index.mjs node tests/site/journey.mjs [URL]
const { chromium } = await import(process.env.PLAYWRIGHT_MODULE || 'playwright');
const url=process.argv[2]||'http://127.0.0.1:18731/'; const ids=['luca','scene','features','authors','install'];
const b=await chromium.launch(); let bad=0; const fail=m=>{bad++;console.log('FAIL',m)};
for (const [w,h,rm] of [[1440,900],[2560,1080],[3440,1440],[1920,1080],[1280,720],[1080,1440],[390,844],[1440,900,'reduce']]) {
  const p=await b.newPage({viewport:{width:w,height:h},reducedMotion:rm||'no-preference'}); const errs=[];
  p.on('pageerror',e=>errs.push(String(e))); p.on('console',m=>{if(m.type()==='error')errs.push(m.text())});
  await p.goto(url); await p.waitForTimeout(500);
  const j=await p.evaluate(()=>document.documentElement.dataset.journey||'none');
  for (const id of ids) {
    if (j!=='none') { await p.locator(`.chapter-rail a[href="#${id}"]`).click(); await p.waitForTimeout(700); }
    else await p.evaluate(i=>document.getElementById(i).scrollIntoView(),id);
    const r=await p.evaluate(id=>{const s=document.getElementById(id), sr=s.getBoundingClientRect(), out=[];
      for (const e of s.querySelectorAll('h1,h2,h3,p,li,table,pre,.carousel,a.button')) { const r=e.getBoundingClientRect(); if(!r.width) continue;
        const clipL=r.left<-1, clipR=r.right>innerWidth+1; if(clipL||clipR) out.push(e.tagName+'.'+e.className+' x '+Math.round(r.left)+'..'+Math.round(r.right));
        if(e.scrollWidth>e.clientWidth+2 && !['PRE','TABLE'].includes(e.tagName) && getComputedStyle(e).overflowX==='visible' && e.tagName!=='IMG') out.push('overflow '+e.tagName+' '+e.textContent.slice(0,20)); }
      return out;},id);
    if (r.length) fail(`${w}x${h} #${id}: ${r.slice(0,4).join('; ')}`);
  }
  const sw=await p.evaluate(()=>[document.documentElement.scrollWidth,document.documentElement.clientWidth]); if(sw[0]>sw[1]) fail(`${w}x${h} horizontal overflow ${sw}`);
  if (j!=='none') { // vertical fit of journey panels
    const fit=await p.evaluate(()=>[...document.querySelectorAll('.panel')].map(s=>{const sr=s.getBoundingClientRect();let m=0;for(const e of s.querySelectorAll('*')){const r=e.getBoundingClientRect();if(r.width&&r.height){m=Math.max(m,r.bottom-sr.bottom);}}return Math.round(m)}));
    if (fit.some(v=>v>2)) fail(`${w}x${h} content below panel bottom: ${fit}`);
  }
  // carousel + lightbox
  await p.evaluate(()=>document.getElementById('scene').scrollIntoView()); await p.waitForTimeout(300);
  if (j!=='none') { await p.locator('.chapter-rail a[href="#scene"]').click(); await p.waitForTimeout(500); }
  await p.locator('.car-next').click(); await p.waitForTimeout(700);
  const idx=await p.evaluate(()=>Math.round(document.querySelector('.slides').scrollLeft/document.querySelector('.slides').clientWidth)); if(idx!==1) fail(`${w}x${h} carousel did not advance (${idx})`);
  await p.locator('.slide:nth-child(2) picture').click(); await p.waitForTimeout(500);
  if(!await p.locator('.lightbox').count()) fail(`${w}x${h} lightbox did not open`);
  else { const nat=await p.evaluate(()=>{const i=document.querySelector('.lightbox img');return [i.naturalWidth,i.getBoundingClientRect().width>0]}); if(!nat[0]||!nat[1]) fail(`${w}x${h} lightbox img empty`);
    await p.keyboard.press('Escape'); await p.waitForTimeout(200); if(await p.locator('.lightbox').count()) fail(`${w}x${h} Esc did not close`); }
  if (errs.length) fail(`${w}x${h} console: ${errs.join('|')}`);
  console.log(`${w}x${h}${rm?' '+rm:''} journey=${j} ok-so-far bad=${bad}`); await p.close();
}
await b.close(); process.exit(bad?1:0);
