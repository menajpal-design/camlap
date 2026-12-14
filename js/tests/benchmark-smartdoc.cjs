/**
 * Run the shipped live Web neural pipeline on pinned photographs sampled from
 * real SmartDoc video frames. Optional benchmark; not a product quality gate.
 * No fixture files or results are sent outside the local Chromium process.
 */
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

const origin = new URL(process.env.CAMLAB_TEST_URL || 'http://127.0.0.1:48121/').origin;
const fixturesDir = process.env.CAMLAB_SMARTDOC_FIXTURES;
const runtimeDir = process.env.CAMLAB_RUNTIME_DIR;
const baseline = process.env.CAMLAB_BASELINE_DETECTOR;
assert.ok(fixturesDir && runtimeDir, 'Prepare SmartDoc fixtures and set CAMLAB_SMARTDOC_FIXTURES and CAMLAB_RUNTIME_DIR.');
const fixtures = JSON.parse(fs.readFileSync(path.join(fixturesDir, 'manifest.json')));
const runtime = new Set(['ort.min.js', 'ort-wasm-simd-threaded.wasm', 'ort-wasm-simd-threaded.mjs']);

async function main() {
    const browser = await chromium.launch({ executablePath: process.env.CAMLAB_TEST_CHROMIUM });
    try {
        const page = await browser.newPage({ serviceWorkers: 'block' });
        await page.route('**/*', route => {
            const url = new URL(route.request().url());
            if (url.origin !== origin) {
                if (url.hostname !== 'cdn.jsdelivr.net' || !url.pathname.startsWith('/npm/onnxruntime-web@1.19.2/dist/')) {
                    return route.abort();
                }
                const name = path.basename(url.pathname);
                if (!runtime.has(name)) return route.abort();
                return route.fulfill({ path: path.join(runtimeDir, name),
                    contentType: name.endsWith('.wasm') ? 'application/wasm' : 'text/javascript',
                    headers: { 'access-control-allow-origin': '*' } });
            }
            if (url.pathname === '/__smartdoc__') {
                return route.fulfill({ contentType: 'text/html', body:
                    '<!doctype html><script src="https://cdn.jsdelivr.net/npm/onnxruntime-web@1.19.2/dist/ort.min.js"></script>' +
                    '<script src="/js/image_processor.js"></script><script src="/js/ai_doc_detector.js"></script>' });
            }
            if (baseline && url.pathname === '/js/ai_doc_detector.js') {
                return route.fulfill({ path: baseline, contentType: 'text/javascript' });
            }
            if (url.pathname.startsWith('/__smartdoc__/')) {
                const filename = path.basename(url.pathname);
                if (!fixtures.some(f => f.file === filename)) return route.abort();
                return route.fulfill({ path: path.join(fixturesDir, filename), contentType: 'image/png' });
            }
            return route.continue();
        });
        await page.goto(origin + '/__smartdoc__');
        const report = await page.evaluate(async fixtures => {
            await AiDocDetector.init();
            if (!AiDocDetector.pointSession || !AiDocDetector.t8Session) throw new Error('Both bundled models are required.');
            const result = [];
            for (const fixture of fixtures) {
                const frame = new Image();
                frame.src = '/__smartdoc__/' + fixture.file;
                await frame.decode();
                if (frame.naturalWidth !== fixture.width || frame.naturalHeight !== fixture.height) {
                    throw new Error('Unexpected frame dimensions: ' + fixture.file);
                }
                const begin = performance.now();
                const detection = await AiDocDetector.detectCorners(frame, false);
                const ms = Math.round(performance.now() - begin);
                const errors = detection ? Object.entries(fixture.corners).map(([name, [x,y]]) => {
                    const corner = detection.corners.find(point => point.id === name);
                    return 100 * Math.hypot(corner.x-x, corner.y-y) / Math.hypot(fixture.width, fixture.height);
                }) : null;
                result.push({ file: fixture.file, engine: detection?.engine ?? null, ms,
                    mean: errors ? +(errors.reduce((sum,x) => sum+x, 0)/errors.length).toFixed(3) : null,
                    max: errors ? +Math.max(...errors).toFixed(3) : null });
            }
            return result;
        }, fixtures);
        const detected = report.filter(row => row.max !== null);
        const percentile = (xs, p) => [...xs].sort((a,b) => a-b)[Math.max(0, Math.ceil(xs.length*p)-1)] ?? null;
        console.log(JSON.stringify({ samples: report.length, detected: detected.length,
            maxCornerWithin5Percent: detected.filter(row => row.max <= 5).length,
            medianMaxCornerError: percentile(detected.map(row => row.max), 0.5),
            p90MaxCornerError: percentile(detected.map(row => row.max), 0.9),
            medianMs: percentile(report.map(row => row.ms), 0.5),
            p90Ms: percentile(report.map(row => row.ms), 0.9), frames: report }, null, 2));
    } finally {
        await browser.close();
    }
}
main().catch(error => { console.error(error); process.exitCode = 1; });
