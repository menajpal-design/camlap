/* Playwright import, crop-token and camera queue acceptance. Serve web root
 * at localhost. Generate a synthetic fake camera input with:
 * ffmpeg -f lavfi -i color=c=white:s=640x480:r=8 -t 2 -pix_fmt yuv420p fake.y4m
 * Set CAMLAB_TEST_CAMERA_FIXTURE to its absolute path (required).
 */
const {chromium} = require('playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs');

(async () => {
    const url = process.env.CAMLAB_TEST_URL || 'http://127.0.0.1:48121/';
    const source = process.env.CAMLAB_TEST_CAMERA_FIXTURE;
    assert.ok(source && fs.existsSync(source), 'Set CAMLAB_TEST_CAMERA_FIXTURE to a synthetic .y4m file.');
    const browser = await chromium.launch({ executablePath:process.env.CAMLAB_TEST_CHROMIUM,
        args:['--no-sandbox','--use-fake-ui-for-media-stream','--use-fake-device-for-media-stream',
            '--use-file-for-fake-video-capture='+source] });
    try {
        const context = await browser.newContext();
        await context.route('**/*', route => new URL(route.request().url()).origin === new URL(url).origin
            ? route.continue() : route.abort());
        const page = await context.newPage();
        page.on('dialog', dialog => dialog.dismiss());
        await page.goto(url);
        await page.waitForFunction(() => document.body.dataset.camlabReady === 'true');
        const colors = await page.evaluate(() => {
            localStorage.setItem('camlab_default_filter','original');
            localStorage.setItem('camlab_auto_crop','false');
            const make = (color, width) => {
                const c = document.createElement('canvas'); c.width=width; c.height=96;
                const ctx=c.getContext('2d'); ctx.fillStyle=color;ctx.fillRect(0,0,width,96);
                return c.toDataURL('image/png').split(',')[1];
            };
            return { red:make('#ff0000',125), green:make('#00ff00',130), blue:make('#0000ff',135) };
        });
        const files = names => names.map(name => ({name:name+'.png',mimeType:'image/png',
            buffer:colors[name] ? Buffer.from(colors[name],'base64') : Buffer.from('bad-image')}));
        const docCount = () => page.evaluate(() => csEngine.documents.length);
        const inspect = () => page.evaluate(async () => {
            const pages=csEngine.documents[0].pages;
            return await Promise.all(pages.map(async source => {
                const im=new Image(); im.src=source; await im.decode();
                const c=document.createElement('canvas');c.width=im.width;c.height=im.height;
                const ctx=c.getContext('2d');ctx.drawImage(im,0,0);
                return [im.width, ...ctx.getImageData(1,1,1,1).data.slice(0,3)];
            }));
        });
        const dominant = pages => pages.map(([,r,g,b]) => r>g && r>b?'red':g>r && g>b?'green':b>r && b>g?'blue':'white');
        let before = await docCount();
        await page.locator('#cs-batch-upload-home').setInputFiles(files(['blue','bad','red','green']));
        await page.waitForFunction(n => csEngine.documents.length === n + 1, before);
        assert.deepEqual(dominant(await inspect()), ['blue','red','green']);
        assert.match(await page.locator('#cs-comfort-toast-msg').textContent(), /3টি পেজ সেভ হয়েছে; 1টি ছবি যোগ করা যায়নি/);

        // Delay the actual processing entry point, not output bytes. Cancel in
        // flight and start a different real import before the old callback returns.
        await page.evaluate(() => {
            const fn = csEngine.autoProcessAndCropImage;
            window.mediaDelayNext = true;
            csEngine.autoProcessAndCropImage = function(...args) {
                if (window.mediaDelayNext) { window.mediaDelayNext=false; window.mediaDelayed = () => fn.apply(this,args); return; }
                return fn.apply(this,args);
            };
        });
        before = await docCount();
        await page.locator('#cs-batch-upload-home').setInputFiles(files(['red','blue']));
        await page.waitForFunction(() => typeof window.mediaDelayed === 'function');
        await page.locator('#cs-batch-cancel').click();
        assert.equal(await docCount(), before);
        await page.locator('#cs-batch-upload-home').setInputFiles(files(['green','blue']));
        await page.waitForFunction(n => csEngine.documents.length === n + 1, before);
        await page.evaluate(() => { window.mediaDelayed(); delete window.mediaDelayed; });

        await page.waitForFunction(() => document.body.dataset.libraryStorage === 'saved');
        assert.deepEqual(dominant(await inspect()), ['green','blue']);
        assert.equal(await docCount(), before+1);

        // Real default single-file picker opens manual crop, without silently
        // appending to the previously open editor when saved.
        before = await docCount();
        await page.locator('#cs-batch-upload-home').setInputFiles(files(['red']));
        await page.waitForFunction(() => document.querySelector('#cs-crop-screen.active') && !document.querySelector('#cs-btn-crop-done').disabled);
        const cropNext = page.locator('#cs-crop-screen').getByRole('button', { name: 'পরবর্তী' });
        await cropNext.locator('svg[aria-hidden="true"]').waitFor({ state: 'visible' });
        await page.locator('#cs-btn-crop-rotate svg').waitFor({ state: 'visible' });
        await cropNext.click();
        const filterSave = page.locator('.cs-filter-topbar').getByRole('button', { name: 'সংরক্ষণ', exact: true });
        await filterSave.locator('svg[aria-hidden="true"]').waitFor({ state: 'visible' });
        await filterSave.click();
        assert.equal(await docCount(), before+1);
        assert.deepEqual(dominant(await inspect()), ['red']);

        // Delay AI boundary results for a manual crop. An older complete
        // boundary result cannot replace the newly active editor image.
        await page.evaluate(() => {
            localStorage.setItem('camlab_auto_crop','true');
            window.AiDocDetector.isReady = () => true;
            window.AiDocDetector.detectCorners = img => img.width === 125
                ? new Promise(resolve => { window.releaseOldCrop = () => resolve({detected:false}); })
                : Promise.resolve({detected:false});
        });
        await page.locator('#cs-batch-upload-home').setInputFiles(files(['red']));
        await page.waitForFunction(() => typeof window.releaseOldCrop === 'function');
        await page.locator('#cs-btn-crop-close').click();
        await page.locator('#cs-batch-upload-home').setInputFiles(files(['blue']));
        await page.waitForFunction(() => csEngine.currentImage.width === 135);
        await page.evaluate(() => window.releaseOldCrop());
        await page.waitForFunction(() => !document.querySelector('#cs-btn-crop-done').disabled);
        assert.equal(await page.evaluate(() => csEngine.currentImage.width), 135);
        await page.locator('#cs-btn-crop-close').click();
        await page.evaluate(() => {
            window.AiDocDetector.isReady = () => false;
            localStorage.setItem('camlab_auto_crop','false');
            navigateToScreen('screen-home');
            window.mediaDelayNext = true;
        });

        const openCamera = async () => {
            await page.locator('[data-action="camera-docs"]').first().click();
            await page.waitForFunction(() => document.querySelector('#cs-camera-video').readyState >= 2);
        };
        await openCamera();
        const grid = page.getByRole('button', { name: 'গ্রিড গাইড' });
        await grid.locator('svg[aria-hidden="true"]').waitFor({ state: 'visible' });
        await grid.click();
        assert.equal(await grid.getAttribute('aria-pressed'), 'true');
        await page.locator('#cs-camera-grid-overlay').waitFor({ state: 'visible' });
        await grid.click();
        assert.equal(await grid.getAttribute('aria-pressed'), 'false');
        const gallery = page.getByLabel('গ্যালারি থেকে ছবি ইমপোর্ট', { exact: true });
        await gallery.focus();
        assert.equal(await gallery.evaluate(input => input === document.activeElement), true);
        await page.locator('#cs-btn-mode-batch').click();
        await page.locator('#cs-btn-shutter').click();
        await page.waitForFunction(() => typeof window.mediaDelayed === 'function');
        // The original pending frame was not published. Closing via real UI
        // and dismissing the save prompt discards it before a new session.
        await page.locator('#cs-btn-close-camera').click();
        await openCamera();
        await page.evaluate(() => { window.cameraOldCallback=window.mediaDelayed; delete window.mediaDelayed; });
        await page.locator('#cs-btn-shutter').click();
        await page.locator('#cs-camera-import-file').setInputFiles(files(['blue','red']));
        await page.evaluate(() => window.cameraOldCallback());
        await page.waitForFunction(() => cameraSessionPages.length === 3 && pendingBgCount === 0);
        before=await docCount();
        await page.locator('#cs-btn-camera-complete').click();
        await page.waitForFunction(n => csEngine.documents.length === n+1,before);
        assert.deepEqual(dominant(await inspect()), ['white','blue','red']);
        assert.equal(await docCount(),before+1);
        console.log('Ordered batch + unreadable page, cancellation isolation, manual crop, stale crop result, and fake-camera ordered batch all passed.');
    } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode=1; });
