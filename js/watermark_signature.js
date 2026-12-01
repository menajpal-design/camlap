/**
 * CAMLAB Web - Watermark & Digital Signature Studio
 * Adds secure anti-counterfeit watermarks, signature drawing pad, and signature overlay.
 */

class WatermarkSignatureStudio {
    constructor() {
        this.signatureCanvas = document.createElement('canvas');
        this.signatureCtx = this.signatureCanvas.getContext('2d');
        this.isDrawing = false;
        this.lastX = 0;
        this.lastY = 0;
        this.penColor = '#000000';
        this.penSize = 3;
        this.drawMode = 'pen'; // 'pen' | 'highlighter' | 'eraser' | 'mosaic'
        this.mosaicBlockSize = 14;

        // Direct Document Markup / Redaction Canvas state
        this.markupCanvas = null;
        this.markupCtx = null;
        this.markupIsDrawing = false;
        this.markupLastX = 0;
        this.markupLastY = 0;
        this.markupUndoStack = [];
        this.markupBaseDataUrl = null;

        // Overlay signature state
        this.placedSignature = null; // Image/Canvas
        this.sigPos = { x: 100, y: 100, width: 150, height: 75 };
    }

    setDrawMode(mode, color = null) {
        this.drawMode = mode || 'pen';
        if (color) this.penColor = color;
    }

    /**
     * Pixelate a circular brush region into grid-aligned 14x14 pixel mosaic blocks
     * to securely redact sensitive NID / phone / bank digits.
     */
    static applyMosaicBrush(canvas, cx, cy, brushRadius = 22, blockSize = 14) {
        if (!canvas || !canvas.width || !canvas.height) return;
        const ctx = canvas.getContext('2d');
        const w = canvas.width;
        const h = canvas.height;
        const bs = Math.max(8, blockSize || 14);
        const r = Math.max(bs, brushRadius || 22);

        const minBx = Math.max(0, Math.floor((cx - r) / bs) * bs);
        const minBy = Math.max(0, Math.floor((cy - r) / bs) * bs);
        const maxBx = Math.min(w, Math.ceil((cx + r) / bs) * bs);
        const maxBy = Math.min(h, Math.ceil((cy + r) / bs) * bs);
        const rw = maxBx - minBx;
        const rh = maxBy - minBy;
        if (rw <= 0 || rh <= 0) return;

        const imgData = ctx.getImageData(minBx, minBy, rw, rh);
        const d = imgData.data;

        for (let by = minBy; by < maxBy; by += bs) {
            const bh = Math.min(bs, maxBy - by);
            for (let bx = minBx; bx < maxBx; bx += bs) {
                const bw = Math.min(bs, maxBx - bx);
                const centerX = bx + bw * 0.5;
                const centerY = by + bh * 0.5;
                if (Math.hypot(centerX - cx, centerY - cy) > r + bs * 0.35) continue;

                let sumR = 0, sumG = 0, sumB = 0, sumA = 0, cnt = 0;
                for (let py = 0; py < bh; py++) {
                    const rowOff = ((by - minBy) + py) * rw;
                    for (let px = 0; px < bw; px++) {
                        const idx = (rowOff + ((bx - minBx) + px)) * 4;
                        sumR += d[idx];
                        sumG += d[idx + 1];
                        sumB += d[idx + 2];
                        sumA += d[idx + 3];
                        cnt++;
                    }
                }
                if (cnt === 0) continue;
                const avgA = sumA / cnt;
                if (avgA < 10) {
                    // Transparent canvas fallback: draw neutral mosaic redaction tile
                    const checker = ((Math.floor(bx / bs) + Math.floor(by / bs)) % 2 === 0) ? '#94A3B8' : '#CBD5E1';
                    ctx.fillStyle = checker;
                } else {
                    const ar = Math.round(sumR / cnt);
                    const ag = Math.round(sumG / cnt);
                    const ab = Math.round(sumB / cnt);
                    ctx.fillStyle = `rgb(${ar},${ag},${ab})`;
                }
                ctx.fillRect(bx, by, bw, bh);
            }
        }
    }

