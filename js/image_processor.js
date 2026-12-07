/**
 * CAMLAB Web - Image Processor & Filter Engine
 * Implements CAMLAB's signature filters, perspective warping, and passport image processing.
 */

class ImageProcessor {
    /**
     * camlab Pro Automatic Document & Book Corner Detection:
     * Multi-Channel (Gray + Chroma/Saturation) Sobel Edge Fusion + 3 Independent Perspective Generators:
     *   1) 8-Zone Directional Boundary Scan
     *   2) Robust 4-Border Line Fitting & Perspective Intersection (handles shadows/broken edges)
     *   3) Clean-Paper-Seeded RGB FloodFill with True 4-Corner Perspective Extremes (handles tilted A4/books)
     * Every candidate is scored by 4-side edge support, interior/exterior RGB contrast, corner angles, and area.
     */
    static detectDocumentCorners(sourceImage, withMeta = false) {
        const w = sourceImage.width || 640;
        const h = sourceImage.height || 480;

        // Downscale to working canvas for fast, accurate contour & line finding
        const scale = Math.min(320 / w, 240 / h, 1.0);
        const dw = Math.max(64, Math.round(w * scale));
        const dh = Math.max(48, Math.round(h * scale));

        const tempCanvas = document.createElement('canvas');
        tempCanvas.width = dw;
        tempCanvas.height = dh;
        const tCtx = tempCanvas.getContext('2d');
        tCtx.drawImage(sourceImage, 0, 0, dw, dh);

        const imgData = tCtx.getImageData(0, 0, dw, dh);
        const d = imgData.data;
        const numPixels = dw * dh;

        // 1. Extract grayscale luminance & chroma/saturation (reveals white paper on light wooden/colored desks)
        const gray = new Uint8Array(numPixels);
        const chroma = new Uint8Array(numPixels);
        for (let i = 0, j = 0; i < d.length; i += 4, j++) {
            const r = d[i], g = d[i + 1], b = d[i + 2];
            gray[j] = (77 * r + 150 * g + 29 * b) >> 8;
            const mx = r > g ? (r > b ? r : b) : (g > b ? g : b);
            const mn = r < g ? (r < b ? r : b) : (g < b ? g : b);
            chroma[j] = mx - mn;
        }

        // 2. Separable 5x5 Morphological Dilation on Luminance (fast O(N) — erases dark printed text lines)
        const dilTmp = new Uint8Array(numPixels);
        const dilated = new Uint8Array(numPixels);
        for (let y = 0; y < dh; y++) {
            const row = y * dw;
            for (let x = 0; x < dw; x++) {
                let m = 0;
                const x0 = Math.max(0, x - 2), x1 = Math.min(dw - 1, x + 2);
                for (let nx = x0; nx <= x1; nx++) {
                    const v = gray[row + nx];
                    if (v > m) m = v;
                }
                dilTmp[row + x] = m;
            }
        }
        for (let y = 0; y < dh; y++) {
            const y0 = Math.max(0, y - 2), y1 = Math.min(dh - 1, y + 2);
            for (let x = 0; x < dw; x++) {
                let m = 0;
                for (let ny = y0; ny <= y1; ny++) {
                    const v = dilTmp[ny * dw + x];
                    if (v > m) m = v;
                }
                dilated[y * dw + x] = m;
            }
        }

        // 3. Measure Center Paper Luminance & Interior Text Density
        let centerSum = 0, centerCount = 0, textEdgeCount = 0;
        const cx0 = Math.round(dw * 0.28), cx1 = Math.round(dw * 0.72);
        const cy0 = Math.round(dh * 0.28), cy1 = Math.round(dh * 0.72);
        for (let y = cy0; y <= cy1; y++) {
            for (let x = cx0; x <= cx1; x++) {
                const idx = y * dw + x;
                centerSum += dilated[idx];
                centerCount++;
                if (x > 1 && x < dw - 1 && y > 1 && y < dh - 1) {
                    const rawDiff = Math.abs(gray[idx + 1] - gray[idx - 1]) + Math.abs(gray[idx + dw] - gray[idx - dw]);
                    if (rawDiff > 38) textEdgeCount++;
                }
            }
        }
        const centerPaperLum = centerCount > 0 ? centerSum / centerCount : 180;
        const textDensity = centerCount > 0 ? textEdgeCount / centerCount : 0;

        // 4. Compute Multi-Channel (Dilated Gray + Chroma/Saturation + Raw RGB) Sobel Edges
        const edges = new Uint8Array(numPixels);
        let maxGrad = 0;
        for (let y = 1; y < dh - 1; y++) {
            for (let x = 1; x < dw - 1; x++) {
                const idx = y * dw + x;
                const gx = Math.abs(dilated[idx + 1] - dilated[idx - 1]);
                const gy = Math.abs(dilated[idx + dw] - dilated[idx - dw]);
                const cgx = Math.abs(chroma[idx + 1] - chroma[idx - 1]);
                const cgy = Math.abs(chroma[idx + dw] - chroma[idx - dw]);
                const rgx = Math.abs(gray[idx + 1] - gray[idx - 1]) >> 1;
                const rgy = Math.abs(gray[idx + dw] - gray[idx - dw]) >> 1;
                const mag = Math.min(255, Math.max(gx + gy, cgx + cgy) + ((rgx + rgy) >> 1));
                edges[idx] = mag;
                if (mag > maxGrad) maxGrad = mag;
            }
        }

        // Helper geometry & scoring utilities (operates in working [dw x dh] space)
        const polyArea = (pts) => {
            let a = 0;
            for (let i = 0; i < 4; i++) {
                const p1 = pts[i], p2 = pts[(i + 1) % 4];
                a += p1.x * p2.y - p2.x * p1.y;
            }
            return Math.abs(a) * 0.5;
        };

        const cornerAngle = (prev, cur, next) => {
            const ax = prev.x - cur.x, ay = prev.y - cur.y;
            const bx = next.x - cur.x, by = next.y - cur.y;
            const la = Math.hypot(ax, ay), lb = Math.hypot(bx, by);
            if (la < 1e-3 || lb < 1e-3) return 0;
            const cos = Math.max(-1, Math.min(1, (ax * bx + ay * by) / (la * lb)));
            return Math.acos(cos) * (180 / Math.PI);
        };

        const intersect2D = (x1, y1, x2, y2, x3, y3, x4, y4) => {
            const denom = (x1 - x2) * (y3 - y4) - (y1 - y2) * (x3 - x4);
            if (Math.abs(denom) < 1e-4) return null;
            return {
                x: ((x1 * y2 - y1 * x2) * (x3 - x4) - (x1 - x2) * (x3 * y4 - y3 * x4)) / denom,
                y: ((x1 * y2 - y1 * x2) * (y3 - y4) - (y1 - y2) * (x3 * y4 - y3 * x4)) / denom
            };
        };

        const scoreQuad = (pts, rectangularity = 0.88) => {
            const qArea = polyArea(pts);
            if (qArea < numPixels * 0.12 || qArea > numPixels * 0.95) return -1;
            const avgW = (Math.hypot(pts[1].x - pts[0].x, pts[1].y - pts[0].y) + Math.hypot(pts[2].x - pts[3].x, pts[2].y - pts[3].y)) * 0.5;
            const avgH = (Math.hypot(pts[3].x - pts[0].x, pts[3].y - pts[0].y) + Math.hypot(pts[2].x - pts[1].x, pts[2].y - pts[1].y)) * 0.5;
            if (avgW < dw * 0.22 || avgH < dh * 0.22) return -1;
            const aspect = avgW / Math.max(1, avgH);
            if (aspect < 0.35 || aspect > 2.8) return -1;

            let angPen = 0;
            for (let i = 0; i < 4; i++) {
                const ang = cornerAngle(pts[(i + 3) % 4], pts[i], pts[(i + 1) % 4]);
                if (ang < 52 || ang > 128) return -1;
                angPen += Math.abs(90 - ang) / 38;
            }
            const angleScore = Math.max(0, 1 - angPen / 4);

            const qcx = (pts[0].x + pts[1].x + pts[2].x + pts[3].x) * 0.25;
            const qcy = (pts[0].y + pts[1].y + pts[2].y + pts[3].y) * 0.25;
            let edgeSum = 0, contrastSum = 0, strongSides = 0;
            const samples = 20;

            for (let side = 0; side < 4; side++) {
                const p0 = pts[side], p1 = pts[(side + 1) % 4];
                const dxE = p1.x - p0.x, dyE = p1.y - p0.y;
                const lenE = Math.max(1, Math.hypot(dxE, dyE));
                let nx = dyE / lenE, ny = -dxE / lenE;
                const mx = (p0.x + p1.x) * 0.5, my = (p0.y + p1.y) * 0.5;
                if ((mx + nx - qcx) * (mx - qcx) + (my + ny - qcy) * (my - qcy) < 0) {
                    nx = -nx; ny = -ny;
                }
                let sGrad = 0, sDiff = 0;
                for (let s = 1; s < samples; s++) {
                    const t = s / samples;
                    const px = Math.max(1, Math.min(dw - 2, Math.round(p0.x + dxE * t)));
                    const py = Math.max(1, Math.min(dh - 2, Math.round(p0.y + dyE * t)));
                    let maxG = 0;
                    for (let oy = -1; oy <= 1; oy++) {
                        const row = (py + oy) * dw;
                        for (let ox = -1; ox <= 1; ox++) {
                            const g = edges[row + px + ox];
                            if (g > maxG) maxG = g;
                        }
                    }
                    sGrad += maxG;

                    const ix = Math.max(0, Math.min(dw - 1, Math.round(px - nx * 4)));
                    const iy = Math.max(0, Math.min(dh - 1, Math.round(py - ny * 4)));
                    const ox = Math.max(0, Math.min(dw - 1, Math.round(px + nx * 4)));
                    const oy = Math.max(0, Math.min(dh - 1, Math.round(py + ny * 4)));
                    const iP = (iy * dw + ix) * 4, oP = (oy * dw + ox) * 4;
                    const cDiff = Math.abs(d[iP] - d[oP]) + Math.abs(d[iP + 1] - d[oP + 1]) + Math.abs(d[iP + 2] - d[oP + 2]);
                    sDiff += Math.min(180, cDiff);
                }
                const avgG = sGrad / (samples - 1);
                const avgC = sDiff / (samples - 1);
                if (avgG >= 20 || avgC >= 40) strongSides++;
                edgeSum += Math.min(1, avgG / 68);
                contrastSum += Math.min(1, avgC / 92);
            }
            if (strongSides < 2) return -1;

            const centerDist = Math.hypot(qcx / dw - 0.5, qcy / dh - 0.5);
            const centerScore = Math.max(0, 1 - centerDist * 1.5);
            const areaFrac = qArea / numPixels;
            const areaScore = (areaFrac >= 0.20 && areaFrac <= 0.88) ? 1.0 : 0.72;
            return (edgeSum / 4) * 0.45 + (contrastSum / 4) * 0.25 + Math.min(1, rectangularity) * 0.12 + angleScore * 0.10 + (centerScore * 0.5 + areaScore * 0.5) * 0.08;
        };

        const candidates = [];
        const addCandidate = (pts, rect = 0.88, boost = 1.0) => {
            const sc = scoreQuad(pts, rect);
            if (sc > 0.30) candidates.push({ pts, score: sc * boost });
        };

        // --- ENGINE 1: 8-Zone Directional Boundary Scan ---
        const edgeThreshold = Math.max(16, Math.round(maxGrad * 0.16));
        const lumSimThreshold = Math.max(22, centerPaperLum * 0.22);

        const scoreHorizBand = (y, xStart, xEnd, dirY) => {
            let score = 0;
            const span = Math.max(1, xEnd - xStart);
            for (let x = xStart; x < xEnd; x++) {
                const idx = y * dw + x;
                const insideY = Math.min(dh - 1, Math.max(0, y + dirY * 3));
                const outsideY = Math.min(dh - 1, Math.max(0, y - dirY * 3));
                const inSim = Math.abs(dilated[insideY * dw + x] - centerPaperLum) < lumSimThreshold ? 1.4 : 0.6;
                const outDiff = Math.abs(dilated[outsideY * dw + x] - centerPaperLum) > lumSimThreshold * 0.8 ? 1.5 : 0.5;
                if (edges[idx] > edgeThreshold) score += edges[idx] * inSim * outDiff;
            }
            return score / span;
        };

        const scoreVertBand = (x, yStart, yEnd, dirX) => {
            let score = 0;
            const span = Math.max(1, yEnd - yStart);
            for (let y = yStart; y < yEnd; y++) {
                const idx = y * dw + x;
                const insideX = Math.min(dw - 1, Math.max(0, x + dirX * 3));
                const outsideX = Math.min(dw - 1, Math.max(0, x - dirX * 3));
                const inSim = Math.abs(dilated[y * dw + insideX] - centerPaperLum) < lumSimThreshold ? 1.4 : 0.6;
                const outDiff = Math.abs(dilated[y * dw + outsideX] - centerPaperLum) > lumSimThreshold * 0.8 ? 1.5 : 0.5;
                if (edges[idx] > edgeThreshold) score += edges[idx] * inSim * outDiff;
            }
            return score / span;
        };

        const findPeakY = (yStart, yEnd, step, x0, x1, dirY, fallbackY) => {
            let bestY = fallbackY, bestScore = 5;
            for (let y = yStart; step > 0 ? y <= yEnd : y >= yEnd; y += step) {
                const s = scoreHorizBand(y, x0, x1, dirY);
                if (s > bestScore) { bestScore = s; bestY = y; }
            }
            return { pos: bestY, found: bestScore > 5 };
        };

        const findPeakX = (xStart, xEnd, step, y0, y1, dirX, fallbackX) => {
            let bestX = fallbackX, bestScore = 5;
            for (let x = xStart; step > 0 ? x <= xEnd : x >= xEnd; x += step) {
                const s = scoreVertBand(x, y0, y1, dirX);
                if (s > bestScore) { bestScore = s; bestX = x; }
            }
            return { pos: bestX, found: bestScore > 5 };
        };

        const topL = findPeakY(Math.round(dh * 0.03), Math.round(dh * 0.44), 1, Math.round(dw * 0.16), Math.round(dw * 0.48), 1, Math.round(dh * 0.06));
        const topR = findPeakY(Math.round(dh * 0.03), Math.round(dh * 0.44), 1, Math.round(dw * 0.52), Math.round(dw * 0.84), 1, Math.round(dh * 0.06));
        const btmL = findPeakY(Math.round(dh * 0.97), Math.round(dh * 0.56), -1, Math.round(dw * 0.16), Math.round(dw * 0.48), -1, Math.round(dh * 0.94));
        const btmR = findPeakY(Math.round(dh * 0.97), Math.round(dh * 0.56), -1, Math.round(dw * 0.52), Math.round(dw * 0.84), -1, Math.round(dh * 0.94));
        const lftT = findPeakX(Math.round(dw * 0.03), Math.round(dw * 0.44), 1, Math.round(dh * 0.16), Math.round(dh * 0.48), 1, Math.round(dw * 0.06));
        const lftB = findPeakX(Math.round(dw * 0.03), Math.round(dw * 0.44), 1, Math.round(dh * 0.52), Math.round(dh * 0.84), 1, Math.round(dw * 0.06));
        const rgtT = findPeakX(Math.round(dw * 0.97), Math.round(dw * 0.56), -1, Math.round(dh * 0.16), Math.round(dh * 0.48), -1, Math.round(dw * 0.94));
        const rgtB = findPeakX(Math.round(dw * 0.97), Math.round(dw * 0.56), -1, Math.round(dh * 0.52), Math.round(dh * 0.84), -1, Math.round(dw * 0.94));

        const sidesFound = (topL.found || topR.found ? 1 : 0) +
                           (btmL.found || btmR.found ? 1 : 0) +
                           (lftT.found || lftB.found ? 1 : 0) +
                           (rgtT.found || rgtB.found ? 1 : 0);

        const e1Pts = [
            { x: lftT.pos, y: topL.pos },
            { x: rgtT.pos, y: topR.pos },
            { x: rgtB.pos, y: btmR.pos },
            { x: lftB.pos, y: btmL.pos }
        ];
        if (sidesFound >= 2) addCandidate(e1Pts, 0.88, 1.0);

        // --- ENGINE 2: Robust 4-Border Line Fitting & Exact Perspective Intersection ---
        const fitHorizEdge = (y0, y1) => {
            const leftPts = [], rightPts = [];
            for (let x = Math.round(dw * 0.14); x <= Math.round(dw * 0.86); x += 4) {
                let bestY = -1, bestG = edgeThreshold;
                for (let y = y0; y <= y1; y++) {
                    const g = edges[y * dw + x];
                    if (g > bestG) { bestG = g; bestY = y; }
                }
                if (bestY >= 0) {
                    if (x < dw * 0.5) leftPts.push({ x, y: bestY });
                    else rightPts.push({ x, y: bestY });
                }
            }
            if (leftPts.length < 3 || rightPts.length < 3) return null;
            leftPts.sort((a, b) => a.y - b.y);
            rightPts.sort((a, b) => a.y - b.y);
            const pA = leftPts[Math.floor(leftPts.length / 2)];
            const pB = rightPts[Math.floor(rightPts.length / 2)];
            return [pA.x, pA.y, pB.x, pB.y];
        };
        const fitVertEdge = (x0, x1) => {
            const topPts = [], botPts = [];
            for (let y = Math.round(dh * 0.14); y <= Math.round(dh * 0.86); y += 4) {
                let bestX = -1, bestG = edgeThreshold;
                for (let x = x0; x <= x1; x++) {
                    const g = edges[y * dw + x];
                    if (g > bestG) { bestG = g; bestX = x; }
                }
                if (bestX >= 0) {
                    if (y < dh * 0.5) topPts.push({ x: bestX, y });
                    else botPts.push({ x: bestX, y });
                }
            }
            if (topPts.length < 3 || botPts.length < 3) return null;
            topPts.sort((a, b) => a.x - b.x);
            botPts.sort((a, b) => a.x - b.x);
            const pA = topPts[Math.floor(topPts.length / 2)];
            const pB = botPts[Math.floor(botPts.length / 2)];
            return [pA.x, pA.y, pB.x, pB.y];
        };

        const lineT = fitHorizEdge(Math.round(dh * 0.02), Math.round(dh * 0.44));
        const lineB = fitHorizEdge(Math.round(dh * 0.56), Math.round(dh * 0.97));
        const lineL = fitVertEdge(Math.round(dw * 0.02), Math.round(dw * 0.44));
        const lineR = fitVertEdge(Math.round(dw * 0.56), Math.round(dw * 0.97));
        if (lineT && lineB && lineL && lineR) {
            const iTL = intersect2D(...lineT, ...lineL);
            const iTR = intersect2D(...lineT, ...lineR);
            const iBR = intersect2D(...lineB, ...lineR);
            const iBL = intersect2D(...lineB, ...lineL);
            if (iTL && iTR && iBR && iBL) {
                const clampPt = (p) => ({ x: Math.max(1, Math.min(dw - 2, p.x)), y: Math.max(1, Math.min(dh - 2, p.y)) });
                addCandidate([clampPt(iTL), clampPt(iTR), clampPt(iBR), clampPt(iBL)], 0.92, 1.04);
            }
        }

        // --- ENGINE 3: Clean-Paper-Seeded RGB FloodFill with TRUE 4-Corner Perspective Extremes ---
        let seedX = Math.floor(dw / 2), seedY = Math.floor(dh / 2), bestLum = -1;
        const sx0 = Math.floor(dw * 0.35), sx1 = Math.floor(dw * 0.65);
        const sy0 = Math.floor(dh * 0.35), sy1 = Math.floor(dh * 0.65);
        for (let y = sy0; y <= sy1; y += 2) {
            for (let x = sx0; x <= sx1; x += 2) {
                const l = dilated[y * dw + x];
                if (l > bestLum) { bestLum = l; seedX = x; seedY = y; }
            }
        }
        const seedIdx = seedY * dw + seedX;
        const seedLum = dilated[seedIdx];
        const seedP = seedIdx * 4;
        const seedR = d[seedP], seedG = d[seedP + 1], seedB = d[seedP + 2];

        for (const [lumTol, colTol] of [[24, 70], [36, 102]]) {
            const visited = new Uint8Array(numPixels);
            const queue = new Int32Array(numPixels);
            let qHead = 0, qTail = 0;
            queue[qTail++] = seedIdx;
            visited[seedIdx] = 1;

            let bestTlSum = 1e9, bestBrSum = -1e9, bestTrDiff = -1e9, bestBlDiff = 1e9;
            let tlP = { x: seedX, y: seedY }, trP = { x: seedX, y: seedY };
            let brP = { x: seedX, y: seedY }, blP = { x: seedX, y: seedY };
            let pHits = 0;

            while (qHead < qTail) {
                const cur = queue[qHead++];
                const x = cur % dw;
                const y = (cur - x) / dw;
                pHits++;
                const s = x + y, df = x - y;
                if (s < bestTlSum) { bestTlSum = s; tlP = { x, y }; }
                if (s > bestBrSum) { bestBrSum = s; brP = { x, y }; }
                if (df > bestTrDiff) { bestTrDiff = df; trP = { x, y }; }
                if (df < bestBlDiff) { bestBlDiff = df; blP = { x, y }; }

                const nbs = [
                    x > 0 ? cur - 1 : -1,
                    x < dw - 1 ? cur + 1 : -1,
                    y > 0 ? cur - dw : -1,
                    y < dh - 1 ? cur + dw : -1
                ];
                for (let k = 0; k < 4; k++) {
                    const n = nbs[k];
                    if (n < 0 || visited[n]) continue;
                    const lumDiff = Math.abs(dilated[n] - seedLum);
                    const np = n * 4;
                    const colDiff = Math.abs(d[np] - seedR) + Math.abs(d[np + 1] - seedG) + Math.abs(d[np + 2] - seedB);
                    if (lumDiff < lumTol && colDiff < colTol) {
                        visited[n] = 1;
                        queue[qTail++] = n;
                    }
                }
            }

            const ratio = pHits / Math.max(1, numPixels);
            if (ratio >= 0.12 && ratio <= 0.94) {
                const qPts = [tlP, trP, brP, blP];
                const qArea = Math.max(1, polyArea(qPts));
                const rect = Math.min(1, pHits / qArea);
                if (rect >= 0.68) {
                    addCandidate(qPts, rect, 1.02);
                }
            }
        }

        // Select winning perspective quad
        let bestCand = null;
        for (const c of candidates) {
            if (!bestCand || c.score > bestCand.score) bestCand = c;
        }

        const winPts = bestCand ? bestCand.pts : [
            { x: dw * 0.06, y: dh * 0.06 },
            { x: dw * 0.94, y: dh * 0.06 },
            { x: dw * 0.94, y: dh * 0.94 },
            { x: dw * 0.06, y: dh * 0.94 }
        ];

        const invScale = 1.0 / scale;
        const insetX = w * 0.003;
        const insetY = h * 0.003;
        const tlX = Math.max(0, Math.min(w, winPts[0].x * invScale + insetX));
        const tlY = Math.max(0, Math.min(h, winPts[0].y * invScale + insetY));
        const trX = Math.max(0, Math.min(w, winPts[1].x * invScale - insetX));
        const trY = Math.max(0, Math.min(h, winPts[1].y * invScale + insetY));
        const brX = Math.max(0, Math.min(w, winPts[2].x * invScale - insetX));
        const brY = Math.max(0, Math.min(h, winPts[2].y * invScale - insetY));
        const blX = Math.max(0, Math.min(w, winPts[3].x * invScale + insetX));
        const blY = Math.max(0, Math.min(h, winPts[3].y * invScale - insetY));

        const corners = [
            { x: Math.round(tlX), y: Math.round(tlY), id: 'tl' },
            { x: Math.round((tlX + trX) / 2), y: Math.round((tlY + trY) / 2), id: 't' },
            { x: Math.round(trX), y: Math.round(trY), id: 'tr' },
            { x: Math.round((trX + brX) / 2), y: Math.round((trY + brY) / 2), id: 'r' },
            { x: Math.round(brX), y: Math.round(brY), id: 'br' },
            { x: Math.round((blX + brX) / 2), y: Math.round((blY + brY) / 2), id: 'b' },
            { x: Math.round(blX), y: Math.round(blY), id: 'bl' },
            { x: Math.round((tlX + blX) / 2), y: Math.round((tlY + blY) / 2), id: 'l' }
        ];

        if (!withMeta) return corners;

        return {
            corners,
            detected: Boolean(bestCand && bestCand.score > 0.34),
            sidesFound,
            textDensity,
            grayBuffer: gray
        };
    }

