const files = ['/browser.html','/uvdoc.onnx','/ort/ort.min.js','/ort/ort-wasm-simd-threaded.mjs','/ort/ort-wasm-simd-threaded.wasm',
    ...['flat','smooth'].flatMap(n=>['/fixtures/'+n+'.png','/results/'+n+'-output.png'])];
self.addEventListener('install', e=>e.waitUntil((async()=>{
    const c=await caches.open('uvdoc-pinned');
    for(const f of files) await c.add(f);
    await self.skipWaiting();
})()));
self.addEventListener('activate',e=>e.waitUntil(self.clients.claim()));
self.addEventListener('fetch',e=>e.respondWith((async()=>await caches.match(e.request) || new Response('No cache entry', {status:404}))()));
