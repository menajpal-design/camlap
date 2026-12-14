/* A non-destructive paper-cleanup preview for an existing local scan. */
const CamLabPaperCleanup = (() => {
    const MAX_PIXELS = 12_000_000;
    const MAX_EDGE = 8192;
    const isLocalImage = value => typeof value === 'string' &&
        /^data:image\/(?:jpeg|png|webp|gif|bmp|avif);base64,/i.test(value);

    function initDialog() {
        const el = document.createElement('dialog');
        el.id = 'camlab-paper-cleanup';
        el.className = 'camlab-paper-cleanup';
        el.setAttribute('aria-labelledby', 'camlab-paper-cleanup-title');
        el.innerHTML = `
            <form method="dialog" class="camlab-paper-cleanup-form">
                <h2 id="camlab-paper-cleanup-title">পেজের ছায়া কমান</h2>
                <p>প্রিভিউ দেখে আলাদা PNG কপি নামান। লাইব্রেরির আসল পেজ বদলাবে না।</p>
                <div class="camlab-paper-cleanup-controls">
                    <label>পেজ <select id="camlab-paper-cleanup-page"></select></label>
                    <label>প্রিভিউ
                        <select id="camlab-paper-cleanup-mode">
                            <option value="magic">Magic Color</option>
                            <option value="paper_soft">Soft Paper</option>
                            <option value="original">বর্তমান পেজ (পরিবর্তন ছাড়া)</option>
                        </select>
                    </label>
                </div>
                <p id="camlab-paper-cleanup-status" role="status"></p>
                <canvas aria-label="পেজের প্রিভিউ" hidden></canvas>
                <div class="camlab-paper-cleanup-controls">
                    <button type="submit" class="cs-icon-btn">বন্ধ করুন</button>
                    <button type="button" class="cs-icon-btn" id="camlab-paper-cleanup-download" disabled>PNG কপি নামান</button>
                </div>
            </form>`;
        document.body.append(el);
        return el;
    }

    function open(doc, initialPage = 0) {
        if (!doc?.pages?.length || !window.HTMLDialogElement) return false;
        document.getElementById('camlab-paper-cleanup')?.close();
        // Copy only the URL list, not decoded bitmaps or library records.
        const pages = doc.pages.slice();
        const el = initDialog();
        const page = el.querySelector('#camlab-paper-cleanup-page');
        const mode = el.querySelector('#camlab-paper-cleanup-mode');
        const status = el.querySelector('#camlab-paper-cleanup-status');
        const save = el.querySelector('#camlab-paper-cleanup-download');
        const canvas = el.querySelector('canvas');
        const ctx = canvas.getContext('2d', {willReadFrequently: true});
        const safePage = (Number.isInteger(initialPage) && initialPage >= 0 && initialPage < pages.length) ? initialPage : 0;
        for (let i = 0; i < pages.length; i++) page.add(new Option(String(i + 1), String(i)));
        page.value = String(safePage);
        let version = 0;

        async function render() {
            const token = ++version;
            const index = Number(page.value);
            const selected = mode.value;
            const stillCurrent = () => el.open && token === version;
            status.textContent = 'পেজ তৈরি হচ্ছে…';
            save.disabled = true;
            canvas.hidden = true;
            try {
                if (!ctx || !isLocalImage(pages[index])) throw new Error('No supported local raster page');
                const image = new Image();
                image.src = pages[index];
                await image.decode();
                if (!stillCurrent()) return;
                const w = image.naturalWidth, h = image.naturalHeight;
                if (!w || !h || w > MAX_EDGE || h > MAX_EDGE || w * h > MAX_PIXELS) {
                    status.textContent = 'এই পেজটি প্রিভিউয়ের জন্য বেশি বড় (সর্বোচ্চ ১২ মেগাপিক্সেল)।';
                    return;
                }
                canvas.width = w;
                canvas.height = h;
                ctx.drawImage(image, 0, 0);
                if (selected !== 'original') {
                    const data = ctx.getImageData(0, 0, w, h);
                    ImageProcessor.applyFilter(data, selected);
                    ctx.putImageData(data, 0, 0);
                }
                if (!stillCurrent()) return;
                canvas.hidden = false;
                status.textContent = `${w} × ${h} পিক্সেল · আসল পেজ অক্ষত`;
                save.disabled = false;
            } catch (error) {
                if (stillCurrent()) status.textContent = 'এই পেজের প্রিভিউ তৈরি করা যায়নি। আসল পেজ বদলায়নি।';
            }
        }

        save.addEventListener('click', () => {
            if (save.disabled) return;
            const token = version;
            const index = Number(page.value);
            save.disabled = true;
            canvas.toBlob(blob => {
                if (!el.open || token !== version) return;
                save.disabled = false;
                if (!blob) {
                    status.textContent = 'PNG কপি তৈরি হয়নি। আসল পেজ বদলায়নি।';
                    return;
                }
                const link = document.createElement('a');
                const url = URL.createObjectURL(blob);
                link.href = url;
                link.download = `CamLab-page-${index + 1}-${mode.value}.png`;
                document.body.append(link);
                link.click();
                link.remove();
                setTimeout(() => URL.revokeObjectURL(url), 10000);
                status.textContent = 'PNG কপি নামানো শুরু হয়েছে। আসল পেজ অক্ষত।';
            }, 'image/png');
        });
        el.addEventListener('close', () => {
            version++;
            canvas.width = canvas.height = 1;
            el.remove();
        }, {once: true});
        page.addEventListener('change', render);
        mode.addEventListener('change', render);
        el.showModal();
        render();
        return true;
    }

    return Object.freeze({open});
})();