    /**
     * Analyze live camera frame for motion stability, page change, and document boundaries
     */
    static analyzeLiveFrame(sourceCanvas, prevGrayBuffer = null, lastCapturedGrayBuffer = null) {
        const meta = ImageProcessor.detectDocumentCorners(sourceCanvas, true);
        const currGray = meta.grayBuffer;

        // 1. Frame-to-frame motion score (lower = steadier camera)
        let motionScore = 0;
        if (prevGrayBuffer && prevGrayBuffer.length === currGray.length) {
            let diffSum = 0;
            let samples = 0;
            for (let i = 0; i < currGray.length; i += 4) {
                diffSum += Math.abs(currGray[i] - prevGrayBuffer[i]);
                samples++;
            }
            motionScore = samples > 0 ? diffSum / samples : 0;
        }

        // 2. Scene difference from last captured frame (detects page turn / new document)
        let diffFromLastCapture = 100;
        if (lastCapturedGrayBuffer && lastCapturedGrayBuffer.length === currGray.length) {
            let diffSum = 0;
            let samples = 0;
            for (let i = 0; i < currGray.length; i += 4) {
                diffSum += Math.abs(currGray[i] - lastCapturedGrayBuffer[i]);
                samples++;
            }
            diffFromLastCapture = samples > 0 ? diffSum / samples : 100;
        }

        return {
            corners: meta.corners,
            detected: meta.detected,
            isSteady: motionScore < 9.5,
            motionScore,
            diffFromLastCapture,
            grayBuffer: currGray
        };
    }

