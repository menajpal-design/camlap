const paths = ['/', '/transformers.min.mjs', '/wasm/ort-wasm-simd-threaded.jsep.mjs', '/wasm/ort-wasm-simd-threaded.jsep.wasm',
    ...['config.json','generation_config.json','tokenizer.json','tokenizer_config.json',
        'onnx/encoder_model_quantized.onnx','onnx/decoder_model_merged_quantized.onnx'].map(f => '/models/fintutto/opus-mt-bn-en/' + f)];
self.addEventListener('install', e => e.waitUntil((async () => {
    const cache = await caches.open('translation-experiment-48aa28b');
    for (const p of paths) await cache.add(p);
    await self.skipWaiting();
})()));
self.addEventListener('activate', e => e.waitUntil(self.clients.claim()));
self.addEventListener('fetch', e => e.respondWith((async () => (await caches.match(e.request)) ||
    new Response('Offline experiment: only pinned assets allowed', { status: 404 }))()));
