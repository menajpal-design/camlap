const assert=require('node:assert/strict'), fs=require('node:fs'), path=require('node:path'), {createHash}=require('node:crypto'), {chromium}=require('playwright');
const base=process.env.CAMLAB_TEST_URL||'http://127.0.0.1:48308/';
const fixture=process.env.CAMLAB_RUNTIME_DIR;
const inputs=process.env.CAMLAB_PASSPORT_PROBE_DIR;
assert.ok(fixture && inputs, 'Set CAMLAB_RUNTIME_DIR and CAMLAB_PASSPORT_PROBE_DIR.');
const digest=b=>createHash('sha256').update(b).digest('hex');
const load=(file,hash)=>{const b=fs.readFileSync(path.join(inputs,file)); assert.equal(digest(b),hash); return b.toString('base64')};
const model=load('model.onnx','552d8a984054e59b5d773d24b9b12022b22046ceb2bbc4c9aaeaceb36a9ddf24');
const portrait=load('portrait.jpg','ff4a9955e342b14cbd2aaca74b52ffaa1e5c507ba65c3e991ef34e56d0bfc057');
const allowed=new Set(['jspdf.umd.min.js','tesseract.min.js','worker.min.js','tesseract-core-lstm.wasm.js','ben.traineddata.gz','eng.traineddata.gz','ort.min.js','ort-wasm-simd-threaded.mjs','ort-wasm-simd-threaded.wasm']);
(async()=>{
 const browser=await chromium.launch({executablePath:process.env.CAMLAB_TEST_CHROMIUM||'/usr/bin/chromium',args:['--no-sandbox','--js-flags=--expose-gc']});
 try{
 const ctx=await browser.newContext(); let blocked=false;
 const attempts=[], responses=[];
 await ctx.route('**/*',route=>{
  const u=new URL(route.request().url()); if(blocked){if(!u.pathname.endsWith('/sw.js'))attempts.push(u.href);return route.abort();}
  if(u.origin===new URL(base).origin)return route.continue();
  const name=path.basename(u.pathname); if(!allowed.has(name))return route.abort();
  return route.fulfill({path:path.join(fixture,name),contentType:name.endsWith('.wasm')?'application/wasm':/\.m?js$/.test(name)?'text/javascript':'application/octet-stream',headers:{'access-control-allow-origin':'*'}});
 });
 ctx.on('response',r=>{if(blocked&&r.ok())responses.push([r.url(),r.fromServiceWorker()]);});
 const setup=await ctx.newPage();
 await setup.goto(base); await setup.locator('.cs-tab-item[data-screen="screen-me"]').click();
 await setup.locator('#camlab-offline-status[data-state="shell-ready"]').waitFor({state:'attached'});
 await setup.locator('#camlab-offline-prepare').click();
 await setup.locator('#camlab-offline-status[data-state="ready"]').waitFor({state:'attached',timeout:90000});
 await setup.close(); blocked=true; await ctx.setOffline(true);
 const tab=await ctx.newPage(); await tab.goto(base);
 const cdp=await browser.newBrowserCDPSession();
 const rss=async()=>Object.fromEntries((await cdp.send('SystemInfo.getProcessInfo')).processInfo.map(({type,id})=>{
  let hwm=null; try{hwm=Number(fs.readFileSync('/proc/'+id+'/status','utf8').match(/^VmHWM:\s+(\d+)/m)?.[1]||0)}catch{}
  return [type+'-'+id,hwm];
 }));
 const rssBefore=await rss();
 const result=await tab.evaluate(async({model,portrait})=>{
  const path=new URL('__camlab_ocr/',location.href).href;
  await new Promise((resolve,reject)=>{const el=document.createElement('script');el.src=path+'ort.min.js';el.onload=resolve;el.onerror=reject;document.head.append(el);});
  const auth=Uint8Array.from(atob(model),c=>c.charCodeAt(0));
  ort.env.wasm.wasmPaths=path; ort.env.wasm.numThreads=1; ort.env.wasm.proxy=false;
  const image=new Image(); image.src='data:image/jpeg;base64,'+portrait; await image.decode();
  gc(); const heap0=performance.memory.usedJSHeapSize, start=performance.now();
  const sess=await ort.InferenceSession.create(auth,{executionProviders:['wasm']}); const init=performance.now()-start;
  const dims=192, pixels=dims*dims;
  const make=(w,h)=>{const c=document.createElement('canvas');c.width=w;c.height=h;return c;};
  const canvas=make(277,360), g=canvas.getContext('2d',{willReadFrequently:true}), small=make(dims,dims), s=small.getContext('2d',{willReadFrequently:true});
  const areas={face:[85,73,195,182],clothes:[199,273,266,343],hair:[112,20,167,51],hairEdge:[116,13,158,22],backLeft:[1,4,50,224],backRight:[229,4,276,224]};
  const pct=(f,n)=>+(100*f/n).toFixed(2);
  const stats=(q,source,out,rect)=>{
   let n=0, retained=0,removal=0, certainForeground=0, uncertain=0;
   for(let y=rect[1];y<rect[3];y++)for(let x=rect[0];x<rect[2];x++){const i=y*277+x,p=i*4; n++;
    if(out[p]===source[p]&&out[p+1]===source[p+1]&&out[p+2]===source[p+2]&&out[p+3]===source[p+3])retained++;
    if(out[p]===13&&out[p+1]===187&&out[p+2]===225)removal++;
    if(q[i]>=0.9)certainForeground++; if(q[i]>0.1&&q[i]<0.9)uncertain++;
   }
   return {pixels:n,exactRgba:pct(retained,n),replaced:pct(removal,n),fg90:pct(certainForeground,n),uncertain:pct(uncertain,n)};
  };
  const test=async (name,draw,regions=areas)=>{
   g.fillStyle='#f4ede6';g.fillRect(0,0,277,360);draw();
   const source=g.getImageData(0,0,277,360).data, prior=new Uint8ClampedArray(source);
   s.drawImage(canvas,0,0,dims,dims);const pix=s.getImageData(0,0,dims,dims).data, chw=new Float32Array(pixels*3);
   for(let i=0;i<pixels;i++)for(let c=0;c<3;c++)chw[c*pixels+i]=pix[i*4+c]/127.5-1;
   const t=performance.now(), output=await sess.run({[sess.inputNames[0]]:new ort.Tensor('float32',chw,[1,3,dims,dims])}), elapsed=performance.now()-t;
   const tensor=output[sess.outputNames[0]], scores=tensor.data;
   if(tensor.dims.join(',')!=='1,2,192,192')throw Error(tensor.dims);
   const finite=scores.every(Number.isFinite); if(!finite)throw Error('non-finite model score');
   let min=1,max=0,maxSumDev=0,components=[];
   for(let i=0;i<pixels;i++){min=Math.min(min,scores[i+pixels]);max=Math.max(max,scores[i+pixels]);maxSumDev=Math.max(maxSumDev,Math.abs(scores[i]+scores[i+pixels]-1));}
   if(min<0||max>1||maxSumDev>1e-5)throw Error('unexpected non-probability scores');
   const seen=new Uint8Array(pixels), data=new Float32Array(277*360), copy=new Uint8ClampedArray(source);
   for(let j=0;j<pixels;j++){if(seen[j]||scores[j+pixels]<0.90)continue;let stack=[j],total=0;seen[j]=1;while(stack.length){const i=stack.pop();total++;
    for(const k of [i%dims>0?i-1:-1,i%dims<dims-1?i+1:-1,i-dims,i+dims]){if(k>=0&&k<pixels&&!seen[k]&&scores[k+pixels]>=.90){seen[k]=1;stack.push(k);}}} if(total>=.004*pixels)components.push(total);}
   for(let y=0;y<360;y++)for(let x=0;x<277;x++){const fx=Math.max(0,Math.min(dims-1,(x+.5)*dims/277-.5)),fy=Math.max(0,Math.min(dims-1,(y+.5)*dims/360-.5)),x0=Math.floor(fx),x1=Math.ceil(fx),y0=Math.floor(fy),y1=Math.ceil(fy),a=fx-x0,b=fy-y0;
    const q=(1-b)*((1-a)*scores[pixels+y0*dims+x0]+a*scores[pixels+y0*dims+x1])+b*((1-a)*scores[pixels+y1*dims+x0]+a*scores[pixels+y1*dims+x1]); const i=y*277+x;data[i]=q;
    if(q<=.10){copy[i*4]=13;copy[i*4+1]=187;copy[i*4+2]=225;}
   }
   if(!source.every((v,i)=>v===prior[i])||!g.getImageData(0,0,277,360).data.every((v,i)=>v===prior[i]))throw Error('source pixels modified');
   const strandPixels=[];
   if(name==='weak-hair-edge')for(let i=0;i<20;i++)for(let y=5;y<11;y++)strandPixels.push(y*277+112+3*i);
   const strandExact=strandPixels.length?strandPixels.filter(i=>copy[i*4]===source[i*4]&&copy[i*4+1]===source[i*4+1]&&copy[i*4+2]===source[i*4+2]).length:null;
   const preview=make(277,360);preview.getContext('2d').putImageData(new ImageData(copy,277,360),0,0);
   return {name,elapsed,min,max,maxSumDev,components,strandExact,strandPixels:strandPixels.length,regions:Object.fromEntries(Object.entries(regions).map(([k,r])=>[k,stats(data,source,copy,r)])),preview:preview.toDataURL().split(',')[1]};
  };
  const draw=()=>g.drawImage(image,0,0,277,360);
  const cases=[];
  cases.push(await test('actual-complex',draw));
  cases.push(await test('same-face-and-cloth-colors',()=>{
   draw(); const flat=(x,y,w,h,xx,yy)=>{const [r,b,c]=g.getImageData(xx,yy,1,1).data;g.fillStyle='rgb('+[r,b,c]+')';g.fillRect(x,y,w,h);};
   flat(0,0,59,208,118,95); flat(228,0,49,211,233,306);
  }));
  cases.push(await test('weak-hair-edge',()=>{
   draw(); g.fillStyle='rgba(38,34,29,0.25)';g.fillRect(65,0,145,24);
   g.fillStyle='rgba(56,52,47,.46)';
   for(let i=0;i<20;i++)g.fillRect(112+3*i,3+(i%3),1,13);
  },{...areas,hairStrands:[112,5,171,11]}));
  const twoRois={leftFace:[47,64,86,105],rightFace:[164,64,203,105],midBg:[124,45,137,250]};
  cases.push(await test('two-separated',()=>{g.drawImage(image,4,28,108,240);g.drawImage(image,146,28,108,240)},twoRois));
  cases.push(await test('two-touching',()=>{g.drawImage(image,5,16,145,300);g.drawImage(image,129,16,145,300)},twoRois));
  cases.push(await test('blank',()=>g.fillRect(0,0,0,0),{entire:[0,0,277,360]}));
  // Offscreen measurement is only the JS heap, not WASM allocator or native RSS.
  const heap=performance.memory.usedJSHeapSize;
  await sess.release();
  return {ort:ort.env.versions.web,inputs:sess.inputNames,outputs:sess.outputNames,init,heap0,heap,cases};
 },{model,portrait});
 await tab.evaluate(()=>navigateToScreen('screen-passport'));
 await tab.locator('#passport-upload').setInputFiles(path.join(inputs,'portrait.jpg'));
 await tab.locator('#passport-canvas').waitFor({state:'visible'});
 await tab.locator('#toggle-guidelines').uncheck();
 const frame=()=>tab.locator('#passport-canvas').evaluate(c=>c.toDataURL());
 const before=await frame();
 await tab.locator('#btn-magic-bg').click();
 const refusal=await tab.locator('#passport-bg-status').innerText();
 assert.match(refusal,/বদলায়নি/);
 assert.equal(await frame(),before,'Refusal must leave actual studio preview identical');
 result.plainRefusal={message:refusal,unchangedPreviewSHA256:digest(Buffer.from(before))};
 for(const c of result.cases){fs.writeFileSync(path.join(inputs,c.name+'.png'),Buffer.from(c.preview,'base64'));delete c.preview;}
 assert.deepEqual(attempts,[]);
 assert.ok(responses.some(([u,sw])=>sw&&u.endsWith('/__camlab_ocr/ort.min.js')));
 assert.ok(responses.some(([u,sw])=>sw&&u.endsWith('ort-wasm-simd-threaded.wasm')));
 assert.ok(responses.every(([u,sw])=>sw&&(u.startsWith(base)||allowed.has(path.basename(new URL(u).pathname)))),JSON.stringify(responses));
 const evidence={...result,rssBeforeKiB:rssBefore,rssAfterKiB:await rss(),runtimeResponses:responses.filter(([u])=>u.includes('ort')),networkAttempts:attempts};
 console.log(JSON.stringify(evidence,null,2));
 }finally{await browser.close();}
})().catch(e=>{console.error(e);process.exitCode=1});