    /**
     * camlab Pro Shadow & Uneven Lighting Removal via Downscaled Background Illumination Division.
     * Estimates smooth paper illumination surface (dilate + box-blur) and divides each RGB channel
     * so phone/lamp shadows vanish and paper turns clean white with crisp dark text & vivid colors.
     */
    static divideByIlluminationMap(imageData, strength = 0.88) {
        const w = imageData.width, h = imageData.height;
        if (w < 16 || h < 16) return imageData;
        const d = imageData.data;

        const sc = Math.min(1, 140 / Math.max(w, h));
        const sw = Math.max(16, Math.round(w * sc));
        const sh = Math.max(16, Math.round(h * sc));
        const bgR = new Float32Array(sw * sh);
        const bgG = new Float32Array(sw * sh);
        const bgB = new Float32Array(sw * sh);

        // Downsample with local max-sampling to ignore thin dark ink strokes
        for (let sy = 0; sy < sh; sy++) {
            const y0 = Math.floor((sy * h) / sh);
            const y1 = Math.min(h - 1, Math.floor(((sy + 1) * h) / sh));
            for (let sx = 0; sx < sw; sx++) {
                const x0 = Math.floor((sx * w) / sw);
                const x1 = Math.min(w - 1, Math.floor(((sx + 1) * w) / sw));
                let mr = 0, mg = 0, mb = 0;
                const stepY = Math.max(1, Math.floor((y1 - y0) / 3));
                const stepX = Math.max(1, Math.floor((x1 - x0) / 3));
                for (let y = y0; y <= y1; y += stepY) {
                    for (let x = x0; x <= x1; x += stepX) {
                        const p = (y * w + x) * 4;
                        if (d[p] > mr) mr = d[p];
                        if (d[p + 1] > mg) mg = d[p + 1];
                        if (d[p + 2] > mb) mb = d[p + 2];
                    }
                }
                const idx = sy * sw + sx;
                bgR[idx] = mr; bgG[idx] = mg; bgB[idx] = mb;
            }
        }

        // Separable morphological dilation (radius 5) + smoothing box blur (radius 6)
        const dilateAndBlur = (ch) => {
            const t1 = new Float32Array(sw * sh);
            const t2 = new Float32Array(sw * sh);
            for (let y = 0; y < sh; y++) {
                const row = y * sw;
                for (let x = 0; x < sw; x++) {
                    let m = 0;
                    const x0 = Math.max(0, x - 4), x1 = Math.min(sw - 1, x + 4);
                    for (let k = x0; k <= x1; k++) if (ch[row + k] > m) m = ch[row + k];
                    t1[row + x] = m;
                }
            }
            for (let y = 0; y < sh; y++) {
                const y0 = Math.max(0, y - 4), y1 = Math.min(sh - 1, y + 4);
                for (let x = 0; x < sw; x++) {
                    let m = 0;
                    for (let k = y0; k <= y1; k++) if (t1[k * sw + x] > m) m = t1[k * sw + x];
                    t2[y * sw + x] = m;
                }
            }
            // Box blur pass
            for (let y = 0; y < sh; y++) {
                const row = y * sw;
                for (let x = 0; x < sw; x++) {
                    let sum = 0, cnt = 0;
                    const x0 = Math.max(0, x - 6), x1 = Math.min(sw - 1, x + 6);
                    for (let k = x0; k <= x1; k++) { sum += t2[row + k]; cnt++; }
                    t1[row + x] = sum / cnt;
                }
            }
            for (let y = 0; y < sh; y++) {
                const y0 = Math.max(0, y - 6), y1 = Math.min(sh - 1, y + 6);
                for (let x = 0; x < sw; x++) {
                    let sum = 0, cnt = 0;
                    for (let k = y0; k <= y1; k++) { sum += t1[k * sw + x]; cnt++; }
                    ch[y * sw + x] = Math.max(42, sum / cnt);
                }
            }
        };
        dilateAndBlur(bgR);
        dilateAndBlur(bgG);
        dilateAndBlur(bgB);

        // Divide original image by bilinearly upsampled background illumination
        const invStr = 1 - strength;
        for (let y = 0; y < h; y++) {
            const fy = (y * (sh - 1)) / Math.max(1, h - 1);
            const y0 = Math.floor(fy), y1 = Math.min(sh - 1, y0 + 1), wy = fy - y0;
            const row0 = y0 * sw, row1 = y1 * sw;
            for (let x = 0; x < w; x++) {
                const fx = (x * (sw - 1)) / Math.max(1, w - 1);
                const x0 = Math.floor(fx), x1 = Math.min(sw - 1, x0 + 1), wx = fx - x0;
                const i00 = row0 + x0, i10 = row0 + x1, i01 = row1 + x0, i11 = row1 + x1;
                const w00 = (1 - wx) * (1 - wy), w10 = wx * (1 - wy), w01 = (1 - wx) * wy, w11 = wx * wy;

                const br = bgR[i00] * w00 + bgR[i10] * w10 + bgR[i01] * w01 + bgR[i11] * w11;
                const bg = bgG[i00] * w00 + bgG[i10] * w10 + bgG[i01] * w01 + bgG[i11] * w11;
                const bb = bgB[i00] * w00 + bgB[i10] * w10 + bgB[i01] * w01 + bgB[i11] * w11;

                const p = (y * w + x) * 4;
                const nr = Math.min(255, (d[p] / br) * 255);
                const ng = Math.min(255, (d[p + 1] / bg) * 255);
                const nb = Math.min(255, (d[p + 2] / bb) * 255);

                d[p] = Math.round(nr * strength + d[p] * invStr);
                d[p + 1] = Math.round(ng * strength + d[p + 1] * invStr);
                d[p + 2] = Math.round(nb * strength + d[p + 2] * invStr);
            }
        }
        return imageData;
    }

    /**
     * Automatic Brightness & Lighting Normalization (White Balance & Shadow Lift)
     */
    static autoBrightnessNormalize(imageData) {
        const d = imageData.data;
        const len = d.length;

        // Sample luminance to build histogram
        const hist = new Int32Array(256);
        let total = 0;
        for (let i = 0; i < len; i += 16) {
            const lum = Math.round(0.299 * d[i] + 0.587 * d[i+1] + 0.114 * d[i+2]);
            hist[lum]++;
            total++;
        }

        // Find 5th percentile (ink/shadows) and 92nd percentile (paper background)
        let count = 0;
        let pLow = 30;
        let pHigh = 220;

        for (let i = 0; i < 256; i++) {
            count += hist[i];
            if (count >= total * 0.05 && pLow === 30) pLow = i;
            if (count >= total * 0.92) { pHigh = i; break; }
        }

        if (pHigh <= pLow) { pLow = 30; pHigh = 220; }

        // Contrast stretch: map [pLow, pHigh] -> [20, 255]
        const range = pHigh - pLow;
        for (let i = 0; i < len; i += 4) {
            for (let c = 0; c < 3; c++) {
                let v = d[i + c];
                // Lift shadows and whiten paper
                let stretched = ((v - pLow) / range) * 235 + 20;
                d[i + c] = Math.min(255, Math.max(0, Math.round(stretched)));
            }
        }

        return imageData;
    }

