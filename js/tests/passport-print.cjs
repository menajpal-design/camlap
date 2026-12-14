// Serve app locally. Needs Playwright Chromium or Firefox, Python 3 and the pinned jsPDF runtime.
const { chromium, firefox } = require('playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { execFileSync } = require('node:child_process');

async function main() {
    const base = process.env.CAMLAB_TEST_URL || 'http://127.0.0.1:48121/';
    const runtime = process.env.CAMLAB_JSPDF_PATH;
    assert.ok(runtime, 'Set CAMLAB_JSPDF_PATH to the local jsPDF bundle.');
    const folder = fs.mkdtempSync(path.join(os.tmpdir(), 'camlab-passport-'));
    const engine = process.env.CAMLAB_TEST_BROWSER || 'chromium';
    assert.ok(engine === 'chromium' || engine === 'firefox', 'CAMLAB_TEST_BROWSER must be chromium or firefox.');
    const browser = engine === 'firefox' ? await firefox.launch({ timeout: 25000 }) :
        await chromium.launch({ executablePath: process.env.CAMLAB_TEST_CHROMIUM, args: ['--no-sandbox'] });
    console.log(`Browser engine: ${engine} ${browser.version()}`);
    try {
        const page = await browser.newPage({ acceptDownloads: true, serviceWorkers: 'block' });
        await page.route('**/*', route => {
            const url = new URL(route.request().url());
            return url.origin === new URL(base).origin ? route.continue()
                : url.pathname.endsWith('/jspdf.umd.min.js')
                    ? route.fulfill({ path: runtime, contentType: 'application/javascript' }) : route.abort();
        });
        await page.goto(base);
        await page.evaluate(() => navigateToScreen('screen-passport'));
        await page.locator('#passport-a4-four-preset').click();
        assert.equal(await page.locator('#custom-width').inputValue(), '37.592');
        assert.equal(await page.locator('#custom-height').inputValue(), '50.292');
        await page.locator('#passport-print-margin').fill('10');
        await page.locator('#passport-print-gap').fill('5');
        await page.locator('#passport-print-save').click();
        await page.reload();
        await page.evaluate(() => navigateToScreen('screen-passport'));
        assert.equal(await page.locator('#inline-sheet-per-row').inputValue(), '4');
        assert.equal(await page.locator('#passport-print-margin').inputValue(), '10');
        assert.equal(await page.locator('#passport-print-gap').inputValue(), '5');
        const fixture = await page.evaluate(() => {
            const canvas = document.createElement('canvas');
            canvas.width = 450;
            canvas.height = 600;
            const ctx = canvas.getContext('2d');
            ctx.fillStyle = '#fff'; ctx.fillRect(0, 0, 450, 600);
            ctx.fillStyle = '#a45'; ctx.fillRect(100, 45, 250, 510);
            return canvas.toDataURL('image/png').split(',')[1];
        });
        await page.locator('#passport-upload').setInputFiles({ name: 'synthetic.png', mimeType: 'image/png', buffer: Buffer.from(fixture, 'base64') });
        await page.waitForFunction(() => document.getElementById('passport-inline-sheet-canvas').width > 2000);
        await page.locator('#passport-print-margin').fill('100');
        assert.match(await page.locator('#inline-sheet-summary').innerText(), /ফিট হয় না/);
        assert.equal(await page.locator('#passport-inline-sheet-canvas').evaluate(canvas => canvas.width), 0);
        let rejectedDownload = false;
        const onUnexpectedDownload = () => { rejectedDownload = true; };
        page.on('download', onUnexpectedDownload);
        await page.locator('#btn-inline-download-pdf').click();
        assert.match(await page.locator('#cs-comfort-toast-msg').innerText(), /সর্বোচ্চ 2টি × 0 সারি/);
        page.off('download', onUnexpectedDownload);
        assert.equal(rejectedDownload, false, 'Impossible layouts must not silently download a smaller sheet.');
        await page.locator('#passport-print-last').click();
        assert.equal(await page.locator('#passport-print-margin').inputValue(), '10');
        const [download] = await Promise.all([page.waitForEvent('download'), page.locator('#btn-inline-download-pdf').click()]);
        const pdf = path.join(folder, 'print.pdf');
        await download.saveAs(pdf);
        execFileSync(process.env.CAMLAB_TEST_PYTHON || 'python3', ['-c', `
import sys, re, math
from pathlib import Path
raw = Path(sys.argv[1]).read_bytes()
pt = 72 / 25.4
def near(actual, expected): assert math.isclose(actual / pt, expected, abs_tol=1e-5), (actual / pt, expected)
media = re.search(rb'/MediaBox \\[0 0 ([0-9.]+) ([0-9.]+)\\]', raw)
assert media, 'missing A4 MediaBox'
near(float(media[1]), 297); near(float(media[2]), 210)
assert b'/PrintScaling /None' in raw
tiles = re.findall(rb'([0-9.]+) 0 0 ([0-9.]+) ([0-9.]+) ([0-9.]+) cm\\r?\\n/I[0-9]+ Do', raw)
assert len(tiles) == 12, tiles
x0 = (297 - 4 * 37.592 - 3 * 5) / 2
y0 = (210 - 3 * 50.292 - 2 * 5) / 2
for i, values in enumerate(tiles):
    width, height, x, y = map(float, values)
    near(width, 37.592); near(height, 50.292)
    near(x, x0 + (i % 4) * (37.592 + 5)); near(y, 210 - y0 - (i // 4) * (50.292 + 5) - 50.292)
assert len(re.findall(rb'(?m)^[0-9.]+ [0-9.]+ l$', raw)) == 96, 'missing vector cut marks'
`, pdf], { stdio: 'inherit' });
        console.log('Passport A4 landscape PDF: exact 12 upright photo tiles, 5 mm equal gaps, vector marks, saved settings, impossible layout rejected.');
    } finally {
        await browser.close();
        fs.rmSync(folder, { recursive: true, force: true });
    }
}
main().catch(error => { console.error(error); process.exitCode = 1; });
