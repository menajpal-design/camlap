/** Run against a local Cam Lab server with Playwright and Python docx/openpyxl. */
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const os = require('node:os');
const { execFileSync } = require('node:child_process');

async function main() {
    const base = process.env.CAMLAB_TEST_URL || 'http://127.0.0.1:48121/';
    const temp = fs.mkdtempSync(path.join(os.tmpdir(), 'camlab-office-'));
    const browser = await chromium.launch({
        executablePath: process.env.CAMLAB_TEST_CHROMIUM, args: ['--no-sandbox']
    });
    try {
        const context = await browser.newContext({ acceptDownloads: true });
        await context.route('**/*', route => new URL(route.request().url()).origin === new URL(base).origin
            ? route.continue() : route.abort());
        const page = await context.newPage();
        await page.goto(base);
        const fixture = '  বাংলা যুক্তাক্ষর & <test> 😀\n0012\t\t=2+2\nInvoice, B';
        await page.evaluate(value => {
            const output = document.getElementById('ocr-output');
            output.value = value;
            output.dispatchEvent(new Event('input'));
        }, fixture);
        const glossary = page.locator('#btn-ocr-glossary');
        await glossary.evaluate(button => button.click());
        assert.equal(await glossary.getAttribute('aria-expanded'), 'true');
        assert.equal(await page.locator('#ocr-glossary-result').textContent(), 'invoice = চালান / বিল');
        assert.equal(await page.locator('#ocr-output').inputValue(), fixture, 'Preview must preserve raw OCR including whitespace');
        await glossary.evaluate(button => button.click());
        assert.equal(await glossary.getAttribute('aria-expanded'), 'false');
        for (const [name, ext] of [['word', 'docx'], ['excel', 'xlsx']]) {
            const [download] = await Promise.all([
                page.waitForEvent('download'),
                page.locator('#btn-download-ocr-' + name).evaluate(button => button.click())
            ]);
            assert.ok(download.suggestedFilename().endsWith('.' + ext), download.suggestedFilename());
            await download.saveAs(path.join(temp, 'test.' + ext));
        }
        execFileSync(process.env.CAMLAB_TEST_PYTHON || 'python3', ['-c', `
import sys, zipfile
from pathlib import Path
from docx import Document
from openpyxl import load_workbook
p = Path(sys.argv[1])
fixture = sys.argv[2].splitlines()
for ext in ('docx', 'xlsx'):
    with zipfile.ZipFile(p / ('test.' + ext)) as z:
        assert z.testzip() is None, ext
assert [p.text for p in Document(p / 'test.docx').paragraphs] == fixture
ws = load_workbook(p / 'test.xlsx').active
assert ws['A1'].value == fixture[0]
assert ws['A2'].value == '0012'
assert ws['B2'].value in (None, '')
assert ws['C2'].value == '=2+2' and ws['C2'].data_type == 's'
assert ws['A3'].value == 'Invoice, B'
`, temp, fixture], { stdio: 'inherit' });
        assert.equal(await page.evaluate(() => PDFExporter.exportDocumentToWord({ ocrText: 'cached' }, '')), false,
            'Explicitly empty OCR text must not use another document’s cached text');
        console.log('Browser Word/Excel export: independent editable OOXML, Unicode, tabs, and literal cells verified');
    } finally {
        await browser.close();
        fs.rmSync(temp, { recursive: true, force: true });
    }
}
main().catch(error => { console.error(error); process.exitCode = 1; });
