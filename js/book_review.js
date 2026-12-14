/* Local single-spread review. The source stays immutable while editing. */
'use strict';
(() => {
    const dialog = document.getElementById('camlab-book-review');
    const byId = suffix => document.getElementById('book-review-' + suffix);
    const fileInput = byId('file'), preview = byId('preview'), split = byId('split'), gutter = byId('gutter');
    const status = byId('status'), save = byId('save');
    let job = null;

    function clear() {
        if (job?.url) URL.revokeObjectURL(job.url);
        job = null;
        preview.width = preview.height = 0;
        fileInput.value = '';
        save.disabled = true;
    }
    function close() { clear(); dialog.close(); }
    dialog.addEventListener('cancel', event => { event.preventDefault(); close(); });
    byId('cancel').addEventListener('click', close);
    byId('camera').addEventListener('click', () => {
        const camera = job?.camera;
        close();
        camera?.();
    });

    function bounds(width) {
        const mid = Number(split.value) / 100, half = Number(gutter.value) / 200;
        if (!Number.isFinite(mid) || !Number.isFinite(half) || mid - half <= 0 || mid + half >= 1) return null;
        const left = Math.round(width * (mid - half)), right = Math.round(width * (mid + half));
        return left > 0 && right < width ? { left, right } : null;
    }

    function draw() {
        byId('split-value').textContent = split.value + '%';
        byId('gutter-value').textContent = gutter.value + '%';
        const img = job?.image;
        if (!img) return;
        const scale = Math.min(1, 960 / Math.max(img.naturalWidth, img.naturalHeight));
        preview.width = Math.round(img.naturalWidth * scale);
        preview.height = Math.round(img.naturalHeight * scale);
        const ctx = preview.getContext('2d');
        ctx.drawImage(img, 0, 0, preview.width, preview.height);
        const cut = bounds(img.naturalWidth);
        save.disabled = !cut;
        if (!cut) return;
        const x1 = cut.left * preview.width / img.naturalWidth, x2 = cut.right * preview.width / img.naturalWidth;
        ctx.fillStyle = 'rgba(244,63,94,0.38)';
        ctx.fillRect(x1, 0, x2 - x1, preview.height);
        ctx.fillStyle = '#f43f5e';
        ctx.fillRect(x1 - 1, 0, 2, preview.height);
        ctx.fillRect(x2 - 1, 0, 2, preview.height);
        status.textContent = `বাম: ${cut.left} px • ডান: ${img.naturalWidth - cut.right} px`;
    }
    split.addEventListener('input', draw);
    gutter.addEventListener('input', draw);

    function load(source, url = null) {
        const current = job;
        if (!current) return;
        if (current.url) URL.revokeObjectURL(current.url);
        current.url = url;
        current.image = null;
        preview.width = preview.height = 0;
        save.disabled = true;
        status.textContent = 'ছবি খোলা হচ্ছে…';
        const img = new Image();
        current.pending = img;
        const fresh = () => job === current && current.pending === img;
        const fail = () => { if (fresh()) status.textContent = 'ছবি খোলা যায়নি। সর্বোচ্চ ১২ মেগাপিক্সেলের ছবি বাছুন।'; };
        img.onerror = fail;
        img.onload = () => {
            if (!fresh()) return;
            if (img.naturalWidth < 80 || img.naturalHeight < 40 ||
                Math.max(img.naturalWidth, img.naturalHeight) > 8192 ||
                img.naturalWidth * img.naturalHeight > 12_000_000) return fail();
            current.image = img;
            draw();
        };
        img.src = source;
    }
    fileInput.addEventListener('change', () => {
        const file = fileInput.files[0];
        if (!file || !job) return;
        fileInput.value = '';
        if (file.size > 15 * 1024 * 1024) {
            status.textContent = '১৫ MiB-এর বেশি ছবি এখানে খোলা যায় না।';
            return;
        }
        const local = URL.createObjectURL(file);
        load(local, local);
    });

    save.addEventListener('click', () => {
        const current = job, img = current?.image;
        const cut = img && bounds(img.naturalWidth);
        if (!cut) return;
        save.disabled = true;
        try {
            const canvas = document.createElement('canvas');
            const pages = [[0, cut.left], [cut.right, img.naturalWidth - cut.right]].map(([x, width]) => {
                canvas.width = width;
                canvas.height = img.naturalHeight;
                const ctx = canvas.getContext('2d', { alpha: false });
                ctx.fillStyle = 'white';
                ctx.fillRect(0, 0, width, canvas.height);
                ctx.drawImage(img, x, 0, width, canvas.height, 0, 0, width, canvas.height);
                return canvas.toDataURL('image/jpeg', 0.95);
            });
            canvas.width = canvas.height = 0;
            if (pages.some(page => !page.startsWith('data:image/jpeg;base64,')) ||
                pages[0].length + pages[1].length > 24 * 1024 * 1024) throw new Error('Encoding limit');
            if (current.save(pages)) close();
            else { status.textContent = 'ডকুমেন্ট বদলেছে। কোনো পেজ যোগ হয়নি।'; save.disabled = false; }
        } catch {
            status.textContent = 'পাতা তৈরি করা যায়নি। ছোট ছবি দিয়ে আবার চেষ্টা করুন।';
            save.disabled = false;
        }
    });

    globalThis.CamLabBookReview = {
        open(source, callbacks) {
            clear();
            job = { ...callbacks };
            split.value = 50;
            gutter.value = 0;
            status.textContent = 'ছবি বাছুন বা ক্যামেরা খুলুন।';
            draw();
            if (!dialog.open) dialog.showModal();
            if (source) load(source);
        }
    };
})();
