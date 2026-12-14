'use strict';

// Bump when shipped local app shell files change. The fixed-address runtime pack
// is separately versioned and survives app-shell updates.
const SHELL_VERSION = 'v2-passport-outline-file-1';
const RUNTIME_VERSION = '1';
const prefix = 'camlab-offline:' + self.registration.scope + ':';
const shellCacheName = prefix + 'shell:' + SHELL_VERSION;
const runtimeCacheName = prefix + 'runtime:' + RUNTIME_VERSION;
const appUrl = path => new URL(path, self.registration.scope).href;
const entryUrl = appUrl('index.html');
const shellUrls = new Set([
    "index.html",
    "manifest.json",
    "css/styles.css",
    "js/qr_real.js",
    "js/suits.js",
    "js/ai_doc_detector.js",
    "js/document_whitening.js",
    "js/image_processor.js",
    "js/paper_cleanup.js",
    "js/hd_image_export.js",
    "js/hd_image_worker.js",
    "js/library_storage.js",
    "js/camlab_engine.js",
    "js/media_queue.js",
    "js/book_review.js",
    "js/crop_view.js",
    "js/passport_file.js",
    "js/passport_outline.js",
    "js/passport_studio.js",
    "js/idcard_scanner.js",
    "js/watermark_signature.js",
    "js/ocr_engine.js",
    "js/pdf_ocr_font.js",
    "js/vendor/pptxgen-4.0.1.bundle.js",
    "js/office_exporter.js",
    "js/table_ocr.js",
    "js/pdf_note_worker.js",
    "js/vendor/pdf-lib-1.17.1.min.js",
    "js/pdf_exporter.js",
    "js/app.js",
    "js/object_counter.js",
    "js/object_count_worker.js",
    "js/offline.js",
    "assets/camlab_icon.png",
    "assets/camlab_icon_192.png"
].map(appUrl));

const runtime = {
    'jspdf.umd.min.js': 'https://cdnjs.cloudflare.com/ajax/libs/jspdf/2.5.1/jspdf.umd.min.js',
    'tesseract.min.js': 'https://cdn.jsdelivr.net/npm/tesseract.js@5.1.1/dist/tesseract.min.js',
    'worker.min.js': 'https://cdn.jsdelivr.net/npm/tesseract.js@5.1.1/dist/worker.min.js',
    'tesseract-core-lstm.wasm.js': 'https://cdn.jsdelivr.net/npm/tesseract.js-core@5.1.1/tesseract-core-lstm.wasm.js',
    'ben.traineddata.gz': 'https://cdn.jsdelivr.net/npm/@tesseract.js-data/ben/4.0.0_best_int/ben.traineddata.gz',
    'eng.traineddata.gz': 'https://cdn.jsdelivr.net/npm/@tesseract.js-data/eng/4.0.0_best_int/eng.traineddata.gz',
    'ort.min.js': 'https://cdn.jsdelivr.net/npm/onnxruntime-web@1.19.2/dist/ort.min.js',
    'ort-wasm-simd-threaded.mjs': 'https://cdn.jsdelivr.net/npm/onnxruntime-web@1.19.2/dist/ort-wasm-simd-threaded.mjs',
    'ort-wasm-simd-threaded.wasm': 'https://cdn.jsdelivr.net/npm/onnxruntime-web@1.19.2/dist/ort-wasm-simd-threaded.wasm',
    'doc_aligner_point_lcnet050.onnx': appUrl('models/doc_aligner_point_lcnet050.onnx'),
    'doc_aligner_fastvit_t8.onnx': appUrl('models/doc_aligner_fastvit_t8.onnx')
};
// Exact body lengths and SHA-256 for the runtime assets pinned in the QA fetcher.
// Old, valid offline packs are adopted in place; a version bump is not required.
const runtimeIntegrity = Object.freeze({
    'jspdf.umd.min.js': [364463, '98ccf17aa10c20bb1301762618fcc9b6ab3a4e7f26b6071d64d0b41154df3875'],
    'tesseract.min.js': [66695, 'a8e29918d098b2b06e1012bdaeffb4aec0445c5d5654709023e0bd1f442a80e8'],
    'worker.min.js': [123724, 'aca1229639fc9907d86f96e825955a2b7c5716d17f3bc3acd71f9c7ab66181fc'],
    'tesseract-core-lstm.wasm.js': [3938277, '8f04aa0cc81e7bde33f80e92fa01a7a665f0b4884d098acf5de9c7104a11dfaa'],
    'ben.traineddata.gz': [1373429, 'a7c1fd170b796d6b8d01b401d4bfcc54409f47b313a200e9e3756ce20d742725'],
    'eng.traineddata.gz': [2952873, '45b4cb346724ac1774f1c36f42f182b887bcdb28ebe63e6fff90ac41f3fcff91'],
    'ort.min.js': [443678, '6c5e8696a7993c8af6bbf7666a8acf7f3179165939d9dba459506a59c178061a'],
    'ort-wasm-simd-threaded.mjs': [24503, 'd870a377322c3053fb97432d548423f165dd15e2af232947592fc07b0d2f3639'],
    'ort-wasm-simd-threaded.wasm': [11018731, '1bf0b9ed7ad025cf9ca88ce6da29e54df3f128a169f8241d71823e81f078d578'],
    'doc_aligner_point_lcnet050.onnx': [4911217, '32d186080ce16442674d4c0eaaaaac878eea289b56a8d1284f05fff1ff42e220'],
    'doc_aligner_fastvit_t8.onnx': [13167814, '950070fd4a46e25d46db7c35d0ed77612d9063f70d4543c7c504f0da6a943a89'],
});
const integrityHeader = 'X-CamLab-Verified-SHA256';
const virtualUrl = name => appUrl('__camlab_ocr/' + name);
// The opt-in counter must never fetch a model or even fall back to a
// network runtime when its already-prepared ONNX assets are missing.
const cachedCounterRuntime = new Map(['ort.min.js','ort-wasm-simd-threaded.mjs','ort-wasm-simd-threaded.wasm']
    .map(name => [appUrl('__camlab_ort_local/' + name), name]));
