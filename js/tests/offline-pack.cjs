/**
 * Test Cam Lab from a local static server (default :48121).
 * Needs Playwright Chromium, Poppler and a Bengali system font (e.g. fonts-noto-core).
 * Optional CAMLAB_TEST_URL, CAMLAB_TEST_CHROMIUM and CAMLAB_RUNTIME_DIR.
 * The optional runtime directory contains the six exact pinned assets in sw.js.
 * When provided it replaces only the online asset origin for reproducible tests.
 */
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { execFileSync } = require('node:child_process');

const appUrl = process.env.CAMLAB_TEST_URL || 'http://127.0.0.1:48121/';
const appOrigin = new URL(appUrl).origin;
const assetDir = process.env.CAMLAB_RUNTIME_DIR;

async function main() {
    const tempDir = fs.mkdtempSync(path.join(os.tmpdir(), 'camlab-offline-pack-'));
    const browser = await chromium.launch({
        executablePath: process.env.CAMLAB_TEST_CHROMIUM,
        headless: true,
        args: ['--no-sandbox']
    });
    try {
        const context = await browser.newContext({ acceptDownloads: true });
        const runtimeFiles = new Set([
            'jspdf.umd.min.js', 'tesseract.min.js', 'worker.min.js',
            'tesseract-core-lstm.wasm.js', 'ben.traineddata.gz', 'eng.traineddata.gz'
        ]);
        let offline = false;
        let outgoingWhileOffline = 0;
        let blockLanguage = true;
        await context.route('**/*', route => {
            const url = new URL(route.request().url());
            if (url.origin === appOrigin) return route.continue();
            const name = path.basename(url.pathname);
            if (!runtimeFiles.has(name)) return route.abort();
            if (offline) {
                outgoingWhileOffline++;
                return route.abort();
            }
            if (blockLanguage && name === 'eng.traineddata.gz') {
                return route.fulfill({ status: 503, headers: { 'access-control-allow-origin': '*' } });
            }
            if (assetDir) {
                return route.fulfill({
                    path: path.join(assetDir, name),
                    contentType: name.endsWith('.js') ? 'text/javascript' : 'application/octet-stream',
                    headers: { 'access-control-allow-origin': '*' }
                });
            }
            return route.continue();
        });
        const page = await context.newPage();
        await page.goto(appUrl);

        const chooseSettings = () => page.locator('.cs-tab-item[data-screen="screen-me"]').click();
        const state = (value) => page.waitForFunction(expected =>
            document.getElementById('camlab-offline-status')?.dataset.state === expected,
        value, { timeout: 90000 });
        const downloadAssets = () => page.locator('#camlab-offline-prepare').click();
        await chooseSettings();
        await state('shell-ready');

        // A failed asset never counts as prepared; the partial pack is retryable.
        await downloadAssets();
        await state('error');
        blockLanguage = false;
        await downloadAssets();
        await state('ready');

        // Switch transport off before a cold reload; no browser/server document
        // upload and no worker/CDN request is allowed to satisfy recognition.
        offline = true;
        await context.setOffline(true);
        await page.reload();
        await state('ready');
        const text = await page.evaluate(async () => {
            const canvas = document.createElement('canvas');
            canvas.width = 1300;
            canvas.height = 440;
            const ctx = canvas.getContext('2d');
            ctx.fillStyle = 'white';
            ctx.fillRect(0, 0, canvas.width, canvas.height);
            ctx.fillStyle = 'black';
            ctx.font = '88px "Noto Sans Bengali", sans-serif';
            ctx.fillText('বাংলা লেখা', 80, 140);
            ctx.font = '88px sans-serif';
            ctx.fillText('Cam Lab scanner', 80, 330);
            const recognized = await new OCREngine().recognizeText(canvas);
            const id = 'test-offline';
            csEngine.documents = [{ id, title: 'Synthetic offline test',
                pages: [canvas.toDataURL('image/png')], pageOcr: [recognized] }];
            csEngine.currentDocId = id;
            openPDFExportDialog(id);
            return recognized;
        });
        assert.match(text, /বাংলা লেখা/);
        assert.match(text, /Cam Lab scanner/);
        await page.locator('#pdf-opt-searchable').setChecked(true);
        const [download] = await Promise.all([
            page.waitForEvent('download'),
            page.locator('#btn-download-final-pdf').click()
        ]);
        const out = path.join(tempDir, 'offline.pdf');
        await download.saveAs(out);
        const extracted = execFileSync('pdftotext', [out, '-'], { encoding: 'utf8' });
        assert.match(extracted, /বাংলা লেখা/);
        assert.match(extracted, /Cam Lab scanner/);
        await page.evaluate(() => {
            const active = csEngine.documents[0];
            csEngine.documents = [
                { id: 'other', title: 'Other document', pages: active.pages, ocrText: 'NOT THIS DOCUMENT' },
                { ...active, pageOcr: [], ocrText: '' }
            ];
            document.getElementById('ocr-output').value = 'NOT THE STUDIO TEXT';
        });
        const [office] = await Promise.all([
            page.waitForEvent('download', { timeout: 90000 }),
            page.locator('[data-action="tool-to-word"]').evaluate(button => button.click())
        ]);
        const officePath = path.join(tempDir, 'offline.docx');
        await office.saveAs(officePath);
        const wordXml = execFileSync(process.env.CAMLAB_TEST_PYTHON || 'python3', ['-c',
            'import sys,zipfile; print(zipfile.ZipFile(sys.argv[1]).read("word/document.xml").decode())',
            officePath], { encoding: 'utf8' });
        assert.match(wordXml, /বাংলা লেখা/);
        assert.match(wordXml, /Cam Lab scanner/);
        assert.doesNotMatch(wordXml, /NOT (THIS|THE)/);
        await page.evaluate(() => {
            const doc = csEngine.documents.find(doc => doc.id === csEngine.currentDocId);
            const canvas = document.createElement('canvas');
            canvas.width = 120;
            canvas.height = 360;
            const ctx = canvas.getContext('2d');
            ctx.fillStyle = 'red';
            ctx.fillRect(0, 0, 120, 360);
            doc.pages.push(canvas.toDataURL('image/jpeg'));
        });
        const [slides] = await Promise.all([
            page.waitForEvent('download'),
            page.locator('[data-action="tool-to-ppt"]').evaluate(button => button.click())
        ]);
        assert.match(slides.suggestedFilename(), /\.pptx$/);
        const slidePath = path.join(tempDir, 'offline.pptx');
        await slides.saveAs(slidePath);
        execFileSync(process.env.CAMLAB_TEST_PYTHON || 'python3', ['-c', `
import sys
from pptx import Presentation
from pptx.enum.shapes import MSO_SHAPE_TYPE
deck = Presentation(sys.argv[1])
assert len(deck.slides) == 2
for slide, dimensions in zip(deck.slides, ((1300, 440), (120, 360))):
    assert len(slide.shapes) == 1
    pic = slide.shapes[0]
    assert pic.shape_type == MSO_SHAPE_TYPE.PICTURE
    assert pic.image.size == dimensions
    x, y = dimensions
    assert abs(pic.width / pic.height - x / y) < 0.001
    assert pic.left >= 0 and pic.top >= 0
    assert pic.left + pic.width <= deck.slide_width
    assert pic.top + pic.height <= deck.slide_height
`, slidePath], { stdio: 'inherit' });
        assert.equal(outgoingWhileOffline, 0);
        console.log('Offline package retry, cold restart, Bengali + English OCR, searchable PDF and selected-document Word and PowerPoint exports verified.');
    } finally {
        await browser.close();
        fs.rmSync(tempDir, { recursive: true, force: true });
    }
}

main().catch(error => { console.error(error); process.exitCode = 1; });
