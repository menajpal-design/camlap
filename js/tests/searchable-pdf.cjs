/**
 * From the repository root, serve the app: python -m http.server 48121
 * Install Playwright and Chromium in your test environment; install Poppler (pdftotext).
 * Then run: node js/tests/searchable-pdf.cjs
 * Optional env: CAMLAB_TEST_URL, CAMLAB_TEST_CHROMIUM, CAMLAB_JSPDF_PATH.
 * This test seeds synthetic known OCR to separately verify PDF text extraction.
 */
const { chromium } = require('playwright');
const fs=require('node:fs');
const assert=require('node:assert/strict');
const os=require('node:os');
const path=require('node:path');
const { execFileSync }=require('node:child_process');
const output=fs.mkdtempSync(path.join(os.tmpdir(),'camlab-web-test-'));
const appUrl=process.env.CAMLAB_TEST_URL || 'http://127.0.0.1:48121/';
const origin=new URL(appUrl).origin;
const jsPdfPath=process.env.CAMLAB_JSPDF_PATH; // Optional copy of the site's jsPDF 2.5.1 bundle.
(async () => {
  const browser = await chromium.launch({ executablePath:process.env.CAMLAB_TEST_CHROMIUM, headless:true,args:['--no-sandbox'] });
  try {
    const page = await browser.newPage({acceptDownloads:true});
    page.on('pageerror', error=>console.error('PAGE ERROR',error.message));
    await page.route('**/*', async route => {
      const url = route.request().url();
      if (url.startsWith(origin+'/')) return route.continue();
      if (url.includes('jspdf.umd.min.js')) return jsPdfPath ? route.fulfill({path:jsPdfPath,contentType:'application/javascript'}) : route.continue();
      return route.abort();
    });
    await page.goto(appUrl);
    await page.waitForFunction(() => typeof csEngine === 'object' && csEngine && window.jspdf && typeof PDFExporter !== 'undefined');
    const evaluateSeed = async (mode) => page.evaluate((mode) => {
      const canvas=document.createElement('canvas'); canvas.width=350; canvas.height=600;
      const ctx = canvas.getContext('2d');
      ctx.fillStyle='white';ctx.fillRect(0,0,350,600);ctx.fillStyle='black';ctx.fillRect(30,30,290,8);
      const image=canvas.toDataURL('image/png');
      const short='বাংলা টেক্সট English marker UNO';
      const long=Array.from({length:75},(_,i)=>'বাংলা লাইন '+(i+1)+' two '+(i+1)).join('\n');
      const doc={ id:'test-doc',title:'Synthetic-'+mode,pages:[image,image],pageOcr:[short,long] };
      csEngine.documents=[doc];csEngine.currentDocId=doc.id;openPDFExportDialog(doc.id);
    },mode);
    for (const mode of ['searchable','plain','protected']) {
      await evaluateSeed(mode);
      await page.locator('#pdf-opt-searchable').setChecked(mode!=='plain');
      await page.locator('#pdf-opt-password').fill(mode==='protected'?'camlab-pass':'');
      await page.locator('#pdf-comp-low').click();
      const [download] = await Promise.all([page.waitForEvent('download',{timeout:12000}),page.locator('#btn-download-final-pdf').click()]);
      await download.saveAs(path.join(output,mode+'.pdf'));
      assert.ok(fs.statSync(path.join(output,mode+'.pdf')).size > 0);

    }
    const extract=(name,args=[])=>execFileSync('pdftotext',[...args,path.join(output,name+'.pdf'),'-'],{encoding:'utf8'});
    const searchable=extract('searchable');
    assert.ok(searchable.includes('বাংলা টেক্সট English marker UNO'));
    assert.ok(searchable.includes('বাংলা লাইন 75 two 75'));
    assert.ok(!extract('plain').includes('marker'));
    assert.throws(()=>execFileSync('pdftotext',[path.join(output,'protected.pdf'),'-'],{stdio:'pipe'}));
    assert.equal(extract('protected',['-upw','camlab-pass']),searchable);
    console.log('Bengali/English extraction, full 75-line page, raster-only export and PDF password verified');

    await evaluateSeed('no-runtime');
    await page.evaluate(()=>{window.jspdf=undefined});
    await page.locator('#pdf-opt-searchable').setChecked(true);
    await page.locator('#pdf-opt-password').fill('');
    await page.locator('#btn-download-final-pdf').click();
    assert.match(await page.locator('#pdf-ocr-status').textContent(),/PDF লাইব্রেরি/);
    console.log('requested searchable export without PDF runtime reports failure, not a raster-only success');

    const indices = await page.evaluate(()=>{
      const doc={ id:'index-test',pages:['p0','p1','p2'],originalPages:['o0','o1','o2'],pageOcr:[null,null,'third'] };
      csEngine.documents=[doc];csEngine.currentDocId=doc.id;
      csEngine.reorderPageInCurrentDocument(0,2);
      csEngine.duplicatePageInCurrentDocument(0);
      csEngine.removePageFromCurrentDocument(0);
      return [doc.pages,doc.originalPages,doc.pageOcr,doc.ocrText];
    });
    assert.deepEqual(indices,[['p1','p2','p0'],['o1','o2','o0'],['','third',''],'third']);
    console.log('OCR stays associated with correct page across reorder, duplicate and delete');
  } finally { await browser.close(); fs.rmSync(output,{recursive:true,force:true}); }
})().catch(e=>{console.error(e);process.exitCode=1;});
