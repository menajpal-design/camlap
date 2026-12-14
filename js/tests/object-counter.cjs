/* Optional, actual-model browser gate. Use verified local model/cat paths.
 * Reuses the offline runtime fixture directory; no model fixture is bundled.
 */
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {createHash} = require('node:crypto');

const base = process.env.CAMLAB_TEST_URL || 'http://127.0.0.1:48121/';
const runtime = process.env.CAMLAB_RUNTIME_DIR;
const model = process.env.CAMLAB_COCO_MODEL;
const cat = process.env.CAMLAB_COCO_CAT;
const sha = bytes => createHash('sha256').update(bytes).digest('hex');
assert.ok(runtime && model && cat, 'Set CAMLAB_RUNTIME_DIR, CAMLAB_COCO_MODEL and CAMLAB_COCO_CAT.');
assert.equal(sha(fs.readFileSync(model)), 'b8fba5e404077d4048d27fcd1667e85e27e192eb9bf51e696c46a3acd7d21058');
assert.equal(sha(fs.readFileSync(cat)), 'cf6f3c4befa148732c7453e0de5afab00f682427435fead2d88b07a9615cdac2');
const allowed = new Set(['jspdf.umd.min.js','tesseract.min.js','worker.min.js','tesseract-core-lstm.wasm.js',
    'ben.traineddata.gz','eng.traineddata.gz','ort.min.js','ort-wasm-simd-threaded.mjs','ort-wasm-simd-threaded.wasm']);