    /**
     * Apply signature CAMLAB filters
     */
    static applyFilter(imageData, filterType, options = {}) {
        const d = imageData.data;
        const len = d.length;
        const brightness = options.brightness || 0; // -100 to 100
        const contrast = options.contrast || 0;     // -100 to 100
        const exposure = options.exposure || 0;     // -60 to 60
        const saturation = options.saturation || 0; // -60 to 60
        const sharpness = options.sharpness || 0;   // 0 to 100

        // Brightness & Contrast multiplier
        const factor = (259 * (contrast + 255)) / (255 * (259 - contrast));

        switch (filterType) {
            case 'original':
                for (let i = 0; i < len; i += 4) {
                    if (brightness !== 0 || contrast !== 0) {
                        d[i] = Math.min(255, Math.max(0, factor * (d[i] - 128) + 128 + brightness));
                        d[i+1] = Math.min(255, Math.max(0, factor * (d[i+1] - 128) + 128 + brightness));
                        d[i+2] = Math.min(255, Math.max(0, factor * (d[i+2] - 128) + 128 + brightness));
                    }
                }
                break;

            case 'auto':
                // Auto Enhance: shadow illumination division + crisp balanced contrast
                ImageProcessor.divideByIlluminationMap(imageData, 0.72);
                for (let i = 0; i < len; i += 4) {
                    d[i] = Math.min(255, Math.max(0, 1.18 * (d[i] - 128) + 128 + brightness));
                    d[i+1] = Math.min(255, Math.max(0, 1.18 * (d[i+1] - 128) + 128 + brightness));
                    d[i+2] = Math.min(255, Math.max(0, 1.18 * (d[i+2] - 128) + 128 + brightness));
                }
                break;

            case 'magic':
                // Signature camlab Magic Color: remove shadows -> pure white paper, sharp ink & vibrant colors
                ImageProcessor.divideByIlluminationMap(imageData, 0.92);
                for (let i = 0; i < len; i += 4) {
                    let r = d[i], g = d[i+1], b = d[i+2];
                    const lum = 0.299 * r + 0.587 * g + 0.114 * b;
                    if (lum > 180) {
                        // Whiten clean paper background to pure crisp white
                        r = Math.min(255, r * 1.16 + 14);
                        g = Math.min(255, g * 1.16 + 14);
                        b = Math.min(255, b * 1.16 + 14);
                    } else if (lum < 135) {
                        // Deepen text & colored stamps
                        r = Math.max(0, r * 0.78 - 8);
                        g = Math.max(0, g * 0.78 - 8);
                        b = Math.max(0, b * 0.78 - 8);
                    }
                    // Gentle saturation & contrast boost
                    const avg = (r + g + b) / 3;
                    r = Math.min(255, Math.max(0, avg + (r - avg) * 1.22));
                    g = Math.min(255, Math.max(0, avg + (g - avg) * 1.22));
                    b = Math.min(255, Math.max(0, avg + (b - avg) * 1.22));

                    d[i] = Math.min(255, Math.max(0, 1.22 * (r - 124) + 124 + brightness));
                    d[i+1] = Math.min(255, Math.max(0, 1.22 * (g - 124) + 124 + brightness));
                    d[i+2] = Math.min(255, Math.max(0, 1.22 * (b - 124) + 124 + brightness));
                }
                break;

            case 'bw':
                // Shadow-normalized B&W
                ImageProcessor.divideByIlluminationMap(imageData, 0.90);
                for (let i = 0; i < len; i += 4) {
                    const lum = 0.299 * d[i] + 0.587 * d[i+1] + 0.114 * d[i+2];
                    const threshold = Math.max(60, Math.min(235, 168 - brightness * 0.5));
                    const val = lum > threshold ? 255 : 0;
                    d[i] = val;
                    d[i+1] = val;
                    d[i+2] = val;
                }
                break;

            case 'bw2':
                // B&W 2 (Shadow-free crisp text scan with anti-aliased edges)
                ImageProcessor.divideByIlluminationMap(imageData, 0.94);
                for (let i = 0; i < len; i += 4) {
                    const lum = 0.299 * d[i] + 0.587 * d[i+1] + 0.114 * d[i+2];
                    const threshold = Math.max(70, Math.min(238, 178 - brightness * 0.6));
                    let val;
                    if (lum > threshold) val = 255;
                    else if (lum < threshold - 38) val = 0;
                    else val = Math.round(((lum - (threshold - 38)) / 38) * 255);
                    d[i] = val;
                    d[i+1] = val;
                    d[i+2] = val;
                }
                break;

            case 'grayscale':
                // Clean grayscale photocopy style
                for (let i = 0; i < len; i += 4) {
                    let gray = 0.299 * d[i] + 0.587 * d[i+1] + 0.114 * d[i+2];
                    gray = Math.min(255, Math.max(0, factor * (gray - 128) + 128 + brightness));
                    d[i] = gray;
                    d[i+1] = gray;
                    d[i+2] = gray;
                }
                break;

            case 'lighten':
                // Lighten filter removes dirty shadow artifacts while preserving dark text
                for (let i = 0; i < len; i += 4) {
                    let r = d[i], g = d[i+1], b = d[i+2];
                    const lum = 0.299 * r + 0.587 * g + 0.114 * b;
                    const boost = (lum / 255) * 60 + 20;

                    d[i] = Math.min(255, r + boost + brightness);
                    d[i+1] = Math.min(255, g + boost + brightness);
                    d[i+2] = Math.min(255, b + boost + brightness);
                }
                break;

            case 'document':
                // Clean Document mode: even white paper illumination + crisp dark legible ink
                ImageProcessor.divideByIlluminationMap(imageData, 0.86);
                for (let i = 0; i < len; i += 4) {
                    let r = d[i], g = d[i+1], b = d[i+2];
                    const lum = 0.299 * r + 0.587 * g + 0.114 * b;
                    if (lum > 188) {
                        r = Math.min(255, r * 1.12 + 16);
                        g = Math.min(255, g * 1.12 + 16);
                        b = Math.min(255, b * 1.12 + 16);
                    } else if (lum < 140) {
                        r = Math.max(0, r * 0.72);
                        g = Math.max(0, g * 0.72);
                        b = Math.max(0, b * 0.72);
                    }
                    d[i] = Math.min(255, Math.max(0, factor * (r - 128) + 128 + brightness));
                    d[i+1] = Math.min(255, Math.max(0, factor * (g - 128) + 128 + brightness));
                    d[i+2] = Math.min(255, Math.max(0, factor * (b - 128) + 128 + brightness));
                }
                break;

            case 'dark':
                // Dark / Deep Ink mode: deepens faded pencil/light ink while keeping paper neutral
                ImageProcessor.divideByIlluminationMap(imageData, 0.78);
                for (let i = 0; i < len; i += 4) {
                    const r = Math.min(255, Math.max(0, 1.32 * (d[i] - 142) + 122 + brightness));
                    const g = Math.min(255, Math.max(0, 1.32 * (d[i+1] - 142) + 122 + brightness));
                    const b = Math.min(255, Math.max(0, 1.32 * (d[i+2] - 142) + 122 + brightness));
                    d[i] = r; d[i+1] = g; d[i+2] = b;
                }
                break;

            case 'sharpen':
                // Convolution Sharpen
                ImageProcessor.applySharpen(imageData);
                break;

            case 'erase_handwriting':
                ImageProcessor.applyEraseHandwritingData(imageData);
                break;

            case 'demoire':
                ImageProcessor.applyRemoveMoireData(imageData);
                break;

            case 'hd_restore':
                ImageProcessor.applyHdRestoreData(imageData);
                break;

            case 'remove_watermark':
                ImageProcessor.applyRemoveWatermarkData(imageData);
                break;

            case 'restore_photo':
                ImageProcessor.applyRestorePhotoData(imageData);
                break;

            case 'ai_super':
                ImageProcessor.applyAiSuperFilterData(imageData);
                break;
        }

        // Custom Exposure & Saturation post-adjustments
        if (exposure !== 0 || saturation !== 0) {
            const expMul = Math.pow(2, exposure / 60);
            const satMul = Math.max(0, 1 + saturation / 60);
            for (let i = 0; i < len; i += 4) {
                let r = Math.min(255, Math.max(0, d[i] * expMul));
                let g = Math.min(255, Math.max(0, d[i + 1] * expMul));
                let b = Math.min(255, Math.max(0, d[i + 2] * expMul));
                if (saturation !== 0) {
                    const avg = 0.299 * r + 0.587 * g + 0.114 * b;
                    r = Math.min(255, Math.max(0, avg + (r - avg) * satMul));
                    g = Math.min(255, Math.max(0, avg + (g - avg) * satMul));
                    b = Math.min(255, Math.max(0, avg + (b - avg) * satMul));
                }
                d[i] = Math.round(r);
                d[i + 1] = Math.round(g);
                d[i + 2] = Math.round(b);
            }
        }

        // Custom Sharpness post-pass (0..100 blended)
        if (sharpness > 0) {
            const alpha = Math.min(1, sharpness / 100);
            const pre = new Uint8ClampedArray(d);
            ImageProcessor.applySharpen(imageData);
            for (let i = 0; i < len; i += 4) {
                d[i] = Math.min(255, Math.max(0, Math.round(pre[i] * (1 - alpha) + d[i] * alpha)));
                d[i + 1] = Math.min(255, Math.max(0, Math.round(pre[i + 1] * (1 - alpha) + d[i + 1] * alpha)));
                d[i + 2] = Math.min(255, Math.max(0, Math.round(pre[i + 2] * (1 - alpha) + d[i + 2] * alpha)));
            }
        }

        return imageData;
    }

    /**
     * Module 1: Erase Handwriting (wrongscan) — 100% offline
     * Suppresses blue/red/green ballpoint ink (high chroma/saturation or strong R/B/G color cast)
     * to pure white #FFFFFF while darkening low-saturation black printed text sharply.
     */
    static applyEraseHandwritingData(imageData) {
        const d = imageData.data;
        const len = d.length;
        for (let i = 0; i < len; i += 4) {
            const r = d[i], g = d[i + 1], b = d[i + 2];
            const maxC = r > g ? (r > b ? r : b) : (g > b ? g : b);
            const minC = r < g ? (r < b ? r : b) : (g < b ? g : b);
            const chroma = maxC - minC;
            const satPct = maxC > 0 ? (chroma / maxC) * 100 : 0;
            const lum = 0.299 * r + 0.587 * g + 0.114 * b;

            const isBlueInk = (b - r) > 22;
            const isRedInk = (r - b) > 24;
            const isGreenInk = (g - Math.max(r, b)) > 20;
            const isHighSatInk = (chroma > 28 && satPct > 45) || chroma > 45;

            if (isBlueInk || isRedInk || isGreenInk || isHighSatInk) {
                d[i] = 255;
                d[i + 1] = 255;
                d[i + 2] = 255;
            } else if (lum < 130 && chroma < 35) {
                // Darken low-saturation black printed question text for crisp output
                const dark = Math.max(0, Math.round(lum * 0.55 - 10));
                d[i] = dark;
                d[i + 1] = dark;
                d[i + 2] = dark;
            } else if (lum > 168) {
                // Whiten paper background seamlessly
                d[i] = 255;
                d[i + 1] = 255;
                d[i + 2] = 255;
            } else {
                // Smooth crisp anti-aliased edge transition for printed glyphs
                const v = Math.min(255, Math.max(0, Math.round((lum - 130) * 3.5 + 118)));
                d[i] = v;
                d[i + 1] = v;
                d[i + 2] = v;
            }
        }
        return imageData;
    }

    static eraseHandwriting(canvas) {
        if (!canvas || !canvas.width || !canvas.height) return canvas;
        const ctx = canvas.getContext('2d');
        const imgData = ctx.getImageData(0, 0, canvas.width, canvas.height);
        ImageProcessor.applyEraseHandwritingData(imgData);
        ctx.putImageData(imgData, 0, 0);
        return canvas;
    }

    /**
     * Module 2A: Screen De-Moiré — 100% offline
     * Separates YCbCr channels, applies 5x5 separable smoothing to Cb/Cr chroma (eliminates rainbow
     * moiré banding), applies edge-preserving bilateral filtering on Y luminance to preserve sharp
     * text strokes, and lifts contrast slightly.
     */
    static applyRemoveMoireData(imageData) {
        const w = imageData.width;
        const h = imageData.height;
        const d = imageData.data;
        const n = w * h;

        const yBuf = new Float32Array(n);
        const cbBuf = new Float32Array(n);
        const crBuf = new Float32Array(n);

        for (let i = 0, p = 0; i < n; i++, p += 4) {
            const r = d[p], g = d[p + 1], b = d[p + 2];
            yBuf[i] = 0.299 * r + 0.587 * g + 0.114 * b;
            cbBuf[i] = -0.168736 * r - 0.331264 * g + 0.5 * b + 128;
            crBuf[i] = 0.5 * r - 0.418688 * g - 0.081312 * b + 128;
        }

        // Separable 5-tap Gaussian blur [1, 4, 6, 4, 1] / 16 for chroma channels
        const blurChannel5 = (src) => {
            const tmp = new Float32Array(n);
            const out = new Float32Array(n);
            for (let y = 0; y < h; y++) {
                const row = y * w;
                for (let x = 0; x < w; x++) {
                    const xm2 = x > 1 ? x - 2 : 0;
                    const xm1 = x > 0 ? x - 1 : 0;
                    const xp1 = x + 1 < w ? x + 1 : w - 1;
                    const xp2 = x + 2 < w ? x + 2 : w - 1;
                    tmp[row + x] = (src[row + xm2] + 4 * src[row + xm1] + 6 * src[row + x] + 4 * src[row + xp1] + src[row + xp2]) * 0.0625;
                }
            }
            for (let y = 0; y < h; y++) {
                const ym2 = (y > 1 ? y - 2 : 0) * w;
                const ym1 = (y > 0 ? y - 1 : 0) * w;
                const y0 = y * w;
                const yp1 = (y + 1 < h ? y + 1 : h - 1) * w;
                const yp2 = (y + 2 < h ? y + 2 : h - 1) * w;
                for (let x = 0; x < w; x++) {
                    out[y0 + x] = (tmp[ym2 + x] + 4 * tmp[ym1 + x] + 6 * tmp[y0 + x] + 4 * tmp[yp1 + x] + tmp[yp2 + x]) * 0.0625;
                }
            }
            return out;
        };

        // Two passes of chroma smoothing strongly suppress rainbow moiré fringes
        const cbSmooth = blurChannel5(blurChannel5(cbBuf));
        const crSmooth = blurChannel5(blurChannel5(crBuf));

        // 3x3 edge-preserving bilateral filter on Y to tame fine pixel-grid ripples while preserving text
        const yOut = new Float32Array(n);
        const invTwoSigma2 = 1 / (2 * 24 * 24);
        for (let y = 0; y < h; y++) {
            const y0 = y > 0 ? y - 1 : 0;
            const y1 = y + 1 < h ? y + 1 : h - 1;
            for (let x = 0; x < w; x++) {
                const idx = y * w + x;
                const center = yBuf[idx];
                const x0 = x > 0 ? x - 1 : 0;
                const x1 = x + 1 < w ? x + 1 : w - 1;
                let wSum = 0;
                let vSum = 0;
                for (let ny = y0; ny <= y1; ny++) {
                    const rowOff = ny * w;
                    for (let nx = x0; nx <= x1; nx++) {
                        const val = yBuf[rowOff + nx];
                        const diff = val - center;
                        const weight = (nx === x && ny === y) ? 2.0 : Math.exp(-(diff * diff) * invTwoSigma2);
                        vSum += val * weight;
                        wSum += weight;
                    }
                }
                // Slight contrast lift
                const yf = wSum > 0 ? (vSum / wSum) : center;
                yOut[idx] = Math.min(255, Math.max(0, 1.08 * (yf - 128) + 132));
            }
        }

        // Convert YCbCr back to RGB
        for (let i = 0, p = 0; i < n; i++, p += 4) {
            const Y = yOut[i];
            const Cb = cbSmooth[i] - 128;
            const Cr = crSmooth[i] - 128;
            d[p] = Math.min(255, Math.max(0, Math.round(Y + 1.402 * Cr)));
            d[p + 1] = Math.min(255, Math.max(0, Math.round(Y - 0.344136 * Cb - 0.714136 * Cr)));
            d[p + 2] = Math.min(255, Math.max(0, Math.round(Y + 1.772 * Cb)));
        }
        return imageData;
    }

