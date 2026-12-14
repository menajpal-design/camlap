/* Only exact pinned SSD-MobileNet V1 opset 12, manually supplied from disk. */
'use strict';
const LENGTH = 29461455;
const SHA = 'b8fba5e404077d4048d27fcd1667e85e27e192eb9bf51e696c46a3acd7d21058';
const CATEGORIES = new Set([1, 2, 3, 17, 18, 44, 47, 62, 75]);
self.onmessage = async ({data}) => {
    let session = null;
    try {
        const {file, width, height, rgb, category, threshold} = data;
        if (!(file instanceof Blob) || file.size !== LENGTH) throw new Error('MODEL');
        if (!(rgb instanceof Uint8Array) || ![width,height].every(n => Number.isSafeInteger(n) && n > 0 && n <= 640) ||
            rgb.length !== width * height * 3 || !CATEGORIES.has(category) ||
            !Number.isFinite(threshold) || threshold < .3 || threshold > .9) throw new Error('INPUT');
        const bytes = await file.arrayBuffer();
        const digest = Array.from(new Uint8Array(await crypto.subtle.digest('SHA-256', bytes)), b =>
            b.toString(16).padStart(2, '0')).join('');
        if (digest !== SHA) throw new Error('MODEL');
        const path = new URL('../__camlab_ort_local/', self.location.href).href;
        try { importScripts(path + 'ort.min.js'); }
        catch { throw new Error('RUNTIME'); }
        if (ort.env.versions?.web !== '1.19.2') throw new Error('RUNTIME');
        ort.env.wasm.wasmPaths = path;
        ort.env.wasm.numThreads = 1;
        ort.env.wasm.proxy = false;
        try { session = await ort.InferenceSession.create(bytes, {executionProviders:['wasm']}); }
        catch { throw new Error('RUNTIME'); }
        const out = await session.run({ inputs: new ort.Tensor('uint8', rgb, [1, height, width, 3]) });
        const { detection_boxes: b, detection_scores: s, detection_classes: c, num_detections: n } = out;
        const count = n?.data?.[0];
        if (b?.type !== 'float32' || s?.type !== 'float32' || c?.type !== 'float32' || n?.type !== 'float32' ||
            b.dims.length !== 3 || b.dims[0] !== 1 || b.dims[2] !== 4 || n.data.length !== 1 ||
            !Number.isSafeInteger(count) || count < 0 || count > 100 ||
            b.dims[1] < count || s.data.length < count || c.data.length < count) throw new Error('OUTPUT');
        const clamp = v => Math.max(0, Math.min(1, v));
        const hits = [];
        // The verified checkpoint already performs NMS; don't remove close-by subjects a second time.
        for (let i=0; i<count; i++) {
            const score = s.data[i], coords = Array.from(b.data.subarray(i*4,i*4+4));
            if (!Number.isFinite(score) || score < 0 || score > 1 || !coords.every(Number.isFinite) ||
                !Number.isSafeInteger(c.data[i])) throw new Error('OUTPUT');
            if (c.data[i] !== category || score < threshold) continue;
            const [y1, x1, y2, x2] = coords.map(clamp);
            if (x2 > x1 && y2 > y1) hits.push({x1,y1,x2,y2,score});
        }
        self.postMessage({hits});
    } catch(error) {
        const known = new Set(['MODEL','RUNTIME','INPUT','OUTPUT']);
        self.postMessage({error:known.has(error.message) ? error.message : 'FAILED'});
    } finally {
        if (session) await session.release().catch(() => {});
    }
};
