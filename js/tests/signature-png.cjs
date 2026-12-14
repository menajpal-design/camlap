// Real standalone PNG download from a prepared, cold-offline Cam Lab session.
const {chromium}=require('playwright'),fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict');
const base=process.env.CAMLAB_TEST_URL||'http://127.0.0.1:48121/', runtime=process.env.CAMLAB_RUNTIME_DIR;
const allowed=new Set(['jspdf.umd.min.js','tesseract.min.js','worker.min.js','tesseract-core-lstm.wasm.js','ben.traineddata.gz','eng.traineddata.gz','ort.min.js','ort-wasm-simd-threaded.mjs','ort-wasm-simd-threaded.wasm']);
assert.ok(runtime,'Specify the existing pinned offline runtime test directory');
(async()=>{
 const browser=await chromium.launch({executablePath:process.env.CAMLAB_TEST_CHROMIUM,args:['--no-sandbox']});
 try{
  const context=await browser.newContext({viewport:{width:390,height:700},hasTouch:true,acceptDownloads:true});
  const remote=[], errors=[];let offline=false;
  await context.route('**/*',route=>{
   const url=new URL(route.request().url());
   if(offline){if(!url.pathname.endsWith('/sw.js'))remote.push(url.href);return route.abort();}
   if(url.origin===new URL(base).origin)return route.continue();
   const name=path.basename(url.pathname);if(!allowed.has(name))return route.abort();
   return route.fulfill({path:path.join(runtime,name),contentType:name.endsWith('.wasm')?'application/wasm':/\.m?js$/.test(name)?'text/javascript':'application/octet-stream',headers:{'access-control-allow-origin':'*'}});
  });
  const setup=await context.newPage();await setup.goto(base);
  await setup.locator('.cs-tab-item[data-screen="screen-me"]').tap();
  await setup.locator('#camlab-offline-status[data-state="shell-ready"]').waitFor({state:'attached'});
  await setup.locator('#camlab-offline-prepare').tap();
  await setup.locator('#camlab-offline-status[data-state="ready"]').waitFor({state:'attached',timeout:90000});
  await setup.close();offline=true;await context.setOffline(true);
  const p=await context.newPage();p.on('pageerror',err=>errors.push(err.message));await p.goto(base);
  const clickTools=async()=>{
   await p.locator('.cs-tab-item[data-screen="screen-tools"]').tap();
   await p.getByRole('button',{name:'সিগনেচার',exact:true}).press('Enter');
   await p.locator('#signature-pad').waitFor({state:'visible'});
  };
  await p.evaluate(async()=>{await csEngine.storageReady;csEngine.documents=[];csEngine.currentDocId=null;if(!await csEngine.saveToStorage())throw Error('Empty test library could not be established');});
  await clickTools();
  const pad=p.getByRole('group',{name:'স্বাক্ষর আঁকার জায়গা'}), button=id=>p.locator('#btn-'+id+'-sig');
  const png=button('download'), stamp=p.locator('#btn-stamp-signature');
  const data=()=>pad.evaluate(c=>c.toDataURL('image/png'));
  const sigCount=()=>p.evaluate(()=>csEngine.documents.length);
  assert.equal(await sigCount(),0);assert.equal(await png.isDisabled(),true);
  assert.equal(await stamp.isDisabled(),true);
  await pad.scrollIntoViewIfNeeded();const box=await pad.boundingBox();
  assert.ok(Math.abs(box.width/box.height-2.25)<.02,JSON.stringify(box));
  assert.ok(box.width<390&&box.width>200);
  const width=await p.getByRole('slider',{name:'ব্রাশ সাইজ'}).inputValue();assert.equal(width,'6');
  const touch=await context.newCDPSession(p);
  const pen=async(points)=>{
   await pad.scrollIntoViewIfNeeded();const b=await pad.boundingBox();
   for(const [j,[x,y]] of points.entries())await touch.send('Input.dispatchTouchEvent',{type:j?'touchMove':'touchStart',
      touchPoints:[{x:b.x+x*b.width,y:b.y+y*b.height}]});
   await touch.send('Input.dispatchTouchEvent',{type:'touchEnd',touchPoints:[]});
  };
  const readPng=async()=>{
   const [dl]=await Promise.all([p.waitForEvent('download'),png.press('Enter')]);
   assert.equal(dl.suggestedFilename(),'camlab-signature.png');
   const chunks=[];for await(const chunk of await dl.createReadStream())chunks.push(chunk);
   const bytes=Buffer.concat(chunks);
   assert.equal(bytes.subarray(0,8).toString('hex'),'89504e470d0a1a0a');
   assert.equal(bytes[25],6,'PNG IHDR must have RGBA color type');
   return bytes;
  };
  await pen([[.003,.033],[.22,.12],[.42,.55],[.65,.21]]);
  const first=await data();
  await p.getByRole('button',{name:'নীল কলম',exact:true}).press('Enter');
  assert.equal(await p.getByRole('button',{name:'নীল কলম',exact:true}).getAttribute('aria-pressed'),'true');
  await pad.focus();await pad.press('ArrowRight');await pad.press('Enter');
  for(let j=0;j<9;j++)await pad.press('ArrowDown');
  await pad.press('Space');
  const both=await data();assert.notEqual(both,first);
  assert.equal(await button('redo').isDisabled(),true);
  await button('undo').press('Enter');assert.equal(await data(),first);
  await button('redo').press('Enter');assert.equal(await data(),both);
  await pad.focus();await pad.press('Space');await pad.press('ArrowRight');await pad.press('Escape');assert.equal(await data(),both);
  const bytes=await readPng();assert.equal(await data(),both);assert.equal(await sigCount(),0);
  const observed=await pad.evaluate(async(c,b64)=>{
   const raw=c.getContext('2d').getImageData(0,0,c.width,c.height).data;
   const im=new Image();im.src='data:image/png;base64,'+b64;await im.decode();
   const decoded=document.createElement('canvas');decoded.width=im.width;decoded.height=im.height;
   const ctx=decoded.getContext('2d');ctx.drawImage(im,0,0);
   const rgba=ctx.getImageData(0,0,im.width,im.height).data;
   let left=c.width,right=-1,top=c.height,bottom=-1,partialAlpha=0,blue=0;
   for(let y=0;y<c.height;y++)for(let x=0;x<c.width;x++){
    if(raw[(y*c.width+x)*4+3]){left=Math.min(left,x);right=Math.max(right,x);top=Math.min(top,y);bottom=Math.max(bottom,y);}
   }
   let mismatch=0, marginInk=0;
   for(let y=0;y<im.height;y++)for(let x=0;x<im.width;x++){
    const i=(y*im.width+x)*4;
    if(x<8||x>=im.width-8||y<8||y>=im.height-8){if(rgba[i+3])marginInk++;continue;}
    const j=((y-8+top)*c.width+x-8+left)*4;
    if(rgba[i+3]!==raw[j+3]||(rgba[i+3]===255&&rgba.slice(i,i+3).some((v,k)=>v!==raw[j+k])))mismatch++;
    if(rgba[i+3]>0&&rgba[i+3]<255)partialAlpha++;
    if(rgba[i]===30&&rgba[i+1]===58&&rgba[i+2]===138&&rgba[i+3]===255)blue++;
   }
   return {left,top,width:im.width,height:im.height,expectedWidth:right-left+17,expectedHeight:bottom-top+17,mismatch,marginInk,partialAlpha,blue};
  },bytes.toString('base64'));
  assert.equal(observed.left,0,'Ink at absolute outer edge retained');
  assert.equal(observed.width,observed.expectedWidth);assert.equal(observed.height,observed.expectedHeight);
  assert.equal(observed.mismatch,0);assert.equal(observed.marginInk,0);
  assert.ok(observed.partialAlpha>200&&observed.blue>400,JSON.stringify(observed));
  if(process.env.CAMLAB_TEST_SIGNATURE_PNG)fs.writeFileSync(process.env.CAMLAB_TEST_SIGNATURE_PNG,bytes);
  const priorLib=await p.evaluate(async()=>{
   const c=document.createElement('canvas');c.width=20;c.height=20;
   const ctx=c.getContext('2d');ctx.fillStyle='#ffb400';ctx.fillRect(0,0,20,20);
   const data=c.toDataURL();
   csEngine.documents.push({id:'signature-test-original',title:'Untouched scan',pages:[data],thumbnail:data,pageCount:1,category:'All Docs'});
   if(!await csEngine.saveToStorage())throw Error('Local fixture library write failed');
   return JSON.stringify(csEngine.documents);
  });
  await readPng();
  assert.equal(await p.evaluate(()=>JSON.stringify(csEngine.documents)),priorLib);
  await p.getByRole('button',{name:/স্বাক্ষরের কালি মুছুন/}).tap();
  await pen([[.003,.033],[.06,.052]]);
  const deleted=await pad.evaluate(c=>Array.from(c.getContext('2d').getImageData(0,13,1,1).data));
  assert.equal(deleted[3],0,'Eraser creates alpha, not opaque white');
  await button('undo').press('Enter');assert.equal(await data(),both);
  await button('clear').press('Enter');assert.equal(await png.isDisabled(),true);assert.equal(await stamp.isDisabled(),true);
  await button('undo').press('Enter');assert.equal(await data(),both);
  await button('redo').press('Enter');assert.equal(await png.isDisabled(),true);
  await p.reload();await clickTools();
  assert.equal(await png.isDisabled(),true,'Signature draft is not persisted');
  await p.waitForFunction(()=>csEngine.documents.some(d=>d.id==='signature-test-original'));
  assert.equal(await p.evaluate(()=>JSON.stringify(csEngine.documents)),priorLib,'Original remains byte-identical after reload');
  assert.deepEqual(errors,[]);assert.deepEqual(remote,[]);
  console.log('Cold offline standalone RGBA PNG, 390×700 touch + keyboard, near-edge ink, true alpha eraser, exact undo/redo, empty export refused, unrelated library unchanged, zero network:',JSON.stringify(observed));
 }finally{await browser.close();}
})().catch(err=>{console.error(err);process.exitCode=1});