    static removeMoire(canvas) {
        if (!canvas || !canvas.width || !canvas.height) return canvas;
        const ctx = canvas.getContext('2d');
        const imgData = ctx.getImageData(0, 0, canvas.width, canvas.height);
        ImageProcessor.applyRemoveMoireData(imgData);
        ctx.putImageData(imgData, 0, 0);
        return canvas;
    }

    /**
     * Module 2B: HD Sharpen Restore — 100% offline
     * Unsharp Mask (original + 1.35 * (original - gaussianBlur(original))) + local contrast boost
     */
    static applyHdRestoreData(imageData) {
        const w = imageData.width;
        const h = imageData.height;
        const d = imageData.data;
        const n = w * h;
        const src = new Uint8ClampedArray(d);
        const tmp = new Float32Array(n * 3);
        const blur = new Float32Array(n * 3);

        // Horizontal 5-tap Gaussian [1, 4, 6, 4, 1] / 16
        for (let y = 0; y < h; y++) {
            const row = y * w;
            for (let x = 0; x < w; x++) {
                const xm2 = (row + (x > 1 ? x - 2 : 0)) * 4;
                const xm1 = (row + (x > 0 ? x - 1 : 0)) * 4;
                const x0 = (row + x) * 4;
                const xp1 = (row + (x + 1 < w ? x + 1 : w - 1)) * 4;
                const xp2 = (row + (x + 2 < w ? x + 2 : w - 1)) * 4;
                const outIdx = (row + x) * 3;
                for (let c = 0; c < 3; c++) {
                    tmp[outIdx + c] = (src[xm2 + c] + 4 * src[xm1 + c] + 6 * src[x0 + c] + 4 * src[xp1 + c] + src[xp2 + c]) * 0.0625;
                }
            }
        }

        // Vertical 5-tap Gaussian [1, 4, 6, 4, 1] / 16
        for (let y = 0; y < h; y++) {
            const ym2 = (y > 1 ? y - 2 : 0) * w;
            const ym1 = (y > 0 ? y - 1 : 0) * w;
            const y0 = y * w;
            const yp1 = (y + 1 < h ? y + 1 : h - 1) * w;
            const yp2 = (y + 2 < h ? y + 2 : h - 1) * w;
            for (let x = 0; x < w; x++) {
                const o = (y0 + x) * 3;
                const i1 = (ym2 + x) * 3;
                const i2 = (ym1 + x) * 3;
                const i3 = (y0 + x) * 3;
                const i4 = (yp1 + x) * 3;
                const i5 = (yp2 + x) * 3;
                for (let c = 0; c < 3; c++) {
                    blur[o + c] = (tmp[i1 + c] + 4 * tmp[i2 + c] + 6 * tmp[i3 + c] + 4 * tmp[i4 + c] + tmp[i5 + c]) * 0.0625;
                }
            }
        }

        // Unsharp mask (amount = 1.35) + local contrast boost (1.14)
        const amount = 1.35;
        for (let i = 0, p = 0, bIdx = 0; i < n; i++, p += 4, bIdx += 3) {
            for (let c = 0; c < 3; c++) {
                const orig = src[p + c];
                const sharp = orig + amount * (orig - blur[bIdx + c]);
                const boosted = 1.14 * (sharp - 128) + 128;
                d[p + c] = boosted < 0 ? 0 : (boosted > 255 ? 255 : Math.round(boosted));
            }
        }
        return imageData;
    }

    static hdRestoreSharpen(canvas) {
        if (!canvas || !canvas.width || !canvas.height) return canvas;
        const ctx = canvas.getContext('2d');
        const imgData = ctx.getImageData(0, 0, canvas.width, canvas.height);
        ImageProcessor.applyHdRestoreData(imgData);
        ctx.putImageData(imgData, 0, 0);
        return canvas;
    }

    /**
     * Offline Watermark Remover — 100% offline
     * Runs illumination normalization, then whitens pale gray/colored watermark pixels
     * to pure #FFFFFF while darkening crisp dark printed text.
     */
    static applyRemoveWatermarkData(imageData) {
        ImageProcessor.divideByIlluminationMap(imageData, 0.88);
        const d = imageData.data;
        const len = d.length;
        for (let i = 0; i < len; i += 4) {
            const r = d[i], g = d[i + 1], b = d[i + 2];
            const lum = 0.299 * r + 0.587 * g + 0.114 * b;
            const maxC = r > g ? (r > b ? r : b) : (g > b ? g : b);
            const minC = r < g ? (r < b ? r : b) : (g < b ? g : b);
            const chroma = maxC - minC;

            if (lum > 152 || (lum > 120 && chroma > 28)) {
                d[i] = 255;
                d[i + 1] = 255;
                d[i + 2] = 255;
            } else if (lum < 115 && chroma < 35) {
                const dark = Math.max(0, Math.round(lum * 0.62 - 6));
                d[i] = dark;
                d[i + 1] = dark;
                d[i + 2] = dark;
            } else if (chroma < 35) {
                const v = Math.min(255, Math.max(0, Math.round(65 + ((lum - 115) / 37) * 190)));
                d[i] = v;
                d[i + 1] = v;
                d[i + 2] = v;
            } else {
                d[i] = Math.max(0, Math.round(r * 0.85));
                d[i + 1] = Math.max(0, Math.round(g * 0.85));
                d[i + 2] = Math.max(0, Math.round(b * 0.85));
            }
        }
        return imageData;
    }

    static removeWatermark(canvas) {
        if (!canvas || !canvas.width || !canvas.height) return canvas;
        const ctx = canvas.getContext('2d');
        const imgData = ctx.getImageData(0, 0, canvas.width, canvas.height);
        ImageProcessor.applyFilter(imgData, 'remove_watermark');
        ctx.putImageData(imgData, 0, 0);
        return canvas;
    }

    /**
     * Offline Photo & Faded Document Restore — 100% offline
     * Applies gentle edge-preserving noise smoothing, histogram contrast stretch (2%..98%),
     * gentle saturation lift (1.18x), and unsharp sharpening via applySharpen.
     */
    static applyRestorePhotoData(imageData) {
        const w = imageData.width;
        const h = imageData.height;
        const d = imageData.data;
        const len = d.length;
        if (w < 3 || h < 3) return imageData;

        // 1. Gentle edge-preserving 3x3 noise smoothing
        const src = new Uint8ClampedArray(d);
        for (let y = 1; y < h - 1; y++) {
            const row = y * w;
            for (let x = 1; x < w - 1; x++) {
                const idx = (row + x) * 4;
                const r0 = src[idx], g0 = src[idx + 1], b0 = src[idx + 2];
                let wSum = 3.5;
                let rSum = r0 * 3.5, gSum = g0 * 3.5, bSum = b0 * 3.5;

                for (let oy = -1; oy <= 1; oy++) {
                    const nRow = (y + oy) * w;
                    for (let ox = -1; ox <= 1; ox++) {
                        if (ox === 0 && oy === 0) continue;
                        const nIdx = (nRow + x + ox) * 4;
                        const nr = src[nIdx], ng = src[nIdx + 1], nb = src[nIdx + 2];
                        const diff = Math.abs(nr - r0) + Math.abs(ng - g0) + Math.abs(nb - b0);
                        if (diff < 48) {
                            const spatial = (ox !== 0 && oy !== 0) ? 0.5 : 1.0;
                            const weight = spatial * (1 - diff / 56);
                            rSum += nr * weight;
                            gSum += ng * weight;
                            bSum += nb * weight;
                            wSum += weight;
                        }
                    }
                }
                d[idx] = Math.round(rSum / wSum);
                d[idx + 1] = Math.round(gSum / wSum);
                d[idx + 2] = Math.round(bSum / wSum);
            }
        }

        // 2. Histogram contrast stretch (2%..98%)
        const histL = new Int32Array(256);
        const histR = new Int32Array(256);
        const histG = new Int32Array(256);
        const histB = new Int32Array(256);
        const total = w * h;

        for (let i = 0; i < len; i += 4) {
            const r = d[i], g = d[i + 1], b = d[i + 2];
            const lum = Math.min(255, Math.max(0, Math.round(0.299 * r + 0.587 * g + 0.114 * b)));
            histL[lum]++;
            histR[r]++;
            histG[g]++;
            histB[b]++;
        }

        const findBounds = (hist) => {
            const loTarget = total * 0.02;
            const hiTarget = total * 0.98;
            let acc = 0, lo = 0, hi = 255, foundLo = false;
            for (let v = 0; v < 256; v++) {
                acc += hist[v];
                if (!foundLo && acc >= loTarget) { lo = v; foundLo = true; }
                if (acc >= hiTarget) { hi = v; break; }
            }
            return [lo, hi];
        };

        const [lLo, lHi] = findBounds(histL);
        const [rLo, rHi] = findBounds(histR);
        const [gLo, gHi] = findBounds(histG);
        const [bLo, bHi] = findBounds(histB);

        const doStretch = (lHi - lLo) >= 16;
        const loR = lLo * 0.65 + rLo * 0.35, hiR = lHi * 0.65 + rHi * 0.35;
        const loG = lLo * 0.65 + gLo * 0.35, hiG = lHi * 0.65 + gHi * 0.35;
        const loB = lLo * 0.65 + bLo * 0.35, hiB = lHi * 0.65 + bHi * 0.35;
        const rangeR = Math.max(16, hiR - loR);
        const rangeG = Math.max(16, hiG - loG);
        const rangeB = Math.max(16, hiB - loB);

        // 3. Apply stretch + gentle saturation lift (1.18x)
        for (let i = 0; i < len; i += 4) {
            let r = d[i], g = d[i + 1], b = d[i + 2];
            if (doStretch) {
                r = Math.min(255, Math.max(0, ((r - loR) * 255) / rangeR));
                g = Math.min(255, Math.max(0, ((g - loG) * 255) / rangeG));
                b = Math.min(255, Math.max(0, ((b - loB) * 255) / rangeB));
            }
            const avg = (r + g + b) / 3;
            d[i] = Math.min(255, Math.max(0, Math.round(avg + (r - avg) * 1.18)));
            d[i + 1] = Math.min(255, Math.max(0, Math.round(avg + (g - avg) * 1.18)));
            d[i + 2] = Math.min(255, Math.max(0, Math.round(avg + (b - avg) * 1.18)));
        }

        // 4. Unsharp sharpening via applySharpen blended gently to avoid ringing halos
        const preSharp = new Uint8ClampedArray(d);
        ImageProcessor.applySharpen(imageData);
        for (let i = 0; i < len; i += 4) {
            d[i] = Math.min(255, Math.max(0, Math.round(preSharp[i] * 0.45 + d[i] * 0.55)));
            d[i + 1] = Math.min(255, Math.max(0, Math.round(preSharp[i + 1] * 0.45 + d[i + 1] * 0.55)));
            d[i + 2] = Math.min(255, Math.max(0, Math.round(preSharp[i + 2] * 0.45 + d[i + 2] * 0.55)));
        }

        return imageData;
    }

    static restorePhoto(canvas) {
        if (!canvas || !canvas.width || !canvas.height) return canvas;
        const ctx = canvas.getContext('2d');
        const imgData = ctx.getImageData(0, 0, canvas.width, canvas.height);
        ImageProcessor.applyFilter(imgData, 'restore_photo');
        ctx.putImageData(imgData, 0, 0);
        return canvas;
    }

