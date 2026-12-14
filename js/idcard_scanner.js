/**
 * CAMLAB Web - Authentic ID Card 2-Sided Scanner
 * Replicates CAMLAB's exact ID Card scanning workflow:
 * - Card Templates: National ID / NID, Driver's License, Passport
 * - Step 1: Scan Front Side with interactive card guide
 * - Step 2: Scan Back Side with flip guide
 * - Step 3: Combine onto A4 Paper with 1:1 physical millimeter scale
 * - Anti-theft security watermark ("FOR VERIFICATION ONLY")
 * - Layout options: Stacked Center, Side-by-Side, Front Only
 * - Magic Color enhancement for crisp text
 */

class IDCardScanner {
    constructor() {
        this.frontCanvas = null;
        this.backCanvas = null;
        this.currentStep = 1; // 1: Front, 2: Back, 3: A4 Preview
        this.selectedTemplate = 'nid'; // 'nid', 'driver_license', 'passport'

        this.templates = {
            nid: {
                id: 'nid',
                name_bn: 'জাতীয় পরিচয়পত্র / NID কার্ড',
                name_en: 'National ID / Smart Card',
                widthMm: 85.6,
                heightMm: 53.98,
                needsBack: true,
                icon: '🪪'
            },
            driver_license: {
                id: 'driver_license',
                name_bn: 'ড্রাইভিং লাইসেন্স (Driver License)',
                name_en: 'Driver\'s License',
                widthMm: 85.6,
                heightMm: 53.98,
                needsBack: true,
                icon: '🚗'
            },
            passport: {
                id: 'passport',
                name_bn: 'পাসপোর্ট বায়োপেজ (Passport Bio)',
                name_en: 'Passport Bio Page',
                widthMm: 125,
                heightMm: 88,
                needsBack: false,
                icon: '🛂'
            }
        };

        this.layout = 'vertical'; // 'vertical' (stacked), 'horizontal' (side-by-side), 'front_only'
        this.antiTheftWatermark = 'FOR VERIFICATION ONLY';
        this.watermarkEnabled = true;
        this.filterMode = 'original'; // 'magic', 'bw', 'original'
        this.dpi = 300;
        this.sources = {};
        this.captureVersion = 0;
    }

    setTemplate(templateId) {
        if (this.templates[templateId]) {
            if (templateId !== this.selectedTemplate) this.reset();
            this.selectedTemplate = templateId;
        }
    }

    getCardDimensions() {
        return this.templates[this.selectedTemplate] || this.templates.nid;
    }

    reset() {
        this.captureVersion++;
        this.sources = {};
        this.frontCanvas = this.backCanvas = null;
        this.currentStep = 1;
    }

    setFrontImage(src, callback) { this.loadSide('front', src, callback); }
    setBackImage(src, callback) { this.loadSide('back', src, callback); }

    loadSide(side, src, callback) {
        const version = ++this.captureVersion;
        const img = new Image();
        const failed = () => { if (version === this.captureVersion) callback?.(null); };
        img.onerror = failed;
        img.onload = () => {
            if (version !== this.captureVersion) return;
            if (!img.naturalWidth || img.naturalWidth * img.naturalHeight > 16_000_000) return failed();
            this.sources[side] = img;
            this[side + 'Canvas'] = this.processCardImage(img);
            this.currentStep = side === 'front' && this.getCardDimensions().needsBack ? 2 : 3;
            callback?.(this[side + 'Canvas']);
        };
        img.src = src;
    }

    setFilter(mode) {
        this.filterMode = mode;
        for (const side of ['front', 'back']) {
            if (this.sources[side]) this[side + 'Canvas'] = this.processCardImage(this.sources[side]);
        }
    }

    processCardImage(img) {
        const { widthMm, heightMm } = this.getCardDimensions();
        const canvas = document.createElement('canvas');
        canvas.width = Math.round(widthMm * this.dpi / 25.4);
        canvas.height = Math.round(heightMm * this.dpi / 25.4);
        const ctx = canvas.getContext('2d');
        ctx.fillStyle = '#fff';
        ctx.fillRect(0, 0, canvas.width, canvas.height);
        const scale = Math.min(canvas.width / img.naturalWidth, canvas.height / img.naturalHeight);
        const w = img.naturalWidth * scale, h = img.naturalHeight * scale;
        ctx.drawImage(img, (canvas.width - w) / 2, (canvas.height - h) / 2, w, h);
        if (this.filterMode !== 'original') {
            const pixels = ctx.getImageData(0, 0, canvas.width, canvas.height);
            ImageProcessor.applyFilter(pixels, this.filterMode);
            ctx.putImageData(pixels, 0, 0);
        }
        return canvas;
    }

