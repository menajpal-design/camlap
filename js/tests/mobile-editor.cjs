/* Actual crop→whiten→compare→save on small mobile screens, from a cold offline shell. */
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const path = require('node:path');
const base = process.env.CAMLAB_TEST_URL || 'http://127.0.0.1:48121/';
const fixtureRuntime = process.env.CAMLAB_RUNTIME_DIR;
assert.ok(fixtureRuntime, 'Set CAMLAB_RUNTIME_DIR to scripts/fetch-web-test-runtime.sh output.');
const runtime = new Set(['jspdf.umd.min.js','tesseract.min.js','worker.min.js','tesseract-core-lstm.wasm.js',
    'ben.traineddata.gz','eng.traineddata.gz','ort.min.js','ort-wasm-simd-threaded.mjs','ort-wasm-simd-threaded.wasm']);

async function main() {
    const browser = await chromium.launch({ executablePath:process.env.CAMLAB_TEST_CHROMIUM,args:['--no-sandbox'] });
    try {
        const context = await browser.newContext({viewport:{width:320,height:568},isMobile:true,hasTouch:true,deviceScaleFactor:1});
        const outgoing=[]; let offline=false;
        await context.route('**/*', route => {
            const url = new URL(route.request().url());
            if (offline) {
                if (!url.pathname.endsWith('/sw.js') && !url.pathname.endsWith('/mobile-editor-network-canary')) outgoing.push(url.href);
                return route.abort();
            }
            if (url.origin===new URL(base).origin) return route.continue();
            const name=path.basename(url.pathname);
            if (!runtime.has(name)) return route.abort();
            const type=name.endsWith('.wasm')?'application/wasm':/\.m?js$/.test(name)?'text/javascript':'application/octet-stream';
            return route.fulfill({path:path.join(fixtureRuntime,name),contentType:type,headers:{'access-control-allow-origin':'*'}});
        });
        const page=await context.newPage();
        await page.goto(base);
        await page.locator('.cs-tab-item[data-screen="screen-me"]').tap();
        await page.locator('#camlab-offline-status[data-state="shell-ready"]').waitFor({state:'attached'});
        await page.locator('#camlab-offline-prepare').tap();
        await page.locator('#camlab-offline-status[data-state="ready"]').waitFor({state:'attached',timeout:60000});
        offline=true;
        await context.setOffline(true);
        await page.reload();
        await page.waitForFunction(() => document.body.dataset.camlabReady === 'true');
        // navigator.onLine is not a network probe on Chromium mobile emulation.
        // The controlled shell must have loaded, but uncached transport must fail.
        assert.equal(await page.evaluate(async()=>{
            try { await fetch('mobile-editor-network-canary',{cache:'no-store'}); return false; }
            catch { return Boolean(navigator.serviceWorker.controller); }
        }),true);
        const { file, sentinel } = await page.evaluate(async () => {
            const sheet=document.createElement('canvas');sheet.width=640;sheet.height=830;
            const g=sheet.getContext('2d');
            g.fillStyle='#f1eee4';g.fillRect(0,0,640,830);
            g.fillStyle='#a0a0a0';g.fillRect(0,0,275,830);
            g.font='bold 39px sans-serif';g.fillStyle='#262326';g.fillText('বাংলা নথি',62,100);
            for (let i=0;i<8;i++) g.fillRect(60,180+i*61,490,3);
            g.strokeStyle='#b5253d';g.lineWidth=3;g.strokeRect(325,450,92,68);
            const file=sheet.toDataURL();
            const unrelated={id:'editor-unrelated',title:'Unrelated',category:'All Docs',pages:[file,file],
                originalPages:[file,file],pageCount:2,thumbnail:file,pageOcr:['one','two']};
            csEngine.documents.unshift(unrelated);
            if (!await csEngine.saveToStorage()) throw new Error('Synthetic baseline not saved');
            return { file, sentinel:JSON.stringify(unrelated) };
        });
        const paper=Buffer.from(file.split(',')[1],'base64');
        const geometry = selector => page.locator(selector).evaluate(el=>{
            const r=el.getBoundingClientRect(),cx=r.x+r.width/2,cy=r.y+r.height/2;
            const hit=document.elementFromPoint(cx,cy);
            return {width:r.width,height:r.height,
                full:r.width>0&&r.height>0&&r.x>=0&&r.y>=0&&r.right<=innerWidth+.5&&r.bottom<=innerHeight+.5,
                hit:hit===el||el.contains(hit)};
        });
        const color = () => page.locator('#cs-filter-viewport-wrap canvas').evaluate(c=>
            [...c.getContext('2d').getImageData(Math.round(c.width*.18),Math.round(c.height*.15),1,1).data]);
        const previousDoc = () => page.evaluate(()=>JSON.stringify(csEngine.documents.find(doc=>doc.id==='editor-unrelated')));
        const expectedMin = [[320,568,250],[360,640,320],[390,700,385],[320,480,165]];
        for (const [width,height,minPreview] of expectedMin) {
            await page.setViewportSize({width,height});
            const docCount=await page.evaluate(()=>{
                localStorage.setItem('camlab_auto_crop','false');
                localStorage.setItem('camlab_default_filter','original');
                csEngine.exposure=19; // A previous edit must not tint the next source.
                navigateToScreen('screen-home');
                csEngine.currentDocId='editor-unrelated';
                return csEngine.documents.length;
            });
            await page.locator('#cs-batch-upload-home').setInputFiles({name:`paper-${width}.png`,mimeType:'image/png',buffer:paper});
            const crop=page.getByRole('dialog',{name:'ক্রপ ও সীমানা নির্ধারণ'});
            const cropNext=crop.getByRole('button',{name:'পরবর্তী',exact:true});
            await page.waitForFunction(()=>document.querySelector('#cs-crop-screen.active') && !document.getElementById('cs-btn-crop-done').disabled);
            assert.equal(await page.evaluate(()=>document.activeElement.id),'cs-btn-crop-close');
            assert.ok((await geometry('#cs-crop-canvas')).hit);
            assert.ok((await geometry('#cs-btn-crop-done')).full);
            await cropNext.tap();
            const editor=page.getByRole('dialog',{name:'পেজের ফিল্টার ও সম্পাদনা'});
            const soft=editor.getByRole('button',{name:'নরম সাদা',exact:true});
            const compare=editor.getByRole('button',{name:'আসল দেখুন'});
            assert.equal(await page.evaluate(()=>document.activeElement.id),'cs-btn-filter-back');
            await editor.getByRole('textbox',{name:'ডকুমেন্টের নাম'}).waitFor();
            assert.ok(await editor.getByRole('slider',{name:'উজ্জ্বলতা',exact:true}).isHidden());
            const preview=await geometry('#cs-filter-viewport-wrap canvas');
            assert.ok(preview.full&&preview.hit&&preview.height>=minPreview,JSON.stringify({width,height,preview}));
            for(const sel of ['[data-filter="paper_soft"]','#cs-btn-filter-done','#cs-btn-filter-next','#cs-btn-filter-compare']){
                const g=await geometry(sel);
                assert.ok(g.full&&g.hit&&g.height>=44,JSON.stringify({width,height,sel,g}));
            }
            const original=await color();
            assert.deepEqual(original,[160,160,160,255]);
            if(width===320) {
                await soft.focus();
                await page.keyboard.press('Enter');
            } else await soft.tap();
            assert.equal(await soft.getAttribute('aria-pressed'),'true');
            const whitened=await color();
            assert.ok(whitened[0]-original[0]>=45,JSON.stringify({original,whitened}));
            await compare.tap();
            assert.equal(await compare.getAttribute('aria-pressed'),'true');
            assert.deepEqual(await color(),original);
            await soft.tap(); // A filter change while viewing Original must immediately show After.
            assert.equal(await compare.getAttribute('aria-pressed'),'false');
            assert.deepEqual(await color(),whitened);
            await compare.tap();
            assert.deepEqual(await color(),original);
            await compare.tap();
            assert.deepEqual(await color(),whitened);

            await editor.locator('#cs-filter-adjustments summary').tap();
            await editor.getByRole('slider',{name:'উজ্জ্বলতা',exact:true}).waitFor({state:'visible'});
            assert.ok(await editor.locator('#cs-btn-filter-apply-all').isHidden(),
                'A new scan must not offer to overwrite the previously opened library document.');
            const expanded=await geometry('#cs-filter-viewport-wrap canvas');
            assert.ok(expanded.height>45&&expanded.hit);
            assert.ok((await geometry('#cs-btn-filter-next')).hit);
            await editor.locator('#cs-filter-adjustments summary').tap();

            const bottom=editor.locator('#cs-btn-filter-next');
            await bottom.focus();
            await page.keyboard.press('Tab');
            assert.equal(await page.evaluate(()=>document.activeElement.id),'cs-btn-filter-back');
            await bottom.tap();
            await editor.waitFor({state:'hidden'});
            await page.waitForFunction(n=>csEngine.documents.length===n+1 && document.body.dataset.libraryStorage==='saved',docCount);
            assert.equal(await previousDoc(),sentinel);
            const saved=await page.evaluate(async()=>{
                const doc=csEngine.documents.find(d=>d.id===csEngine.currentDocId);
                const image=await loadImageAsync(doc.pages[0]);
                const c=document.createElement('canvas');c.width=image.width;c.height=image.height;
                const g=c.getContext('2d');g.drawImage(image,0,0);
                return g.getImageData(Math.round(c.width*.18),Math.round(c.height*.15),1,1).data[0];
            });
            assert.ok(saved-original[0]>=43,{original,saved});
            console.log(`${width}×${height}: preview ${Math.round(preview.width)}×${Math.round(preview.height)} CSS px, visible crop/Soft Paper/compare/saves, paper ${original[0]}→${whitened[0]}, saved ${saved}, unrelated record untouched`);
        }
        const ids = () => page.evaluate(() => csEngine.documents.map(doc => doc.id).sort());
        const persistedIds = await ids();
        await page.reload();
        await page.waitForFunction(() => document.body.dataset.camlabReady === 'true');
        assert.deepEqual(await ids(),persistedIds,'Every saved record, including the existing sample, must survive reload.');
        assert.equal(await previousDoc(),sentinel);

        await page.evaluate(async file => {
            const doc={ id:'mobile-apply-intent',title:'Explicit two-page target',category:'All Docs',
                pages:[file,file],originalPages:[file,file],pageCount:2,thumbnail:file,pageOcr:['one','two'] };
            csEngine.documents.unshift(doc);
            await csEngine.saveToStorage();
            openDocumentDetail(doc.id,true);
        }, file);
        await page.locator('.cs-docpage-card[data-page-idx="0"] .cs-docpage-thumb').tap();
        await page.locator('[data-pv-action="filter"]').tap();
        const batchEditor=page.locator('#cs-filter-screen');
        await batchEditor.getByRole('button',{name:'নরম সাদা',exact:true}).tap();
        await batchEditor.locator('#cs-filter-adjustments summary').tap();
        let confirmed=0;
        page.once('dialog', async dialog=>{
            if (dialog.type()==='confirm' && dialog.message().includes('Explicit two-page target')) confirmed++;
            await dialog.accept();
        });
        await batchEditor.locator('#cs-btn-filter-apply-all').tap();
        await batchEditor.waitFor({state:'hidden'});
        await page.waitForFunction(()=>document.body.dataset.libraryStorage==='saved');
        assert.equal(confirmed,1,'Expected explicit confirmation naming the target document.');
        const bulk=await page.evaluate(()=>csEngine.documents.find(doc=>doc.id==='mobile-apply-intent'));
        assert.deepEqual(bulk.originalPages,[file,file]);
        assert.equal(bulk.pages.length,2);
        assert.ok(bulk.pages.every(source=>source.startsWith('data:image/jpeg;base64,')&&source!==file));
        assert.deepEqual(bulk.pageOcr,['one','two'], 'tone-only edits retain previously reviewed text');
        assert.equal(await previousDoc(),sentinel);
        assert.deepEqual(outgoing,[]);
        console.log('Explicit two-page apply-all: confirmation, both edits saved, originals and unrelated document retained.');
    } finally { await browser.close(); }
}
main().catch(error=>{console.error(error);process.exitCode=1;});
