/* A non-destructive paper-cleanup preview for an existing local scan. */
const CamLabPaperCleanup = (() => {
    const MAX_PIXELS = 12_000_000;
    const MAX_EDGE = 8192;
    const isLocalImage = value => typeof value === 'string' &&
        /^data:image\/(?:jpeg|png|webp|gif|bmp|avif);base64,/i.test(value);

    // An illumination-only correction: don't copy neighboring pixels,
    // infer hidden marks, or paint opaque objects white.
    function liftNeutralPaper(ctx, x, y, w, h) {
        if (w < 16 || h < 16 || w * h > 2_000_000) return null;
        const before = ctx.getImageData(x, y, w, h);
        const out = ctx.createImageData(w, h);
        out.data.set(before.data);
        const d = out.data;
        const src = before.data;
        const close = (i, j) => Math.abs(src[i] - src[j]) <= 7 &&
            Math.abs(src[i + 1] - src[j + 1]) <= 7 && Math.abs(src[i + 2] - src[j + 2]) <= 7;
        const candidate = i => {
            const hi = Math.max(d[i], d[i + 1], d[i + 2]), lo = Math.min(d[i], d[i + 1], d[i + 2]);
            return d[i + 3] === 255 && lo >= 165 && hi <= 238 && hi - lo <= 10;
        };
        let samples = 0, eligible = 0;
        for (let yy = 0; yy < h; yy += 3) for (let xx = 0; xx < w; xx += 3) {
            samples++;
            if (candidate((yy * w + xx) * 4)) eligible++;
        }
        // Require a strong paper signal; a colored, fully dark or opaque
        // obstruction is not recoverable and is left untouched.
        if (eligible < samples * 0.55) return null;

        let changed = 0;
        const feather = Math.max(3, Math.min(14, Math.floor(Math.min(w, h) * 0.12)));
        for (let yy = 0; yy < h; yy++) for (let xx = 0; xx < w; xx++) {
            const i = (yy * w + xx) * 4;
            if (!candidate(i)) continue;
            const hi = Math.max(d[i], d[i + 1], d[i + 2]), lo = Math.min(d[i], d[i + 1], d[i + 2]);
            const border = Math.min(1, Math.min(xx, yy, w - 1 - xx, h - 1 - yy) / feather);
            // Smooth, nearly neutral paper can safely take a stronger lift.
            // Use neighboring source pixels only to reduce gain near edges and
            // thin marks; never fill or interpolate from them.
            const flat = xx >= 2 && yy >= 2 && xx + 2 < w && yy + 2 < h &&
                close(i, i - 8) && close(i, i + 8) && close(i, i - 8 * w) && close(i, i + 8 * w);
            const inkProtection = Math.min(1, (lo - 165) / (flat ? 14 : 22));
            const gain = Math.round(Math.min(36, (246 - hi) * 0.72) * border * inkProtection);
            if (!gain) continue;
            d[i] += gain; d[i + 1] += gain; d[i + 2] += gain;
            changed++;
        }
        if (!changed) return null;
        ctx.putImageData(out, x, y);
        return { data: before, x, y };
    }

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
                            <option value="manual_shadow">নির্বাচিত অংশের হালকা ছায়া</option>
                            <option value="original">বর্তমান পেজ (পরিবর্তন ছাড়া)</option>
                        </select>
                    </label>
                </div>
                <p id="camlab-paper-cleanup-status" role="status"></p>
                <div class="camlab-paper-cleanup-preview">
                    <canvas aria-label="পেজের প্রিভিউ" hidden></canvas>
                    <div class="camlab-paper-cleanup-selection" aria-hidden="true" hidden></div>
                </div>
                <div id="camlab-paper-manual" hidden>
                    <p>প্রিভিউতে টেনে জায়গা বাছুন অথবা সীমানা (%) লিখুন। কালি ও রঙিন দাগ রেখে হালকা ধূসর কাগজ উজ্জ্বল করে। আঙুলে ঢাকা লেখা ফেরানো যাবে না।</p>
                    <div class="camlab-paper-cleanup-controls">
                        <label>বাম <input type="number" min="0" max="100" step="0.1" value="0" data-edge="l"></label>
                        <label>ওপর <input type="number" min="0" max="100" step="0.1" value="0" data-edge="t"></label>
                        <label>ডান <input type="number" min="0" max="100" step="0.1" value="100" data-edge="r"></label>
                        <label>নিচ <input type="number" min="0" max="100" step="0.1" value="100" data-edge="b"></label>
                        <button type="button" class="cs-icon-btn" id="camlab-paper-manual-apply" disabled>নির্বাচিত অংশ উজ্জ্বল করুন</button>
                        <button type="button" class="cs-icon-btn" id="camlab-paper-manual-undo" disabled>আনডু</button>
                    </div>
                </div>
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
        const manual = el.querySelector('#camlab-paper-manual');
        const outline = el.querySelector('.camlab-paper-cleanup-selection');
        const preview = outline.parentElement;
        const resized = new ResizeObserver(syncSelection);
        resized.observe(canvas);
        const apply = el.querySelector('#camlab-paper-manual-apply');
        const undo = el.querySelector('#camlab-paper-manual-undo');
        const fields = Object.fromEntries(Array.from(manual.querySelectorAll('[data-edge]'), field => [field.dataset.edge, field]));
        let lastEdit = null, drag = null;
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
            lastEdit = drag = null;
            outline.hidden = true;
            undo.disabled = apply.disabled = true;
            manual.hidden = selected !== 'manual_shadow';
            canvas.classList.toggle('manual-shadow', !manual.hidden);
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
                if (selected !== 'original' && selected !== 'manual_shadow') {
                    const data = ctx.getImageData(0, 0, w, h);
                    ImageProcessor.applyFilter(data, selected);
                    ctx.putImageData(data, 0, 0);
                }
                if (!stillCurrent()) return;
                canvas.hidden = false;
                status.textContent = `${w} × ${h} পিক্সেল · আসল পেজ অক্ষত`;
                save.disabled = selected === 'manual_shadow';
                if (!manual.hidden) syncSelection();
            } catch (error) {
                if (stillCurrent()) status.textContent = 'এই পেজের প্রিভিউ তৈরি করা যায়নি। আসল পেজ বদলায়নি।';
            }
        }

        function selection() {
            const v = Object.fromEntries(Object.entries(fields).map(([key, input]) => [key, input.valueAsNumber]));
            if (!Object.values(v).every(n => Number.isFinite(n) && n >= 0 && n <= 100) || v.l >= v.r || v.t >= v.b) return null;
            return v;
        }

        function syncSelection() {
            const v = selection();
            apply.disabled = manual.hidden || !v || canvas.hidden || !!lastEdit;
            outline.hidden = apply.disabled;
            if (v && !outline.hidden) {
                const box = canvas.getBoundingClientRect(), parent = preview.getBoundingClientRect();
                Object.assign(outline.style, {
                    left: (box.left - parent.left + v.l * box.width / 100) + 'px',
                    top: (box.top - parent.top + v.t * box.height / 100) + 'px',
                    width: ((v.r - v.l) * box.width / 100) + 'px',
                    height: ((v.b - v.t) * box.height / 100) + 'px'
                });
            }
        }
        Object.values(fields).forEach(input => input.addEventListener('input', syncSelection));

        function pointerPoint(event) {
            const bounds = canvas.getBoundingClientRect();
            return [event.clientX - bounds.left, event.clientY - bounds.top].map(
                (value, axis) => Math.max(0, Math.min(100, value * 100 / (axis ? bounds.height : bounds.width))));
        }
        canvas.addEventListener('pointerdown', event => {
            if (manual.hidden || canvas.hidden || lastEdit || event.button !== 0 || drag) return;
            drag = { id: event.pointerId, point: pointerPoint(event) };
            canvas.setPointerCapture(event.pointerId);
            event.preventDefault();
        });
        const dragTo = event => {
            if (drag?.id !== event.pointerId) return;
            const [x, y] = pointerPoint(event), [x0, y0] = drag.point;
            for (const [key, value] of Object.entries({ l: Math.min(x, x0), r: Math.max(x, x0),
                t: Math.min(y, y0), b: Math.max(y, y0) })) fields[key].value = value.toFixed(1);
            syncSelection();
        };
        canvas.addEventListener('pointermove', dragTo);
        canvas.addEventListener('pointerup', event => { dragTo(event); if (drag?.id === event.pointerId) drag = null; });
        canvas.addEventListener('lostpointercapture', () => { drag = null; });

        apply.addEventListener('click', () => {
            const v = selection();
            if (!v || apply.disabled) return;
            const [x, y, right, bottom] = [v.l, v.t, v.r, v.b].map((part, i) =>
                Math.round(part / 100 * (i % 2 ? canvas.height : canvas.width)));
            const w = right - x, h = bottom - y;
            if (w < 16 || h < 16 || w * h > 2_000_000) {
                status.textContent = '১৬ × ১৬ পিক্সেল বা তার বড়, সর্বোচ্চ ২ মেগাপিক্সেলের অংশ বাছুন।';
                return;
            }
            try {
                lastEdit = liftNeutralPaper(ctx, x, y, w, h);
            } catch { lastEdit = null; }
            if (!lastEdit) {
                status.textContent = 'এখানে যথেষ্ট হালকা ধূসর কাগজ নেই। ঢাকা বা গাঢ় অংশ অনুমান করে ভরা হয়নি।';
                return;
            }
            version++;
            status.textContent = 'প্রিভিউ উজ্জ্বল হয়েছে। আসল পেজ অক্ষত। একবারে একটি অংশ; নতুন অংশ বাছতে আনডু করুন।';
            undo.disabled = save.disabled = false;
            syncSelection();
        });
        undo.addEventListener('click', () => {
            if (!lastEdit) return;
            version++;
            ctx.putImageData(lastEdit.data, lastEdit.x, lastEdit.y);
            lastEdit = null;
            undo.disabled = save.disabled = true;
            status.textContent = 'প্রিভিউর পরিবর্তন বাতিল হয়েছে। আসল পেজ অক্ষত।';
            syncSelection();
        });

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
            resized.disconnect();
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
