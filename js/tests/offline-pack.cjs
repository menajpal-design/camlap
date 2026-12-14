/**
 * Test Cam Lab from a local static server (default :48121).
 * Needs Playwright Chromium, Poppler, Pillow and a Bengali system font (e.g. fonts-noto-core).
 * Playwright 1.57+ is required to route Chromium service worker requests.
 * Set CAMLAB_RUNTIME_DIR to the output of scripts/fetch-web-test-runtime.sh.
 * Optional: CAMLAB_TEST_URL, CAMLAB_TEST_CHROMIUM and CAMLAB_TEST_PYTHON.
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
const [major, minor] = require('playwright/package.json').version.split('.').map(Number);
assert.ok(major > 1 || (major === 1 && minor >= 57), 'Service worker routing requires Playwright 1.57 or later.');
assert.ok(assetDir, 'Set CAMLAB_RUNTIME_DIR using scripts/fetch-web-test-runtime.sh.');
const runtimeFiles = new Set([
    'jspdf.umd.min.js', 'tesseract.min.js', 'worker.min.js',
    'tesseract-core-lstm.wasm.js', 'ben.traineddata.gz', 'eng.traineddata.gz',
    'ort.min.js', 'ort-wasm-simd-threaded.mjs', 'ort-wasm-simd-threaded.wasm'
]);
for (const asset of runtimeFiles) fs.accessSync(path.join(assetDir, asset), fs.constants.R_OK);

async function main() {
    const tempDir = fs.mkdtempSync(path.join(os.tmpdir(), 'camlab-offline-pack-'));
    const browser = await chromium.launch({
        executablePath: process.env.CAMLAB_TEST_CHROMIUM,
        headless: true,
        args: ['--no-sandbox']
    });
    try {
        const context = await browser.newContext({ acceptDownloads: true });
        let offline = false;
        let outgoingWhileOffline = 0;
        const disallowedOutbound = [];
        let blockLanguage = true;
        let corruptLanguage = false;
        let injectedCorruptions = 0;
        let injectedFailures = 0;
        await context.route('**/*', route => {
            const url = new URL(route.request().url());
            if (url.origin === appOrigin) return route.continue();
            const name = path.basename(url.pathname);
            if (!runtimeFiles.has(name)) {
                disallowedOutbound.push(url.href);
                return route.abort();
            }
            if (offline) {
                outgoingWhileOffline++;
                return route.abort();
            }
            if (blockLanguage && name === 'eng.traineddata.gz') {
                assert.ok(route.request().serviceWorker(), 'Expected the English asset to be fetched by the service worker.');
                injectedFailures++;
                return route.fulfill({
                    status: 503,
                    headers: { 'access-control-allow-origin': '*', 'cache-control': 'no-store' }
                });
            }
            if (corruptLanguage && name === 'eng.traineddata.gz') {
                const body = fs.readFileSync(path.join(assetDir, name));
                body[body.length - 1] ^= 1;
                injectedCorruptions++;
                return route.fulfill({body, contentType:'application/octet-stream',
                    headers:{'access-control-allow-origin':'*','cache-control':'no-store'}});
            }
            return route.fulfill({
                path: path.join(assetDir, name),
                contentType: name.endsWith('.wasm') ? 'application/wasm'
                    : /\.m?js$/.test(name) ? 'text/javascript' : 'application/octet-stream',
                headers: { 'access-control-allow-origin': '*' }
            });
        });
        const page = await context.newPage();
        await page.goto(appUrl);

        const chooseSettings = () => page.locator('.cs-tab-item[data-screen="screen-me"]').click();
        const state = async (expected) => {
            const status = page.locator('#camlab-offline-status');
            try {
                await page.locator(`#camlab-offline-status[data-state="${expected}"]`)
                    .waitFor({ state: 'attached', timeout: 30000 });
            } catch (cause) {
                const current = await status.getAttribute('data-state', { timeout: 1000 }).catch(() => '<missing>');
                throw new Error(`Offline pack expected "${expected}", got "${current}" (injected failures: ${injectedFailures})`, { cause });
            }
        };
        const downloadAssets = () => page.locator('#camlab-offline-prepare').click();
        await chooseSettings();
        await state('shell-ready');

        // A failed asset never counts as prepared; the partial pack is retryable.
        await downloadAssets();
        await state('error');
        assert.equal(injectedFailures, 1);
        blockLanguage = false;
        corruptLanguage = true;
        await downloadAssets();
        await state('error');
        assert.equal(injectedCorruptions, 1, 'same-length altered runtime bytes must be refused');
        const cachedEnglish = await page.evaluate(async () => {
            const name = (await caches.keys()).find(key => key.endsWith(':runtime:1'));
            return Boolean(name && await (await caches.open(name)).match(new URL('__camlab_ocr/eng.traineddata.gz',location.href)));
        });
        assert.equal(cachedEnglish,false);
        corruptLanguage = false;
        await downloadAssets();
        await state('ready');

        // Emulate the verified old pack schema: exact bytes but no new stamp.
        await page.evaluate(async () => {
            const name = (await caches.keys()).find(key => key.endsWith(':runtime:1'));
            const cache = await caches.open(name);
            const key = new URL('__camlab_ocr/ort.min.js',location.href);
            const bytes = await (await cache.match(key)).arrayBuffer();
            await cache.put(key, new Response(bytes,{headers:{'Content-Type':'text/javascript'}}));
        });

        // Switch transport off before a cold reload; no browser/server document
        // upload and no worker/CDN request is allowed to satisfy recognition.
        offline = true;
        await context.setOffline(true);
        await page.reload();
        await state('ready');
        const navigation = page.getByRole('navigation', { name: 'প্রধান নেভিগেশন' });
        await navigation.getByRole('button', { name: 'হোম' }).locator('svg[aria-hidden="true"]').waitFor({ state: 'visible' });
        await navigation.getByRole('button', { name: 'ফাইল' }).click();
        assert.equal(await navigation.getByRole('button', { name: 'ফাইল' }).getAttribute('aria-current'), 'page');
        assert.equal(await navigation.getByRole('button', { name: 'হোম' }).getAttribute('aria-current'), null);
        const artwork = await page.evaluate(async () => (await Promise.all((await caches.keys()).map(async key =>
            (await (await caches.open(key)).keys()).map(request => new URL(request.url).pathname)))).flat());
        assert.ok(artwork.every(path => !/assets\/(cs_ic_tabbar_|home_toolbar_share|ic_capture_shutter|ic_crop_|ic_filter_|ic_idcard_|icon_type_pdf|image_idcard|img_lead_idcards)/.test(path)));
        const dimensions = await page.evaluate(async () => {
            const manifest = await (await fetch('manifest.json')).json();
            return Promise.all(manifest.icons.map(async icon => {
                const image = await createImageBitmap(await (await fetch(icon.src)).blob());
                return `${image.width}x${image.height}:${icon.sizes}`;
            }));
        });
        assert.deepEqual(dimensions, ['192x192:192x192', '512x512:512x512']);
        const neural = await page.evaluate(async () => {
            await AiDocDetector.init();
            return { point: !!AiDocDetector.pointSession, t8: !!AiDocDetector.t8Session };
        });
        assert.deepEqual(neural, { point: true, t8: true }, 'Both neural models must initialize after a cold offline reload');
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
        await page.evaluate(() => {
            const makePage = rows => {
                const canvas = document.createElement('canvas');
                canvas.width = 1450;
                canvas.height = 900;
                const ctx = canvas.getContext('2d');
                ctx.fillStyle = 'white';
                ctx.fillRect(0, 0, canvas.width, canvas.height);
                ctx.fillStyle = 'black';
                ctx.font = '64px "Noto Sans Bengali", sans-serif';
                rows.forEach(([text, y]) => ctx.fillText(text, 130, y));
                return canvas.toDataURL('image/png');
            };
            csEngine.documents = [{ id: 'structured', title: 'Structured OCR', pageOcr: [],
                pages: [
                    makePage([['বাংলা লেখা', 145], ['বাংলা ভাষা', 230],
                        ['Cam Lab scanner', 575], ['Keep this editable', 660]]),
                    makePage([['Second scanned page', 140]])
                ] }];
            csEngine.currentDocId = 'structured';
        });
        await page.locator('.cs-tab-item[data-screen="screen-tools"]').click();
        const [structuredWord] = await Promise.all([
            page.waitForEvent('download', { timeout: 90000 }),
            page.locator('[data-action="tool-to-word"]').click()
        ]);
        const structuredPath = path.join(tempDir, 'structured.docx');
        await structuredWord.saveAs(structuredPath);
        execFileSync(process.env.CAMLAB_TEST_PYTHON || 'python3', ['-c', `
import sys, zipfile
import xml.etree.ElementTree as ET
with zipfile.ZipFile(sys.argv[1]) as docx:
    assert docx.testzip() is None
    xml = ET.fromstring(docx.read('word/document.xml'))
ns = {'w': 'http://schemas.openxmlformats.org/wordprocessingml/2006/main'}
paras = xml.findall('./w:body/w:p', ns)
contents = [[run.text for run in para.findall('.//w:t', ns)] for para in paras]
assert contents == [
    ['বাংলা লেখা', 'বাংলা ভাষা'], ['Cam Lab scanner', 'Keep this editable'], [], ['Second scanned page']
], contents
assert [len(para.findall('.//w:br', ns)) for para in paras] == [1, 1, 1, 0]
assert paras[2].find('.//w:br', ns).get('{' + ns['w'] + '}type') == 'page'
`, structuredPath], { stdio: 'inherit' });
        await page.evaluate(() => navigateToScreen('screen-ocr'));
        await page.locator('#btn-run-ocr').click();
        await page.waitForFunction(() => document.getElementById('ocr-output').value.includes('Keep this editable'));
        const [studioWord] = await Promise.all([
            page.waitForEvent('download'),
            page.locator('#btn-download-ocr-word').click()
        ]);
        const studioPath = path.join(tempDir, 'studio.docx');
        await studioWord.saveAs(studioPath);
        await page.locator('#ocr-output').fill('বাংলা সংশোধন\nEdited text');
        const [editedWord] = await Promise.all([
            page.waitForEvent('download'),
            page.locator('#btn-download-ocr-word').click()
        ]);
        const editedPath = path.join(tempDir, 'edited.docx');
        await editedWord.saveAs(editedPath);
        execFileSync(process.env.CAMLAB_TEST_PYTHON || 'python3', ['-c', `
import sys, zipfile
import xml.etree.ElementTree as ET
ns = {'w': 'http://schemas.openxmlformats.org/wordprocessingml/2006/main'}
def paragraphs(filename):
    with zipfile.ZipFile(filename) as z:
        xml = ET.fromstring(z.read('word/document.xml'))
    return [[run.text for run in p.findall('.//w:t', ns)] for p in xml.findall('./w:body/w:p', ns)]
assert paragraphs(sys.argv[1]) == [['বাংলা লেখা', 'বাংলা ভাষা'], ['Cam Lab scanner', 'Keep this editable']]
assert paragraphs(sys.argv[2]) == [['বাংলা সংশোধন'], ['Edited text']]
`, studioPath, editedPath], { stdio: 'inherit' });
        assert.equal(await page.evaluate(() => OCREngine.readParagraphs(
            '<div class="ocr_par"><span class="ocr_line"><span class="ocrx_word">only</span></span></div>',
            'only with missing words'
        )), null, 'Incomplete hOCR must not overwrite recognized text');
        // Generic synthetic cards have four corner marks on a deliberately
        // mismatched aspect ratio: cropping or destructive filtering loses pixels.
        await page.evaluate(() => navigateToScreen('screen-idcard'));
        for (const [i, color] of ['#e51931', '#174cdb'].entries()) {
            const image = await page.evaluate(color => {
                const canvas = document.createElement('canvas');
                canvas.width = 500;
                canvas.height = 500;
                const ctx = canvas.getContext('2d');
                ctx.fillStyle = '#fff'; ctx.fillRect(0, 0, 500, 500);
                ctx.fillStyle = color;
                for (const x of [0, 425]) for (const y of [0, 425]) ctx.fillRect(x, y, 75, 75);
                ctx.font = 'bold 43px sans-serif'; ctx.fillText('SAMPLE', 140, 250);
                return canvas.toDataURL().split(',')[1];
            }, color);
            await page.locator('#idcard-step-upload').setInputFiles({ name: `synthetic-${i}.png`,
                buffer: Buffer.from(image, 'base64'), mimeType: 'image/png' });
            await page.waitForFunction(side => idCardScanner.currentStep === side, i + 2);
        }
        const cardSnapshot = () => page.evaluate(() => [idCardScanner.frontCanvas, idCardScanner.backCanvas].map(canvas => {
            const ctx = canvas.getContext('2d');
            const left = Math.round((canvas.width - canvas.height) / 2);
            return { image: canvas.toDataURL(),
                corners: [left + 14, canvas.width - left - 14].flatMap(x =>
                    [14, canvas.height - 14].map(y => [...ctx.getImageData(x, y, 1, 1).data])) };
        }));
        const before = await cardSnapshot();
        for (const [i, side] of before.entries()) {
            for (const corner of side.corners) assert.deepEqual(corner,
                i === 0 ? [229, 25, 49, 255] : [23, 76, 219, 255]);
        }
        await page.locator('#idcard-filter-mode').selectOption('bw');
        assert.notEqual((await cardSnapshot())[0].image, before[0].image);
        await page.locator('#idcard-filter-mode').selectOption('magic');
        await page.locator('#idcard-filter-mode').selectOption('original');
        assert.deepEqual(await cardSnapshot(), before);
        const pdfPaths = [];
        for (const layout of ['vertical', 'horizontal']) {
            await page.locator('#idcard-layout-mode').selectOption(layout);
            const [cardPDF] = await Promise.all([
                page.waitForEvent('download'),
                page.locator('#btn-idcard-pdf-download').click()
            ]);
            const file = path.join(tempDir, `id-${layout}.pdf`);
            await cardPDF.saveAs(file);
            pdfPaths.push(file);
        }
        execFileSync(process.env.CAMLAB_TEST_PYTHON || 'python3', ['-c', `
import sys, re, zlib, math
from pathlib import Path
pt = 72 / 25.4
def near(a, expected): assert math.isclose(a / pt, expected, abs_tol=0.00002), (a / pt, expected)
for i, f in enumerate(sys.argv[1:]):
    raw = Path(f).read_bytes()
    assert b'/PrintScaling /None' in raw
    media = re.search(rb'/MediaBox \\[0 0 ([.0-9]+) ([.0-9]+)\\]', raw)
    near(float(media[1]), 210); near(float(media[2]), 297)
    streams = []
    for match in re.finditer(rb'/Filter /FlateDecode\\s*>>\\s*stream\\r?\\n', raw):
        streams.append(zlib.decompress(raw[match.end():]))
    placements = []
    for stream in streams:
        placements.extend(re.findall(rb'([.0-9]+) 0 0 ([.0-9]+) ([.0-9]+) ([.0-9]+) cm\\r?\\n/I[0-9]+ Do', stream))
    cards = [tuple(map(float, row)) for row in placements if float(row[0]) < 100 * pt]
    assert len(cards) == 2, placements
    for w, h, x, y in cards:
        near(w, 85.60); near(h, 53.98)
    a, b = cards
    if i == 0:
        near(a[2], (210 - 85.6) / 2); near(b[2], (210 - 85.6) / 2)
        near(a[3] - b[3], 53.98 + 12)
    else:
        near(a[3], (297 - 53.98) / 2); near(b[3], (297 - 53.98) / 2)
        near(b[2] - a[2], 85.6 + 12)
`, ...pdfPaths], { stdio: 'inherit' });
        console.log('Cold offline ID scanner: original corner pixels and filter reversibility, aligned front/back ID-1 PDF placement verified.');
        // Offline Book tool, genuine file chooser and manual split/gutter.
        const fixture = await page.evaluate(() => {
            const c = document.createElement('canvas');
            c.width = 1000; c.height = 500;
            const ctx = c.getContext('2d');
            ctx.fillStyle = '#d21c27'; ctx.fillRect(0, 0, 560, 500);
            ctx.fillStyle = '#111111'; ctx.fillRect(560, 0, 80, 500);
            ctx.fillStyle = '#195ae2'; ctx.fillRect(640, 0, 360, 500);
            const image = c.toDataURL();
            csEngine.documents = [{ id: 'unrelated-book-test', title: 'Unrelated', pages: [image], pageCount: 1 }];
            csEngine.currentDocId = csEngine.documents[0].id;
            return image;
        });
        const chooseSpread = async () => {
            await page.locator('.cs-tab-item[data-screen="screen-tools"]').click();
            await page.locator('[data-action="tool-book"]').click();
            await page.locator('#book-review-file').setInputFiles({ name: 'synthetic-spread.png',
                buffer: Buffer.from(fixture.split(',')[1], 'base64'), mimeType: 'image/png' });
            await page.locator('#book-review-save:enabled').waitFor();
        };
        await chooseSpread();
        await page.locator('#book-review-cancel').click();
        assert.equal(await page.evaluate(() => csEngine.documents.length), 1);
        await chooseSpread();
        for (const [control, value] of [['split', '60'], ['gutter', '8']]) {
            await page.locator('#book-review-' + control).fill(value);
        }
        assert.match(await page.locator('#book-review-status').innerText(), /560 px.*360 px/);
        await page.locator('#book-review-save').click();
        await page.waitForFunction(() => document.getElementById('cs-comfort-toast-msg').textContent.includes('বাম ও ডান পাতা'));
        await page.reload();
        await page.waitForFunction(() => csEngine.documents.some(doc => doc.category === 'Book'));
        const splitBook = await page.evaluate(async () => {
            const book = csEngine.documents.find(doc => doc.category === 'Book');
            const info = [];
            for (const src of book.pages) {
                const im = await loadImageAsync(src);
                const canvas = document.createElement('canvas');
                canvas.width = im.width; canvas.height = im.height;
                const ctx = canvas.getContext('2d');
                ctx.drawImage(im, 0, 0);
                const x = Math.floor(im.width / 2);
                info.push([im.width, im.height, [...ctx.getImageData(x, 100, 1, 1).data]]);
            }
            return { info, restored: csEngine.documents.find(doc => doc.id === 'unrelated-book-test')?.pages[0],
                originals: book.pages.every((page, i) => book.originalPages[i] === page) };
        });
        assert.deepEqual(splitBook.info.map(row => row.slice(0, 2)), [[560, 500], [360, 500]]);
        assert.ok(splitBook.info[0][2][0] > 180 && splitBook.info[1][2][2] > 180);
        assert.equal(splitBook.restored, fixture);
        assert.equal(splitBook.originals, true);
        console.log('Cold offline Book Scanner: cancel, 60% split + 8% gutter, ordered durable pages and unrelated document preserved.');
        const pdfOriginal = Buffer.from(await page.evaluate(() => {
            const source = new window.jspdf.jsPDF();
            source.text('First original page', 15, 18);
            source.addPage();
            source.text('Second original page', 15, 18);
            return Array.from(new Uint8Array(source.output('arraybuffer')));
        }));
        const choosePDF = async (source, name) => {
            await page.locator('#cs-pdf-import-input').setInputFiles({ name, buffer: source, mimeType: 'application/pdf' });
            await page.locator('#reader-pdf-download[download="' + name + '"]').waitFor({ state: 'visible' });
            await page.locator('#reader-pdf-notes > summary').click();
        };
        await choosePDF(pdfOriginal, 'original.pdf');
        const noteText = 'বাংলা নোট & review';
        await page.locator('#reader-pdf-note-text').fill(noteText);
        await page.locator('#reader-pdf-note-page').fill('3');
        await page.locator('#reader-pdf-note-save').click();
        await page.waitForFunction(() => document.getElementById('reader-pdf-note-status').textContent.includes('সঠিক পেজ নম্বর'));
        await page.locator('#reader-pdf-note-page').fill('2');
        const [annotated] = await Promise.all([
            page.waitForEvent('download'),
            page.locator('#reader-pdf-note-save').click()
        ]);
        assert.equal(annotated.suggestedFilename(), 'original-note.pdf');
        const notePath = path.join(tempDir, 'annotated.pdf');
        const originalPath = path.join(tempDir, 'unannotated.pdf');
        await annotated.saveAs(notePath);
        const [originalDownload] = await Promise.all([
            page.waitForEvent('download'),
            page.locator('#reader-pdf-download').click()
        ]);
        await originalDownload.saveAs(originalPath);
        assert.deepEqual(fs.readFileSync(originalPath), pdfOriginal);
        const extractedPdfText = file => execFileSync('pdftotext', [file, '-'], { encoding: 'utf8' });
        assert.equal(extractedPdfText(notePath), extractedPdfText(originalPath));
        execFileSync(process.env.CAMLAB_TEST_PYTHON || 'python3', ['-c', `
import sys, re
from pathlib import Path
pdf = Path(sys.argv[1]).read_bytes()
objects = dict(re.findall(rb'(?ms)^(\\d+) 0 obj\\s*(.*?)\\s*^endobj', pdf))
page_ids = re.search(rb'/Kids\\s*\\[\\s*(\\d+) 0 R\\s+(\\d+) 0 R', pdf)
assert page_ids
first, second = (objects[i] for i in page_ids.groups())
assert b'/Annots' not in first
ref = re.search(rb'/Annots\\s*\\[\\s*(\\d+) 0 R', second)
assert ref, second
note = objects[ref[1]]
assert b'/Subtype /Text' in note
assert b'/Name /Comment' in note
raw = bytes.fromhex(re.search(rb'/Contents <([A-Fa-f0-9]+)>', note)[1].decode())
assert raw.decode('utf-16') == sys.argv[2]
`, notePath, noteText], { stdio: 'inherit' });
        const rotateButton = page.locator('#reader-pdf-rotate-save');
        const showHighlight = () => page.locator('#reader-pdf-highlight-settings > summary').click();
        const highlightButton = page.locator('#reader-pdf-highlight-save');
        const pdfStatusIncludes = expected => page.waitForFunction(text =>
            document.getElementById('reader-pdf-note-status').textContent.includes(text), expected);
        await page.locator('#reader-pdf-note-page').fill('3');
        await rotateButton.click();
        await pdfStatusIncludes('সঠিক পেজ নম্বর');
        await page.locator('#reader-pdf-note-page').fill('2');
        const [rotated] = await Promise.all([page.waitForEvent('download'), rotateButton.click()]);
        assert.equal(rotated.suggestedFilename(), 'original-rotated.pdf');
        const rotationPath = path.join(tempDir, 'rotated.pdf');
        await rotated.saveAs(rotationPath);
        const rotations = filename => {
            const info = execFileSync('pdfinfo', ['-f','1','-l','2',filename], { encoding: 'utf8' });
            return Array.from(info.matchAll(/^Page\s+(\d+)\s+rot:\s+(\d+)$/gm), match => Number(match[2]));
        };
        assert.deepEqual(rotations(originalPath), [0, 0]);
        assert.deepEqual(rotations(rotationPath), [0, 90]);
        // Poppler can wrap words vertically after a native page rotation. Check
        // the same words in the same pages independently, as well as exact
        // unchanged PDF content stream bytes below.
        const pageText = file => execFileSync('pdftotext', ['-raw', file, '-'], { encoding: 'utf8' })
            .split('\f').map(page => page.trim().replace(/\s+/g, ' '));
        assert.deepEqual(pageText(originalPath), ['First original page', 'Second original page', '']);
        assert.deepEqual(pageText(rotationPath), pageText(originalPath));
        const [afterRotateOriginal] = await Promise.all([
            page.waitForEvent('download'),
            page.locator('#reader-pdf-download').click()
        ]);
        const originalAfterPath = path.join(tempDir, 'original-after-rotate.pdf');
        await afterRotateOriginal.saveAs(originalAfterPath);
        assert.deepEqual(fs.readFileSync(originalAfterPath), pdfOriginal);
        await choosePDF(fs.readFileSync(rotationPath), 'reopen-rotated.pdf');
        await page.locator('#reader-pdf-note-page').fill('2');
        const [again] = await Promise.all([page.waitForEvent('download'), rotateButton.click()]);
        const againPath = path.join(tempDir, 'rotated-twice.pdf');
        await again.saveAs(againPath);
        assert.deepEqual(rotations(againPath), [0, 180]);
        assert.deepEqual(pageText(againPath), pageText(originalPath));
        execFileSync(process.env.CAMLAB_TEST_PYTHON || 'python3', ['-c', `
import sys, re
from pathlib import Path
def streams(filename):
    pdf = Path(filename).read_bytes()
    objects = dict(re.findall(rb'(?ms)^(\\d+) 0 obj\\s*(.*?)\\s*^endobj', pdf))
    pages = re.search(rb'/Kids\\s*\\[\\s*(\\d+) 0 R\\s+(\\d+) 0 R', pdf)
    out = []
    for page in pages.groups():
        ref = re.search(rb'/Contents\\s+(\\d+) 0 R', objects[page])[1]
        stream = objects[ref]
        size = int(re.search(rb'/Length\\s+(\\d+)', stream)[1])
        start = re.search(rb'\\bstream\\r?\\n', stream).end()
        payload = stream[start:start+size]
        assert len(payload) == size
        out.append(payload)
    return out
baseline = streams(sys.argv[1])
assert b'First original page' in baseline[0] and b'Second original page' in baseline[1]
for file in sys.argv[2:]:
    assert streams(file) == baseline, 'Native rotation changed source content streams'
`, originalPath, rotationPath, againPath], { stdio: 'inherit' });
        await choosePDF(Buffer.from('%PDF-1.7\nnot a valid PDF\n%%EOF'), 'broken.pdf');
        await page.locator('#reader-pdf-note-text').fill('Not a substitute PDF');
        await page.locator('#reader-pdf-note-save').click();
        await page.waitForFunction(() => document.getElementById('reader-pdf-note-status').textContent.includes('PDF পড়া যায়নি'));
        await rotateButton.click();
        await pdfStatusIncludes('PDF পড়া যায়নি');
        for (const [name, expected] of [['encrypted.pdf', 'PDF পড়া যায়নি'], ['signed-marker.pdf', 'ডিজিটাল স্বাক্ষর']]) {
            const protectedBytes = Buffer.from(await page.evaluate(name => {
                const encryption = name === 'encrypted.pdf'
                    ? { userPassword: 'fixture', ownerPassword: 'fixture-owner' } : undefined;
                const pdf = new window.jspdf.jsPDF({ encryption });
                if (!encryption) pdf.internal.events.subscribe('putCatalog', () => {
                    pdf.internal.write('/Perms << /DocMDP 1 0 R >>');
                });
                pdf.text('Synthetic restricted document', 15, 15);
                return Array.from(new Uint8Array(pdf.output('arraybuffer')));
            }, name));
            await choosePDF(protectedBytes, name);
            await page.locator('#reader-pdf-note-text').fill(noteText);
            await page.locator('#reader-pdf-note-save').click();
            await page.waitForFunction(text => document.getElementById('reader-pdf-note-status').textContent.includes(text), expected);
            await rotateButton.click();
            await pdfStatusIncludes(expected);
            await showHighlight();
            await highlightButton.click();
            await pdfStatusIncludes(expected);
        }
        for (const [name, expected] of [['form.pdf','ফর্মযুক্ত PDF'], ['portfolio.pdf','কাঠামো বা পেজের মাপ']]) {
            const original = Buffer.from(await page.evaluate(name => {
                const pdf = new window.jspdf.jsPDF();
                if (name === 'form.pdf') {
                    const field = new window.jspdf.AcroFormTextField();
                    field.Rect = [12, 12, 70, 10];
                    field.value = 'Synthetic form field';
                    pdf.addField(field);
                } else {
                    pdf.internal.events.subscribe('putCatalog', () => pdf.internal.write('/Collection << /Type /Collection >>'));
                }
                pdf.text('Synthetic unsupported document', 15, 30);
                return Array.from(new Uint8Array(pdf.output('arraybuffer')));
            }, name));
            await choosePDF(original, name);
            await rotateButton.click();
            await pdfStatusIncludes(expected);
            await showHighlight();
            await highlightButton.click();
            await pdfStatusIncludes(expected);
        }
        const setRegion = async values => {
            for (const [index, edge] of ['left','top','right','bottom'].entries()) {
                await page.locator('#reader-pdf-region-' + edge).fill(String(values[index]));
            }
        };
        const makeHighlightFixture = async mode => Buffer.from(await page.evaluate(mode => {
            const pdf = new window.jspdf.jsPDF({ unit:'pt', format:[300,400] });
            pdf.text('Unselected page remains searchable',40,65);
            pdf.addPage([300,400],'portrait');
            pdf.text('Selected page remains searchable',42,73);
            pdf.internal.events.subscribe('putPage', ({ pageNumber }) => {
                if (pageNumber===2) {
                    pdf.internal.write(mode==='outside' ? '/CropBox [20 30 310 370]' : '/CropBox [20 30 280 370]');
                    if (mode==='units') pdf.internal.write('/UserUnit 2');
                }
            });
            if (mode==='action') pdf.internal.events.subscribe('putCatalog', () =>
                pdf.internal.write('/OpenAction << /S /JavaScript /JS () >>'));
            return Array.from(new Uint8Array(pdf.output('arraybuffer')));
        }, mode));
        const cropOriginal = await makeHighlightFixture('normal');
        await choosePDF(cropOriginal,'crop-original.pdf');
        await page.locator('#reader-pdf-note-page').fill('2');
        await page.locator('#reader-pdf-note-text').fill('আগের নোট থাকবে');
        const [withNote] = await Promise.all([page.waitForEvent('download'), page.locator('#reader-pdf-note-save').click()]);
        const noteSource = path.join(tempDir,'crop-with-note.pdf');
        await withNote.saveAs(noteSource);
        const noteOriginal = fs.readFileSync(noteSource);
        await choosePDF(noteOriginal,'crop-with-note.pdf');
        await page.locator('#reader-pdf-note-page').fill('2');
        await showHighlight();
        await setRegion([80,30,20,55]);
        await highlightButton.click();
        await pdfStatusIncludes('৩ × ৩');
        assert.ok(await page.locator('#reader-pdf-region-rect').isHidden());
        await setRegion([20,30,20.1,55]);
        await highlightButton.click();
        await pdfStatusIncludes('৩ × ৩');
        await page.waitForFunction(() => !document.getElementById('reader-pdf-highlight-save').disabled);
        await page.locator('#reader-pdf-note-page').fill('3');
        await setRegion([20,30,70,55]);
        await highlightButton.click();
        await pdfStatusIncludes('সঠিক পেজ নম্বর');
        await page.locator('#reader-pdf-note-page').fill('2');
        assert.equal(await page.locator('#reader-pdf-region-rect').getAttribute('width'),'50');
        const [highlighted] = await Promise.all([page.waitForEvent('download'), highlightButton.click()]);
        assert.equal(highlighted.suggestedFilename(),'crop-with-note-highlight.pdf');
        const highlightPath = path.join(tempDir,'region-highlight.pdf');
        await highlighted.saveAs(highlightPath);
        assert.equal(extractedPdfText(highlightPath),extractedPdfText(noteSource));
        const [originalAfterHighlight] = await Promise.all([
            page.waitForEvent('download'), page.locator('#reader-pdf-download').click()
        ]);
        assert.deepEqual(fs.readFileSync(await originalAfterHighlight.path()),noteOriginal);
        execFileSync(process.env.CAMLAB_TEST_PYTHON || 'python3', ['-c', `
import re, subprocess, sys, zlib
from pathlib import Path
def read_document(path):
    raw=Path(path).read_bytes()
    objects=dict(re.findall(rb'(?ms)^(\\d+) 0 obj\\s*(.*?)\\s*^endobj',raw))
    ids=re.search(rb'/Kids\\s*\\[\\s*(\\d+) 0 R\\s*(\\d+) 0 R',raw)
    pages=[objects[ref] for ref in ids.groups()]
    return (objects,pages)
def stream(obj):
    size=int(re.search(rb'/Length\\s+(\\d+)',obj)[1])
    start=re.search(rb'\\bstream\\r?\\n',obj).end()
    return obj[start:start+size]
def contents(objects,pages):
    streams=[]
    for page in pages:
        entry=re.search(rb'/Contents\\s+(\\[[^\\]]*\\]|\\d+ 0 R)',page)[1]
        refs=re.findall(rb'(\\d+) 0 R',entry)
        assert refs
        streams.append([stream(objects[ref]) for ref in refs])
    return streams
old,old_pages=read_document(sys.argv[1])
objects,pages=read_document(sys.argv[2])
assert pages[0]==old_pages[0] and b'/Annots' not in pages[0]
assert contents(old,old_pages)==contents(objects,pages)
assert re.search(rb'/CropBox\\s*\\[\\s*20\\s+30\\s+280\\s+370\\s*\\]',pages[1])
ref=re.search(rb'/Annots\\s*\\[\\s*(\\d+) 0 R\\s+(\\d+) 0 R\\s*\\]',pages[1])
note,hl=[objects[value] for value in ref.groups()]
assert b'/Subtype /Text' in note and b'/Subtype /Highlight' in hl
contents_hex=re.search(rb'/Contents <([A-Fa-f0-9]+)>',note)[1]
assert bytes.fromhex(contents_hex.decode()).decode('utf-16')=='আগের নোট থাকবে'
def numbers(key,obj):
    return [float(x) for x in re.search(rb'/'+key+rb'\\s*\\[([^\\]]+)\\]',obj)[1].split()]
assert numbers(b'Rect',hl)==[72,183,202,268]
assert numbers(b'QuadPoints',hl)==[72,268,202,268,72,183,202,183]
appearance=objects[re.search(rb'/AP\\s*<<\\s*/N\\s+(\\d+) 0 R',hl)[1]]
assert b'/Subtype /Form' in appearance and b'/BM /Multiply' in appearance
assert b'130.000000 85.000000 re f Q' in zlib.decompress(stream(appearance))
def raster(file,page):
    return subprocess.check_output(['pdftoppm','-f',str(page),'-l',str(page),'-r','72','-cropbox','-singlefile',file])
assert raster(sys.argv[1],1)==raster(sys.argv[2],1)
def pixel(blob,x,y):
    header=re.match(rb'P6\\s+(\\d+)\\s+(\\d+)\\s+255[ \\t]*\\r?\\n',blob)
    w,h=map(int,header.groups())
    assert (w,h)==(260,340)
    off=header.end()+3*(y*w+x)
    return tuple(blob[off:off+3])
before=raster(sys.argv[1],2)
after=raster(sys.argv[2],2)
assert pixel(before,100,150)==(255,255,255)
inside=pixel(after,100,150)
assert inside[0]>=245 and inside[1]>=220 and inside[2]<220, inside
assert pixel(before,20,150)==pixel(after,20,150)==(255,255,255)
`,noteSource,highlightPath],{stdio:'inherit'});
        for (const [fixture, name, expected] of [
            [fs.readFileSync(rotationPath),'rotated-highlight-denied.pdf','হাইলাইট সমর্থিত নয়'],
            [await makeHighlightFixture('outside'),'outside-highlight-denied.pdf','হাইলাইট সমর্থিত নয়'],
            [await makeHighlightFixture('units'),'units-highlight-denied.pdf','হাইলাইট সমর্থিত নয়'],
            [await makeHighlightFixture('action'),'active-highlight-denied.pdf','সক্রিয় লিংক']
        ]) {
            await choosePDF(fixture,name);
            await page.locator('#reader-pdf-note-page').fill('2');
            await showHighlight();
            await highlightButton.click();
            await pdfStatusIncludes(expected);
        }
        console.log('Cold offline native PDF highlight: separate editable QuadPoints and visible appearance, exact crop placement, text/original/previous note and other page unchanged, invalid/unsafe inputs refused.');
        console.log('Cold offline PDF rotation: only selected page rotated +90° per copy, text/order and original bytes preserved, unsupported inputs refused.');
        console.log('Cold offline PDF notes: native Unicode annotation on selected page, unchanged source and extractable text, invalid page, malformed, encrypted and signed-marker files refused.');
        // Real review dialog: selection, shade-only changes, PNG copy, undo and refusal.
        await page.locator('#btn-reader-close').click();
        const repairSource = await page.evaluate(async () => {
            await document.fonts.load('bold 37px "Noto Sans Bengali"', 'বাংলা দলিল');
            const c = document.createElement('canvas');
            c.width = 640; c.height = 400;
            const ctx = c.getContext('2d');
            ctx.fillStyle = '#f8f8f8'; ctx.fillRect(0, 0, 640, 400);
            ctx.fillStyle = '#b2b2b2'; ctx.fillRect(55, 55, 390, 250);
            ctx.fillStyle = '#262626'; ctx.font = 'bold 37px "Noto Sans Bengali"';
            ctx.fillText('বাংলা দলিল', 100, 143);
            ctx.fillStyle = '#914231'; ctx.fillRect(270, 166, 95, 43);
            ctx.fillStyle = '#9c9c9c'; ctx.fillRect(92, 236, 212, 2);
            ctx.fillStyle = '#b87352'; ctx.fillRect(454, 55, 175, 250);
            const file = c.toDataURL();
            const doc = { id: 'repair-manual', title: 'Manual repair fixture', pages: [file], pageCount: 1,
                thumbnail: file, category: 'All Docs', pageOcr: ['বাংলা দলিল'] };
            csEngine.documents.unshift(doc);
            if (!await csEngine.saveToStorage()) throw new Error('Failed to save baseline.');
            openDocumentDetail(doc.id, true);
            return file;
        });
        await page.locator('#btn-smart-eraser-clean').evaluate(button => button.click());
        await page.locator('#camlab-paper-cleanup-mode').selectOption('manual_shadow');
        const repairCanvas = page.locator('#camlab-paper-cleanup canvas');
        const repairApply = page.locator('#camlab-paper-manual-apply');
        const repairDownload = page.locator('#camlab-paper-cleanup-download');
        await repairCanvas.waitFor({ state: 'visible' });
        assert.ok(await repairDownload.isDisabled());
        const basePixels = await repairCanvas.evaluate(c => c.toDataURL());
        const box = await repairCanvas.boundingBox();
        await page.mouse.move(box.x + box.width * .1, box.y + box.height * .15);
        await page.mouse.down();
        await page.mouse.move(box.x + box.width * .68, box.y + box.height * .74, { steps: 8 });
        await page.mouse.up();
        assert.match(await page.locator('#camlab-paper-manual [data-edge="l"]').inputValue(), /^10\./);
        await repairApply.click();
        await page.locator('#camlab-paper-cleanup-download:enabled').waitFor();
        const [repair] = await Promise.all([page.waitForEvent('download'), repairDownload.click()]);
        assert.match(repair.suggestedFilename(), /manual_shadow\.png$/);
        const repairBytes = fs.readFileSync(await repair.path());
        const checks = await page.evaluate(async ({ before, after }) => {
            const read = async source => {
                const image = await loadImageAsync(source);
                const c = document.createElement('canvas'); c.width = image.width; c.height = image.height;
                const ctx = c.getContext('2d');
                ctx.drawImage(image, 0, 0);
                return ctx.getImageData(0, 0, c.width, c.height).data;
            };
            const a = await read(before), b = await read(after);
            let changed = 0, protectedChanges = 0, protectedCount = 0;
            for (let i = 0; i < a.length; i += 4) {
                const x = (i / 4) % 640, y = Math.floor(i / 4 / 640);
                const low = Math.min(a[i], a[i+1], a[i+2]), high = Math.max(a[i], a[i+1], a[i+2]);
                const protectedPixel = low < 165 || high - low > 10 || x < 63 || x > 435 || y < 59 || y > 296;
                const differ = [0, 1, 2, 3].some(channel => a[i+channel] !== b[i+channel]);
                if (protectedPixel) { protectedCount++; if (differ) protectedChanges++; }
                if (differ) changed++;
            }
            return { changed, protectedChanges, protectedCount, paperBefore: a[(100*640+410)*4], paperAfter: b[(100*640+410)*4] };
        }, { before: repairSource, after: 'data:image/png;base64,' + repairBytes.toString('base64') });
        assert.ok(checks.changed > 35000 && checks.paperAfter - checks.paperBefore >= 32, JSON.stringify(checks));
        assert.ok(checks.protectedCount > 160000);
        assert.equal(checks.protectedChanges, 0);
        await page.locator('#camlab-paper-manual-undo').click();
        assert.equal(await repairCanvas.evaluate(c => c.toDataURL()), basePixels);
        for (const [edge, value] of [['l','73'],['t','18'],['r','96'],['b','68']]) {
            await page.locator('#camlab-paper-manual [data-edge="' + edge + '"]').fill(value);
        }
        await repairApply.click();
        assert.match(await page.locator('#camlab-paper-cleanup-status').innerText(), /অনুমান করে ভরা হয়নি/);
        assert.ok(await repairDownload.isDisabled());
        assert.equal(await repairCanvas.evaluate(c => c.toDataURL()), basePixels);
        await page.locator('#camlab-paper-cleanup').getByRole('button',{name:'বন্ধ করুন'}).click();
        await page.reload();
        await page.waitForFunction(() => csEngine.documents.some(d => d.id === 'repair-manual'));
        const untouched = await page.evaluate(() => {
            const d = csEngine.documents.find(row => row.id === 'repair-manual');
            return [d.pages[0], d.pageOcr[0]];
        });
        assert.deepEqual(untouched, [repairSource, 'বাংলা দলিল']);
        console.log('Cold offline manual shadow copy: shade lightened without altering dark Bengali ink, red stamp, pencil or outside pixels; undo and opaque-area refusal verified.');
        const previousDocuments = await page.evaluate(() => JSON.stringify(csEngine.documents));
        const tableFixtures = await page.evaluate(async () => {
            await document.fonts.load('bold 45px "Noto Sans Bengali"', 'বাংলা লেখা');
            const make = mode => {
                const c = document.createElement('canvas'); c.width = 1010; c.height = 430;
                const ctx = c.getContext('2d');
                ctx.fillStyle = '#fff'; ctx.fillRect(0, 0, c.width, c.height);
                if (mode === 'skew') { ctx.translate(505, 215); ctx.rotate(.045); ctx.translate(-505, -215); }
                ctx.fillStyle = '#151515';
                if (mode !== 'borderless') {
                    for (const x of [55, 355, 655, 955]) {
                        if (mode === 'merged' && x === 355) ctx.fillRect(x, 150, 4, 240);
                        else ctx.fillRect(x, 30, 4, 364);
                    }
                    for (const y of [30, 150, 270, 390]) ctx.fillRect(55, y, 904, 4);
                }
                const rows = [['বাংলা লেখা', 'Invoice', 'Total'], ['Order', '', '750'], ['Notes', 'Phone', 'End']];
                for (const [r, row] of rows.entries()) for (const [col, value] of row.entries()) {
                    ctx.font = col === 0 && r === 0 ? 'bold 45px "Noto Sans Bengali"' : 'bold 45px sans-serif';
                    ctx.fillText(value, 85 + col * 300, 106 + r * 120);
                }
                return c.toDataURL().split(',')[1];
            };
            return Object.fromEntries(['table','borderless','skew','merged'].map(mode => [mode, make(mode)]));
        });
        await page.locator('.cs-tab-item[data-screen="screen-tools"]').click();
        await page.locator('[data-action="tool-table-ocr"]').click();
        const tableFile = page.locator('#camlab-table-file');
        const tableExport = page.locator('#camlab-table-xlsx');
        for (const mode of ['borderless', 'skew', 'merged']) {
            await tableFile.setInputFiles({ buffer: Buffer.from(tableFixtures[mode], 'base64'), name: mode+'.png', mimeType: 'image/png' });
            await page.waitForFunction(() => document.getElementById('camlab-table-status').textContent.includes('রেখা পাওয়া যায়নি'));
            assert.ok(await tableExport.isDisabled());
        }
        await tableFile.setInputFiles({ buffer: Buffer.from(tableFixtures.table, 'base64'), name: 'bilingual-table.png', mimeType: 'image/png' });
        try { await page.locator('#camlab-table-xlsx:enabled').waitFor({ timeout: 90000 }); }
        catch (error) { throw new Error(await page.locator('#camlab-table-status').innerText(), {cause: error}); }
        assert.equal(await page.getByLabel('সেল A1', {exact:true}).inputValue(), 'বাংলা লেখা');
        assert.equal(await page.getByLabel('সেল B1', {exact:true}).inputValue(), 'Invoice');
        assert.equal(await page.getByLabel('সেল B2', {exact:true}).inputValue(), '');
        assert.equal(await page.getByLabel('সেল C2', {exact:true}).inputValue(), '750');
        await page.getByLabel('সেল C1', {exact:true}).fill('=2+2');
        const [xlsxTable] = await Promise.all([page.waitForEvent('download'), tableExport.click()]);
        const tablePath = path.join(tempDir, 'ruled.xlsx');
        await xlsxTable.saveAs(tablePath);
        execFileSync(process.env.CAMLAB_TEST_PYTHON || 'python3', ['-c', `
import sys
from openpyxl import load_workbook
ws = load_workbook(sys.argv[1]).active
assert (ws.max_row, ws.max_column) == (3,3)
assert ws['A1'].value == 'বাংলা লেখা', ws['A1'].value
assert ws['B1'].value == 'Invoice'
assert ws['C1'].value == '=2+2' and ws['C1'].data_type == 's'
assert ws['A2'].value == 'Order'
assert ws['B2'].value in (None, '')
assert ws['C2'].value == '750'
assert ws['B3'].value == 'Phone'
`, tablePath], { stdio: 'inherit' });
        assert.equal(await page.evaluate(() => JSON.stringify(csEngine.documents)), previousDocuments);
        console.log('Cold offline ruled-grid OCR: Bengali + English cell values, interior blank, review edit, literal Excel formula text, and unsupported grids verified.');
        // A synthetic, deliberately drawn portrait tests mask/output pixels without
        // copying a real person's face. The coat has an enclosed backdrop-colored mark.
        await page.locator('#camlab-table-close').click();
        await page.locator('.cs-tool-item[data-action="tool-idphoto"]').click();
        const portraits = await page.evaluate(() => {
            function make(kind) {
                const c = document.createElement('canvas'); c.width = 300; c.height = 400;
                const ctx = c.getContext('2d');
                ctx.fillStyle = '#d9e5d2'; ctx.fillRect(0, 0, 300, 400);
                if (kind === 'uniform') return c.toDataURL();
                ctx.fillStyle = kind === 'camouflage' ? '#d9e5d2' : '#283b65';
                ctx.beginPath(); ctx.moveTo(45,400); ctx.lineTo(49,270); ctx.lineTo(99,224);
                ctx.lineTo(201,224); ctx.lineTo(251,270); ctx.lineTo(255,400); ctx.fill();
                ctx.fillStyle = '#d9e5d2'; ctx.fillRect(217, 290, 10, 12);
                ctx.fillStyle = '#a55e44'; ctx.fillRect(132, 182, 36, 58);
                ctx.fillStyle = '#3b2534'; ctx.beginPath(); ctx.ellipse(150, 125, 68, 82, 0, 0, Math.PI * 2); ctx.fill();
                ctx.fillStyle = '#bd7655'; ctx.beginPath(); ctx.ellipse(150, 135, 58, 78, 0, 0, Math.PI * 2); ctx.fill();
                ctx.fillStyle = '#332135'; ctx.fillRect(116, 132, 13, 4); ctx.fillRect(171, 132, 13, 4);
                ctx.fillStyle = '#8a4140'; ctx.fillRect(136, 173, 25, 4);
                return c.toDataURL();
            }
            return Object.fromEntries(['portrait', 'uniform', 'camouflage'].map(kind => [kind, make(kind)]));
        });
        const maskRequests = [];
        context.on('request', request => { if (/mediapipe|selfie_segment/i.test(request.url())) maskRequests.push(request.url()); });
        const uploadPortrait = async kind => {
            await page.locator('#passport-upload').setInputFiles({ name: kind + '.png', mimeType: 'image/png',
                buffer: Buffer.from(portraits[kind].split(',')[1], 'base64') });
            await page.waitForFunction(src => passportStudio.rawImage?.src === src &&
                document.getElementById('passport-bg-status').textContent === '', portraits[kind]);
        };
        await uploadPortrait('portrait');
        const compareBg = page.locator('#btn-passport-compare-bg');
        assert.equal(await compareBg.isDisabled(), true);
        await page.locator('#toggle-guidelines').uncheck();
        const previewPassport = () => page.locator('#passport-canvas').evaluate(c => c.toDataURL());
        assert.equal(await page.locator('#passport-smooth').inputValue(), '0');
        const rendered = () => page.evaluate(() => passportStudio.renderCroppedPhoto().toDataURL());
        const baselinePortrait = await rendered();
        await page.locator('#passport-custom-color').fill('#0255ed');
        await page.waitForFunction(() => document.getElementById('passport-bg-status').textContent.includes('পটভূমি বদলেছে।'));
        const alpha = await page.evaluate(() => {
            const ctx = passportStudio.cutoutCanvas.getContext('2d');
            return [[8, 8], [145, 150], [140, 270], [221, 294]].map(([x,y]) => [...ctx.getImageData(x,y,1,1).data]);
        });
        assert.deepEqual(alpha, [[0,0,0,0], [189,118,85,255], [40,59,101,255], [217,229,210,255]]);
        const modifiedPassport = await previewPassport();
        assert.notEqual(modifiedPassport, baselinePortrait);
        const sheetSnapshot = () => page.locator('#passport-inline-sheet-canvas').evaluate(c => c.toDataURL());
        const beforeCompareSheet = await sheetSnapshot();
        assert.equal(await compareBg.isEnabled(), true);
        await compareBg.focus();
        await compareBg.press('Space');
        assert.equal(await compareBg.getAttribute('aria-pressed'), 'true');
        assert.equal(await previewPassport(), baselinePortrait, 'Compare must display the unchanged backdrop in the identical crop');
        assert.equal(await sheetSnapshot(), beforeCompareSheet, 'Comparing must not change the print preview');
        assert.equal(await rendered(), modifiedPassport, 'Comparing must not change the selected export version');
        assert.match(await page.locator('#passport-compare-status').textContent(), /ডাউনলোড ও প্রিন্টে বদলানো/);
        const [passportPNG] = await Promise.all([
            page.waitForEvent('download'), page.locator('#btn-download-single').click()
        ]);
        const passportBytes = fs.readFileSync(await passportPNG.path());
        const passportArtifact = 'data:image/png;base64,' + passportBytes.toString('base64');
        const rgbProof = await page.evaluate(async ({ before, after }) => {
            const study = passportStudio;
            const { width, height } = study.cropCanvas;
            async function pixels(url) {
                const img = await loadImageAsync(url);
                const canvas = document.createElement('canvas'); canvas.width = width; canvas.height = height;
                const ctx = canvas.getContext('2d'); ctx.drawImage(img, 0, 0);
                return ctx.getImageData(0, 0, width, height).data;
            }
            const a = await pixels(before), b = await pixels(after);
            const c = document.createElement('canvas'); c.width = width; c.height = height;
            const ctx = c.getContext('2d');
            const {offsetX, offsetY, scale, rotation, quarterTurnDeg, skinSmoothing, selectedSuit} = study.state;
            if (skinSmoothing || selectedSuit !== 'none') throw Error('Hidden enhancement or suit');
            ctx.translate(width / 2, height / 2);
            ctx.rotate(((rotation || 0) + (quarterTurnDeg || 0)) * Math.PI / 180);
            ctx.translate(-width / 2, -height / 2);
            ctx.drawImage(study.cutoutCanvas, offsetX, offsetY, study.cutoutCanvas.width * scale, study.cutoutCanvas.height * scale);
            const mask = ctx.getImageData(0, 0, width, height).data;
            let solid = 0, changed = 0, backdrop = 0, opaque = true;
            for (let i = 0; i < b.length; i += 4) {
                if (mask[i+3] === 255) {
                    solid++;
                    if (a[i] !== b[i] || a[i+1] !== b[i+1] || a[i+2] !== b[i+2]) changed++;
                }
                if (b[i] === 2 && b[i+1] === 85 && b[i+2] === 237) backdrop++;
                if (b[i+3] !== 255) opaque = false;
            }
            return {solid, changed, backdrop, opaque, source: study.rawImage.src};
        }, {before: baselinePortrait, after: passportArtifact});
        assert.ok(rgbProof.solid > 45000 && rgbProof.backdrop > 10000, JSON.stringify({...rgbProof, source:undefined}));
        assert.equal(rgbProof.changed, 0, 'Solid foreground output pixels must be unchanged.');
        assert.equal(rgbProof.opaque, true);
        assert.equal(rgbProof.source, portraits.portrait);
        assert.equal(await previewPassport(), baselinePortrait, 'Download must not interrupt the comparison view');
        const [wmm, hmm] = await page.evaluate(() => [passportStudio.currentPreset.widthMm, passportStudio.currentPreset.heightMm]);
        await page.locator('#passport-file-format').selectOption('jpg');
        await page.locator('#passport-file-dpi').fill('144');
        await page.locator('#passport-file-max').fill('10');
        const [passportJPEG] = await Promise.all([
            page.waitForEvent('download'), page.locator('#btn-download-single').click()
        ]);
        const jpegFile = await passportJPEG.path();
        const pngFile = await passportPNG.path();
        assert.ok(fs.statSync(jpegFile).size <= 10 * 1024);
        execFileSync(process.env.CAMLAB_TEST_PYTHON || 'python3', ['-c', `
from pathlib import Path
from PIL import Image
import sys
png, jpg, w, h = sys.argv[1:]
w, h = float(w), float(h)
for path, f, dpi in [(png, 'PNG', 300), (jpg, 'JPEG', 144)]:
    with Image.open(path) as im:
        im.load()
        assert im.format == f and im.size == (int(w * dpi / 25.4 + .5), int(h * dpi / 25.4 + .5)), (im.format, im.size)
        assert all(abs(float(actual) - dpi) < .02 for actual in im.info['dpi']), im.info
assert Path(jpg).stat().st_size <= 10240
`, pngFile, jpegFile, String(wmm), String(hmm)], { stdio: 'inherit' });
        assert.equal(await sheetSnapshot(), beforeCompareSheet, 'Custom download DPI must not change paper geometry or preview');
        await page.locator('#passport-file-dpi').fill('600');
        await page.locator('#passport-file-max').fill('1');
        let unexpectedDownload = false;
        const trackUnexpected = () => { unexpectedDownload = true; };
        page.on('download', trackUnexpected);
        await page.locator('#btn-download-single').click();
        await page.waitForFunction(() => document.querySelector('#passport-file-status').textContent.includes('সীমার মধ্যে ধরেনি'));
        page.off('download', trackUnexpected);
        assert.equal(unexpectedDownload, false, 'Impossible limit must not silently download a larger image');
        assert.equal(await previewPassport(), baselinePortrait);
        await compareBg.click();
        assert.equal(await compareBg.getAttribute('aria-pressed'), 'false');
        assert.equal(await previewPassport(), modifiedPassport);
        await compareBg.click();
        await page.locator('#btn-reset-bg').click();
        assert.equal(await compareBg.isDisabled(), true);
        assert.equal(await compareBg.getAttribute('aria-pressed'), 'false');
        assert.equal(await rendered(), baselinePortrait);
        for (const kind of ['uniform','camouflage']) {
            await uploadPortrait(kind);
            const before = await rendered();
            await page.locator('#btn-magic-bg').click();
            await page.waitForFunction(() => {
                const text = document.getElementById('passport-bg-status').textContent;
                return text.includes('আলাদা করা যায়নি') && text.includes('আসল পটভূমিই রাখুন') && text.includes('আগের ছবি বদলায়নি');
            });
            assert.equal(await rendered(), before);
            assert.equal(await page.evaluate(() => passportStudio.bgCutoutEnabled), false);
        }
        assert.deepEqual(maskRequests, []);
        console.log('Cold offline passport background: exact selected RGB, zero opaque foreground changes, enclosed mark kept, keyboard compare, verified PNG/JPEG resolution and size limits without changing the print preview, original reset, uniform/camouflage refusal, and no remote segmenter.');
        await page.locator('.cs-tab-item[data-screen="screen-tools"]').click();
        await page.locator('[data-action="tool-count"]').click();
        const counter = page.locator('#cs-count-modal');
        const blankCountPhoto = await page.evaluate(() => {
            const c=document.createElement('canvas');c.width=240;c.height=170;
            const ctx=c.getContext('2d');ctx.fillStyle='#fff';ctx.fillRect(0,0,240,170);
            return c.toDataURL().split(',')[1];
        });
        await counter.locator('#count-upload-input').setInputFiles({
            name:'local-count.png', mimeType:'image/png', buffer:Buffer.from(blankCountPhoto,'base64')
        });
        await page.waitForFunction(() => document.getElementById('count-source-status').textContent==='');
        await counter.locator('#count-canvas').click({position:{x:150,y:100}});
        assert.match(await counter.locator('#count-total-badge').innerText(), /1$/);
        await counter.locator('summary').click();
        await counter.locator('#btn-count-model-run').click();
        assert.match(await counter.locator('#count-model-status').innerText(), /লোকাল ONNX মডেল দিন/);
        await counter.locator('#count-model-file').setInputFiles({
            name:'bad.onnx',mimeType:'application/octet-stream',buffer:Buffer.from('not an ONNX model')
        });
        assert.match(await counter.locator('#count-model-status').innerText(), /মডেল মেলেনি/);
        await counter.locator('#btn-count-auto').click();
        assert.match(await counter.locator('#count-estimate-badge').innerText(), /0$/);
        assert.match(await counter.locator('#count-total-badge').innerText(), /1$/);
        await counter.locator('#btn-close-count-modal').click();
        console.log('Cold offline Count without model: manual pin remains, contrast estimate stays separate, missing and wrong-size models refused.');
        assert.deepEqual(disallowedOutbound, [], 'No remote fonts or third-party model requests');
        assert.equal(outgoingWhileOffline, 0);
        console.log('Offline package retry, cold restart, neural page detection runtime, Bengali + English OCR, searchable PDF and paragraph/layout-aware Word, edited OCR Word, and selected-document PowerPoint exports verified.');
    } finally {
        await browser.close();
        fs.rmSync(tempDir, { recursive: true, force: true });
    }
}

main().catch(error => { console.error(error); process.exitCode = 1; });
