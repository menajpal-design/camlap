/**
 * camlab Web — Offline Neural AI Document Corner Detector
 * Runs Apache-2.0 DocAligner LCNet-100 BiFPN ONNX (256x256 BGR -> 4-corner heatmaps)
 * inside the browser via ONNX Runtime Web (WASM single-threaded for universal compatibility).
 */
class AiDocDetector {
    static MODEL_URL = 'models/doc_aligner_lcnet100.onnx';
    static INPUT_SIZE = 256;
    static HEATMAP_THRESHOLD = 0.30;

    static session = null;
    static initPromise = null;
    static failed = false;
    static workCanvas = null;
    static workCtx = null;
    static inputBuffer = null;

    static isReady() {
        return Boolean(this.session);
    }

    static init() {
        if (this.session) return Promise.resolve(true);
        if (this.initPromise) return this.initPromise;
        if (this.failed || typeof ort === 'undefined') {
            return Promise.resolve(false);
        }

        this.initPromise = (async () => {
            try {
                if (ort.env && ort.env.wasm) {
                    ort.env.wasm.wasmPaths = 'https://cdn.jsdelivr.net/npm/onnxruntime-web@1.19.2/dist/';
                    ort.env.wasm.numThreads = 1;
                    ort.env.wasm.simd = true;
                }
                this.session = await ort.InferenceSession.create(this.MODEL_URL, {
                    executionProviders: ['wasm'],
                    graphOptimizationLevel: 'all'
                });
                return true;
            } catch (err) {
                console.warn('camlab AI DocDetector init fallback to classical CV:', err);
                this.failed = true;
                this.session = null;
                return false;
            }
        })();
        return this.initPromise;
    }

    /**
     * Runs neural corner detection on an Image, Canvas, or Video element.
     * Returns { detected: true, confidence, corners: [8 handle pts] } or null on low confidence / unavailable.
     */
    static async detectCorners(sourceEl) {
        if (!sourceEl) return null;
        if (!this.session) {
            if (!this.initPromise && !this.failed) this.init();
            return null;
        }

        const srcW = sourceEl.videoWidth || sourceEl.naturalWidth || sourceEl.width || 0;
        const srcH = sourceEl.videoHeight || sourceEl.naturalHeight || sourceEl.height || 0;
        if (srcW < 32 || srcH < 32) return null;

        try {
            const sz = this.INPUT_SIZE;
            if (!this.workCanvas) {
                this.workCanvas = document.createElement('canvas');
                this.workCanvas.width = sz;
                this.workCanvas.height = sz;
                this.workCtx = this.workCanvas.getContext('2d', { willReadFrequently: true });
                this.inputBuffer = new Float32Array(3 * sz * sz);
            }

            this.workCtx.drawImage(sourceEl, 0, 0, sz, sz);
            const rgba = this.workCtx.getImageData(0, 0, sz, sz).data;
            const plane = sz * sz;
            const inv255 = 1.0 / 255.0;
            const buf = this.inputBuffer;

            // DocAligner expects BGR float32 [0..1] CHW [1, 3, 256, 256]
            for (let i = 0, p = 0; i < plane; i++, p += 4) {
                buf[i] = rgba[p + 2] * inv255;             // B
                buf[plane + i] = rgba[p + 1] * inv255;     // G
                buf[plane * 2 + i] = rgba[p] * inv255;     // R
            }

            const tensor = new ort.Tensor('float32', buf, [1, 3, sz, sz]);
            const results = await this.session.run({ img: tensor });
            const outTensor = results.heatmap || results[Object.keys(results)[0]];
            if (!outTensor || !outTensor.dims || outTensor.dims.length !== 4 || outTensor.dims[1] < 4) {
                return null;
            }

            const hmH = outTensor.dims[2];
            const hmW = outTensor.dims[3];
            const decoded = this._decodeHeatmaps(outTensor.data, hmW, hmH);
            if (!decoded) return null;

            const q = decoded.quad;
            const tl = { x: Math.round(q[0].x * srcW), y: Math.round(q[0].y * srcH) };
            const tr = { x: Math.round(q[1].x * srcW), y: Math.round(q[1].y * srcH) };
            const br = { x: Math.round(q[2].x * srcW), y: Math.round(q[2].y * srcH) };
            const bl = { x: Math.round(q[3].x * srcW), y: Math.round(q[3].y * srcH) };

            return {
                detected: true,
                confidence: decoded.confidence,
                corners: [
                    { x: tl.x, y: tl.y, id: 'tl' },
                    { x: Math.round((tl.x + tr.x) / 2), y: Math.round((tl.y + tr.y) / 2), id: 't' },
                    { x: tr.x, y: tr.y, id: 'tr' },
                    { x: Math.round((tr.x + br.x) / 2), y: Math.round((tr.y + br.y) / 2), id: 'r' },
                    { x: br.x, y: br.y, id: 'br' },
                    { x: Math.round((bl.x + br.x) / 2), y: Math.round((bl.y + br.y) / 2), id: 'b' },
                    { x: bl.x, y: bl.y, id: 'bl' },
                    { x: Math.round((tl.x + bl.x) / 2), y: Math.round((tl.y + bl.y) / 2), id: 'l' }
                ]
            };
        } catch (err) {
            return null;
        }
    }

