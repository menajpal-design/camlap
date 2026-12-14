/**
 * Browser regression for the offline viewer and durable browser library.
 * Serve the web root on localhost port 48121; needs Playwright and Chromium or Firefox.
 * Optional CAMLAB_TEST_URL, CAMLAB_TEST_BROWSER and CAMLAB_TEST_CHROMIUM.
 */
const { chromium, firefox } = require('playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');

function tinyPdf() {
    const objects = [
        '<< /Type /Catalog /Pages 2 0 R >>', '<< /Type /Pages /Count 2 /Kids [3 0 R 4 0 R] >>',
        '<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources << >> /Contents 5 0 R >>',
        '<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources << >> /Contents 5 0 R >>',
        '<< /Length 15 >>\nstream\n0 0 40 40 re f\nendstream'
    ];
    let pdf = '%PDF-1.4\n';
    const offsets = [];
    objects.forEach((body, index) => {
        offsets.push(Buffer.byteLength(pdf));
        pdf += `${index + 1} 0 obj\n${body}\nendobj\n`;
    });
    const xref = Buffer.byteLength(pdf);
    pdf += 'xref\n0 6\n0000000000 65535 f \n';
    for (const offset of offsets) pdf += String(offset).padStart(10, '0') + ' 00000 n \n';
    return Buffer.from(pdf + `trailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n${xref}\n%%EOF\n`);
}