    /**
     * Draw a stroke step according to active drawMode ('pen', 'highlighter', 'eraser', 'mosaic')
     */
    _drawSegment(canvas, ctx, x0, y0, x1, y1, scaleFactor = 1) {
        if (this.drawMode === 'mosaic') {
            const dist = Math.hypot(x1 - x0, y1 - y0);
            const blockSz = this.mosaicBlockSize || 14;
            const radius = Math.max(blockSz, (this.penSize * 2.2 + 12) * scaleFactor);
            const steps = Math.max(1, Math.ceil(dist / (blockSz * 0.5)));
            for (let s = 0; s <= steps; s++) {
                const t = steps === 0 ? 1 : s / steps;
                const px = x0 + (x1 - x0) * t;
                const py = y0 + (y1 - y0) * t;
                WatermarkSignatureStudio.applyMosaicBrush(canvas, px, py, radius, blockSz);
            }
            return;
        }

        ctx.save();
        ctx.lineCap = 'round';
        ctx.lineJoin = 'round';
        if (this.drawMode === 'highlighter') {
            ctx.strokeStyle = 'rgba(250, 204, 21, 0.34)';
            ctx.lineWidth = Math.max(14, (this.penSize * 3.2) * scaleFactor);
        } else if (this.drawMode === 'eraser') {
            ctx.strokeStyle = '#FFFFFF';
            ctx.lineWidth = Math.max(10, (this.penSize * 2.4) * scaleFactor);
        } else {
            ctx.strokeStyle = this.penColor || '#000000';
            ctx.lineWidth = Math.max(2, this.penSize * scaleFactor);
        }
        ctx.beginPath();
        ctx.moveTo(x0, y0);
        ctx.lineTo(x1, y1);
        ctx.stroke();
        ctx.restore();
    }

    initSignaturePad(canvasElement) {
        this.signatureCanvas = canvasElement;
        this.signatureCtx = this.signatureCanvas.getContext('2d');
        this.signatureCtx.lineCap = 'round';
        this.signatureCtx.lineJoin = 'round';

        const getPos = (e) => {
            const rect = canvasElement.getBoundingClientRect();
            const clientX = e.touches ? e.touches[0].clientX : e.clientX;
            const clientY = e.touches ? e.touches[0].clientY : e.clientY;
            return {
                x: (clientX - rect.left) * (canvasElement.width / rect.width),
                y: (clientY - rect.top) * (canvasElement.height / rect.height)
            };
        };

        const start = (e) => {
            e.preventDefault();
            this.isDrawing = true;
            const pos = getPos(e);
            this.lastX = pos.x;
            this.lastY = pos.y;
            if (this.drawMode === 'mosaic') {
                this._drawSegment(this.signatureCanvas, this.signatureCtx, pos.x, pos.y, pos.x, pos.y, 1);
            }
        };

        const move = (e) => {
            if (!this.isDrawing) return;
            e.preventDefault();
            const pos = getPos(e);
            this._drawSegment(this.signatureCanvas, this.signatureCtx, this.lastX, this.lastY, pos.x, pos.y, 1);
            this.lastX = pos.x;
            this.lastY = pos.y;
        };

        const stop = () => {
            this.isDrawing = false;
        };

        canvasElement.addEventListener('mousedown', start);
        canvasElement.addEventListener('mousemove', move);
        window.addEventListener('mouseup', stop);

        canvasElement.addEventListener('touchstart', start, { passive: false });
        canvasElement.addEventListener('touchmove', move, { passive: false });
        window.addEventListener('touchend', stop);
    }

    /**
     * Initialize Direct Document Markup & Mosaic Redaction Canvas
     */
    initDocumentMarkupCanvas(canvasElement) {
        this.markupCanvas = canvasElement;
        this.markupCtx = canvasElement.getContext('2d');

        const getPos = (e) => {
            const rect = canvasElement.getBoundingClientRect();
            const clientX = e.touches ? e.touches[0].clientX : e.clientX;
            const clientY = e.touches ? e.touches[0].clientY : e.clientY;
            return {
                x: (clientX - rect.left) * (canvasElement.width / Math.max(1, rect.width)),
                y: (clientY - rect.top) * (canvasElement.height / Math.max(1, rect.height))
            };
        };

        const pushUndoSnapshot = () => {
            if (!this.markupCanvas || !this.markupCanvas.width || !this.markupCanvas.height) return;
            try {
                this.markupUndoStack.push(
                    this.markupCtx.getImageData(0, 0, this.markupCanvas.width, this.markupCanvas.height)
                );
                if (this.markupUndoStack.length > 15) this.markupUndoStack.shift();
            } catch (e) { /* ignore */ }
        };

        const start = (e) => {
            if (!this.markupBaseDataUrl) return;
            e.preventDefault();
            pushUndoSnapshot();
            this.markupIsDrawing = true;
            const pos = getPos(e);
            this.markupLastX = pos.x;
            this.markupLastY = pos.y;
            const scaleFactor = Math.max(1, this.markupCanvas.width / 520);
            this._drawSegment(this.markupCanvas, this.markupCtx, pos.x, pos.y, pos.x, pos.y, scaleFactor);
        };

        const move = (e) => {
            if (!this.markupIsDrawing) return;
            e.preventDefault();
            const pos = getPos(e);
            const scaleFactor = Math.max(1, this.markupCanvas.width / 520);
            this._drawSegment(this.markupCanvas, this.markupCtx, this.markupLastX, this.markupLastY, pos.x, pos.y, scaleFactor);
            this.markupLastX = pos.x;
            this.markupLastY = pos.y;
        };

        const stop = () => {
            this.markupIsDrawing = false;
        };

        canvasElement.addEventListener('mousedown', start);
        canvasElement.addEventListener('mousemove', move);
        window.addEventListener('mouseup', stop);

        canvasElement.addEventListener('touchstart', start, { passive: false });
        canvasElement.addEventListener('touchmove', move, { passive: false });
        window.addEventListener('touchend', stop);
    }