    getA4Layout() {
        const { widthMm: w, heightMm: h, needsBack } = this.getCardDimensions();
        const two = needsBack && this.layout !== 'front_only';
        if (!this.frontCanvas || (two && !this.backCanvas)) return { error: 'আগে প্রয়োজনীয় কার্ডের পাশগুলো যোগ করুন।' };
        const wide = two && this.layout === 'horizontal', gap = 12;
        const width = wide ? w * 2 + gap : w;
        const height = two && !wide ? h * 2 + gap : h;
        if (width > 198 || height > 285) return { error: 'এই লেআউটটি আসল মাপে A4-এ ফিট হয় না।' };
        const x = (210 - width) / 2, y = (297 - height) / 2;
        const sides = [{ x, y, card: this.frontCanvas, label: 'Front / সামনে' }];
        if (two) sides.push({ x: wide ? x + w + gap : x, y: wide ? y : y + h + gap,
            card: this.backCanvas, label: 'Back / পেছনে' });
        return { w, h, sides };
    }

    createA4Layer(layout, dpi, includeCards) {
        const canvas = document.createElement('canvas');
        canvas.width = Math.round(210 * dpi / 25.4);
        canvas.height = Math.round(297 * dpi / 25.4);
        const ctx = canvas.getContext('2d');
        const w = canvas.width, h = canvas.height;
        if (includeCards) {
            ctx.fillStyle = '#fff';
            ctx.fillRect(0, 0, w, h);
        }
        ctx.save();
        ctx.scale(w / 210, h / 297);
        // Canvas fonts use CSS pixels; the scaled drawing coordinate is a millimeter.
        ctx.font = '3px sans-serif';
        ctx.textAlign = 'center';
        ctx.fillStyle = '#334155';
        ctx.fillText('IDENTIFICATION DOCUMENT COPY / পরিচয়পত্র অনুলিপি', 105, 14);
        ctx.fillText('A4 • Print Actual Size / 100%', 105, 290);
        for (const side of layout.sides) {
            if (includeCards) ctx.drawImage(side.card, side.x, side.y, layout.w, layout.h);
            ctx.fillText(side.label, side.x + layout.w / 2, side.y - 2);
        }
        ctx.restore();
        if (this.watermarkEnabled && this.antiTheftWatermark.trim()) this.applyAntiTheftWatermark(ctx, w, h, dpi);
        return canvas;
    }

    generateA4Sheet() {
        const layout = this.getA4Layout();
        return layout.error ? null : this.createA4Layer(layout, this.dpi, true);
    }

    downloadA4PDF() {
        const layout = this.getA4Layout();
        if (layout.error) throw new Error(layout.error);
        const PDF = globalThis.jspdf?.jsPDF;
        if (!PDF) throw new Error('PDF টুল লোড হয়নি। অফলাইন প্যাক প্রস্তুত করে আবার চেষ্টা করুন।');
        const pdf = new PDF({ unit: 'mm', format: [210, 297], precision: 6, compress: true });
        pdf.viewerPreferences({ PrintScaling: 'None' });
        for (const { x, y, card } of layout.sides) {
            pdf.addImage(card.toDataURL('image/png'), 'PNG', x, y, layout.w, layout.h);
        }
        const overlay = this.createA4Layer(layout, 120, false);
        pdf.addImage(overlay.toDataURL('image/png'), 'PNG', 0, 0, 210, 297);
        pdf.save('CamLab_ID_Copy_A4.pdf');
    }

    /**
     * Draw authentic anti-counterfeit watermark across the cards
     */
    applyAntiTheftWatermark(ctx, a4W, a4H, dpi) {
        ctx.save();
        ctx.fillStyle = '#dc2626'; // Security Red
        ctx.globalAlpha = 0.22;
        const fontSize = Math.round(dpi * 0.065);
        ctx.font = `bold ${fontSize}px sans-serif`;
        ctx.textAlign = 'center';

        ctx.translate(a4W / 2, a4H / 2);
        ctx.rotate((-28 * Math.PI) / 180);

        const stepY = fontSize * 3.8;
        for (let y = -a4H; y < a4H; y += stepY) {
            ctx.fillText(this.antiTheftWatermark, 0, y);
        }

        ctx.restore();
    }
}