const runtimeRoutes = new Map(Object.entries(runtime).flatMap(([name, remote]) => [
    [virtualUrl(name), name], [remote, name]
]));

self.addEventListener('install', event => {
    event.waitUntil(caches.open(shellCacheName).then(cache => cache.addAll([...shellUrls])));
});

// Let current tabs keep their old worker until closed, then activate the new
// complete shell atomically. Claim only clients within this worker's scope.
self.addEventListener('activate', event => {
    event.waitUntil((async () => {
        const names = await caches.keys();
        await Promise.all(names.filter(name => name.startsWith(prefix)
            && name !== shellCacheName && name !== runtimeCacheName).map(name => caches.delete(name)));
        await self.clients.claim();
    })());
});

async function verifiedBytes(name, response) {
    const [size, digest] = runtimeIntegrity[name];
    if (!response?.ok || !response.body || response.type === 'opaque') throw new Error('Runtime unavailable');
    // Read no more than the exact decompressed HTTP entity length. Do not rely
    // on Content-Length, which can refer to compressed transport bytes.
    const bytes = new Uint8Array(size);
    const reader = response.body.getReader();
    let pos = 0, eof = false;
    try {
        for (;;) {
            const { done, value } = await reader.read();
            if (done) { eof = true; break; }
            if (value.length > size - pos) throw new Error('Runtime length mismatch');
            bytes.set(value, pos);
            pos += value.length;
        }
    } finally {
        if (!eof) await reader.cancel().catch(() => {});
        reader.releaseLock();
    }
    if (pos !== size) throw new Error('Runtime length mismatch');
    const hash = new Uint8Array(await crypto.subtle.digest('SHA-256', bytes));
    if (Array.from(hash, b => b.toString(16).padStart(2, '0')).join('') !== digest)
        throw new Error('Runtime integrity mismatch');
    return bytes;
}

