/* Session-owned serial jobs. Running callbacks may finish after cancellation,
 * but only an active session may publish their result. */
class CamLabMediaQueue {
    constructor(limit = 12) {
        this.limit = limit;
        this.controller = new AbortController();
        this.pending = 0;
        this.tail = Promise.resolve();
    }
    get signal() { return this.controller.signal; }
    cancel() { this.controller.abort(); }
    add(work) {
        if (this.signal.aborted || this.pending >= this.limit) return null;
        this.pending++;
        const job = this.tail.then(() => {
            this.signal.throwIfAborted();
            return work(this.signal);
        }).finally(() => { this.pending--; });
        this.tail = job.catch(() => {});
        return job;
    }
}

const CAMLAB_BATCH_LIMIT = 50;
const CAMLAB_INPUT_BYTES = 25 * 1024 * 1024;
const CAMLAB_BATCH_INPUT_BYTES = 160 * 1024 * 1024;
const CAMLAB_BATCH_OUTPUT_CHARS = 48 * 1024 * 1024;
const CAMLAB_MAX_INPUT_PIXELS = 30 * 1024 * 1024;

function camlabReadImageFile(file, signal) {
    signal.throwIfAborted();
    if (!file.type.startsWith('image/') || file.size === 0 || file.size > CAMLAB_INPUT_BYTES) {
        return Promise.reject(new Error('Unreadable or oversized image input'));
    }
    return new Promise((resolve, reject) => {
        const reader = new FileReader();
        const cleanup = () => signal.removeEventListener('abort', abort);
        const abort = () => {
            cleanup();
            if (reader.readyState === FileReader.LOADING) reader.abort();
            reject(signal.reason);
        };
        reader.onload = () => { cleanup(); resolve(reader.result); };
        reader.onerror = () => { cleanup(); reject(reader.error); };
        reader.onabort = () => { cleanup(); reject(signal.reason || new DOMException('Aborted', 'AbortError')); };
        signal.addEventListener('abort', abort, { once: true });
        try { reader.readAsDataURL(file); }
        catch (error) { cleanup(); reject(error); }
    });
}

function camlabProcessMedia(engine, source, mode, signal, corners) {
    signal.throwIfAborted();
    return new Promise((resolve, reject) => {
        const item = new AbortController();
        let settled = false;
        const finish = (error, pages) => {
            if (settled) return;
            settled = true;
            clearTimeout(timer);
            signal.removeEventListener('abort', abort);
            if (error) {
                item.abort(error);
                reject(error);
            } else resolve(pages);
        };
        const abort = () => finish(signal.reason || new DOMException('Aborted', 'AbortError'));
        const timer = setTimeout(() => finish(new Error('Page processing timed out')), 30000);
        signal.addEventListener('abort', abort, { once: true });
        const output = (...canvases) => {
            if (settled || signal.aborted) return;
            try {
                const expected = mode === 'book' ? 2 : 1;
                if (canvases.length !== expected || canvases.some(c => !c?.width || !c?.height)) {
                    return finish(new Error('No valid processed page'));
                }
                const pages = canvases.map(c => c.toDataURL('image/jpeg', 0.92));
                if (pages.some(page => !page.startsWith('data:image/jpeg;base64,'))) {
                    return finish(new Error('Could not encode processed image'));
                }
                finish(null, pages);
            } catch (error) { finish(error); }
        };
        try {
            (mode === 'book' ? engine.splitBookPages : engine.autoProcessAndCropImage).call(
                engine, source, output, corners, { signal: item.signal, strict: true });
        } catch (error) { finish(error); }
    });
}


function camlabValidateImage(source, signal) {
    signal.throwIfAborted();
    return new Promise((resolve, reject) => {
        const img = new Image();
        const cleanup = () => signal.removeEventListener('abort', abort);
        const abort = () => { cleanup(); reject(signal.reason); };
        signal.addEventListener('abort', abort, { once: true });
        img.onload = () => {
            cleanup();
            if (!img.width || !img.height || img.width * img.height > CAMLAB_MAX_INPUT_PIXELS) {
                reject(new Error('Image dimension limit'));
            } else resolve();
        };
        img.onerror = () => { cleanup(); reject(new Error('Cannot decode image')); };
        img.src = source;
    });
}