(async () => {
    const url = process.env.CAMLAB_TEST_URL || 'http://127.0.0.1:48121/';
    const origin = new URL(url).origin;
    const out = fs.mkdtempSync(path.join(os.tmpdir(), 'camlab-storage-gate-'));
    const engine = process.env.CAMLAB_TEST_BROWSER || 'chromium';
    assert.ok(engine === 'chromium' || engine === 'firefox', 'CAMLAB_TEST_BROWSER must be chromium or firefox.');
    const browser = engine === 'firefox' ? await firefox.launch({ timeout: 25000 }) :
        await chromium.launch({ executablePath: process.env.CAMLAB_TEST_CHROMIUM, args: ['--no-sandbox'] });
    console.log(`Browser engine: ${engine} ${browser.version()}`);
    try {
        const ctx = await browser.newContext({ acceptDownloads: true });
        await ctx.route('**/*', route => new URL(route.request().url()).origin === origin
            ? route.continue() : route.abort());
        const active = await ctx.newPage();
        const localPng = 'data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aLj0AAAAASUVORK5CYII=';
        await active.addInitScript(({ source }) => {
            if (localStorage.getItem('gateLegacyInitialized')) return;
            const make = (prefix, count) => Array.from({ length: count }, (_, i) => ({
                id: prefix + i, title: prefix + i, pages: [source], pageCount: 1, thumbnail: source
            }));
            localStorage.setItem('cs_documents', JSON.stringify(make('Active', 21)));
            localStorage.setItem('cs_trash_documents', JSON.stringify(make('Trash', 16)));
            localStorage.setItem('camlab_folders', JSON.stringify([{ id: 'folder_1', name: 'Legacy fixture' }]));
            localStorage.setItem('gateLegacyInitialized', '1');
        }, { source: localPng });
        const waitReady = page => page.waitForFunction(() => document.body.dataset.camlabReady === 'true');
        await active.goto(url);
        await waitReady(active);
        const storageCounts = page => page.evaluate(() => [csEngine.documents.length, csEngine.trashDocuments.length, csEngine.folders.length]);
        assert.deepEqual(await storageCounts(active), [21, 16, 1]);
        const readLegacy = page => page.evaluate(() => ['cs_documents','cs_trash_documents','camlab_folders'].map(key => localStorage.getItem(key)));
        const legacy = await readLegacy(active);
        assert.equal(await active.evaluate(() => csEngine.saveToStorage()), true);
        await active.reload();
        await waitReady(active);
        assert.deepEqual(await storageCounts(active), [21, 16, 1]);
        assert.deepEqual(await readLegacy(active), legacy);

        const stale = await ctx.newPage();
        await stale.goto(url);
        await waitReady(stale);
        assert.deepEqual(await storageCounts(stale), [21, 16, 1]);

        // Actual library snapshot transaction abort, while keeping unsaved work
        // in this tab and showing the persistent Bengali backup/retry warning.
        assert.equal(await active.evaluate(async () => {
            const put = IDBObjectStore.prototype.put;
            IDBObjectStore.prototype.put = function () {
                throw new DOMException('Synthetic quota failure', 'QuotaExceededError');
            };
            try {
                csEngine.documents[0].title = 'Unsaved fixture edit';
                return await csEngine.saveToStorage();
            } finally { IDBObjectStore.prototype.put = put; }
        }), false);
        assert.match(await active.locator('#camlab-storage-notice').innerText(), /লোকাল সেভ হয়নি/);
        const [backup] = await Promise.all([
            active.waitForEvent('download'),
            active.locator('#camlab-storage-backup').click()
        ]);
        await backup.saveAs(path.join(out, 'recover.json'));
        const recovery = JSON.parse(fs.readFileSync(path.join(out, 'recover.json'), 'utf8'));
        assert.equal(recovery.documents[0].title, 'Unsaved fixture edit');
        assert.equal(recovery.documents.length, 21);
        assert.equal(recovery.trashDocuments.length, 16);
        const check = await ctx.newPage();
        await check.goto(url);
        await waitReady(check);
        assert.equal(await check.evaluate(() => csEngine.documents[0].title), 'Active0');
        await check.close();

        await active.locator('#camlab-storage-retry').click();
        await active.waitForFunction(() => document.body.dataset.libraryStorage === 'saved');
        assert.equal(await stale.evaluate(async () => {
            csEngine.documents[0].title = 'Stale edit';
            return await csEngine.saveToStorage();
        }), false);
        assert.match(await stale.locator('#camlab-storage-notice').innerText(), /অন্য ট্যাবে লাইব্রেরি বদলেছে/);
        const latest = await ctx.newPage();
        await latest.goto(url);
        await waitReady(latest);
        assert.equal(await latest.evaluate(() => csEngine.documents[0].title), 'Unsaved fixture edit');
        assert.deepEqual(await storageCounts(latest), [21, 16, 1]);

        await latest.waitForFunction(() => ['shell-ready','ready'].includes(document.getElementById('camlab-offline-status')?.dataset.state));
        await ctx.setOffline(true);
        await latest.reload();
        await waitReady(latest);
        const pdf = tinyPdf();
        // A misleading .pdf name must never create a placeholder document.
        await latest.locator('#cs-pdf-import-input').setInputFiles({ name: 'invalid.pdf',
            mimeType: 'application/pdf', buffer: Buffer.from('not a pdf') });
        await latest.getByText('ফাইলটি PDF হিসেবে খোলা যায়নি। লাইব্রেরিতে কোনো ফাইল যোগ হয়নি।', { exact: true }).waitFor();
        assert.deepEqual(await storageCounts(latest), [21, 16, 1]);

        await latest.locator('#cs-pdf-import-input').setInputFiles({ name: 'original.pdf', mimeType: 'application/pdf', buffer: pdf });
        await latest.locator('#reader-pdf-notice').waitFor({ state: 'visible' });
        assert.match(await latest.locator('#reader-pdf-notice').innerText(), /লাইব্রেরিতে সেভ হয়নি/);
        const originalBytes = await latest.locator('#reader-pdf-download').evaluate(async link =>
            [...new Uint8Array(await fetch(link.href).then(response => response.arrayBuffer()))]);
        assert.deepEqual(Buffer.from(originalBytes), pdf);
        const [download] = await Promise.all([
            latest.waitForEvent('download'),
            latest.locator('#reader-pdf-download').click()
        ]);
        await download.saveAs(path.join(out, 'original.pdf'));
        assert.deepEqual(fs.readFileSync(path.join(out, 'original.pdf')), pdf);
        assert.deepEqual(await storageCounts(latest), [21, 16, 1]);
        assert.deepEqual(await readLegacy(latest), legacy);
        const readonlyCtx = await browser.newContext();
        await readonlyCtx.route('**/*', route => new URL(route.request().url()).origin === origin
            ? route.continue() : route.abort());
        const readonly = await readonlyCtx.newPage();
        await readonly.addInitScript(({ old, source }) => {
            Object.defineProperty(window, 'indexedDB', { value: undefined, configurable: true });
            if (old) localStorage.setItem('cs_documents', JSON.stringify([
                { id: 'old-db-disabled', title: 'Legacy remains readable', pages: [source], thumbnail: source }
            ]));
        }, { old: true, source: localPng });
        await readonly.goto(url);
        await waitReady(readonly);
        assert.match(await readonly.locator('#camlab-storage-notice').innerText(), /লোকাল লাইব্রেরি লেখা যাচ্ছে না/);
        assert.equal(await readonly.evaluate(() => csEngine.documents[0].title), 'Legacy remains readable');
        assert.equal(await readonly.evaluate(async () => {
            csEngine.documents[0].title = 'Unsaved readonly edit';
            return await csEngine.saveToStorage();
        }), false);
        assert.equal(await readonly.evaluate(() => JSON.parse(localStorage.getItem('cs_documents'))[0].title), 'Legacy remains readable');
        assert.equal(await readonly.evaluate(() => document.body.dataset.libraryStorage), 'readonly');

        const freshReadonlyCtx = await browser.newContext();
        await freshReadonlyCtx.route('**/*', route => new URL(route.request().url()).origin === origin
            ? route.continue() : route.abort());
        const freshReadonly = await freshReadonlyCtx.newPage();
        await freshReadonly.addInitScript(() => Object.defineProperty(window, 'indexedDB', { value: undefined, configurable: true }));
        await freshReadonly.goto(url);
        await waitReady(freshReadonly);
        assert.deepEqual(await storageCounts(freshReadonly), [0, 0, 0]);
        assert.match(await freshReadonly.locator('#camlab-storage-notice').innerText(), /লোকাল লাইব্রেরি লেখা যাচ্ছে না/);
        assert.equal(await freshReadonly.evaluate(() => csEngine.saveToStorage()), false);
        console.log('21/16 records survive reload; legacy keys preserved, aborted write rolls back, in-memory backup + retry work, stale tab blocked, offline PDF stays byte-identical and unsaved, and IndexedDB-disabled fresh/legacy paths report no save.');
    } finally {
        await browser.close();
        fs.rmSync(out, { recursive: true, force: true });
    }
})().catch(error => { console.error(error); process.exitCode = 1; });
