'use strict';

importScripts('document_whitening.js', 'image_processor.js');

const MAX_BYTES = 25 * 1024 * 1024;
const MAX_PIXELS = 12_500_000;
const MAX_EDGE = 8192;
const HEADER_BYTES = 512 * 1024;
const FILTERS = new Set(['original', 'magic', 'paper_soft']);

function dimensionsAllowed(width, height) {
    return width > 0 && height > 0 && width <= MAX_EDGE && height <= MAX_EDGE
        && width * height <= MAX_PIXELS;
}

function preflight(bytes) {
    const data = new DataView(bytes);
    const pngMagic = [137,80,78,71,13,10,26,10];
    const isPng = data.byteLength >= 24 && pngMagic.every((v, i) => data.getUint8(i) === v);
    if (isPng) {
        if (data.getUint32(8) !== 13 || data.getUint32(12) !== 0x49484452) return null; // IHDR
        const width = data.getUint32(16), height = data.getUint32(20);
        if (!dimensionsAllowed(width,height)) throw new Error('dimensions');
        for (let at = 8; at + 8 <= data.byteLength;) {
            const length = data.getUint32(at), type = data.getUint32(at + 4);
            if (type === 0x6163544c) throw new Error('animated'); // acTL precedes IDAT
            if (type === 0x49444154) return { width, height, format:'image/png' }; // IDAT
            if (length > data.byteLength - at - 12) return null;
            at += length + 12;
        }
        return null;
    }
    if (data.byteLength < 4 || data.getUint16(0) !== 0xffd8) return null;
    // Validate dimensions before decode allocation. JPEG metadata is bounded;
    // reject JPEGs whose SOF is not reachable through this finite prefix.
    for (let at = 2; at < data.byteLength;) {
        if (data.getUint8(at++) !== 0xff) return null;
        while (at < data.byteLength && data.getUint8(at) === 0xff) at++;
        if (at >= data.byteLength) break;
        const marker = data.getUint8(at++);
        if (marker === 0xd9 || marker === 0xda) break;
        if (marker === 0x01 || (marker >= 0xd0 && marker <= 0xd7)) continue;
        if (at + 2 > data.byteLength) return null;
        const segment = data.getUint16(at);
        if (segment < 2 || segment > data.byteLength - at) return null;
        if ([0xc0,0xc1,0xc2,0xc3,0xc5,0xc6,0xc7,0xc9,0xca,0xcb,0xcd,0xce,0xcf].includes(marker)) {
            if (segment < 8) return null;
            const height = data.getUint16(at + 3), width = data.getUint16(at + 5);
            return { width, height, format:'image/jpeg' };
        }
        at += segment;
    }
    return null;
}

self.onmessage = async ({ data }) => {
    let bitmap;
    let canvas;
    try {
        const { file, filter } = data;
        if (!(file instanceof Blob) || !file.size || file.size > MAX_BYTES) throw new Error('size');
        if (!FILTERS.has(filter)) throw new Error('format');
        if (typeof OffscreenCanvas === 'undefined' || typeof createImageBitmap === 'undefined') throw new Error('unsupported');
        const header = preflight(await file.slice(0, HEADER_BYTES).arrayBuffer());
        if (!header) throw new Error('format');
        if (!dimensionsAllowed(header.width, header.height)) throw new Error('dimensions');
        // Preserve displayed JPEG EXIF orientation, and never request resizing.
        // Correct the Blob's MIME without changing its input bytes.
        const source = file.type === header.format ? file : file.slice(0, file.size, header.format);
        bitmap = await createImageBitmap(source, { imageOrientation:'from-image' });
        const { width, height } = bitmap;
        const same = width === header.width && height === header.height;
        const swapped = width === header.height && height === header.width;
        if (!dimensionsAllowed(width,height) || !(same || swapped)) throw new Error('dimensions');

        canvas = new OffscreenCanvas(width, height);
        const ctx = canvas.getContext('2d', { alpha:true, willReadFrequently:filter !== 'original' });
        if (!ctx) throw new Error('unsupported');
        ctx.drawImage(bitmap, 0, 0);
        bitmap.close();
        bitmap = null;
        if (filter !== 'original') {
            const pixels = ctx.getImageData(0, 0, width, height);
            ImageProcessor.applyFilter(pixels, filter);
            ctx.putImageData(pixels, 0, 0);
        }

        const blob = await canvas.convertToBlob({ type:'image/png' });
        if (!blob.size || blob.type !== 'image/png') throw new Error('encode');
        self.postMessage({ blob, width, height });
    } catch (error) {
        self.postMessage({ error: ['size','format','animated','dimensions','unsupported','encode']
            .includes(error?.message) ? error.message : 'decode' });
    } finally {
        bitmap?.close();
        if (canvas) { canvas.width = 1; canvas.height = 1; }
    }
};
