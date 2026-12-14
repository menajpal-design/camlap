/**
 * camlab Web — Quad-Brain Offline Neural AI Document Detector (277 MB Total Local AI Brain)
 *   Brain #1 (83.1 MB): Apache-2.0 DocAligner FastViT-SA24 BiFPN (Flagship 24-layer Self-Attention Transformer)
 *   Brain #2 (176.0 MB): Apache-2.0 U2-Net Deep Salient Document Segmentation (cached via browser Cache API)
 *   Brain #3 (13.2 MB): Apache-2.0 DocAligner FastViT-T8 BiFPN (Fast Live Camera Transformer)
 *   Brain #4 (4.9 MB):  Apache-2.0 DocAligner LCNet-050 Point Regressor (Instant Direct 4-Corner)
 */
class AiDocDetector {
    static MODEL_SA24_URL = 'https://huggingface.co/7rplus/pagescan-weights/resolve/main/fastvit_sa24_h_e_bifpn_256_fp32.onnx';
    static MODEL_U2NET_URL = 'https://huggingface.co/tomjackson2023/rembg/resolve/main/u2net.onnx';
    static MODEL_T8_URL = 'models/doc_aligner_fastvit_t8.onnx';
    static MODEL_POINT_URL = 'models/doc_aligner_point_lcnet050.onnx';

    static DOC_INPUT_SIZE = 256;
    static U2_INPUT_SIZE = 320;
    static MIN_CORNER_PEAK = 0.18;
    static MIN_AVG_PEAK = 0.28;
    static MIN_POINT_OBJ_CONF = 0.45;

    static sa24Session = null;
    static u2netSession = null;
    static t8Session = null;
    static pointSession = null;
    static initPromise = null;
    static u2InitPromise = null;
    static failed = false;

    static workCanvas256 = null;
    static workCtx256 = null;
    static workCanvas320 = null;
    static workCtx320 = null;

    static isReady() {
        return Boolean(this.sa24Session || this.t8Session || this.pointSession || this.u2netSession);
    }

    static async _fetchWithOfflineCache(url) {
        if (typeof caches !== 'undefined') {
            try {
                const cache = await caches.open('camlab-ai-models-v2');
                let resp = await cache.match(url);
                if (!resp && navigator.onLine) {
                    resp = await fetch(url, { mode: 'cors' });
                    if (resp && resp.ok) {
                        cache.put(url, resp.clone()).catch(() => {});
                    }
                }
                if (resp && resp.ok) {
                    return new Uint8Array(await resp.arrayBuffer());
                }
            } catch (_) {}
        }
        if (!navigator.onLine) throw new Error('Optional model unavailable offline');
        const resp = await fetch(url);
        if (!resp.ok) throw new Error('HTTP ' + resp.status);
        return new Uint8Array(await resp.arrayBuffer());
    }

    static init() {
        if (this.sa24Session && this.t8Session && this.pointSession) return Promise.resolve(true);
        if (this.initPromise) return this.initPromise;
        if (this.failed || typeof ort === 'undefined') {
            return Promise.resolve(false);
        }

        this.initPromise = (async () => {
            try {
                if (ort.env && ort.env.wasm) {
                    ort.env.wasm.wasmPaths = window.CamLabOffline?.neuralRuntimePath() ||
                        'https://cdn.jsdelivr.net/npm/onnxruntime-web@1.19.2/dist/';
                    ort.env.wasm.numThreads = 1;
                    ort.env.wasm.simd = true;
                }
                // Stage 1: Fast instant live models (4.9MB + 13.2MB)
                try {
                    this.pointSession = await ort.InferenceSession.create(this.MODEL_POINT_URL, {
                        executionProviders: ['wasm'],
                        graphOptimizationLevel: 'all'
                    });
                } catch (_) {}
                try {
                    this.t8Session = await ort.InferenceSession.create(this.MODEL_T8_URL, {
                        executionProviders: ['wasm'],
                        graphOptimizationLevel: 'all'
                    });
                } catch (_) {}

                // Stage 2: Flagship 83.1 MB FastViT-SA24 Self-Attention Vision Transformer (background)
                (async () => {
                    try {
                        const bytes = await this._fetchWithOfflineCache(this.MODEL_SA24_URL);
                        this.sa24Session = await ort.InferenceSession.create(bytes, {
                            executionProviders: ['wasm'],
                            graphOptimizationLevel: 'all'
                        });
                    } catch (e) {
                        console.warn('camlab FastViT-SA24 load skipped:', e);
                    }
                })();

                if (!this.t8Session && !this.pointSession && !this.sa24Session) {
                    return false;
                }
                return true;
            } catch (err) {
                console.warn('camlab AI DocDetector init fallback:', err);
                this.failed = true;
                return false;
            }
        })();
        return this.initPromise;
    }

