/**
 * Actual Cam Lab full-resolution download, offline via production app shell.
 * Serve web root on localhost :48121; Playwright and Chromium required.
 * Optional CAMLAB_TEST_URL and CAMLAB_TEST_CHROMIUM, CAMLAB_HD_OUTPUT_DIR.
 */
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const {createHash}=require('node:crypto');
const os = require('node:os');
const path = require('node:path');
const fs = require('node:fs');

function exifOrientation6(jpeg) {
    // Minimal EXIF, big-endian TIFF; Orientation tag (SHORT, 6 = clockwise).
    const segment = Buffer.from([
        0xff,0xe1,0x00,0x22, 0x45,0x78,0x69,0x66,0x00,0x00,
        0x4d,0x4d,0x00,0x2a,0x00,0x00,0x00,0x08, 0x00,0x01,
        0x01,0x12,0x00,0x03,0x00,0x00,0x00,0x01,0x00,0x06,0x00,0x00, 0,0,0,0
    ]);
    return Buffer.concat([jpeg.subarray(0,2),segment,jpeg.subarray(2)]);
}

(async () => {
    const appUrl = process.env.CAMLAB_TEST_URL || 'http://127.0.0.1:48121/';
    const origin = new URL(appUrl).origin;
    const output = fs.mkdtempSync(path.join(os.tmpdir(), 'camlab-hd-test-'));
    const browser = await chromium.launch({
        executablePath: process.env.CAMLAB_TEST_CHROMIUM,
        args:['--no-sandbox']
    });
    try {
        const context=await browser.newContext({acceptDownloads:true});
        await context.route('**/*', route => new URL(route.request().url()).origin === origin
            ? route.continue() : route.abort());
        const page=await context.newPage();
        await page.goto(appUrl);
        const waitReady=()=>page.waitForFunction(()=>document.body.dataset.camlabReady==='true');
        await waitReady();
        await page.waitForFunction(()=>['ready','shell-ready'].includes(document.querySelector('#camlab-offline-status')?.dataset.state));
        const fixtures=await page.evaluate(()=>{
            const c=document.createElement('canvas');c.width=2620;c.height=1800;
            const ctx=c.getContext('2d');
            ctx.fillStyle='rgb(221,213,205)'; ctx.fillRect(0,0,c.width,c.height);
            ctx.fillStyle='rgb(123,115,107)'; ctx.fillRect(0,0,1048,c.height);
            const corner = (x,y,fill) => {ctx.fillStyle=fill;ctx.fillRect(x,y,36,36);};
            corner(0,0,'#c31828');corner(c.width-36,0,'#0960c9');
            corner(0,c.height-36,'#197d34');corner(c.width-36,c.height-36,'#a214ad');
            ctx.fillStyle='#24201e';
            ctx.font='bold 100px "Noto Sans Bengali",sans-serif';
            ctx.fillText('বাংলা লেখা',140,300);
            ctx.font='bold 92px sans-serif';ctx.fillText('Cam Lab scanner',140,500);
            ctx.fillStyle='#5e5953'; ctx.fillRect(180,640,720,4); // faint pencil against shaded paper
            ctx.fillStyle='#a9a39d'; ctx.fillRect(1370,640,660,4); // faint pencil against lit paper
            ctx.clearRect(1760,900,150,100);
            ctx.save();ctx.globalAlpha=123/255;ctx.fillStyle='#1960b5';ctx.fillRect(1800,930,24,24);ctx.restore();
            return { png:c.toDataURL('image/png').split(',')[1], jpg:c.toDataURL('image/jpeg',0.98).split(',')[1] };
        });
        const png=Buffer.from(fixtures.png,'base64'), jpg=exifOrientation6(Buffer.from(fixtures.jpg,'base64'));
        const savedFixturePng=Buffer.from(png);
        await context.setOffline(true);
        await page.reload();await waitReady();
        const docsDigest=async()=>createHash('sha256').update(await page.evaluate(()=>JSON.stringify(csEngine.documents))).digest('hex');
        const initialDocs=await docsDigest();
        await page.locator('.cs-tab-item[data-screen="screen-tools"]').click();
        await page.locator('#camlab-hd-open').click();
        const pick=(name,buffer,mimeType)=>page.locator('#camlab-hd-file').setInputFiles({name,mimeType,buffer});
        async function save(fileName) {
            const [download]=await Promise.all([
                page.waitForEvent('download',{timeout:30000}), page.locator('#camlab-hd-download').click()
            ]);
            assert.match(download.suggestedFilename(),/_fullres\.png$/);
            await download.saveAs(path.join(output,fileName));
            return fs.readFileSync(path.join(output,fileName));
        }
        const inspect = buf => page.evaluate(async encoded=>{
            const im=new Image();im.src='data:image/png;base64,'+encoded;await im.decode();
            const c=document.createElement('canvas');c.width=im.naturalWidth;c.height=im.naturalHeight;
            const ctx=c.getContext('2d');ctx.drawImage(im,0,0);
            const point=(x,y)=>[...ctx.getImageData(x,y,1,1).data];
            const countDark=(x0,y0,w,h)=>{
                let n=0;const data=ctx.getImageData(x0,y0,w,h).data;
                for(let i=0;i<data.length;i+=4) if(data[i]+data[i+1]+data[i+2]<300 && data[i+3]===255)n++;
                return n;
            };
            return {w:c.width,h:c.height,corner:[
                point(12,12),point(c.width-13,12),point(12,c.height-13),point(c.width-13,c.height-13)
            ], seam:point(1046,780), darkPencil:point(280,642), litPencil:point(1510,642), bg:point(280,680),
            clear:point(1770,914), translucent:point(1811,941),
            bengali:countDark(132,206,500,105), latin:countDark(132,410,850,110)};
        },buf.toString('base64'));

        await pick('shadow-fixture.png',png,'image/png');
        const editedPng=await save('edited.png');
        // Independent PNG header check; browser decodes actual saved bytes for pixel metrics.
        assert.equal(editedPng.readUInt32BE(16),2620);
        assert.equal(editedPng.readUInt32BE(20),1800);
        const result=await inspect(editedPng);
        assert.equal(result.clear[3],0);
        assert.equal(result.translucent[3],123);
        const color=(rgba,a,b)=>rgba[a]-rgba[b];
        assert.ok(color(result.corner[0],0,1)>80 && color(result.corner[1],2,0)>80
            && color(result.corner[2],1,0)>60 && color(result.corner[3],2,1)>60,JSON.stringify(result.corner));
        assert.ok(result.bengali>1500 && result.latin>2000,JSON.stringify(result));
        assert.ok(result.seam[0]>=245 && result.bg[0]>=245 && result.darkPencil[0]<225 && result.litPencil[0]<225,JSON.stringify(result));
        assert.deepEqual(png,savedFixturePng);
        assert.equal(await docsDigest(),initialDocs);

        await pick('camera-exif.jpg',jpg,'image/jpeg');
        await page.locator('#camlab-hd-filter').selectOption('original');
        const rotated=await save('oriented.png');
        assert.equal(rotated.readUInt32BE(16),1800);assert.equal(rotated.readUInt32BE(20),2620);
        const oriented=await inspect(rotated);
        assert.ok(color(oriented.corner[0],1,0)>60 && color(oriented.corner[1],0,1)>80
            && color(oriented.corner[2],2,1)>60 && color(oriented.corner[3],2,0)>80,JSON.stringify(oriented.corner));

        let unexpectedDownload=false;
        page.on('download',()=>{unexpectedDownload=true;});
        const large=Buffer.from(png);
        large.writeUInt32BE(7000,16);large.writeUInt32BE(7000,20);
        await pick('outside-limit.png',large,'image/png');
        await page.locator('#camlab-hd-download').click();
        await page.waitForFunction(()=>document.querySelector('#camlab-hd-status').dataset.state==='error');
        assert.match(await page.locator('#camlab-hd-status').textContent(),/১২.৫ MP/);
        assert.equal(unexpectedDownload,false);
        await pick('invalid.png',Buffer.from('not an image'),'image/png');
        await page.locator('#camlab-hd-download').click();
        await page.waitForFunction(()=>document.querySelector('#camlab-hd-status').dataset.state==='error');
        assert.equal(unexpectedDownload,false);
        await pick('cancelled.png',png,'image/png');
        await page.evaluate(() => {
            document.querySelector('#camlab-hd-download').click();
            document.querySelector('#camlab-hd-close').click();
        });
        await page.waitForFunction(() => !document.querySelector('#camlab-hd-dialog').open &&
            !document.querySelector('#camlab-hd-file').value);
        assert.equal(unexpectedDownload,false);
        assert.equal(await docsDigest(),initialDocs);
        if (process.env.CAMLAB_HD_OUTPUT_DIR) {
            const dir=process.env.CAMLAB_HD_OUTPUT_DIR;
            fs.mkdirSync(dir,{recursive:true});
            fs.writeFileSync(path.join(dir,'source-2620.png'),png);
            fs.writeFileSync(path.join(dir,'magic-fullres-2620.png'),editedPng);
        }
        console.log('Offline full-res download 2620×1800, four corner markers, dark/light pencil, Bengali/English text, alpha, JPEG EXIF 6 orientation, input limits, and unchanged library verified.');
    } finally {
        await browser.close();
        fs.rmSync(output,{recursive:true,force:true});
    }
})().catch(error=>{console.error(error);process.exitCode=1;});
