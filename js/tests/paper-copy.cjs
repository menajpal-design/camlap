/* Verify the actual Doc Detail cleanup button does not overwrite either page. */
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const url = process.env.CAMLAB_TEST_URL || 'http://127.0.0.1:48121/';

(async () => {
    const browser = await chromium.launch({ executablePath: process.env.CAMLAB_TEST_CHROMIUM });
    try {
        const context = await browser.newContext({ acceptDownloads: true });
        await context.route('**/*', route => new URL(route.request().url()).origin === new URL(url).origin
            ? route.continue() : route.abort());
        const page = await context.newPage();
        await page.goto(url);
        await page.waitForFunction(() => document.body.dataset.camlabReady === 'true');
        const sources = await page.evaluate(async () => {
            const make = (w, rgb) => {
                const canvas = Object.assign(document.createElement('canvas'), {width: w, height: 140});
                const ctx = canvas.getContext('2d');
                ctx.fillStyle = `rgb(${rgb.join(',')})`;
                ctx.fillRect(0, 0, w, 140);
                ctx.fillStyle = '#764b42';
                ctx.fillRect(24, 80, 100, 3);
                return canvas.toDataURL('image/png');
            };
            const pages = [make(220,[225,223,216]),make(240,[150,144,135])];
            csEngine.documents.unshift({ id:'paper-copy', title:'paper-copy', locked:false,
                pages:pages.slice(), pageCount:2, thumbnail:pages[0], category:'All Docs', pageOcr:['one','two'] });
            if (!await csEngine.saveToStorage()) throw new Error('Could not seed local library.');
            openDocumentDetail('paper-copy', true);
            return pages;
        });

        await page.locator('#btn-smart-eraser-clean').evaluate(button => button.click());
        const dialog = page.locator('#camlab-paper-cleanup');
        await dialog.waitFor();
        await page.selectOption('#camlab-paper-cleanup-page',{value:'1'});
        await page.selectOption('#camlab-paper-cleanup-mode','original');
        const canvas = dialog.locator('canvas');
        await canvas.waitFor({state:'visible'});
        await page.waitForFunction(() => document.querySelector('#camlab-paper-cleanup-status')?.textContent.includes('240 × 140'));
        const inspect = () => canvas.evaluate(c => {
            const ctx = c.getContext('2d');
            return [c.width,c.height,ctx.getImageData(125,20,1,1).data[0],ctx.getImageData(40,81,1,1).data[0]];
        });
        assert.deepEqual(await inspect(), [240,140,150,118]);
        await page.selectOption('#camlab-paper-cleanup-mode','paper_soft');
        await canvas.waitFor({state:'visible'});
        await page.waitForFunction(() => document.querySelector('#camlab-paper-cleanup-status')?.textContent.includes('240 × 140'));
        const clean = await inspect();
        assert.deepEqual(clean.slice(0,2), [240,140]);
        assert.ok(clean[2] >= 240 && clean[3] <= 230, 'Pale paper should lift while the colored mark remains visible.');
        const [download] = await Promise.all([
            page.waitForEvent('download'),
            dialog.locator('#camlab-paper-cleanup-download').click()
        ]);
        assert.equal(download.suggestedFilename(),'CamLab-page-2-paper_soft.png');
        assert.equal(await download.failure(), null);
        const png = fs.readFileSync(await download.path());
        assert.equal(png.toString('hex', 0, 8), '89504e470d0a1a0a');
        assert.deepEqual([png.readUInt32BE(16), png.readUInt32BE(20)],[240,140]);
        await dialog.getByRole('button', {name:'বন্ধ করুন'}).click();
        await dialog.waitFor({state:'detached'});
        const selectPages = () => page.evaluate(() => {
            const doc = csEngine.documents.find(d => d.id === 'paper-copy');
            return { pages:doc.pages, ocr:doc.pageOcr };
        });
        assert.deepEqual(await selectPages(), {pages:sources,ocr:['one','two']});
        await page.reload();
        await page.waitForFunction(() => document.body.dataset.camlabReady === 'true');
        assert.deepEqual(await selectPages(), {pages:sources,ocr:['one','two']});
        console.log('Reported cleanup now preserves original page bytes and OCR across reload; second-page Soft Paper PNG copy downloaded.');
    } finally {
        await browser.close();
    }
})().catch(error => { console.error(error); process.exitCode = 1; });