    /**
     * AI Sub-Pixel Corner Snapping: snaps normalized 4-point AI quad (±6px perpendicular Sobel gradient)
     * on a 256px working map and intersects the refined edges (max 3.5% shift per corner).
     */
    static refineQuadSubPixel(sourceEl, quad4) {
        if (!sourceEl || !quad4 || quad4.length !== 4) return quad4;
        try {
            const srcW = sourceEl.videoWidth || sourceEl.naturalWidth || sourceEl.width || 0;
            const srcH = sourceEl.videoHeight || sourceEl.naturalHeight || sourceEl.height || 0;
            if (srcW < 32 || srcH < 32) return quad4;
            const scale = Math.min(1, 256 / Math.max(srcW, srcH));
            const sw = Math.max(48, Math.round(srcW * scale));
            const sh = Math.max(48, Math.round(srcH * scale));

            const c = document.createElement('canvas');
            c.width = sw;
            c.height = sh;
            const ctx = c.getContext('2d', { willReadFrequently: true });
            ctx.drawImage(sourceEl, 0, 0, sw, sh);
            const rgba = ctx.getImageData(0, 0, sw, sh).data;

            const lum = new Uint8Array(sw * sh);
            for (let i = 0, p = 0; i < lum.length; i++, p += 4) {
                lum[i] = (rgba[p] * 77 + rgba[p + 1] * 150 + rgba[p + 2] * 29) >> 8;
            }
            const grad = new Float32Array(sw * sh);
            for (let y = 1; y < sh - 1; y++) {
                const row = y * sw;
                for (let x = 1; x < sw - 1; x++) {
                    const gx = -lum[row - sw + x - 1] + lum[row - sw + x + 1]
                        - 2 * lum[row + x - 1] + 2 * lum[row + x + 1]
                        - lum[row + sw + x - 1] + lum[row + sw + x + 1];
                    const gy = -lum[row - sw + x - 1] - 2 * lum[row - sw + x] - lum[row - sw + x + 1]
                        + lum[row + sw + x - 1] + 2 * lum[row + sw + x] + lum[row + sw + x + 1];
                    grad[row + x] = (Math.abs(gx) + Math.abs(gy)) * 0.25;
                }
            }

            const qx = quad4.map(p => p.x * sw);
            const qy = quad4.map(p => p.y * sh);
            const lineA = new Float32Array(4);
            const lineB = new Float32Array(4);
            const lineC = new Float32Array(4);

            for (let k = 0; k < 4; k++) {
                const n = (k + 1) & 3;
                const dx = qx[n] - qx[k], dy = qy[n] - qy[k];
                const len = Math.hypot(dx, dy);
                if (len < 12) return quad4;
                const nx = -dy / len, ny = dx / len;
                let bestOff = 0, bestScore = -1;
                for (let off = -6; off <= 6; off++) {
                    let sum = 0, cnt = 0;
                    for (let s = 2; s <= 10; s++) {
                        const t = s / 12;
                        const sx = Math.round(qx[k] + dx * t + nx * off);
                        const sy = Math.round(qy[k] + dy * t + ny * off);
                        if (sx >= 1 && sx < sw - 1 && sy >= 1 && sy < sh - 1) {
                            sum += grad[sy * sw + sx];
                            cnt++;
                        }
                    }
                    const score = (cnt > 0 ? sum / cnt : 0) - Math.abs(off) * 0.6;
                    if (score > bestScore) { bestScore = score; bestOff = off; }
                }
                const shift = bestScore >= 28 ? bestOff : 0;
                const px0 = qx[k] + nx * shift;
                const py0 = qy[k] + ny * shift;
                lineA[k] = nx;
                lineB[k] = ny;
                lineC[k] = nx * px0 + ny * py0;
            }

            const maxShiftX = sw * 0.035;
            const maxShiftY = sh * 0.035;
            const out = [];
            for (let k = 0; k < 4; k++) {
                const prev = (k + 3) & 3;
                const det = lineA[prev] * lineB[k] - lineA[k] * lineB[prev];
                let ix = qx[k], iy = qy[k];
                if (Math.abs(det) > 0.08) {
                    const cx = (lineC[prev] * lineB[k] - lineC[k] * lineB[prev]) / det;
                    const cy = (lineA[prev] * lineC[k] - lineA[k] * lineC[prev]) / det;
                    if (Math.abs(cx - qx[k]) <= maxShiftX && Math.abs(cy - qy[k]) <= maxShiftY) {
                        ix = cx;
                        iy = cy;
                    }
                }
                out.push({
                    x: Math.max(0.005, Math.min(0.995, ix / sw)),
                    y: Math.max(0.005, Math.min(0.995, iy / sh))
                });
            }
            return out;
        } catch (_) {
            return quad4;
        }
    }

    /**
     * AI Curved / Folded Page Dewarping (📐 কার্ভ ফ্ল্যাটেন):
     * Measures vertical arch profile across 16 columns, unwraps cylindrical spine curve,
     * lifts dark spine shadows, and applies bilinear mesh remap.
     */
    static dewarpCurvedCanvas(canvas) {
        if (!canvas || canvas.width < 64 || canvas.height < 64) return canvas;
        const w = canvas.width, h = canvas.height;
        const ctx = canvas.getContext('2d', { willReadFrequently: true });
        const srcImg = ctx.getImageData(0, 0, w, h);
        const src = srcImg.data;

        // 1. Estimate top/bottom arch profile across 16 columns
        const cols = 16;
        const topY = new Float32Array(cols);
        const botY = new Float32Array(cols);
        for (let c = 0; c < cols; c++) {
            const x = Math.min(w - 1, Math.round(((c + 0.5) * w) / cols));
            let tFound = 0, bFound = h - 1;
            const step = Math.max(1, Math.floor(h / 200));
            for (let y = 1; y < h / 3; y += step) {
                const idx = (y * w + x) * 4;
                const lum = 0.299 * src[idx] + 0.587 * src[idx + 1] + 0.114 * src[idx + 2];
                if (lum > 115) { tFound = y; break; }
            }
            for (let y = h - 2; y > (h * 2) / 3; y -= step) {
                const idx = (y * w + x) * 4;
                const lum = 0.299 * src[idx] + 0.587 * src[idx + 1] + 0.114 * src[idx + 2];
                if (lum > 115) { bFound = y; break; }
            }
            topY[c] = tFound / h;
            botY[c] = bFound / h;
        }

        const edgeTop = (topY[0] + topY[1] + topY[cols - 2] + topY[cols - 1]) * 0.25;
        const midTop = (topY[cols / 2 - 1] + topY[cols / 2]) * 0.5;
        const edgeBot = (botY[0] + botY[1] + botY[cols - 2] + botY[cols - 1]) * 0.25;
        const midBot = (botY[cols / 2 - 1] + botY[cols / 2]) * 0.5;

        let archTop = Math.max(-0.07, Math.min(0.07, midTop - edgeTop));
        let archBot = Math.max(-0.07, Math.min(0.07, midBot - edgeBot));
        if (Math.abs(archTop) < 0.008 && Math.abs(archBot) < 0.008) {
            archTop = 0.022;
            archBot = -0.022;
        }

        // 2. Bilinear remap + gentle center spine illumination lift
        const outImg = ctx.createImageData(w, h);
        const dst = outImg.data;
        const w1 = w - 1, h1 = h - 1;
        for (let y = 0; y < h; y++) {
            const ny = y / h1;
            const rowOff = y * w;
            for (let x = 0; x < w; x++) {
                const nx = (x / w1) * 2 - 1;
                const parabola = 1 - nx * nx;
                const sxNorm = nx + 0.035 * nx * parabola;
                const fx = Math.max(0, Math.min(w1, ((sxNorm + 1) * 0.5) * w1));
                const fy = Math.max(0, Math.min(h1, y + ((1 - ny) * archTop + ny * archBot) * parabola * h));

                const x0 = fx | 0, y0 = fy | 0;
                const x1 = x0 < w1 ? x0 + 1 : w1;
                const y1 = y0 < h1 ? y0 + 1 : h1;
                const tx = fx - x0, ty = fy - y0;
                const itx = 1 - tx, ity = 1 - ty;

                const i00 = (y0 * w + x0) * 4;
                const i10 = (y0 * w + x1) * 4;
                const i01 = (y1 * w + x0) * 4;
                const i11 = (y1 * w + x1) * 4;

                const spineLift = 1 + 0.07 * Math.exp(-nx * nx * 18);
                const dIdx = (rowOff + x) * 4;
                for (let ch = 0; ch < 3; ch++) {
                    const v = (src[i00 + ch] * itx + src[i10 + ch] * tx) * ity
                        + (src[i01 + ch] * itx + src[i11 + ch] * tx) * ty;
                    dst[dIdx + ch] = Math.min(255, Math.max(0, Math.round(v * spineLift)));
                }
                dst[dIdx + 3] = 255;
            }
        }
        ctx.putImageData(outImg, 0, 0);
        return canvas;
    }

    /**
     * AI Super Filter (🌟 AI সুপার ফিল্টার):
     * 2-scale morphological illumination division (medium kernel removes creases/wrinkles,
     * large kernel removes broad phone/hand shadows) + glare recovery + contrast/vibrancy + sharpen.
     */
    static applyAiSuperFilterData(imageData) {
        const w = imageData.width, h = imageData.height;
        const d = imageData.data;
        if (w < 8 || h < 8) return imageData;
        const n = w * h;

        // Downscale to 256px for fast 2-scale background illumination estimation
        const scale = Math.min(1, 256 / Math.max(w, h));
        const sw = Math.max(32, Math.round(w * scale));
        const sh = Math.max(32, Math.round(h * scale));
        const sR = new Float32Array(sw * sh);
        const sG = new Float32Array(sw * sh);
        const sB = new Float32Array(sw * sh);

        for (let y = 0; y < sh; y++) {
            const sy = Math.min(h - 1, Math.round((y * h) / sh));
            for (let x = 0; x < sw; x++) {
                const sx = Math.min(w - 1, Math.round((x * w) / sw));
                const idx = (sy * w + sx) * 4;
                const si = y * sw + x;
                sR[si] = d[idx];
                sG[si] = d[idx + 1];
                sB[si] = d[idx + 2];
            }
        }

        const dilateAndBlur = (srcArr, rad) => {
            const tmp = new Float32Array(sw * sh);
            const dil = new Float32Array(sw * sh);
            for (let y = 0; y < sh; y++) {
                const row = y * sw;
                for (let x = 0; x < sw; x++) {
                    let m = 0;
                    const x0 = Math.max(0, x - rad), x1 = Math.min(sw - 1, x + rad);
                    for (let k = x0; k <= x1; k++) if (srcArr[row + k] > m) m = srcArr[row + k];
                    tmp[row + x] = m;
                }
            }
            for (let y = 0; y < sh; y++) {
                const y0 = Math.max(0, y - rad), y1 = Math.min(sh - 1, y + rad);
                for (let x = 0; x < sw; x++) {
                    let m = 0;
                    for (let k = y0; k <= y1; k++) if (tmp[k * sw + x] > m) m = tmp[k * sw + x];
                    dil[y * sw + x] = m;
                }
            }
            // Box blur the dilated background
            const out = new Float32Array(sw * sh);
            for (let y = 0; y < sh; y++) {
                const row = y * sw;
                for (let x = 0; x < sw; x++) {
                    let sum = 0, cnt = 0;
                    const x0 = Math.max(0, x - rad), x1 = Math.min(sw - 1, x + rad);
                    for (let k = x0; k <= x1; k++) { sum += dil[row + k]; cnt++; }
                    tmp[row + x] = sum / cnt;
                }
            }
            for (let y = 0; y < sh; y++) {
                const y0 = Math.max(0, y - rad), y1 = Math.min(sh - 1, y + rad);
                for (let x = 0; x < sw; x++) {
                    let sum = 0, cnt = 0;
                    for (let k = y0; k <= y1; k++) { sum += tmp[k * sw + x]; cnt++; }
                    out[y * sw + x] = sum / cnt;
                }
            }
            return out;
        };

        const rMed = Math.max(3, Math.round(Math.min(sw, sh) / 36));
        const rBig = Math.max(8, Math.round(Math.min(sw, sh) / 12));
        const bgR1 = dilateAndBlur(sR, rMed), bgG1 = dilateAndBlur(sG, rMed), bgB1 = dilateAndBlur(sB, rMed);
        const bgR2 = dilateAndBlur(sR, rBig), bgG2 = dilateAndBlur(sG, rBig), bgB2 = dilateAndBlur(sB, rBig);

        // Divide full-res pixels by 2-scale fused illumination + mild saturation & contrast lift
        for (let y = 0; y < h; y++) {
            const fy = (y * (sh - 1)) / Math.max(1, h - 1);
            const y0 = fy | 0, y1 = Math.min(sh - 1, y0 + 1), ty = fy - y0;
            for (let x = 0; x < w; x++) {
                const fx = (x * (sw - 1)) / Math.max(1, w - 1);
                const x0 = fx | 0, x1 = Math.min(sw - 1, x0 + 1), tx = fx - x0;
                const i00 = y0 * sw + x0, i10 = y0 * sw + x1, i01 = y1 * sw + x0, i11 = y1 * sw + x1;

                const sampleBg = (a1, a2) => {
                    const v1 = (a1[i00] * (1 - tx) + a1[i10] * tx) * (1 - ty) + (a1[i01] * (1 - tx) + a1[i11] * tx) * ty;
                    const v2 = (a2[i00] * (1 - tx) + a2[i10] * tx) * (1 - ty) + (a2[i01] * (1 - tx) + a2[i11] * tx) * ty;
                    return Math.max(28, v1 * 0.45 + v2 * 0.55);
                };

                const idx = (y * w + x) * 4;
                const r0 = d[idx], g0 = d[idx + 1], b0 = d[idx + 2];
                let r = Math.min(255, (r0 / sampleBg(bgR1, bgR2)) * 248);
                let g = Math.min(255, (g0 / sampleBg(bgG1, bgG2)) * 248);
                let b = Math.min(255, (b0 / sampleBg(bgB1, bgB2)) * 248);

                // Blend 82% normalized + 18% original
                r = r * 0.82 + r0 * 0.18;
                g = g * 0.82 + g0 * 0.18;
                b = b * 0.82 + b0 * 0.18;

                // S-curve contrast & saturation lift
                const boost = (v) => Math.min(255, Math.max(0, (v - 128) * 1.16 + 132));
                r = boost(r); g = boost(g); b = boost(b);
                const avg = (r + g + b) / 3;
                d[idx] = Math.min(255, Math.max(0, Math.round(avg + (r - avg) * 1.14)));
                d[idx + 1] = Math.min(255, Math.max(0, Math.round(avg + (g - avg) * 1.14)));
                d[idx + 2] = Math.min(255, Math.max(0, Math.round(avg + (b - avg) * 1.14)));
            }
        }

        // Edge-preserving text sharpen
        const pre = new Uint8ClampedArray(d);
        ImageProcessor.applySharpen(imageData);
        for (let i = 0; i < d.length; i += 4) {
            d[i] = Math.min(255, Math.max(0, Math.round(pre[i] * 0.45 + d[i] * 0.55)));
            d[i + 1] = Math.min(255, Math.max(0, Math.round(pre[i + 1] * 0.45 + d[i + 1] * 0.55)));
            d[i + 2] = Math.min(255, Math.max(0, Math.round(pre[i + 2] * 0.45 + d[i + 2] * 0.55)));
        }
        return imageData;
    }

