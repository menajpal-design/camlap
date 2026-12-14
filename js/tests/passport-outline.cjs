// Cold offline browser fixture, no customer photos. Run as with offline-pack.cjs.
const { chromium }=require('playwright'),fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict');
const base=process.env.CAMLAB_TEST_URL||'http://127.0.0.1:48121/', runtime=process.env.CAMLAB_RUNTIME_DIR;
const allowed=new Set(['jspdf.umd.min.js','tesseract.min.js','worker.min.js','tesseract-core-lstm.wasm.js','ben.traineddata.gz',
 'eng.traineddata.gz','ort.min.js','ort-wasm-simd-threaded.mjs','ort-wasm-simd-threaded.wasm']);
assert.ok(runtime,'Set CAMLAB_RUNTIME_DIR to the pinned offline fixture directory.');
(async()=>{
 const browser=await chromium.launch({executablePath:process.env.CAMLAB_TEST_CHROMIUM,args:['--no-sandbox']});
 try{
  const context=await browser.newContext({viewport:{width:390,height:700},hasTouch:true,acceptDownloads:true});
  const remote=[], errors=[]; let offline=false;
  await context.route('**/*',route=>{
   const url=new URL(route.request().url());
   if(offline){
    if(!url.pathname.endsWith('/sw.js'))remote.push(url.href);
    return route.abort();
   }
   if(url.origin===new URL(base).origin)return route.continue();
   const name=path.basename(url.pathname);
   if(!allowed.has(name))return route.abort();
   return route.fulfill({path:path.join(runtime,name),contentType:name.endsWith('.wasm')?'application/wasm':/\.m?js$/.test(name)?'text/javascript':'application/octet-stream',headers:{'access-control-allow-origin':'*'}});
  });
  const setup=await context.newPage();
  await setup.goto(base);
  await setup.locator('.cs-tab-item[data-screen="screen-me"]').tap();
  await setup.locator('#camlab-offline-status[data-state="shell-ready"]').waitFor({state:'attached'});
  await setup.locator('#camlab-offline-prepare').tap();
  await setup.locator('#camlab-offline-status[data-state="ready"]').waitFor({state:'attached',timeout:90000});
  await setup.close();
  offline=true; await context.setOffline(true);
  const page=await context.newPage();
  page.on('pageerror',err=>errors.push(err.message));
  await page.goto(base);
  await page.evaluate(()=>navigateToScreen('screen-passport'));
  const fixture=await page.evaluate(()=>{
   const c=document.createElement('canvas');c.width=320;c.height=400;
   const g=c.getContext('2d');g.fillStyle='#f5e092';g.fillRect(0,0,320,400);
   g.fillStyle='#3d8152';for(let y=0;y<400;y+=40)g.fillRect(0,y,320,20);
   g.fillStyle='#283020';g.fillRect(101,50,118,92); // hair
   g.fillStyle='#b37b58';g.fillRect(108,118,104,125); // face
   g.fillStyle='#3d8152';g.fillRect(78,240,164,159); // intentionally same color as a backdrop stripe
   g.fillStyle='#0a1821';g.fillRect(115,101,4,9); // exact fine edge/interior reference
   return c.toDataURL('image/png');
  });
  await page.locator('#passport-upload').setInputFiles({name:'busy-synthetic.png',mimeType:'image/png',buffer:Buffer.from(fixture.split(',')[1],'base64')});
  await page.waitForFunction(()=>!!passportStudio.snapshotOutline()&&document.getElementById('passport-canvas').style.display!=='none');
  await page.locator('#toggle-guidelines').uncheck();
  const ui=id=>page.locator('#passport-outline-'+id), dlg=ui('dialog'), tool=ui('canvas');
  const output=()=>page.evaluate(()=>passportStudio.renderCroppedPhoto().toDataURL());
  const source=()=>page.evaluate(()=>{
   const im=passportStudio.rawImage,c=document.createElement('canvas');c.width=im.naturalWidth;c.height=im.naturalHeight;
   c.getContext('2d').drawImage(im,0,0);return c.toDataURL();
  });
  const before=await output(), original=await source();
  const open=async()=>{await ui('open').tap();await dlg.waitFor({state:'visible'});assert.equal(await ui('apply').isDisabled(),true);};
  const point=async(x,y)=>{
   const box=await tool.boundingBox();
   assert.ok(box.width<=390);
   await tool.tap({position:{x:x*box.width/320,y:y*box.height/400}});
  };
  const polygon=async()=>{for(const [x,y] of [[87,30],[230,30],[230,215],[255,238],[255,397],[65,397],[65,238],[87,215]])await point(x,y);};
  const color='#1763d4';
  await open();
  await tool.focus();await tool.press('ArrowUp');await tool.press('Enter');
  assert.match(await ui('status').innerText(),/বিন্দু: 1/);
  await ui('undo').tap();assert.match(await ui('status').innerText(),/বিন্দু: 0/);
  for(const [x,y] of [[35,50],[290,350],[35,350],[290,50]])await point(x,y);
  await ui('preview').tap();assert.match(await ui('status').innerText(),/ছেদ/);
  assert.equal(await ui('apply').isDisabled(),true);
  assert.equal(await output(),before);
  await ui('clear').tap();
  for(const [x,y] of [[30,30],[35,31],[32,35]])await point(x,y);
  await ui('preview').tap();assert.match(await ui('status').innerText(),/যথেষ্ট জায়গা/);
  assert.equal(await ui('apply').isDisabled(),true);
  await ui('clear').tap();await polygon();await ui('color').fill(color);await ui('preview').tap();
  assert.equal(await ui('apply').isDisabled(),false);
  assert.equal(await output(),before,'Preview must not change export');
  await page.keyboard.press('Escape');await dlg.waitFor({state:'hidden'});
  assert.equal(await output(),before,'Cancel must leave export identical');
  await open();await polygon();await ui('color').fill(color);await ui('preview').tap();
  await ui('apply').tap();await dlg.waitFor({state:'hidden'});
  const masked=await output();assert.notEqual(masked,before);
  assert.equal(await source(),original,'Original photo pixels must remain unchanged');
  const check=await page.evaluate(()=>{
   const c=passportStudio.cutoutCanvas, g=c.getContext('2d'), d=g.getImageData(0,0,c.width,c.height).data,
    raw=document.createElement('canvas');raw.width=c.width;raw.height=c.height;
   const rg=raw.getContext('2d');rg.drawImage(passportStudio.rawImage,0,0);
   const original=rg.getImageData(0,0,c.width,c.height).data;
   let rgbaMismatch=0, opaque=0, transparent=0, mixed=0;
   for(let i=0;i<d.length;i+=4) {
    if(d[i+3]===0)transparent++;
    else if(d[i+3]!==255)mixed++;
    else{opaque++;if(d.slice(i,i+4).some((v,j)=>v!==original[i+j]))rgbaMismatch++;}
   }
   const at=(x,y)=>Array.from(d.slice((y*c.width+x)*4,(y*c.width+x)*4+4));
   return {rgbaMismatch,opaque,transparent,mixed,points:[at(114,65),at(122,165),at(125,278),at(86,105),at(2,2)]};
  });
  assert.equal(check.rgbaMismatch,0);assert.equal(check.mixed,0);
  assert.ok(check.opaque>39000&&check.transparent>39000,JSON.stringify(check));
  assert.deepEqual(check.points,[[40,48,32,255],[179,123,88,255],[61,129,82,255],[245,224,146,255],[0,0,0,0]]);
  await page.evaluate(()=>{passportStudio.state.brightness=65;passportStudio.state.contrast=25;passportStudio.state.skinSmoothing=.6;});
  assert.equal(await output(),masked,'Manual outline export bypasses face/color adjustments');
  await page.locator('#btn-passport-compare-bg').tap();
  assert.equal(await output(),masked,'Comparing should not modify corrected export');
  await page.locator('#btn-passport-compare-bg').tap();
  const read=async(download)=>{const stream=await download.createReadStream();const chunks=[];for await(const chunk of stream)chunks.push(chunk);return Buffer.concat(chunks);};
  const [pngDownload]=await Promise.all([page.waitForEvent('download'),page.locator('#btn-download-single').tap()]);
  const png=await read(pngDownload);
  const pngCheck=await page.evaluate(async(data)=>{
   const im=new Image();im.src='data:image/png;base64,'+data;await im.decode();
   const c=document.createElement('canvas');c.width=im.width;c.height=im.height;const g=c.getContext('2d');g.drawImage(im,0,0);
   const d=g.getImageData(0,0,c.width,c.height).data;let color=0,face=0,cloth=0;
   for(let i=0;i<d.length;i+=4){if(d[i]===23&&d[i+1]===99&&d[i+2]===212&&d[i+3]===255)color++;
    if(d[i]===179&&d[i+1]===123&&d[i+2]===88&&d[i+3]===255)face++;
    if(d[i]===61&&d[i+1]===129&&d[i+2]===82&&d[i+3]===255)cloth++;}
   return {color,face,cloth,width:c.width,height:c.height};
  },png.toString('base64'));
  assert.ok(pngCheck.color>5000&&pngCheck.face>5000&&pngCheck.cloth>5000,JSON.stringify(pngCheck));
  await page.locator('#passport-a4-four-preset').tap();
  const [pdfDownload]=await Promise.all([page.waitForEvent('download'),page.locator('#btn-inline-download-pdf').tap()]);
  const pdf=await read(pdfDownload);assert.match(pdf.toString('latin1'),/\/MediaBox \[0 0 841\.88\d+ 595\.27\d+\]/);
  if(process.env.CAMLAB_TEST_PASS_OUTLINE_PDF)fs.writeFileSync(process.env.CAMLAB_TEST_PASS_OUTLINE_PDF,pdf);
  const errorsFromCore=await page.evaluate(()=>[
   PassportOutline.validate([{x:-1,y:0},{x:200,y:1},{x:200,y:300}],320,400),
   PassportOutline.validate([{x:1,y:1},{x:200,y:1},{x:20,y:1},{x:100,y:300}],320,400),
   PassportOutline.validate([{x:1,y:1},{x:200,y:1},{x:100,y:300}],320,9999)]);
  assert.deepEqual(errorsFromCore,['range','cross','size']);
  await open();await polygon();await ui('preview').tap();
  await page.evaluate(fixture=>new Promise(resolve=>passportStudio.loadImage(fixture,resolve)),fixture);
  await ui('apply').tap();assert.match(await ui('status').innerText(),/ছবিটি বদলেছে/);
  assert.equal(await page.evaluate(()=>passportStudio.bgCutoutEnabled),false,'A stale outline cannot contaminate a new photo');
  await ui('cancel').tap();assert.equal(await source(),original);
  assert.deepEqual(remote,[]);assert.deepEqual(errors,[]);
  console.log('Cold offline manual outline: touch/keyboard, invalid/cancel/stale refusal, unchanged source, exact RGBA '+JSON.stringify(check)+', downloaded custom PNG '+JSON.stringify(pngCheck)+', A4 landscape PDF, zero network.');
 }finally{await browser.close();}
})().catch(err=>{console.error(err);process.exitCode=1});