    loadDocumentIntoMarkup(dataUrl, callback) {
        if (!this.markupCanvas || !dataUrl) return;
        this.markupBaseDataUrl = dataUrl;
        this.markupUndoStack = [];
        const img = new Image();
        img.crossOrigin = 'anonymous';
        img.onload = () => {
            // Keep crisp working resolution up to 1400px wide for fast smooth mosaic redaction
            const maxDim = 1400;
            const scale = Math.min(1, maxDim / Math.max(img.width, img.height));
            this.markupCanvas.width = Math.max(100, Math.round(img.width * scale));
            this.markupCanvas.height = Math.max(100, Math.round(img.height * scale));
            this.markupCtx.clearRect(0, 0, this.markupCanvas.width, this.markupCanvas.height);
            this.markupCtx.drawImage(img, 0, 0, this.markupCanvas.width, this.markupCanvas.height);
            if (callback) callback();
        };
        img.src = dataUrl;
    }

    undoDocumentMarkup() {
        if (!this.markupCtx || this.markupUndoStack.length === 0) return false;
        const prev = this.markupUndoStack.pop();
        if (prev) {
            this.markupCtx.putImageData(prev, 0, 0);
            return true;
        }
        return false;
    }

    resetDocumentMarkup() {
        if (this.markupBaseDataUrl) {
            this.loadDocumentIntoMarkup(this.markupBaseDataUrl);
        }
    }

    clearSignature() {
        if (!this.signatureCanvas) return;
        this.signatureCtx.clearRect(0, 0, this.signatureCanvas.width, this.signatureCanvas.height);
    }

    /**
     * Remove white background from an uploaded signature photo
     */
    extractSignatureFromPhoto(imageSrc, callback) {
        const img = new Image();
        img.crossOrigin = 'anonymous';
        img.onload = () => {
            const canvas = document.createElement('canvas');
            canvas.width = img.width;
            canvas.height = img.height;
            const ctx = canvas.getContext('2d');
            ctx.drawImage(img, 0, 0);

            const imgData = ctx.getImageData(0, 0, img.width, img.height);
            const d = imgData.data;

            // Make white/light background transparent and keep ink dark
            for (let i = 0; i < d.length; i += 4) {
                const lum = 0.299 * d[i] + 0.587 * d[i+1] + 0.114 * d[i+2];
                if (lum > 180) {
                    d[i+3] = 0; // Transparent
                } else {
                    // Turn ink to crisp blue/black
                    d[i] = 20;
                    d[i+1] = 40;
                    d[i+2] = 100;
                    d[i+3] = Math.min(255, (255 - lum) * 1.5);
                }
            }
            ctx.putImageData(imgData, 0, 0);
            if (callback) callback(canvas);
        };
        img.src = imageSrc;
    }

    /**
     * Apply diagonal or centered text watermark to a canvas
     */
    static applyWatermark(targetCanvas, text, options = {}) {
        if (!text || text.trim() === '') return targetCanvas;

        const ctx = targetCanvas.getContext('2d');
        const w = targetCanvas.width;
        const h = targetCanvas.height;

        const opacity = options.opacity !== undefined ? options.opacity : 0.2;
        const color = options.color || '#dc2626'; // Default security red
        const fontSize = options.fontSize || Math.round(w / 18);
        const repeat = options.repeat !== undefined ? options.repeat : true;

        ctx.save();
        ctx.fillStyle = color;
        ctx.globalAlpha = opacity;
        ctx.font = `bold ${fontSize}px sans-serif`;
        ctx.textAlign = 'center';
        ctx.textBaseline = 'middle';

        if (repeat) {
            // Diagonal grid pattern across the page
            ctx.rotate((-30 * Math.PI) / 180);
            const stepX = fontSize * (text.length * 0.7) + 60;
            const stepY = fontSize * 3.5;

            for (let x = -w * 1.5; x < w * 2; x += stepX) {
                for (let y = -h * 1.5; y < h * 2; y += stepY) {
                    ctx.fillText(text, x, y);
                }
            }
        } else {
            // Single large centered watermark
            ctx.translate(w / 2, h / 2);
            ctx.rotate((-30 * Math.PI) / 180);
            ctx.fillText(text, 0, 0);
        }

        ctx.restore();
        return targetCanvas;
    }
}