    static ensureU2NetLoaded() {
        if (this.u2netSession) return Promise.resolve(true);
        if (this.u2InitPromise) return this.u2InitPromise;
        if (typeof ort === 'undefined') return Promise.resolve(false);
        this.u2InitPromise = (async () => {
            try {
                const bytes = await this._fetchWithOfflineCache(this.MODEL_U2NET_URL);
                this.u2netSession = await ort.InferenceSession.create(bytes, {
                    executionProviders: ['wasm'],
                    graphOptimizationLevel: 'all'
                });
                return true;
            } catch (err) {
                console.warn('camlab U2-Net 176MB load skipped:', err);
                return false;
            }
        })();
        return this.u2InitPromise;
    }

    /**
     * Runs Quad-Brain neural corner detection.
     * highAccuracy = true (still photos / imports): FastViT-SA24 (83MB) -> U2-Net (176MB) -> FastViT-T8 -> PointAI
     * highAccuracy = false (live camera): FastViT-T8 (13MB) -> PointAI (5MB) -> FastViT-SA24 (83MB)
     */
    static async detectCorners(sourceEl, highAccuracy = false) {
        if (!sourceEl) return null;
        if (!this.isReady()) {
            if (!this.initPromise && !this.failed) this.init();
            return null;
        }

        const srcW = sourceEl.videoWidth || sourceEl.naturalWidth || sourceEl.width || 0;
        const srcH = sourceEl.videoHeight || sourceEl.naturalHeight || sourceEl.height || 0;
        if (srcW < 32 || srcH < 32) return null;

        try {
            const sz = this.DOC_INPUT_SIZE;
            if (!this.workCanvas256) {
                this.workCanvas256 = document.createElement('canvas');
                this.workCanvas256.width = sz;
                this.workCanvas256.height = sz;
                this.workCtx256 = this.workCanvas256.getContext('2d', { willReadFrequently: true });
            }

            this.workCtx256.drawImage(sourceEl, 0, 0, sz, sz);
            const frame = this.workCtx256.getImageData(0, 0, sz, sz);
            const rgba = frame.data;
            const plane = sz * sz;
            const inv255 = 1.0 / 255.0;
            // Inference awaits WASM; other callers may submit another frame
            // before all models have consumed the tensor for this one.
            const buf = new Float32Array(3 * plane);
            for (let i = 0, p = 0; i < plane; i++, p += 4) {
                buf[i] = rgba[p + 2] * inv255;             // B
                buf[plane + i] = rgba[p + 1] * inv255;     // G
                buf[plane * 2 + i] = rgba[p] * inv255;     // R
            }

            const tensor = new ort.Tensor('float32', buf, [1, 3, sz, sz]);
            let winner = null;
            const pick = (cand) => {
                if (!cand) return;
                if (!winner || cand.confidence > winner.confidence) winner = cand;
            };

            const runHeatmap = async (sess, tag) => {
                if (!sess) return null;
                try {
                    const res = await sess.run({ img: tensor });
                    const outTensor = res.heatmap || res[Object.keys(res)[0]];
                    if (outTensor && outTensor.dims && outTensor.dims.length === 4 && outTensor.dims[1] >= 4) {
                        const hmRes = this._decodeHeatmaps(outTensor.data, outTensor.dims[3], outTensor.dims[2]);
                        if (hmRes) return { ...hmRes, engine: tag };
                    }
                } catch (_) {}
                return null;
            };

            const runPoint = async () => {
                if (!this.pointSession) return null;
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
                        if (ordered) return { quad: ordered, confidence: hasObj, engine: 'PointAI' };
                    }
                } catch (_) {}
                return null;
            };

            if (highAccuracy) {
                if (this.sa24Session) {
                    const r = await runHeatmap(this.sa24Session, 'FastViT-SA24');
                    if (r && r.confidence >= 0.36) winner = r;
                    else pick(r);
                }
                if (!winner || winner.confidence < 0.36) {
                    pick(await runHeatmap(this.t8Session, 'FastViT-T8'));
                }
                if (!winner || winner.confidence < 0.36) {
                    pick(await runPoint());
                }
                if (!winner || winner.confidence < 0.36) {
                    if (!this.u2netSession) await this.ensureU2NetLoaded();
                    if (this.u2netSession) pick(await this._runU2Net(sourceEl));
                }
            } else {
                const rT8 = await runHeatmap(this.t8Session, 'FastViT-T8');
                if (rT8 && rT8.confidence >= 0.38) winner = rT8;
                else pick(rT8);

                if (!winner || winner.confidence < 0.38) {
                    pick(await runPoint());
                }
                if (!winner && this.sa24Session) {
                    pick(await runHeatmap(this.sa24Session, 'FastViT-SA24'));
                }
            }

