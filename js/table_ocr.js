/* Proof of one upright, fully ruled grid in the user-provided close crop. */
'use strict';
(() => {
    const LIMIT = 60;
    const byId = name => document.getElementById('camlab-table-' + name);
    const dialog = byId('ocr'), fileInput = byId('file'), status = byId('status');
    const review = byId('review'), download = byId('xlsx');
    let work = null, fields = [];

    function detectGrid(luma, width, height) {
        const hist = new Uint32Array(256);
        for (const pixel of luma) hist[pixel]++;
        let white = 0, remaining = Math.ceil(luma.length * .85);
        while (white < 255 && (remaining -= hist[white]) > 0) white++;
        if (white < 145) return null;
        const threshold = Math.max(70, Math.min(160, white - 64));
        const tight = horizontal => {
            const along = horizontal ? width : height, across = horizontal ? height : width;
            const at = (fixed, moving) => luma[horizontal ? fixed * width + moving : moving * width + fixed];
            const minimum = Math.floor(along * .62);
            const candidates = [];
            let group = null;
            const endGroup = () => {
                if (group && group.last - group.first <= 18) candidates.push(group);
                group = null;
            };
            for (let fixed = 0; fixed < across; fixed++) {
                let run = 0, best = 0, from = 0, to = 0;
                for (let moving = 0; moving < along; moving++) {
                    if (at(fixed, moving) <= threshold) {
                        if (++run > best) {
                            best = run;
                            from = moving - run + 1;
                            to = moving;
                        }
                    } else run = 0;
                }
                if (best < minimum) endGroup();
                else {
                    if (group && (Math.abs(group.from - from) > 4 || Math.abs(group.to - to) > 4)) endGroup();
                    if (group) group.last = fixed;
                    else group = { first: fixed, last: fixed, from, to };
                }
            }
            endGroup();
            return candidates;
        };
        const rows = tight(true), cols = tight(false);
        if (rows.length < 3 || cols.length < 3 || rows.length > 16 || cols.length > 13 ||
            (rows.length - 1) * (cols.length - 1) > LIMIT) return null;

        // Every line must reach both opposite outer rules. Refuse extra long
        // rulings, more than one table, skew, broken borders and nested grids.
        const spans = (lines, edge) => lines.every(line =>
            line.from >= edge[0].first - 3 && line.from <= edge[0].last + 1 &&
            line.to >= edge.at(-1).first - 1 && line.to <= edge.at(-1).last + 3);
        if (!spans(rows, cols) || !spans(cols, rows)) return null;
        const divider = (x, y, w, h, horizontal) => {
            const n = horizontal ? w : h, m = horizontal ? h : w;
            for (let fixed = 0; fixed < m; fixed++) {
                let longest = 0, run = 0;
                for (let v = 0; v < n; v++) {
                    const index = horizontal ? (y + fixed) * width + x + v : (y + v) * width + x + fixed;
                    if (luma[index] <= threshold) longest = Math.max(longest, ++run);
                    else run = 0;
                }
                if (longest >= n * .87) return true;
            }
            return false;
        };
        const cells = [];
        for (let row = 0; row < rows.length - 1; row++) for (let col = 0; col < cols.length - 1; col++) {
            const x = cols[col].last + 3, y = rows[row].last + 3;
            const w = cols[col + 1].first - 2 - x, h = rows[row + 1].first - 2 - y;
            if (w < 24 || h < 18 || divider(x, y, w, h, true) || divider(x, y, w, h, false)) return null;
            let ink = 0;
            const inkThreshold = Math.min(212, white - 27);
            for (let yy = y; yy < y + h; yy++) for (let xx = x; xx < x + w; xx++) {
                if (luma[yy * width + xx] <= inkThreshold) ink++;
            }
            cells.push({ row, col, x, y, w, h, hasInk: ink >= 3 });
        }
        return { rows: rows.length - 1, cols: cols.length - 1, cells };
    }

    // Reject excessive decoded dimensions before handing the compressed input
    // to the browser decoder. JPEGs with >128 KiB of metadata before SOF are
    // outside this deliberately small local crop path.
    async function dimensions(file) {
        const data = new DataView(await file.slice(0, 131072).arrayBuffer());
        const png = [137, 80, 78, 71, 13, 10, 26, 10];
        if (data.byteLength >= 24 && png.every((value, i) => data.getUint8(i) === value)) {
            if (data.getUint32(8) !== 13 || data.getUint32(12) !== 0x49484452) throw new Error('SOURCE');
            return [data.getUint32(16), data.getUint32(20)];
        }
        if (data.byteLength < 4 || data.getUint16(0) !== 0xffd8) throw new Error('SOURCE');
        let pos = 2;
        while (pos + 4 < data.byteLength && data.getUint8(pos) === 255) {
            while (pos < data.byteLength && data.getUint8(pos) === 255) pos++;
            if (pos + 3 >= data.byteLength) break;
            const marker = data.getUint8(pos++), length = data.getUint16(pos);
            if (length < 2 || pos + length > data.byteLength || marker === 0xda || marker === 0xd9) break;
            if ([0xc0, 0xc1, 0xc2].includes(marker) && length >= 8) {
                return [data.getUint16(pos + 5), data.getUint16(pos + 3)];
            }
            pos += length;
        }
        throw new Error('SOURCE');
    }

    function validSize(width, height) {
        return Math.max(width, height) <= 2200 && Math.min(width, height) >= 72 && width * height <= 4_000_000;
    }

    function stop() {
        if (work) {
            clearTimeout(work.timer);
            work.controller.abort(new DOMException('Table OCR cancelled', 'AbortError'));
            work = null;
        }
    }

    function clearReview() {
        stop();
        review.replaceChildren();
        fields = [];
        download.disabled = true;
    }

    function buildReview(rows) {
        const table = document.createElement('table');
        const body = table.createTBody();
        fields = rows.map((row, ri) => {
            const tr = body.insertRow();
            return row.map((value, ci) => {
                const td = tr.insertCell();
                const input = document.createElement('textarea');
                input.value = value;
                input.rows = 2;
                input.cols = 13;
                input.maxLength = 2000;
                input.className = 'cs-input-clean';
                input.setAttribute('aria-label', `সেল ${String.fromCharCode(65 + ci)}${ri + 1}`);
                td.append(input);
                return input;
            });
        });
        review.append(table);
        download.disabled = false;
        status.textContent = `${rows.length} × ${rows[0].length} সেল। OCR ভুল হতে পারে; Excel নামানোর আগে সেলগুলো যাচাই ও সম্পাদনা করুন।`;
    }

    async function process(file) {
        clearReview();
        if (!file) return;
        if (file.size > 8 * 1024 * 1024) { status.textContent = 'সর্বোচ্চ ৮ MiB-এর PNG বা JPEG দিন।'; return; }
        const current = { controller: new AbortController() };
        const signal = current.controller.signal;
        work = current;
        current.timer = setTimeout(() => current.controller.abort(new Error('TIME')), 90000);
        const active = () => dialog.open && work === current;
        const source = document.createElement('canvas');
        let image;
        try {
            status.textContent = 'আঁকা সীমানা যাচাই হচ্ছে…';
            const [declaredW, declaredH] = await dimensions(file);
            signal.throwIfAborted();
            if (!validSize(declaredW, declaredH)) throw new Error('SIZE');
            image = await createImageBitmap(file);
            signal.throwIfAborted();
            const {width, height} = image;
            const matchesHeader = (width === declaredW && height === declaredH) || (width === declaredH && height === declaredW);
            if (!matchesHeader || width < 96 || !validSize(width, height)) throw new Error('SIZE');
            source.width = width;
            source.height = height;
            const ctx = source.getContext('2d', { willReadFrequently: true });
            ctx.fillStyle = '#fff';
            ctx.fillRect(0, 0, width, height);
            ctx.drawImage(image, 0, 0);
            image.close();
            image = null;
            const rgba = ctx.getImageData(0, 0, width, height).data;
            const luma = new Uint8Array(width * height);
            for (let i = 0, j = 0; j < luma.length; i += 4, j++) luma[j] = (77 * rgba[i] + 150 * rgba[i + 1] + 29 * rgba[i + 2]) >> 8;
            const grid = detectGrid(luma, width, height);
            if (!grid) throw new Error('GRID');
            const nonblank = grid.cells.filter(cell => cell.hasInk);
            if (!nonblank.length) throw new Error('EMPTY');
            const factories = nonblank.map(({ x, y, w, h }) => () => {
                const canvas = document.createElement('canvas');
                const zoom = h < 60 ? 2 : 1, pad = 16;
                canvas.width = w * zoom + pad * 2;
                canvas.height = h * zoom + pad * 2;
                const ctx = canvas.getContext('2d');
                ctx.fillStyle = '#fff';
                ctx.fillRect(0, 0, canvas.width, canvas.height);
                ctx.drawImage(source, x, y, w, h, pad, pad, w * zoom, h * zoom);
                return canvas;
            });
            status.textContent = 'অফলাইনে বাংলা ও ইংরেজি সেল পড়া হচ্ছে…';
            const recognized = await new OCREngine().recognizeCells(factories, signal, ({ status: state, pageIndex }) => {
                if (active() && state === 'recognizing') status.textContent = `সেল পড়া হচ্ছে… ${pageIndex + 1}/${nonblank.length}`;
            });
            if (!active()) return;
            const rows = Array.from({length: grid.rows}, () => Array(grid.cols).fill(''));
            for (const [i, cell] of nonblank.entries()) {
                const { text, confidence } = recognized[i];
                if (!text || text.length > 2000 || !Number.isFinite(confidence) || confidence < 30) {
                    status.textContent = `সেল ${String.fromCharCode(65 + cell.col)}${cell.row + 1} পরিষ্কার পড়া যায়নি। ভালো ছবি দিন; অনুমান করে পূরণ করা হয়নি।`;
                    return;
                }
                rows[cell.row][cell.col] = text;
            }
            buildReview(rows);
        } catch (error) {
            if (active()) status.textContent = ({
                SOURCE: 'PNG বা JPEG ছবিটি খোলা যায়নি।',
                SIZE: 'টেবিলের ছবিটি সীমার বাইরে। সর্বোচ্চ ২২০০ পিক্সেল প্রতি দিক ও ৪ মেগাপিক্সেল দিন।',
                GRID: 'সম্পূর্ণ সোজা টেবিলের রেখা পাওয়া যায়নি। জোড়া সেল, রেখাহীন বা বাঁকা টেবিল সমর্থিত নয়।',
                EMPTY: 'টেবিলে পড়ার মতো লেখা নেই।',
                TIME: 'টেবিল পড়ার সময়সীমা শেষ। ছোট টেবিল দিয়ে চেষ্টা করুন।'
            })[error.message] || 'টেবিল পড়া যায়নি। ছবিটি ও অফলাইন OCR প্যাক পরীক্ষা করুন।';
        } finally {
            clearTimeout(current.timer);
            image?.close();
            source.width = source.height = 0;
            if (work === current) work = null;
        }
    }

    fileInput.addEventListener('change', () => {
        const file = fileInput.files[0];
        fileInput.value = '';
        void process(file);
    });
    byId('close').addEventListener('click', () => { clearReview(); dialog.close(); });
    dialog.addEventListener('cancel', clearReview);
    download.addEventListener('click', () => {
        if (!fields.length) return;
        try {
            const office = globalThis.CamLabOfficeExporter;
            const parts = office.excelRows(fields.map(row => row.map(field => field.value)));
            const url = URL.createObjectURL(new Blob(parts, { type: office.mime.xlsx }));
            const link = document.createElement('a');
            link.href = url;
            link.download = 'CamLab_Ruled_Table.xlsx';
            link.click();
            setTimeout(() => URL.revokeObjectURL(url), 10000);
        } catch {
            status.textContent = 'Excel ফাইল তৈরি হয়নি।';
        }
    });

    function open() {
        clearReview();
        status.textContent = 'ছবি বাছুন।';
        if (!dialog.open) dialog.showModal();
    }
    byId('open').addEventListener('click', open);
    globalThis.CamLabTableOcr = Object.freeze({ open });
})();