function verifiedResponse(name, bytes) {
    const type = name.endsWith('.wasm') ? 'application/wasm'
        : /\.m?js$/.test(name) ? 'text/javascript; charset=utf-8' : 'application/octet-stream';
    return new Response(bytes, { headers: {
        'Content-Type': type,
        [integrityHeader]: runtimeIntegrity[name][1]
    } });
}

async function cachedRuntime(name, cache, verify) {
    const key = virtualUrl(name);
    const cached = await cache.match(key);
    if (!cached) return null;
    const stamped = cached.headers.get(integrityHeader) === runtimeIntegrity[name][1];
    // Readiness checks only need to hash old unmarked entries. An asset is
    // always hashed before it is used, including a previously marked entry.
    if (stamped && !verify) return cached;
    let bytes;
    try { bytes = await verifiedBytes(name, cached); }
    catch (_) { await cache.delete(key); return null; }
    const result = verifiedResponse(name, bytes);
    if (!stamped) await cache.put(key, result.clone());
    return result;
}

const inFlight = new Map();
async function getRuntime(name) {
    if (!inFlight.has(name)) {
        const operation = (async () => {
            const cache = await caches.open(runtimeCacheName);
            const cached = await cachedRuntime(name, cache, true);
            if (cached) return cached;
            const response = await fetch(runtime[name], { mode: 'cors', credentials: 'omit', cache: 'no-cache' });
            const result = verifiedResponse(name, await verifiedBytes(name, response));
            await cache.put(virtualUrl(name), result.clone());
            return result;
        })();
        inFlight.set(name, operation);
        operation.finally(() => inFlight.delete(name)).catch(() => {});
    }
    return (await inFlight.get(name)).clone();
}

self.addEventListener('fetch', event => {
    const {request} = event;
    if (request.method !== 'GET') return;
    const url = request.url;
    const counterAsset = cachedCounterRuntime.get(url);
    const runtimeName = runtimeRoutes.get(url);
    if ((counterAsset || runtimeName) && request.headers.has('range')) {
        event.respondWith(new Response(null, { status: 416 }));
        return;
    }
    if (counterAsset) {
        event.respondWith(caches.open(runtimeCacheName)
            .then(cache => cachedRuntime(counterAsset, cache, true))
            .catch(() => null)
            .then(asset => asset || new Response('Local ONNX runtime unavailable', { status: 503 })));
        return;
    }
    if (request.headers.has('range')) return;
    if (runtimeName) {
        event.respondWith(getRuntime(runtimeName).catch(() => Response.error()));
        return;
    }
    if (request.mode === 'navigate' && [appUrl(''), entryUrl].includes(url.split('?')[0])) {
        event.respondWith((async () => {
            const cache = await caches.open(shellCacheName);
            return await cache.match(entryUrl) || fetch(request);
        })());
        return;
    }
    if (shellUrls.has(url)) {
        event.respondWith(caches.open(shellCacheName).then(async cache => await cache.match(url) || fetch(request)));
    }
});

async function state() {
    const cache = await caches.open(runtimeCacheName);
    const names = Object.keys(runtime);
    let count = 0;
    // Adopt legacy assets sequentially to bound WebView and low-memory usage.
    for (const name of names) if (await cachedRuntime(name, cache, false)) count++;
    return { ready: count === names.length, count, total: names.length };
}

self.addEventListener('message', event => {
    const port = event.ports[0];
    if (!port || !['camlab-offline-status', 'camlab-offline-prepare'].includes(event.data)) return;
    event.waitUntil((async () => {
        try {
            if (event.data === 'camlab-offline-prepare') {
                // Keep memory and bandwidth under control: only one fetch at a time.
                for (const name of Object.keys(runtime)) {
                    await getRuntime(name);
                    port.postMessage({ type: 'progress', ...await state() });
                }
            }
            port.postMessage({ type: 'complete', ...await state() });
        } catch (error) {
            console.warn('Cam Lab offline assets unavailable:', error);
            port.postMessage({ type: 'error' });
        } finally {
            port.close();
        }
    })());
});