            if (!winner) return null;

            let q = winner.quad;
            let engine = winner.engine;
            if (typeof ImageProcessor !== 'undefined') {
                // A neural corner can drift inward under perspective even at
                // high document-presence confidence. Verify against the pixels
                // of the same frame, not the live camera's current frame.
                const snapshot = document.createElement('canvas');
                snapshot.width = snapshot.height = sz;
                snapshot.getContext('2d').putImageData(frame, 0, 0);
                if (typeof ImageProcessor.refineQuadSubPixel === 'function') {
                    q = ImageProcessor.refineQuadSubPixel(snapshot, q) || q;
                }
                const neuralSupport = this._boundarySupport(q, rgba, sz);
                if (neuralSupport < 0.65 && typeof ImageProcessor.detectDocumentCorners === 'function') {
                    const estimate = ImageProcessor.detectDocumentCorners(snapshot, true);
                    if (estimate?.detected && estimate.sidesFound === 4) {
                        const candidate = ['tl', 'tr', 'br', 'bl'].map(id => estimate.corners.find(c => c.id === id))
                            .map(c => c && ({ x: c.x / sz, y: c.y / sz }));
                        const closeToNeural = candidate.every((c, i) => c &&
                            Math.hypot(c.x - q[i].x, c.y - q[i].y) <= 0.18);
                        if (closeToNeural && this._orderAndValidate(candidate) &&
                            this._boundarySupport(candidate, rgba, sz) >= Math.max(0.7, neuralSupport + 0.25)) {
                            q = candidate;
                            engine += ' + edge verification';
                        }
                    }
                }
            }
            const tl = { x: Math.round(q[0].x * srcW), y: Math.round(q[0].y * srcH) };
            const tr = { x: Math.round(q[1].x * srcW), y: Math.round(q[1].y * srcH) };
            const br = { x: Math.round(q[2].x * srcW), y: Math.round(q[2].y * srcH) };
            const bl = { x: Math.round(q[3].x * srcW), y: Math.round(q[3].y * srcH) };