    static aiSuperFilter(canvas) {
        if (!canvas || !canvas.width || !canvas.height) return canvas;
        const ctx = canvas.getContext('2d');
        const imgData = ctx.getImageData(0, 0, canvas.width, canvas.height);
        ImageProcessor.applyFilter(imgData, 'ai_super');
        ctx.putImageData(imgData, 0, 0);
        return canvas;
    }

    /**
     * 3x3 Convolution Sharpen Kernel
     */
    static applySharpen(imageData) {
        const w = imageData.width;
        const h = imageData.height;
        const src = new Uint8ClampedArray(imageData.data);
        const dst = imageData.data;

        // Kernel:
        // [  0, -1,  0 ]
        // [ -1,  5, -1 ]
        // [  0, -1,  0 ]
        for (let y = 1; y < h - 1; y++) {
            for (let x = 1; x < w - 1; x++) {
                const idx = (y * w + x) * 4;

                for (let c = 0; c < 3; c++) {
                    const top = ((y - 1) * w + x) * 4 + c;
                    const btm = ((y + 1) * w + x) * 4 + c;
                    const lft = (y * w + (x - 1)) * 4 + c;
                    const rgt = (y * w + (x + 1)) * 4 + c;
                    const cur = idx + c;

                    const val = 5 * src[cur] - src[top] - src[btm] - src[lft] - src[rgt];
                    dst[cur] = Math.min(255, Math.max(0, val));
                }
            }
        }
    }

    /**
     * 4-Point Perspective Warp / Homography Rectification
     * Transforms quadrilateral corners [TL, TR, BR, BL] into a flat rectangle of targetWidth x targetHeight.
     */
    static perspectiveWarp(srcCanvas, corners, targetWidth, targetHeight) {
        const dstCanvas = document.createElement('canvas');
        dstCanvas.width = targetWidth;
        dstCanvas.height = targetHeight;
        const dstCtx = dstCanvas.getContext('2d');

        const srcCtx = srcCanvas.getContext('2d');
        const srcW = srcCanvas.width;
        const srcH = srcCanvas.height;
        const srcImgData = srcCtx.getImageData(0, 0, srcW, srcH);
        const dstImgData = dstCtx.createImageData(targetWidth, targetHeight);

        // Compute projective transformation matrix from dst rectangle to src quad
        // Destination points: (0,0), (targetWidth,0), (targetWidth,targetHeight), (0,targetHeight)
        const matrix = ImageProcessor.getPerspectiveTransform(
            [
                {x: 0, y: 0},
                {x: targetWidth, y: 0},
                {x: targetWidth, y: targetHeight},
                {x: 0, y: targetHeight}
            ],
            corners
        );

        const srcD = srcImgData.data;
        const dstD = dstImgData.data;

        // Backward mapping with bilinear interpolation
        for (let y = 0; y < targetHeight; y++) {
            for (let x = 0; x < targetWidth; x++) {
                const dIdx = (y * targetWidth + x) * 4;

                // Transform (x, y) via matrix
                const denom = matrix[6] * x + matrix[7] * y + matrix[8];
                if (Math.abs(denom) < 1e-7) continue;

                const sx = (matrix[0] * x + matrix[1] * y + matrix[2]) / denom;
                const sy = (matrix[3] * x + matrix[4] * y + matrix[5]) / denom;

                if (sx >= 0 && sx < srcW - 1 && sy >= 0 && sy < srcH - 1) {
                    const x0 = Math.floor(sx);
                    const y0 = Math.floor(sy);
                    const x1 = x0 + 1;
                    const y1 = y0 + 1;
                    const wx = sx - x0;
                    const wy = sy - y0;

                    for (let c = 0; c < 4; c++) {
                        const c00 = srcD[(y0 * srcW + x0) * 4 + c];
                        const c10 = srcD[(y0 * srcW + x1) * 4 + c];
                        const c01 = srcD[(y1 * srcW + x0) * 4 + c];
                        const c11 = srcD[(y1 * srcW + x1) * 4 + c];

                        const top = c00 * (1 - wx) + c10 * wx;
                        const btm = c01 * (1 - wx) + c11 * wx;
                        dstD[dIdx + c] = top * (1 - wy) + btm * wy;
                    }
                }
            }
        }

        dstCtx.putImageData(dstImgData, 0, 0);
        return dstCanvas;
    }

    /**
     * Compute 3x3 Projective Homography Matrix mapping src points to dst points
     */
    static getPerspectiveTransform(src, dst) {
        // Solves 8 linear equations for 8 matrix unknowns:
        // x' = (h00*x + h01*y + h02) / (h20*x + h21*y + 1)
        // y' = (h10*x + h11*y + h12) / (h20*x + h21*y + 1)
        const a = [];
        const b = [];

        for (let i = 0; i < 4; i++) {
            const sx = src[i].x;
            const sy = src[i].y;
            const dx = dst[i].x;
            const dy = dst[i].y;

            a.push([sx, sy, 1, 0, 0, 0, -dx * sx, -dx * sy]);
            b.push(dx);
            a.push([0, 0, 0, sx, sy, 1, -dy * sx, -dy * sy]);
            b.push(dy);
        }

        const h = ImageProcessor.solveGaussian(a, b);
        return [
            h[0], h[1], h[2],
            h[3], h[4], h[5],
            h[6], h[7], 1
        ];
    }

    /**
     * Gaussian elimination solver for 8x8 system
     */
    static solveGaussian(A, b) {
        const n = A.length;
        for (let i = 0; i < n; i++) {
            let maxEl = Math.abs(A[i][i]);
            let maxRow = i;
            for (let k = i + 1; k < n; k++) {
                if (Math.abs(A[k][i]) > maxEl) {
                    maxEl = Math.abs(A[k][i]);
                    maxRow = k;
                }
            }

            for (let k = i; k < n; k++) {
                const tmp = A[maxRow][k];
                A[maxRow][k] = A[i][k];
                A[i][k] = tmp;
            }
            const tmp = b[maxRow];
            b[maxRow] = b[i];
            b[i] = tmp;

            for (let k = i + 1; k < n; k++) {
                const c = -A[k][i] / (A[i][i] || 1e-7);
                for (let j = i; j < n; j++) {
                    if (i === j) {
                        A[k][j] = 0;
                    } else {
                        A[k][j] += c * A[i][j];
                    }
                }
                b[k] += c * b[i];
            }
        }

        const x = new Array(n).fill(0);
        for (let i = n - 1; i >= 0; i--) {
            x[i] = b[i] / (A[i][i] || 1e-7);
            for (let k = i - 1; k >= 0; k--) {
                b[k] -= A[k][i] * x[i];
            }
        }
        return x;
    }

    /**
     * Load MediaPipe Selfie Segmentation lazily on demand with fast offline fallback.
     */
    static async _getMediaPipeSegmenter() {
        if (this._mpSegmenter) return this._mpSegmenter;
        if (this._mpLoadFailed) return null;

        if (!this._mpInitPromise) {
            this._mpInitPromise = (async () => {
                try {
                    if (typeof window.SelfieSegmentation === 'undefined') {
                        await new Promise((resolve, reject) => {
                            const s = document.createElement('script');
                            s.src = 'https://cdn.jsdelivr.net/npm/@mediapipe/selfie_segmentation/selfie_segmentation.js';
                            s.async = true;
                            s.crossOrigin = 'anonymous';
                            const timer = setTimeout(() => reject(new Error('timeout')), 4500);
                            s.onload = () => { clearTimeout(timer); resolve(); };
                            s.onerror = () => { clearTimeout(timer); reject(new Error('load-error')); };
                            document.head.appendChild(s);
                        });
                    }
                    if (typeof window.SelfieSegmentation === 'undefined') {
                        throw new Error('SelfieSegmentation unavailable');
                    }
                    const seg = new window.SelfieSegmentation({
                        locateFile: (file) => `https://cdn.jsdelivr.net/npm/@mediapipe/selfie_segmentation/${file}`
                    });
                    seg.setOptions({ modelSelection: 1 });
                    if (typeof seg.initialize === 'function') {
                        await Promise.race([
                            seg.initialize(),
                            new Promise((_, rej) => setTimeout(() => rej(new Error('init-timeout')), 5000))
                        ]);
                    }
                    this._mpSegmenter = seg;
                    return seg;
                } catch {
                    this._mpLoadFailed = true;
                    return null;
                }
            })();
        }
        return this._mpInitPromise;
    }

    /**
     * Build a clean transparent RGBA cutout canvas using a normalized [0..1] foreground alpha mask,
     * smoothing hair/shoulder transitions and removing background color spill along edges.
     */
    static _buildTransparentCutoutFromAlpha(srcImgOrCanvas, alphaGrid, mw, mh) {
        const w = srcImgOrCanvas.width;
        const h = srcImgOrCanvas.height;

        const alphaCanvas = document.createElement('canvas');
        alphaCanvas.width = mw;
        alphaCanvas.height = mh;
        const aCtx = alphaCanvas.getContext('2d');
        const aData = aCtx.createImageData(mw, mh);
        for (let i = 0; i < mw * mh; i++) {
            const p = i * 4;
            const aByte = Math.max(0, Math.min(255, Math.round(alphaGrid[i] * 255)));
            aData.data[p] = aByte;
            aData.data[p + 1] = aByte;
            aData.data[p + 2] = aByte;
            aData.data[p + 3] = 255;
        }
        aCtx.putImageData(aData, 0, 0);

        const upscaledAlphaCanvas = document.createElement('canvas');
        upscaledAlphaCanvas.width = w;
        upscaledAlphaCanvas.height = h;
        const uaCtx = upscaledAlphaCanvas.getContext('2d');
        uaCtx.imageSmoothingEnabled = true;
        uaCtx.imageSmoothingQuality = 'high';
        uaCtx.filter = w >= 400 ? 'blur(1.4px)' : 'blur(0.9px)';
        uaCtx.drawImage(alphaCanvas, 0, 0, w, h);
        uaCtx.filter = 'none';
        const upAlpha = uaCtx.getImageData(0, 0, w, h).data;

        const outCanvas = document.createElement('canvas');
        outCanvas.width = w;
        outCanvas.height = h;
        const outCtx = outCanvas.getContext('2d');
        outCtx.drawImage(srcImgOrCanvas, 0, 0, w, h);
        const outImg = outCtx.getImageData(0, 0, w, h);
        const d = outImg.data;

        // Estimate dominant background color from pure-background samples for spill suppression
        let bgR = 0, bgG = 0, bgB = 0, bgCnt = 0;
        const step = Math.max(4, Math.floor((w * h) / 4000));
        for (let i = 0; i < w * h; i += step) {
            const p = i * 4;
            if (upAlpha[p] < 16) {
                bgR += d[p]; bgG += d[p + 1]; bgB += d[p + 2]; bgCnt++;
            }
        }
        const hasBg = bgCnt > 20;
        const mBgR = hasBg ? bgR / bgCnt : 220;
        const mBgG = hasBg ? bgG / bgCnt : 220;
        const mBgB = hasBg ? bgB / bgCnt : 220;

        for (let i = 0; i < w * h; i++) {
            const p = i * 4;
            let a = upAlpha[p];
            if (a < 22) a = 0;
            else if (a > 236) a = 255;
            else if (hasBg) {
                // De-fringe semi-transparent boundary pixels toward true foreground color
                const af = a / 255;
                if (af > 0.15) {
                    const inv = 1 - af;
                    d[p] = Math.max(0, Math.min(255, Math.round((d[p] - mBgR * inv) / af)));
                    d[p + 1] = Math.max(0, Math.min(255, Math.round((d[p + 1] - mBgG * inv) / af)));
                    d[p + 2] = Math.max(0, Math.min(255, Math.round((d[p + 2] - mBgB * inv) / af)));
                }
            }
            d[p + 3] = a;
        }
        outCtx.putImageData(outImg, 0, 0);
        return outCanvas;
    }

