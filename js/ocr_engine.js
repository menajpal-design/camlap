/**
 * Cam Lab web OCR. Recognition runs in a browser worker; document images are
 * never sent to a server. The worker/runtime/language packs may need an initial
 * download. A missing worker is an error, not a made-up OCR result.
 */
class OCREngine {
    async recognizePages(canvases, lang = 'ben+eng', onProgress = null) {
        const results = await this._recognizePages(canvases, lang, onProgress, false);
        return results.map(result => result.text);
    }

    async recognizeStructuredPages(canvases, lang = 'ben+eng', onProgress = null) {
        return this._recognizePages(canvases, lang, onProgress, true);
    }

    async recognizeCells(canvases, signal, onProgress) {
        return this._recognizePages(canvases, 'ben+eng', onProgress, false, signal);
    }

    async _recognizePages(canvases, lang, onProgress, layout, cellSignal = null) {
        cellSignal?.throwIfAborted();
        if (!canvases.length) return [];
        if (typeof Tesseract === 'undefined') {
            throw new Error('OCR runtime unavailable');
        }

        let worker;
        let startupTimer;
        let abandonStartup = false;
        let rejectStartup;
        const startupFailed = new Promise((_, reject) => { rejectStartup = reject; });
        let pageIndex = 0;
        const aborted = () => rejectStartup(cellSignal.reason);
        cellSignal?.addEventListener('abort', aborted, { once: true });
        try {
            onProgress?.({ status: 'initializing', progress: 0, pageIndex: 0 });
            const offlineRuntime = globalThis.CamLabOffline?.ocrPaths() || {};
            const startup = Tesseract.createWorker(lang, 1, {
                ...offlineRuntime,
                logger(message) {
                    if (message.status !== 'recognizing text') return;
                    onProgress?.({
                        status: 'recognizing',
                        pageIndex,
                        progress: (pageIndex + message.progress) / canvases.length
                    });
                },
                // Tesseract 5 can leave startup pending after a language error.
                errorHandler(error) {
                    if (!worker) rejectStartup(new Error(String(error)));
                }
            }).then(async ready => {
                if (abandonStartup) {
                    await ready.terminate();
                    return null;
                }
                return ready;
            });
            startupTimer = setTimeout(() => rejectStartup(new Error('OCR startup timed out')), 60000);
            worker = await Promise.race([startup, startupFailed]);
            clearTimeout(startupTimer);

            // Automatic layout segmentation, not the default single text block.
            if (layout) await worker.setParameters({ tessedit_pageseg_mode: '3' });
            if (cellSignal) await Promise.race([worker.setParameters({ tessedit_pageseg_mode: '6' }), startupFailed]);
            const pages = [];
            for (pageIndex = 0; pageIndex < canvases.length; pageIndex++) {
                cellSignal?.throwIfAborted();
                const entry = canvases[pageIndex];
                const canvas = typeof entry === 'function' ? await entry() : entry;
                try {
                    const { data } = layout
                        ? await worker.recognize(canvas, {}, { text: true, hocr: true })
                        : await Promise.race([worker.recognize(canvas), startupFailed]);
                    const text = (data.text || '').trim();
                    pages.push({ text, confidence: data.confidence, paragraphs: layout ? OCREngine.readParagraphs(data.hocr, text) : null });
                } finally {
                    // Factory-created canvases belong to this worker job; release one before decoding the next.
                    if (typeof entry === 'function') canvas.width = canvas.height = 0;
                }
            }
            onProgress?.({ status: 'done', progress: 1, pageIndex: canvases.length - 1 });
            return pages;
        } finally {
            clearTimeout(startupTimer);
            cellSignal?.removeEventListener('abort', aborted);
            abandonStartup = true;
            if (worker) await worker.terminate();
        }
    }

    async recognizeText(canvas, lang = 'ben+eng', onProgress = null) {
        return (await this.recognizePages([canvas], lang, onProgress))[0];
    }

    static readParagraphs(hocr, text) {
        if (!text || typeof hocr !== 'string' || !hocr) return null;
        // Parse as XML (no active HTML, no resource loads). The runtime returns a
        // fragment, so wrap it and consume only recognized OCR lines and words.
        const xml = new DOMParser().parseFromString('<scan>' + hocr + '</scan>', 'application/xml');
        if (xml.querySelector('parsererror')) return null;
        const paragraphs = Array.from(xml.querySelectorAll('.ocr_par'), paragraph =>
            Array.from(paragraph.querySelectorAll('.ocr_line, .ocr_header, .ocr_textfloat, .ocr_caption'), line =>
                Array.from(line.querySelectorAll('.ocrx_word'), word => word.textContent.trim())
                    .filter(Boolean).join(' ')
            ).filter(Boolean)
        ).filter(lines => lines.length);
        const normalize = value => value.replace(/\s+/gu, ' ').trim();
        // Refuse layout if hOCR omitted any recognized words or disagrees with
        // the engine's text order. Fall back to the complete literal OCR text.
        return paragraphs.length && normalize(paragraphs.flat().join(' ')) === normalize(text) ? paragraphs : null;
    }

    static isRecognizedText(value) {
        // Older builds persisted a simulated status message as OCR.
        return typeof value === 'string' && Boolean(value.trim())
            && !value.trimStart().startsWith('[CAMLAB OCR ফলাফল]');
    }
}
