/**
 * Cam Lab web OCR. Recognition runs in a browser worker; document images are
 * never sent to a server. The worker/runtime/language packs may need an initial
 * download. A missing worker is an error, not a made-up OCR result.
 */
class OCREngine {
    async recognizePages(canvases, lang = 'ben+eng', onProgress = null) {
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

            const texts = [];
            for (pageIndex = 0; pageIndex < canvases.length; pageIndex++) {
                const result = await worker.recognize(canvases[pageIndex]);
                texts.push((result.data.text || '').trim());
            }
            onProgress?.({ status: 'done', progress: 1, pageIndex: canvases.length - 1 });
            return texts;
        } finally {
            clearTimeout(startupTimer);
            abandonStartup = true;
            if (worker) await worker.terminate();
        }
    }

    async recognizeText(canvas, lang = 'ben+eng', onProgress = null) {
        return (await this.recognizePages([canvas], lang, onProgress))[0];
    }

    static isRecognizedText(value) {
        // Older builds persisted a simulated status message as OCR.
        return typeof value === 'string' && Boolean(value.trim())
            && !value.trimStart().startsWith('[CAMLAB OCR ফলাফল]');
    }
}