(async () => {
    const browser = await chromium.launch({ executablePath:process.env.CAMLAB_TEST_CHROMIUM,args:['--no-sandbox'] });
    try {
        const context = await browser.newContext({acceptDownloads:true});
        let offline = false, countPhase = false;
        const leaks = [], startupAttempts = [];
        await context.route('**/*', route => {
            const url=new URL(route.request().url());
            // Nothing used for inference can hit transport after the actual cold reload.
            if (offline) {
                if (!url.pathname.endsWith('/sw.js')) (countPhase ? leaks : startupAttempts).push(url.href);
                return route.abort();
            }
            if (url.origin===new URL(base).origin) return route.continue();
            const name=path.basename(url.pathname);
            if (!allowed.has(name)) return route.abort();
            return route.fulfill({path:path.join(runtime,name),contentType:name.endsWith('.wasm')?'application/wasm':
                /\.m?js$/.test(name)?'text/javascript':'application/octet-stream',headers:{'access-control-allow-origin':'*'}});
        });
        const page=await context.newPage();
        await page.goto(base);
        await page.locator('.cs-tab-item[data-screen="screen-me"]').click();
        await page.locator('#camlab-offline-status[data-state="shell-ready"]').waitFor({state:'attached'});
        await page.locator('#camlab-offline-prepare').click();
        await page.locator('#camlab-offline-status[data-state="ready"]').waitFor({state:'attached',timeout:60000});
        offline=true;
        await context.setOffline(true);
        await page.reload();
        await page.waitForFunction(() => window.AiDocDetector?.isReady());
        assert.deepEqual(startupAttempts, [], 'Cold offline startup did not need transport');
        countPhase=true;
        await page.locator('.cs-tab-item[data-screen="screen-tools"]').click();
        await page.locator('[data-action="tool-count"]').click();
        const modal=page.locator('#cs-count-modal');
        await modal.locator('summary').click();
        const input=modal.locator('#count-upload-input'), modelInput=modal.locator('#count-model-file');
        const count=modal.locator('#btn-count-model-run');
        const status=want=>page.waitForFunction(s=>document.getElementById('count-model-status').textContent.includes(s),want);
        const canvas=modal.locator('#count-canvas');
        const pins=()=>modal.locator('#count-total-badge').innerText();
        await input.setInputFiles({name:'public-coco39769.png',mimeType:'image/png',buffer:fs.readFileSync(cat)});
        await page.waitForFunction(()=>document.getElementById('count-source-status').textContent==='');
        await canvas.click({position:{x:120,y:110}});
        assert.match(await pins(), /1$/);
        await count.click();
        await status('সঠিক লোকাল ONNX');
        assert.match(await pins(), /1$/);
        await modelInput.setInputFiles(model);
        assert.equal(await categoryCount(page),9);
        await count.click();
        await status('বিড়াল 1টি');
        assert.match(await pins(), /1$/);
        await modal.locator('#count-model-score').fill('30');
        await count.click();
        await status('বিড়াল 2টি');
        assert.match(await pins(), /1$/);
        const blueSides=await canvas.evaluate(c=>{
            const d=c.getContext('2d').getImageData(0,0,c.width,c.height).data;
            const at=(x,y)=>Array.from(d.slice((y*c.width+x)*4,(y*c.width+x)*4+3)).join(',');
            return [[55,130],[286,130]].map(([x,y])=>[x-1,x,x+1].some(xx=>at(xx,y)==='56,189,248'));
        });
        assert.deepEqual(blueSides,[true,true], 'two independently localized detections on left and right');
        await modal.locator('#btn-count-auto').click();
        assert.match(await pins(), /1$/);
        const bad=fs.readFileSync(model);
        bad[0]^=1;
        await modelInput.setInputFiles({name:'same-size-wrong.onnx',mimeType:'application/octet-stream',buffer:bad});
        await count.click();
        await status('SHA-256');
        await page.waitForFunction(()=>document.getElementById('count-model-status').textContent.includes('মডেল মেলেনি'));
        assert.match(await pins(), /1$/);

        const white=await page.evaluate(()=>{
            const canvas=document.createElement('canvas');canvas.width=640;canvas.height=480;
            const ctx=canvas.getContext('2d');ctx.fillStyle='#fff';ctx.fillRect(0,0,640,480);
            return canvas.toDataURL().split(',')[1];
        });
        await input.setInputFiles({name:'blank.png',mimeType:'image/png',buffer:Buffer.from(white,'base64')});
        await page.waitForFunction(()=>document.getElementById('count-source-status').textContent==='');
        await canvas.click({position:{x:120,y:110}});
        await modelInput.setInputFiles(model);
        await count.click();
        await status('বিড়াল 0টি');
        assert.match(await pins(), /1$/);

        // Corrupt a previously verified JS response without changing its
        // size or stamp. Count must refuse, evict it and not fetch a fallback.
        await page.evaluate(async()=>{
            const runtime=(await caches.keys()).find(name=>name.endsWith('runtime:1'));
            const c=await caches.open(runtime);
            const req=(await c.keys()).find(request=>request.url.endsWith('/__camlab_ocr/ort.min.js'));
            const valid=req && await c.match(req);
            if(!valid)throw new Error('runtime not found');
            const bytes=new Uint8Array(await valid.arrayBuffer());
            bytes[10]^=1;
            await c.put(req,new Response(bytes,{headers:valid.headers}));
        });
        await count.click();
        await status('রানটাইম পাওয়া যায়নি');
        assert.match(await pins(), /1$/);
        assert.equal(await page.evaluate(async()=>{
            const runtime=(await caches.keys()).find(name=>name.endsWith('runtime:1'));
            const c=await caches.open(runtime);
            return (await c.keys()).some(request=>request.url.endsWith('/__camlab_ocr/ort.min.js'));
        }),false,'corrupt cached runtime must be removed');
        assert.deepEqual(leaks,[]);
        console.log('Cold offline semantic object Count: genuine localized cats (1 @ 50%, 2 @ 30%), blank zero, model/runtime refusals, separate preserved pins and no inference transport.');
    } finally { await browser.close(); }
})().catch(error=>{console.error(error);process.exitCode=1;});
async function categoryCount(page) {
    return page.locator('#count-model-category option').count();
}
