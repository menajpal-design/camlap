/**
 * Execute the bundled PointAI and FastViT-T8 models in Chromium, without
 * network access. Programmatically drawn pages have known corner positions.
 * This is a synthetic regression test, not a camera/hardware accuracy study.
 */
const assert = require('node:assert/strict');
const path = require('node:path');
const { chromium } = require('playwright');

const origin = new URL(process.env.CAMLAB_TEST_URL || 'http://127.0.0.1:48121/').origin;
const fixtureDir = process.env.CAMLAB_RUNTIME_DIR;
assert.ok(fixtureDir, 'Set CAMLAB_RUNTIME_DIR to the directory containing the pinned browser runtime.');
const wasmAssets = new Set(['ort.min.js', 'ort-wasm-simd-threaded.wasm', 'ort-wasm-simd-threaded.mjs']);

async function main() {
    const browser = await chromium.launch({ executablePath: process.env.CAMLAB_TEST_CHROMIUM });
    try {
        const page = await browser.newPage({ serviceWorkers: 'block' });
        const failed = [];
        await page.route('**/*', route => {
            const url = new URL(route.request().url());
            if (url.origin !== origin) {
                if (url.hostname !== 'cdn.jsdelivr.net' || !url.pathname.startsWith('/npm/onnxruntime-web@1.19.2/dist/')) {
                    return route.abort();
                }
                const name = path.basename(url.pathname);
                if (!wasmAssets.has(name)) {
                    failed.push(name);
                    return route.abort();
                }
                return route.fulfill({
                    path: path.join(fixtureDir, name),
                    contentType: name.endsWith('.wasm') ? 'application/wasm' : 'text/javascript',
                    headers: { 'access-control-allow-origin': '*' }
                });
            }
            if (url.pathname === '/__live-document-fixtures__') {
                return route.fulfill({ contentType: 'text/html', body:
                    '<!doctype html><script src="https://cdn.jsdelivr.net/npm/onnxruntime-web@1.19.2/dist/ort.min.js"></script>' +
                    '<script src="/js/image_processor.js"></script><script src="/js/ai_doc_detector.js"></script>' });
            }
            return route.continue();
        });
        await page.goto(origin + '/__live-document-fixtures__');
        const results = await page.evaluate(async () => {
            await AiDocDetector.init();
            const models = { point: !!AiDocDetector.pointSession, t8: !!AiDocDetector.t8Session };
            const width = 640, height = 480;
            const fixtures = [
                { name: 'upright-paper', quad: [[146, 48], [490, 61], [492, 427], [145, 418]] },
                { name: 'perspective-paper', quad: [[139, 96], [478, 46], [538, 401], [108, 434]] },
                { name: 'shadowed-paper', quad: [[165, 59], [502, 102], [467, 413], [108, 386]], shadow: true },
                { name: 'empty-desk' }
            ];
            function draw(fixture) {
                const canvas = Object.assign(document.createElement('canvas'), { width, height });
                const ctx = canvas.getContext('2d');
                const desk = ctx.createLinearGradient(0, 0, width, height);
                desk.addColorStop(0, '#203544');
                desk.addColorStop(1, '#3c5559');
                ctx.fillStyle = desk;
                ctx.fillRect(0, 0, width, height);
                if (!fixture.quad) return canvas;
                const [tl, tr, br, bl] = fixture.quad;
                const project = (u, v) => [
                    (tl[0] * (1-u) + tr[0] * u) * (1-v) + (bl[0] * (1-u) + br[0] * u) * v,
                    (tl[1] * (1-u) + tr[1] * u) * (1-v) + (bl[1] * (1-u) + br[1] * u) * v
                ];
                const shape = (points, fill) => {
                    ctx.beginPath();
                    points.forEach(([x,y], i) => i ? ctx.lineTo(x,y) : ctx.moveTo(x,y));
                    ctx.closePath();
                    ctx.fillStyle = fill;
                    ctx.fill();
                };
                const box = (x, y, w, h, fill) => shape([
                    project(x,y), project(x+w,y), project(x+w,y+h), project(x,y+h)
                ], fill);
                shape(fixture.quad, '#ece8dc');
                box(.12, .11, .35, .025, '#252b2d');
                for (let row = 0; row < 15; row++) {
                    for (let col = 0; col < (row % 6 === 5 ? 3 : 7); col++) {
                        box(.12 + col * .105, .22 + row * .037, .036 + ((13 * row + 7 * col) % 9) * .004, .007, '#394348');
                    }
                }
                box(.65, .82, .14, .052, '#a73d43');
                if (fixture.shadow) {
                    const shade = ctx.createLinearGradient(145, 0, 440, 0);
                    shade.addColorStop(0, 'rgba(17,20,34,.44)');
                    shade.addColorStop(1, 'rgba(17,20,34,0)');
                    shape(fixture.quad, shade);
                }
                return canvas;
            }
            const rows = [];
            for (const fixture of fixtures) {
                const frame = draw(fixture);
                const start = performance.now();
                const result = await AiDocDetector.detectCorners(frame, false);
                const ms = Math.round(performance.now() - start);
                const error = result && fixture.quad ? ['tl', 'tr', 'br', 'bl'].map((id, i) => {
                    const {x,y} = result.corners.find(point => point.id === id);
                    const [ex, ey] = fixture.quad[i];
                    return Math.hypot(x-ex, y-ey) / Math.hypot(width, height);
                }) : null;
                rows.push({ name: fixture.name, detected: !!result, engine: result?.engine,
                    maxCornerErrorPercent: error ? +(100 * Math.max(...error)).toFixed(2) : null, ms });
            }
            return { models, rows };
        });
        console.log(JSON.stringify(results, null, 2));
        assert.deepEqual(failed, [], 'Only the expected pinned runtime assets may be requested.');
        assert.deepEqual(results.models, { point: true, t8: true }, 'Both bundled neural models must initialize.');
        for (const row of results.rows.filter(row => row.name !== 'empty-desk')) {
            assert.equal(row.detected, true, row.name + ': no neural boundary');
            assert.ok(row.maxCornerErrorPercent <= 5, row.name + ': max corner error exceeded 5% of the frame diagonal');
        }
        assert.equal(results.rows.find(row => row.name === 'empty-desk').detected, false, 'Empty desk must not auto-crop.');
    } finally {
        await browser.close();
    }
}
main().catch(error => { console.error(error); process.exitCode = 1; });