    /**
     * Offline Perceptual Foreground/Background Graph Segmentation:
     * Combines multi-cluster outer-margin background swatches, central face/neck/torso foreground samples,
     * human head-neck-shoulder spatial prior, 4-pass edge-aware 8-neighbor MRF relaxation, and border flood cleanup.
     */
    static _computeOfflineForegroundAlpha(srcImgOrCanvas, faceBox = null, tolerance = 45) {
        const srcW = srcImgOrCanvas.width;
        const srcH = srcImgOrCanvas.height;
        const maxDim = 280;
        const scale = Math.min(1, maxDim / Math.max(srcW, srcH));
        const w = Math.max(80, Math.round(srcW * scale));
        const h = Math.max(80, Math.round(srcH * scale));

        const work = document.createElement('canvas');
        work.width = w;
        work.height = h;
        const wCtx = work.getContext('2d');
        wCtx.drawImage(srcImgOrCanvas, 0, 0, w, h);
        const px = wCtx.getImageData(0, 0, w, h).data;

        const fx = faceBox ? (faceBox.centerX / srcW) * w : w * 0.5;
        const fy = faceBox ? (((faceBox.crownY || srcH * 0.15) + (faceBox.chinY || srcH * 0.58)) * 0.5 / srcH) * h : h * 0.36;
        const fw = faceBox ? Math.max(w * 0.18, ((faceBox.w || srcW * 0.34) / srcW) * w) : w * 0.34;
        const fh = faceBox ? Math.max(h * 0.22, (((faceBox.chinY || srcH * 0.58) - (faceBox.crownY || srcH * 0.15)) / srcH) * h) : h * 0.42;

        // Spatial Human Silhouette Prior [-1..+1]: positive = likely human, negative = likely background
        const prior = new Float32Array(w * h);
        for (let y = 0; y < h; y++) {
            for (let x = 0; x < w; x++) {
                const idx = y * w + x;
                const dxH = (x - fx) / (fw * 0.62);
                const dyH = (y - fy) / (fh * 0.68);
                const dHead = dxH * dxH + dyH * dyH;

                const neckDx = Math.abs(x - fx) / (fw * 0.48);
                const shoulderY = Math.max(0, Math.min(1, (y - (fy + fh * 0.32)) / (h - (fy + fh * 0.32) + 1)));
                const shoulderHalfW = fw * (0.58 + 1.15 * Math.pow(shoulderY, 0.72));
                const dTorso = (y > fy + fh * 0.28) ? Math.abs(x - fx) / shoulderHalfW : 2.5;

                if (dHead < 0.72 || (y > fy + fh * 0.35 && neckDx < 0.88)) {
                    prior[idx] = 1.0;
                } else if (dHead < 1.25 || dTorso < 0.85) {
                    prior[idx] = 0.55;
                } else if (dHead < 1.75 || dTorso < 1.15) {
                    prior[idx] = 0.05;
                } else {
                    prior[idx] = -0.85;
                }
                if (x < w * 0.06 || x > w * 0.94 || y < h * 0.05) {
                    prior[idx] = Math.min(prior[idx], -0.9);
                }
            }
        }

        // Collect quantized color clusters for Background (outer frame) vs Foreground (core person)
        const quantKey = (r, g, b) => ((r >> 4) << 8) | ((g >> 4) << 4) | (b >> 4);
        const buildPalette = (isBg) => {
            const bins = new Map();
            for (let y = 0; y < h; y += 2) {
                for (let x = 0; x < w; x += 2) {
                    const p = prior[y * w + x];
                    if (isBg ? (p > -0.75 || y > h * 0.86) : (p < 0.82)) continue;
                    const i = (y * w + x) * 4;
                    const k = quantKey(px[i], px[i + 1], px[i + 2]);
                    let entry = bins.get(k);
                    if (!entry) { entry = { r: 0, g: 0, b: 0, c: 0 }; bins.set(k, entry); }
                    entry.r += px[i]; entry.g += px[i + 1]; entry.b += px[i + 2]; entry.c++;
                }
            }
            return Array.from(bins.values())
                .sort((a, b) => b.c - a.c)
                .slice(0, 14)
                .map(e => [e.r / e.c, e.g / e.c, e.b / e.c]);
        };

        const bgPalette = buildPalette(true);
        const fgPalette = buildPalette(false);

        const minColorDist = (r, g, b, pal) => {
            let best = 1e9;
            for (let i = 0; i < pal.length; i++) {
                const dr = r - pal[i][0], dg = g - pal[i][1], db = b - pal[i][2];
                // Perceptual luma-weighted distance handles shadows & textured walls better than raw RGB
                const lumaD = 0.299 * dr + 0.587 * dg + 0.114 * db;
                const d2 = (dr * dr + dg * dg + db * db) * 0.72 + lumaD * lumaD * 0.65;
                if (d2 < best) best = d2;
            }
            return Math.sqrt(best);
        };

        const tolBias = (tolerance - 45) * 0.45;
        let fgMask = new Uint8Array(w * h);
        const unary = new Float32Array(w * h);

        for (let i = 0; i < w * h; i++) {
            const p = prior[i];
            const dIdx = i * 4;
            const dBg = bgPalette.length ? minColorDist(px[dIdx], px[dIdx + 1], px[dIdx + 2], bgPalette) : 120;
            const dFg = fgPalette.length ? minColorDist(px[dIdx], px[dIdx + 1], px[dIdx + 2], fgPalette) : 120;
            const colorScore = (dBg - dFg) + tolBias;
            const score = colorScore + p * 34;
            unary[i] = score;
            fgMask[i] = (p >= 0.92 || score > 2.0) ? 1 : 0;
        }

        // 4 passes of edge-aware MRF relaxation to snap cleanly to clothing/hair edges
        let nextMask = new Uint8Array(w * h);
        const offs = [-w - 1, -w, -w + 1, -1, 1, w - 1, w, w + 1];
        for (let pass = 0; pass < 4; pass++) {
            nextMask.set(fgMask);
            for (let y = 1; y < h - 1; y++) {
                for (let x = 1; x < w - 1; x++) {
                    const idx = y * w + x;
                    if (prior[idx] >= 0.95) { nextMask[idx] = 1; continue; }
                    const dIdx = idx * 4;
                    let fgW = 0, bgW = 0;
                    for (let k = 0; k < 8; k++) {
                        const nIdx = idx + offs[k];
                        const nd = nIdx * 4;
                        const diff = Math.abs(px[dIdx] - px[nd]) + Math.abs(px[dIdx + 1] - px[nd + 1]) + Math.abs(px[dIdx + 2] - px[nd + 2]);
                        const edgeW = Math.exp(-diff / 42);
                        if (fgMask[nIdx] === 1) fgW += edgeW; else bgW += edgeW;
                    }
                    const mrfScore = unary[idx] * 0.14 + (fgW - bgW) * 1.45;
                    nextMask[idx] = mrfScore > 0 ? 1 : 0;
                }
            }
            const tmp = fgMask; fgMask = nextMask; nextMask = tmp;
        }

        // Remove floating background islands by keeping foreground blobs connected to core head/torso
        const keep = new Uint8Array(w * h);
        const q = [];
        for (let y = 0; y < h; y++) {
            for (let x = 0; x < w; x++) {
                const idx = y * w + x;
                if (fgMask[idx] === 1 && prior[idx] >= 0.72) {
                    keep[idx] = 1;
                    q.push(idx);
                }
            }
        }
        let qHead = 0;
        while (qHead < q.length) {
            const cur = q[qHead++];
            const cx = cur % w;
            const cy = (cur / w) | 0;
            for (let dy = -1; dy <= 1; dy++) {
                const ny = cy + dy;
                if (ny < 0 || ny >= h) continue;
                for (let dx = -1; dx <= 1; dx++) {
                    const nx = cx + dx;
                    if (nx < 0 || nx >= w) continue;
                    const nIdx = ny * w + nx;
                    if (fgMask[nIdx] === 1 && !keep[nIdx]) {
                        keep[nIdx] = 1;
                        q.push(nIdx);
                    }
                }
            }
        }

        const alpha = new Float32Array(w * h);
        for (let i = 0; i < w * h; i++) alpha[i] = keep[i] ? 1.0 : 0.0;
        return { alpha, mw: w, mh: h };
    }

    /**
     * Primary AI Neural + Offline Graph Background Cutout Extractor for Passport Studio.
     * Returns a transparent RGBA canvas of the extracted person cutout.
     */
    static async extractForegroundCutoutAI(srcImgOrCanvas, faceBox = null, tolerance = 45) {
        const w = srcImgOrCanvas.width;
        const h = srcImgOrCanvas.height;

        try {
            const seg = await this._getMediaPipeSegmenter();
            if (seg) {
                const maskResult = await new Promise((resolve, reject) => {
                    const timer = setTimeout(() => reject(new Error('seg-timeout')), 6500);
                    seg.onResults((res) => {
                        clearTimeout(timer);
                        resolve(res);
                    });
                    seg.send({ image: srcImgOrCanvas }).catch((e) => {
                        clearTimeout(timer);
                        reject(e);
                    });
                });

                if (maskResult && maskResult.segmentationMask) {
                    const mCanvas = document.createElement('canvas');
                    const mw = Math.min(512, w);
                    const mh = Math.min(512, Math.max(120, Math.round(h * (mw / w))));
                    mCanvas.width = mw;
                    mCanvas.height = mh;
                    const mCtx = mCanvas.getContext('2d');
                    mCtx.drawImage(maskResult.segmentationMask, 0, 0, mw, mh);
                    const mData = mCtx.getImageData(0, 0, mw, mh).data;
                    const alpha = new Float32Array(mw * mh);
                    // MediaPipe writes confidence in R/A channel depending on build
                    let fgSum = 0;
                    for (let i = 0; i < mw * mh; i++) {
                        const v = (mData[i * 4] > 0 ? mData[i * 4] : mData[i * 4 + 3]) / 255;
                        // Contrast curve centered around 0.5 to harden solid core and soften hair fringe
                        const tuned = v < 0.28 ? 0 : (v > 0.72 ? 1 : (v - 0.28) / 0.44);
                        alpha[i] = tuned;
                        fgSum += tuned;
                    }
                    const cov = fgSum / (mw * mh);
                    if (cov > 0.06 && cov < 0.94) {
                        const cutout = this._buildTransparentCutoutFromAlpha(srcImgOrCanvas, alpha, mw, mh);
                        cutout.cutoutMethod = 'mediapipe-ai';
                        return cutout;
                    }
                }
            }
        } catch {
            // Fall through cleanly to offline Perceptual Lab/MRF Segmentation
        }

        const { alpha, mw, mh } = this._computeOfflineForegroundAlpha(srcImgOrCanvas, faceBox, tolerance);
        const cutout = this._buildTransparentCutoutFromAlpha(srcImgOrCanvas, alpha, mw, mh);
        cutout.cutoutMethod = 'offline-mrf';
        return cutout;
    }

    /**
     * Synchronous Background Replacement helper (used for legacy/quick fallback paths).
     */
    static replaceBackground(canvas, targetHex, tolerance = 45, seedPoint = null, faceBox = null) {
        const { alpha, mw, mh } = this._computeOfflineForegroundAlpha(canvas, faceBox, tolerance);
        const cutout = this._buildTransparentCutoutFromAlpha(canvas, alpha, mw, mh);
        const ctx = canvas.getContext('2d');
        ctx.save();
        ctx.fillStyle = targetHex || '#FFFFFF';
        ctx.fillRect(0, 0, canvas.width, canvas.height);
        ctx.drawImage(cutout, 0, 0);
        ctx.restore();
        return canvas;
    }
}

