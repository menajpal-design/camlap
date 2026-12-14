/* Serve Cam Lab from a local static server; set CAMLAB_TEST_URL and optionally
 * CAMLAB_TEST_CHROMIUM. Playwright + Chromium + Noto Sans Bengali recommended.
 * CAMLAB_MEASURE_ONLY=1 logs the unchanged baseline without asserting parity.
 */
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

(async () => {
    const base = process.env.CAMLAB_TEST_URL || 'http://127.0.0.1:48121/';
    const browser = await chromium.launch({ executablePath: process.env.CAMLAB_TEST_CHROMIUM, args:['--no-sandbox'] });
    try {
        const context = await browser.newContext();
        await context.route('**/*', route => new URL(route.request().url()).origin === new URL(base).origin
            ? route.continue() : route.abort());
        const page = await context.newPage();
        await page.goto(base);
        await page.waitForFunction(() => document.body.dataset.camlabReady === 'true');
        const metrics = await page.evaluate(() => {
            const fixture = (hard, scale = 1) => {
                const w = 1100 * scale, h = 850 * scale;
                const canvas = document.createElement('canvas'); canvas.width = w; canvas.height = h;
                const ctx = canvas.getContext('2d'); const pixels = ctx.createImageData(w, h);
                const d = pixels.data;
                for (let y=0,i=0;y<h;y++) for(let x=0;x<w;x++,i+=4) {
                    const u = x / w, v = y / h;
                    const light = hard ? (u < 0.4 ? 111 : 213) + Math.trunc(v * 19) : 119 + Math.trunc(103*u+10*v);
                    const noise = (x * 7919 + y * 479) % 9 - 4;
                    const base = light + noise;
                    const pencil = y >= 350*scale && y < 680*scale &&
                        x >= 80*scale && x < 1020*scale && Math.floor(y/scale)%83 < 3;
                    const k = pencil ? 0.8 : 1;
                    d[i] = Math.trunc((base+8)*k); d[i+1] = Math.trunc(base*k); d[i+2] = Math.trunc((base-9)*k); d[i+3]=255;
                }
                ctx.putImageData(pixels,0,0);
                ctx.fillStyle='#211d1c';
                ctx.font=`bold ${62*scale}px "Noto Sans Bengali",sans-serif`;
                ctx.fillText('বাংলা লেখা',80*scale,151*scale);
                ctx.font=`bold ${56*scale}px sans-serif`;
                ctx.fillText('Cam Lab scanner',80*scale,258*scale);
                ctx.fillStyle='#a62029'; ctx.fillRect(121*scale,673*scale,34*scale,42*scale);
                ctx.fillStyle='#1648a5'; ctx.fillRect(801*scale,673*scale,34*scale,42*scale);
                return ctx.getImageData(0,0,w,h);
            };
            const direct = (source, mode, options) => {
                const copy = new ImageData(new Uint8ClampedArray(source.data), source.width, source.height);
                const t = performance.now();
                ImageProcessor.applyFilter(copy, mode, options);
                return {copy, ms:Math.round(performance.now()-t)};
            };
            const pixel = (image,x,y) => image.data.slice((y*image.width+x)*4,(y*image.width+x)*4+3);
            const summarize = (processed, scale=1) => {
                const {copy:out,ms} = processed;
                let minPaper=255, maxPencil=0, minChroma=255, darkBengali=0, darkLatin=0;
                for(const x of [10,95,220,365,505,711,985,1090]) {
                    for(const y of [25,335,730,829]) minPaper=Math.min(minPaper,...pixel(out,x*scale,y*scale));
                    if(x>=80 && x<=1019) maxPencil=Math.max(maxPencil,...pixel(out,x*scale,415*scale));
                }
                for(let y=94*scale;y<165*scale;y++) for(let x=80*scale;x<425*scale;x++) {
                    const i=(y*out.width+x)*4;if(out.data[i]+out.data[i+1]+out.data[i+2]<270)darkBengali++;
                }
                for(let y=210*scale;y<278*scale;y++) for(let x=80*scale;x<540*scale;x++) {
                    const i=(y*out.width+x)*4;if(out.data[i]+out.data[i+1]+out.data[i+2]<270)darkLatin++;
                }
                const red=pixel(out,136*scale,690*scale), blue=pixel(out,815*scale,690*scale);
                minChroma=Math.min(red[0]-red[1],blue[2]-blue[0]);
                return {minPaper,maxPencil,minChroma,darkBengali,darkLatin,edge:Math.min(...pixel(out,438*scale,335*scale)),width:out.width,height:out.height,ms};
            };
            const hard=fixture(true), gradient=fixture(false);
            window.whiteningFixture = hard;
            const hardReview=summarize(direct(hard,'magic'));
            const gradientReview=summarize(direct(gradient,'magic'));
            const softReview=summarize(direct(hard,'paper_soft'));
            const hd=summarize(direct(fixture(true,2),'magic'),2);
            const transparent = new ImageData(new Uint8ClampedArray([17,55,125,0, 153,153,153,184]),2,1);
            const transformed=direct(transparent,'magic').copy;
            const darkened=direct(hard,'magic',{brightness:-20}).copy;
            const adjusted=direct(hard,'magic',{contrast:35}).copy;
            const original=direct(hard,'original').copy;
            // Existing modes remain distinct; unadjusted Original is exact.
            const originalEqual=original.data.every((v,i)=>v===hard.data[i]);
            const blackWhite=direct(hard,'bw').copy;
            const oldLighten=direct(hard,'lighten').copy;
            return {
                hard:hardReview, gradient:gradientReview, soft:softReview, hd,
                alpha:[...transformed.data],originalEqual,
                manualBrightness:Math.min(...pixel(darkened,10,25)),
                manualContrast:Math.max(...pixel(adjusted,95,415)),
                inputPaper:Math.min(...pixel(hard,10,25)),
                oldLightenPaper: Math.min(...pixel(oldLighten,10,25)),
                bwValue: pixel(blackWhite,10,25)[0]
            };
        });
        console.log(JSON.stringify(metrics,null,2));
        if (process.env.CAMLAB_MEASURE_ONLY === '1') return;
        for (const name of ['hard','gradient','hd']) {
            const m=metrics[name];
            assert.ok(m.minPaper>=245,`${name}: dim paper ${m.minPaper}`);
            assert.ok(m.maxPencil<=219,`${name}: pencil lost ${m.maxPencil}`);
            assert.ok(m.minChroma>=85,`${name}: colored ink washed out`);
            assert.ok(m.darkBengali>600 && m.darkLatin>600,`${name}: dark body text lost`);
        }
        assert.equal(metrics.hd.width,2200); assert.equal(metrics.hd.height,1700);
        assert.ok(metrics.hard.edge>=245,'hard-shadow seam left a grey fringe');
        assert.ok(metrics.soft.minPaper>=235 && metrics.soft.minChroma>=85,'soft paper or ink regressed');
        assert.deepEqual(metrics.alpha.slice(0,4),[17,55,125,0]);
        assert.equal(metrics.alpha[7],184);
        assert.equal(metrics.alpha[4],255);
        assert.ok(metrics.originalEqual,'Original or input pixels changed');
        assert.ok(metrics.manualBrightness<metrics.hard.minPaper-10,'Brightness ignored');
        assert.ok(metrics.manualContrast>metrics.hard.maxPencil,'Contrast ignored');
        assert.ok(metrics.inputPaper<145 && metrics.oldLightenPaper<200,'fixture did not distinguish modes');
        assert.ok([0,255].includes(metrics.bwValue),'legacy thresholding changed');
        // Enter the actual Cam Lab editor to verify its stable base canvas,
        // filter cards, sliders and Before/After control (not only raw math).
        await page.evaluate(() => {
            const input = window.whiteningFixture;
            const canvas = document.createElement('canvas');
            canvas.width=input.width; canvas.height=input.height;
            canvas.getContext('2d').putImageData(input,0,0);
            const output=document.createElement('canvas');
            output.width=input.width; output.height=input.height;
            csEngine.baseCroppedCanvas=canvas;
            csEngine.processedCanvas=output;
            csEngine.brightness=0; csEngine.contrast=0;
            csEngine.exposure=0; csEngine.saturation=0; csEngine.sharpness=0;
            csEngine.applyFilter('magic');
            openFilterScreen(output);
        });
        const readPixel = () => page.locator('#cs-filter-viewport-wrap canvas').evaluate(canvas =>
            canvas.getContext('2d').getImageData(438,335,1,1).data[0]);
        await page.locator('[data-filter="magic"]').click();
        assert.ok(await readPixel() >= 245);
        await page.locator('#cs-btn-filter-compare').click();
        assert.ok(await readPixel() < 150);
        await page.locator('#cs-btn-filter-compare').click();
        assert.ok(await readPixel() >= 245);
        await page.locator('[data-filter="paper_soft"]').click();
        assert.equal(await page.evaluate(() => csEngine.currentFilter),'paper_soft');
        assert.ok(await readPixel() >= 235);
        await page.locator('#cs-filter-brightness').evaluate(el => {
            el.value='-20'; el.dispatchEvent(new Event('input',{bubbles:true}));
        });
        assert.ok(await readPixel() <= 235);
        assert.ok(await page.evaluate(() => csEngine.baseCroppedCanvas.getContext('2d').getImageData(438,335,1,1).data[0]) < 150);
        const pngDir = process.env.CAMLAB_TEST_WHITEN_PNG_DIR;
        if (pngDir) {
            fs.mkdirSync(pngDir,{recursive:true});
            const urls=await page.evaluate(() => {
                csEngine.brightness=0;
                csEngine.applyFilter('magic');
                return [csEngine.baseCroppedCanvas.toDataURL(),csEngine.processedCanvas.toDataURL()];
            });
            for (const [idx, label] of ['before','after'].entries()) {
                fs.writeFileSync(path.join(pngDir,label+'.png'),Buffer.from(urls[idx].split(',')[1],'base64'));
            }
        }
        console.log('Magic Color / Soft Paper, Bengali/English, pencil, stamps, alpha, Original, actual editor controls and HD passed in Chromium.');
    } finally {await browser.close();}
})().catch(error=>{console.error(error);process.exitCode=1;});
