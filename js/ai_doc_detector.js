/**
 * camlab Web — Dual-Brain Offline Neural AI Document Corner Detector
 * Brain #1 (Primary): Apache-2.0 DocAligner FastViT-T8 BiFPN (13.2 MB Vision Transformer, 4-corner heatmaps)
 * Brain #2 (Fallback): Apache-2.0 DocAligner LCNet-050 Multi-Decoder Point Regressor (4.9 MB direct 4-corner + has_obj)
 * Runs inside browser via ONNX Runtime Web (WASM single-threaded for universal compatibility).
 */
class AiDocDetector {
    static MODEL_HEATMAP_URL = 'models/doc_aligner_fastvit_t8.onnx';
    static MODEL_POINT_URL = 'models/doc_aligner_point_lcnet050.onnx';
    static INPUT_SIZE = 256;
    static MIN_CORNER_PEAK = 0.18;
    static MIN_AVG_PEAK = 0.28;
    static MIN_POINT_OBJ_CONF = 0.45;

    static heatmapSession = null;
    static pointSession = null;
    static initPromise = null;
    static failed = false;
    static workCanvas = null;
    static workCtx = null;
    static inputBuffer = null;

    static isReady() {
        return Boolean(this.heatmapSession || this.pointSession);
    }

    static init() {
        if (this.heatmapSession && this.pointSession) return Promise.resolve(true);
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
                // Load fast Point Regressor first (4.9 MB) so live AI activates almost immediately
                try {
                    this.pointSession = await ort.InferenceSession.create(this.MODEL_POINT_URL, {
                        executionProviders: ['wasm'],
                        graphOptimizationLevel: 'all'
                    });
                } catch (e1) {
                    console.warn('camlab PointAI model load skipped:', e1);
                }
                // Load flagship FastViT-T8 Vision Transformer Heatmap model (13.2 MB)
                try {
                    this.heatmapSession = await ort.InferenceSession.create(this.MODEL_HEATMAP_URL, {
                        executionProviders: ['wasm'],
                        graphOptimizationLevel: 'all'
                    });
                } catch (e2) {
                    console.warn('camlab FastViT-T8 model load skipped:', e2);
                }
                if (!this.heatmapSession && !this.pointSession) {
                    this.failed = true;
                    return false;
                }
                return true;
            } catch (err) {
                console.warn('camlab AI DocDetector init fallback to classical CV:', err);
                this.failed = true;
                return false;
            }
        })();
        return this.initPromise;
    }

    /**
     * Runs Dual-Brain neural corner detection on an Image, Canvas, or Video element.
     * Returns { detected: true, confidence, engine, corners: [8 handle pts] } or null.
     */
    static async detectCorners(sourceEl) {
        if (!sourceEl) return null;
        if (!this.isReady()) {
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
            let winner = null;

            // Brain #1: FastViT-T8 Vision Transformer Heatmap
            if (this.heatmapSession) {
                try {
                    const res = await this.heatmapSession.run({ img: tensor });
                    const outTensor = res.heatmap || res[Object.keys(res)[0]];
                    if (outTensor && outTensor.dims && outTensor.dims.length === 4 && outTensor.dims[1] >= 4) {
                        const hmRes = this._decodeHeatmaps(outTensor.data, outTensor.dims[3], outTensor.dims[2]);
                        if (hmRes) winner = { ...hmRes, engine: 'FastViT' };
                    }
                } catch (_) {}
            }

            // Brain #2: LCNet-050 Direct Point Regressor when FastViT isn't confident or hasn't loaded yet
            if ((!winner || winner.confidence < 0.40) && this.pointSession) {
                try {
                    const res = await this.pointSession.run({ img: tensor });
                    const ptTensor = res.points || res[Object.keys(res)[0]];
                    const objTensor = res.has_obj || (Object.keys(res).length > 1 ? res[Object.keys(res)[1]] : null);
                    const hasObj = objTensor ? objTensor.data[0] : 1.0;
                    if (hasObj >= this.MIN_POINT_OBJ_CONF && ptTensor && ptTensor.data.length >= 8) {
                        const raw = [];
                        for (let i = 0; i < 4; i++) {
                            raw.push({
                                x: Math.max(0.005, Math.min(0.995, ptTensor.data[i * 2])),
                                y: Math.max(0.005, Math.min(0.995, ptTensor.data[i * 2 + 1]))
                            });
                        }
                        const ordered = this._orderAndValidate(raw);
                        if (ordered && (!winner || hasObj * 0.85 > winner.confidence)) {
                            winner = { quad: ordered, confidence: hasObj, engine: 'PointAI' };
                        }
                    }
                } catch (_) {}
            }

            if (!winner) return null;

            const q = winner.quad;
            const tl = { x: Math.round(q[0].x * srcW), y: Math.round(q[0].y * srcH) };
            const tr = { x: Math.round(q[1].x * srcW), y: Math.round(q[1].y * srcH) };
            const br = { x: Math.round(q[2].x * srcW), y: Math.round(q[2].y * srcH) };
            const bl = { x: Math.round(q[3].x * srcW), y: Math.round(q[3].y * srcH) };

            return {
                detected: true,
                confidence: winner.confidence,
                engine: winner.engine,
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

        const visited = new Uint8Array(plane);
        const queue = new Int32Array(plane);
        const raw = [];
        let confSum = 0;

        for (let ch = 0; ch < 4; ch++) {
            const base = ch * plane;
            let chMax = 0, peakIdx = -1;
            for (let idx = 0; idx < plane; idx++) {
                const v = hm[base + idx];
                if (v > chMax) { chMax = v; peakIdx = idx; }
            }
            if (peakIdx < 0 || chMax < this.MIN_CORNER_PEAK) return null;

            const thr = Math.max(this.MIN_CORNER_PEAK, chMax * 0.45);
            visited.fill(0);
            let qHead = 0, qTail = 0;
            queue[qTail++] = peakIdx;
            visited[peakIdx] = 1;

            let sumX = 0, sumY = 0, sumW = 0;
            while (qHead < qTail) {
                const cur = queue[qHead++];
                const val = hm[base + cur];
                const x = cur % hmW;
                const y = (cur - x) / hmW;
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

            const cx = sumW > 1e-6 ? sumX / sumW : (peakIdx % hmW);
            const cy = sumW > 1e-6 ? sumY / sumW : Math.floor(peakIdx / hmW);
            raw.push({
                x: Math.max(0.005, Math.min(0.995, (cx + 0.5) / hmW)),
                y: Math.max(0.005, Math.min(0.995, (cy + 0.5) / hmH))
            });
            confSum += chMax;
        }

        const avgConf = confSum * 0.25;
        if (avgConf < this.MIN_AVG_PEAK) return null;

        const ordered = this._orderAndValidate(raw);
        if (!ordered) return null;
        return { quad: ordered, confidence: avgConf };
    }

    static _orderAndValidate(raw) {
        const bySum = [...raw].sort((a, b) => (a.x + a.y) - (b.x + b.y));
        const byDiff = [...raw].sort((a, b) => (a.y - a.x) - (b.y - b.x));
        const ordered = [bySum[0], byDiff[0], bySum[3], byDiff[3]];

        let area = 0;
        for (let i = 0; i < 4; i++) {
            const p1 = ordered[i], p2 = ordered[(i + 1) % 4];
            area += p1.x * p2.y - p2.x * p1.y;
        }
        area = Math.abs(area) * 0.5;
        if (area < 0.04 || area > 0.995) return null;

        const avgW = (Math.hypot(ordered[1].x - ordered[0].x, ordered[1].y - ordered[0].y) +
                      Math.hypot(ordered[2].x - ordered[3].x, ordered[2].y - ordered[3].y)) * 0.5;
        const avgH = (Math.hypot(ordered[3].x - ordered[0].x, ordered[3].y - ordered[0].y) +
                      Math.hypot(ordered[2].x - ordered[1].x, ordered[2].y - ordered[1].y)) * 0.5;
        if (avgW < 0.14 || avgH < 0.14) return null;

        for (let i = 0; i < 4; i++) {
            const prev = ordered[(i + 3) % 4], cur = ordered[i], next = ordered[(i + 1) % 4];
            const ax = prev.x - cur.x, ay = prev.y - cur.y;
            const bx = next.x - cur.x, by = next.y - cur.y;
            const la = Math.hypot(ax, ay), lb = Math.hypot(bx, by);
            if (la < 1e-3 || lb < 1e-3) return null;
            const cos = Math.max(-1, Math.min(1, (ax * bx + ay * by) / (la * lb)));
            const ang = Math.acos(cos) * (180 / Math.PI);
            if (ang < 30 || ang > 150) return null;
        }
        return ordered;
    }
}

window.AiDocDetector = AiDocDetector;
if (typeof window !== 'undefined') {
    window.addEventListener('load', () => {
        if (window.AiDocDetector) window.AiDocDetector.init();
    });
}