            return {
                detected: true,
                confidence: winner.confidence,
                engine,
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

    static async _runU2Net(sourceEl) {
        if (!this.u2netSession) return null;
        try {
            const sz = this.U2_INPUT_SIZE;
            if (!this.workCanvas320) {
                this.workCanvas320 = document.createElement('canvas');
                this.workCanvas320.width = sz;
                this.workCanvas320.height = sz;
                this.workCtx320 = this.workCanvas320.getContext('2d', { willReadFrequently: true });
            }
            this.workCtx320.drawImage(sourceEl, 0, 0, sz, sz);
            const rgba = this.workCtx320.getImageData(0, 0, sz, sz).data;
            const plane = sz * sz;
            const inv255 = 1.0 / 255.0;
            const buf = new Float32Array(3 * plane);
            for (let i = 0, p = 0; i < plane; i++, p += 4) {
                const r = rgba[p] * inv255, g = rgba[p + 1] * inv255, b = rgba[p + 2] * inv255;
                buf[i] = (r - 0.485) / 0.229;
                buf[plane + i] = (g - 0.456) / 0.224;
                buf[plane * 2 + i] = (b - 0.406) / 0.225;
            }
            const inName = this.u2netSession.inputNames[0];
            const res = await this.u2netSession.run({ [inName]: new ort.Tensor('float32', buf, [1, 3, sz, sz]) });
            const out = res[this.u2netSession.outputNames[0]];
            if (!out || !out.dims || out.dims.length < 3) return null;
            const mh = out.dims[out.dims.length - 2];
            const mw = out.dims[out.dims.length - 1];
            const mPlane = mh * mw;
            const mask = out.data;

            let mn = Infinity, mx = -Infinity;
            for (let i = 0; i < mPlane; i++) {
                const v = mask[i];
                if (v < mn) mn = v;
                if (v > mx) mx = v;
            }
            const span = mx - mn;
            if (span < 1e-4) return null;

            const visited = new Uint8Array(mPlane);
            const queue = new Int32Array(mPlane);
            let bestCount = 0, bestPts = null;
            for (let idx = 0; idx < mPlane; idx++) {
                if (visited[idx] || ((mask[idx] - mn) / span) < 0.48) continue;
                let qH = 0, qT = 0;
                queue[qT++] = idx; visited[idx] = 1;
                let cnt = 0, bTl = 1e9, bBr = -1e9, bTr = -1e9, bBl = 1e9;
                let tl = { x: 0, y: 0 }, tr = { x: 0, y: 0 }, br = { x: 0, y: 0 }, bl = { x: 0, y: 0 };
                while (qH < qT) {
                    const cur = queue[qH++];
                    const x = cur % mw, y = (cur - x) / mw;
                    cnt++;
                    const s = x + y, df = x - y;
                    if (s < bTl) { bTl = s; tl = { x, y }; }
                    if (s > bBr) { bBr = s; br = { x, y }; }
                    if (df > bTr) { bTr = df; tr = { x, y }; }
                    if (df < bBl) { bBl = df; bl = { x, y }; }
                    if (x > 0 && !visited[cur - 1] && ((mask[cur - 1] - mn) / span) >= 0.48) { visited[cur - 1] = 1; queue[qT++] = cur - 1; }
                    if (x < mw - 1 && !visited[cur + 1] && ((mask[cur + 1] - mn) / span) >= 0.48) { visited[cur + 1] = 1; queue[qT++] = cur + 1; }
                    if (y > 0 && !visited[cur - mw] && ((mask[cur - mw] - mn) / span) >= 0.48) { visited[cur - mw] = 1; queue[qT++] = cur - mw; }
                    if (y < mh - 1 && !visited[cur + mw] && ((mask[cur + mw] - mn) / span) >= 0.48) { visited[cur + mw] = 1; queue[qT++] = cur + mw; }
                }
                if (cnt > bestCount) {
                    bestCount = cnt;
                    bestPts = [
                        { x: Math.max(0.005, Math.min(0.995, tl.x / mw)), y: Math.max(0.005, Math.min(0.995, tl.y / mh)) },
                        { x: Math.max(0.005, Math.min(0.995, tr.x / mw)), y: Math.max(0.005, Math.min(0.995, tr.y / mh)) },
                        { x: Math.max(0.005, Math.min(0.995, br.x / mw)), y: Math.max(0.005, Math.min(0.995, br.y / mh)) },
                        { x: Math.max(0.005, Math.min(0.995, bl.x / mw)), y: Math.max(0.005, Math.min(0.995, bl.y / mh)) }
                    ];
                }
            }
            if (!bestPts || bestCount < mPlane * 0.08) return null;
            const ordered = this._orderAndValidate(bestPts);
            return ordered ? { quad: ordered, confidence: 0.58, engine: 'U2-Net' } : null;
        } catch (_) {
            return null;
        }
    }

    // Require continuity on every side, not just a few strong text strokes.
    // Samples straddle the expected edge by at most 4 pixels on the 256px
    // model input. The minimum side support flags an inward-shifted border.
    static _boundarySupport(quad, rgba, size) {
        const read = (x, y) => {
            const px = Math.round(x), py = Math.round(y);
            if (px < 0 || px >= size || py < 0 || py >= size) return -1;
            const i = (py * size + px) * 4;
            return (77 * rgba[i] + 150 * rgba[i + 1] + 29 * rgba[i + 2]) >> 8;
        };
        let support = 1;
        for (let i = 0; i < 4; i++) {
            const a = quad[i], b = quad[(i + 1) % 4];
            const dx = (b.x - a.x) * size, dy = (b.y - a.y) * size;
            const length = Math.hypot(dx, dy);
            if (length < 12) return 0;
            const nx = -dy / length * 4, ny = dx / length * 4;
            let positive = 0, negative = 0;
            for (let j = 1; j <= 11; j++) {
                const t = 0.08 + 0.84 * j / 12;
                const x = a.x * size + dx * t, y = a.y * size + dy * t;
                const inner = read(x + nx, y + ny), outer = read(x - nx, y - ny);
                if (inner < 0 || outer < 0) continue;
                if (inner - outer >= 24) positive++;
                else if (outer - inner >= 24) negative++;
            }
            support = Math.min(support, Math.max(positive, negative) / 11);
        }
        return support;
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

                if (x > 0 && !visited[cur - 1] && hm[base + cur - 1] >= thr) { visited[cur - 1] = 1; queue[qTail++] = cur - 1; }
                if (x < hmW - 1 && !visited[cur + 1] && hm[base + cur + 1] >= thr) { visited[cur + 1] = 1; queue[qTail++] = cur + 1; }
                if (y > 0 && !visited[cur - hmW] && hm[base + cur - hmW] >= thr) { visited[cur - hmW] = 1; queue[qTail++] = cur - hmW; }
                if (y < hmH - 1 && !visited[cur + hmW] && hm[base + cur + hmW] >= thr) { visited[cur + hmW] = 1; queue[qTail++] = cur + hmW; }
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
