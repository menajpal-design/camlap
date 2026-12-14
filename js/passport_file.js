/* Local passport image encoding; only processes canvases produced by Cam Lab. */
const PassportFile = (() => {
    const PNG = Uint8Array.of(137,80,78,71,13,10,26,10);
    const pngType = (data, offset) => String.fromCharCode(...data.subarray(offset, offset + 4));

    function crc32(bytes) {
        let crc = 0xffffffff;
        for (const b of bytes) {
            crc ^= b;
            for (let i = 0; i < 8; i++) crc = (crc >>> 1) ^ (crc & 1 ? 0xedb88320 : 0);
        }
        return (crc ^ 0xffffffff) >>> 0;
    }

    function pngDensity(bytes, dpi) {
        if (!PNG.every((b, i) => bytes[i] === b)) throw new Error('PNG তৈরি করা যায়নি।');
        const density = new Uint8Array(21);
        const densityView = new DataView(density.buffer);
        densityView.setUint32(0, 9);
        density.set([112,72,89,115], 4); // pHYs
        const ppm = Math.round(dpi / 0.0254);
        densityView.setUint32(8, ppm);
        densityView.setUint32(12, ppm);
        density[16] = 1; // meters
        densityView.setUint32(17, crc32(density.subarray(4, 17)));
        const parts = [bytes.subarray(0, 8)];
        const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
        let offset = 8, ended = false;
        while (offset + 12 <= bytes.length) {
            const length = view.getUint32(offset);
            const end = offset + 12 + length;
            if (end > bytes.length) break;
            const name = pngType(bytes, offset + 4);
            if (offset === 8 && (name !== 'IHDR' || length !== 13)) break;
            if (name !== 'pHYs') parts.push(bytes.subarray(offset, end));
            if (offset === 8) parts.push(density);
            if (name === 'IEND') { ended = length === 0 && end === bytes.length; break; }
            offset = end;
        }
        if (!ended) throw new Error('PNG তৈরি করা যায়নি।');
        return new Blob(parts, { type: 'image/png' });
    }

    function jpegDensity(bytes, dpi) {
        if (bytes[0] !== 0xff || bytes[1] !== 0xd8 || bytes[2] !== 0xff ||
            bytes.at(-2) !== 0xff || bytes.at(-1) !== 0xd9) throw new Error('JPEG তৈরি করা যায়নি।');
        // All supported browsers emit a first-segment JFIF marker for canvas JPEG.
        if (bytes.length >= 20 && bytes[3] === 0xe0 && bytes[4] === 0 && bytes[5] >= 16 &&
            pngType(bytes, 6) === 'JFIF' && bytes[10] === 0) {
            bytes[13] = 1; // inches
            bytes[14] = bytes[16] = dpi >>> 8;
            bytes[15] = bytes[17] = dpi & 255;
            return new Blob([bytes], { type: 'image/jpeg' });
        }
        // When no JFIF APP0 is present, insert a standard one after SOI.
        const segment = Uint8Array.of(0xff, 0xe0, 0, 16, 74, 70, 73, 70, 0, 1, 1, 1,
            dpi >>> 8, dpi & 255, dpi >>> 8, dpi & 255, 0, 0);
        return new Blob([bytes.subarray(0, 2), segment, bytes.subarray(2)], { type: 'image/jpeg' });
    }

    function encode(canvas, type, quality) {
        return new Promise((resolve, reject) => canvas.toBlob(blob => {
            if (blob?.type === type) resolve(blob);
            else reject(new Error('এই ফরম্যাটে ছবি তৈরি করা যায়নি।'));
        }, type, quality));
    }

    async function build(canvas, { format = 'png', dpi = 300, maxKiB = null } = {}) {
        if (!['png', 'jpg'].includes(format) || !Number.isInteger(dpi) || dpi < 72 || dpi > 600 ||
            (maxKiB != null && (!Number.isInteger(maxKiB) || maxKiB < 1 || maxKiB > 20480)))
            throw new Error('DPI বা ফাইল সাইজের সীমা ঠিক নয়।');
        if (!canvas?.width || !canvas.height || canvas.width * canvas.height > 12_000_000)
            throw new Error('এই মাপ ও DPI-তে সর্বোচ্চ ১.২ কোটি পিক্সেলের ছবি তৈরি করা যাবে।');
        const type = format === 'png' ? 'image/png' : 'image/jpeg';
        const max = maxKiB === null ? Infinity : maxKiB * 1024;
        const qualities = format === 'jpg' && max < Infinity
            ? [.96, .88, .80, .72, .64, .55, .45, .35, .25] : [.96];
        for (const quality of qualities) {
            const raw = await encode(canvas, type, quality);
            if (raw.size > 32 * 1024 * 1024) throw new Error('তৈরি ফাইলটি ৩২ MiB সীমার বেশি।');
            const bytes = new Uint8Array(await raw.arrayBuffer());
            const file = format === 'png' ? pngDensity(bytes, dpi) : jpegDensity(bytes, dpi);
            if (file.size <= max) return file;
        }
        throw new Error(format === 'png'
            ? 'PNG ফাইল সীমার মধ্যে ধরেনি। JPEG বাছুন অথবা সীমা বাড়ান।'
            : 'এই মাপ ও DPI-তে JPEG সীমার মধ্যে ধরেনি। DPI কমান অথবা সীমা বাড়ান।');
    }

    function download(file, name) {
        const link = document.createElement('a');
        const url = URL.createObjectURL(file);
        try {
            link.href = url;
            link.download = name;
            document.body.append(link);
            link.click();
        } finally {
            link.remove();
            window.setTimeout(() => URL.revokeObjectURL(url), 5000);
        }
    }

    return Object.freeze({ build, download });
})();