    static _decodeHeatmaps(hm, hmW, hmH) {
        const plane = hmW * hmH;
        if (plane <= 0 || hm.length < plane * 4) return null;

        const thr = this.HEATMAP_THRESHOLD;
        const visited = new Uint8Array(plane);
        const queue = new Int32Array(plane);
        const raw = [];
        let confSum = 0;

        for (let ch = 0; ch < 4; ch++) {
            visited.fill(0);
            const base = ch * plane;
            let bestSize = 0, bestPeak = 0, bestCx = 0, bestCy = 0;

            for (let idx = 0; idx < plane; idx++) {
                if (hm[base + idx] < thr || visited[idx]) continue;

                let qHead = 0, qTail = 0;
                queue[qTail++] = idx;
                visited[idx] = 1;

                let compSize = 0, compPeak = 0, sumX = 0, sumY = 0, sumW = 0;
                while (qHead < qTail) {
                    const cur = queue[qHead++];
                    const val = hm[base + cur];
                    const x = cur % hmW;
                    const y = (cur - x) / hmW;
                    compSize++;
                    if (val > compPeak) compPeak = val;
                    sumX += x * val;
                    sumY += y * val;
                    sumW += val;

                    if (x > 0 && !visited[cur - 1] && hm[base + cur - 1] >= thr) {
                        visited[cur - 1] = 1; queue[qTail++] = cur - 1;
                    }
                    if (x < hmW - 1 && !visited[cur + 1] && hm[base + cur + 1] >= thr) {
                        visited[cur + 1] = 1; queue[qTail++] = cur + 1;
                    }
                    if (y > 0 && !visited[cur - hmW] && hm[base + cur - hmW] >= thr) {
                        visited[cur - hmW] = 1; queue[qTail++] = cur - hmW;
                    }
                    if (y < hmH - 1 && !visited[cur + hmW] && hm[base + cur + hmW] >= thr) {
                        visited[cur + hmW] = 1; queue[qTail++] = cur + hmW;
                    }
                }

                if (compSize > bestSize || (compSize === bestSize && compPeak > bestPeak)) {
                    bestSize = compSize;
                    bestPeak = compPeak;
                    bestCx = sumW > 1e-6 ? sumX / sumW : 0;
                    bestCy = sumW > 1e-6 ? sumY / sumW : 0;
                }
            }

            if (bestSize === 0 || bestPeak < thr) return null;
            raw.push({
                x: Math.max(0.005, Math.min(0.995, (bestCx + 0.5) / hmW)),
                y: Math.max(0.005, Math.min(0.995, (bestCy + 0.5) / hmH))
            });
            confSum += bestPeak;
        }

        // Order clockwise [TL, TR, BR, BL]
        const bySum = [...raw].sort((a, b) => (a.x + a.y) - (b.x + b.y));
        const byDiff = [...raw].sort((a, b) => (a.y - a.x) - (b.y - b.x));
        const ordered = [bySum[0], byDiff[0], bySum[3], byDiff[3]];

        // Geometry sanity checks
        let area = 0;
        for (let i = 0; i < 4; i++) {
            const p1 = ordered[i], p2 = ordered[(i + 1) % 4];
            area += p1.x * p2.y - p2.x * p1.y;
        }
        area = Math.abs(area) * 0.5;
        if (area < 0.06 || area > 0.99) return null;

        const avgW = (Math.hypot(ordered[1].x - ordered[0].x, ordered[1].y - ordered[0].y) +
                      Math.hypot(ordered[2].x - ordered[3].x, ordered[2].y - ordered[3].y)) * 0.5;
        const avgH = (Math.hypot(ordered[3].x - ordered[0].x, ordered[3].y - ordered[0].y) +
                      Math.hypot(ordered[2].x - ordered[1].x, ordered[2].y - ordered[1].y)) * 0.5;
        if (avgW < 0.16 || avgH < 0.16) return null;

        for (let i = 0; i < 4; i++) {
            const prev = ordered[(i + 3) % 4], cur = ordered[i], next = ordered[(i + 1) % 4];
            const ax = prev.x - cur.x, ay = prev.y - cur.y;
            const bx = next.x - cur.x, by = next.y - cur.y;
            const la = Math.hypot(ax, ay), lb = Math.hypot(bx, by);
            if (la < 1e-3 || lb < 1e-3) return null;
            const cos = Math.max(-1, Math.min(1, (ax * bx + ay * by) / (la * lb)));
            const ang = Math.acos(cos) * (180 / Math.PI);
            if (ang < 36 || ang > 144) return null;
        }

        return { quad: ordered, confidence: confSum * 0.25 };
    }
}

window.AiDocDetector = AiDocDetector;
// Begin preloading the 4.77MB neural document model immediately in the background
if (typeof window !== 'undefined') {
    window.addEventListener('load', () => {
        if (window.AiDocDetector) window.AiDocDetector.init();
    });
}
