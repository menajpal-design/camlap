'use strict';

// Bump when shipped local app shell files change. The fixed-address runtime pack
// is separately versioned and survives app-shell updates.
const SHELL_VERSION = 'v2-pdf-notes-1';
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
    "js/passport_studio.js",
    "js/idcard_scanner.js",
    "js/watermark_signature.js",
    "js/ocr_engine.js",
    "js/pdf_ocr_font.js",
    "js/vendor/pptxgen-4.0.1.bundle.js",
    "js/office_exporter.js",
    "js/pdf_note_worker.js",
    "js/vendor/pdf-lib-1.17.1.min.js",
    "js/pdf_exporter.js",
    "js/app.js",
    "js/offline.js",
    "assets/camlab_icon.png",
    "assets/cs_ic_tabbar_files_highlight.webp",
    "assets/cs_ic_tabbar_files_normal.webp",
    "assets/cs_ic_tabbar_home_normal.webp",
    "assets/cs_ic_tabbar_me_normal.webp",
    "assets/cs_ic_tabbar_tools_normal.webp",
    "assets/home_toolbar_share.webp",
    "assets/ic_capture_shutter.png",
    "assets/ic_crop_24.webp",
    "assets/ic_crop_all.webp",
    "assets/ic_crop_auto.webp",
    "assets/ic_crop_line_24px.webp",
    "assets/ic_crop_maxedge.webp",
    "assets/ic_crop_rotate.webp",
    "assets/ic_crop_sn.webp",
    "assets/ic_crop_toolbar_done.webp",
    "assets/ic_filter_bw2_5213.webp",
    "assets/ic_filter_bw_5213.webp",
    "assets/ic_filter_gray_mode_5213.webp",
    "assets/ic_filter_lighten_5213.webp",
    "assets/ic_filter_magic_color_5213.webp",
    "assets/ic_filter_original_5213.webp",
    "assets/ic_filter_remove_5213.webp",
    "assets/ic_idcard_car_license_60px.webp",
    "assets/ic_idcard_drive_license_60px.webp",
    "assets/ic_idcard_drive_license_60px_2.webp",
    "assets/ic_idcard_emblem.webp",
    "assets/ic_idcard_emblem_refactor.webp",
    "assets/ic_idcard_emblem_refactor_portrait.webp",
    "assets/ic_idcard_firm_60px.webp",
    "assets/ic_idcard_head.webp",
    "assets/ic_idcard_head_refactor.webp",
    "assets/ic_idcard_head_refactor_portrait.webp",
    "assets/ic_idcard_hkb_60px.webp",
    "assets/ic_idcard_hkb_60px_2.webp",
    "assets/ic_idcard_idcard_ch_60px.webp",
    "assets/ic_idcard_idcard_en_60px.webp",
    "assets/ic_idcard_more.webp",
    "assets/ic_idcard_passport_60px.webp",
    "assets/ic_idcard_property_60px.webp",
    "assets/ic_idcard_title_60px.webp",
    "assets/ic_idcard_visa_60px.webp",
    "assets/icon_type_pdf.webp",
    "assets/image_idcard.webp",
    "assets/img_lead_idcards_240_126.webp"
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
const virtualUrl = name => appUrl('__camlab_ocr/' + name);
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

const inFlight = new Map();
async function getRuntime(name) {
    if (!inFlight.has(name)) {
        const operation = (async () => {
            const cache = await caches.open(runtimeCacheName);
            const key = virtualUrl(name);
            if (await cache.match(key)) return;
            const response = await fetch(runtime[name], { mode: 'cors', credentials: 'omit', cache: 'force-cache' });
            if (!response.ok || response.type === 'opaque') throw new Error('Runtime download failed: ' + name);
            // Build a same-origin response for the virtual worker/core routes.
            // Bytes are from the allowlisted, pinned URLs above, never user files.
            const bytes = await response.arrayBuffer();
            if (!bytes.byteLength) throw new Error('Empty runtime asset: ' + name);
            const type = name.endsWith('.wasm') ? 'application/wasm'
                : /\.m?js$/.test(name) ? 'text/javascript; charset=utf-8' : 'application/octet-stream';
            await cache.put(key, new Response(bytes, { headers: { 'Content-Type': type } }));
        })();
        inFlight.set(name, operation);
        operation.finally(() => inFlight.delete(name)).catch(() => {});
    }
    await inFlight.get(name);
    const response = await (await caches.open(runtimeCacheName)).match(virtualUrl(name));
    if (!response) throw new Error('Runtime missing from cache: ' + name);
    return response;
}

self.addEventListener('fetch', event => {
    const {request} = event;
    if (request.method !== 'GET' || request.headers.has('range')) return;
    const url = request.url;
    const runtimeName = runtimeRoutes.get(url);
    if (runtimeName) {
        event.respondWith(getRuntime(runtimeName).catch(() => {
            // Retain normal online behavior if Cache Storage is full or CORS
            // is unavailable; failures never imply that a pack is ready.
            return url === runtime[runtimeName] ? fetch(request) : Response.error();
        }));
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
    const present = await Promise.all(Object.keys(runtime).map(name => cache.match(virtualUrl(name))));
    return { ready: present.every(Boolean), count: present.filter(Boolean).length, total: present.length };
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
