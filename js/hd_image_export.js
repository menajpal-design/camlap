/* Cam Lab local full-resolution PNG tool. Does not import or edit library docs. */
(() => {
    const workerUrl = new URL('hd_image_worker.js', document.currentScript.src);
    const launch = document.getElementById('camlab-hd-open');
    const dialog = document.getElementById('camlab-hd-dialog');
    const fileInput = document.getElementById('camlab-hd-file');
    const filter = document.getElementById('camlab-hd-filter');
    const download = document.getElementById('camlab-hd-download');
    const cancel = document.getElementById('camlab-hd-close');
    const status = document.getElementById('camlab-hd-status');
    if (!launch || !dialog || !fileInput || !filter || !download || !cancel || !status) return;

    const warnings = {
        size: 'ছবি খালি, অথবা ২৫ MiB সীমা ছাড়িয়েছে।',
        format: 'সমর্থিত স্থির JPEG/PNG ফাইল বেছে নিন। ছবির শিরোনাম পড়া যায়নি।',
        animated: 'অ্যানিমেটেড PNG সমর্থিত নয়। একটি স্থির ছবি নিন।',
        dimensions: 'সর্বোচ্চ ১২.৫ MP ও যেকোনো পাশে ৮১৯২ px। ছবি ছোট করে রপ্তানি করা হয়নি।',
        unsupported: 'এই ব্রাউজারে পূর্ণ রেজোলিউশন রপ্তানি চালানো যায়নি।',
        encode: 'PNG তৈরি হয়নি। মূল ফাইল আগের মতোই আছে।',
        decode: 'ছবিটি পড়া বা প্রসেস করা যায়নি। কিছু ডাউনলোড হয়নি।',
        timeout: 'রপ্তানির সময়সীমা পেরিয়েছে। কিছু ডাউনলোড হয়নি।'
    };
    let active = null;
    let lastUrl = null;
    function stop() {
        if (!active) return;
        clearTimeout(active.timer);
        active.worker.terminate();
        active = null;
    }
    function report(state, message) {
        status.dataset.state = state;
        status.textContent = message;
    }
    function selectionChanged() {
        stop();
        const file = fileInput.files?.[0];
        download.disabled = !file;
        report('idle', file ? 'বাছাই করা ফাইল: ' + file.name : 'একটি স্থির JPEG বা PNG বেছে নিন।');
    }
    launch.addEventListener('click', () => {
        if (typeof dialog.showModal !== 'function' || typeof Worker !== 'function') {
            window.alert(warnings.unsupported);
            return;
        }
        dialog.showModal();
    });
    cancel.addEventListener('click', () => { stop(); dialog.close(); });
    dialog.addEventListener('cancel', stop);
    dialog.addEventListener('close', () => {
        stop();
        fileInput.value = '';
        filter.value = 'magic';
        selectionChanged();
    });
    fileInput.addEventListener('change', selectionChanged);
    filter.addEventListener('change', selectionChanged);

    download.addEventListener('click', () => {
        const file = fileInput.files?.[0];
        if (!dialog.open || !file || active) return;
        try {
            const worker = new Worker(workerUrl);
            const fail = code => {
                if (active?.worker !== worker) return;
                stop();
                download.disabled = false;
                report('error', warnings[code] || warnings.decode);
            };
            active = { worker, timer:setTimeout(() => fail('timeout'), 45000) };
            report('working', 'মূল পিক্সেল মাপে আলাদা PNG তৈরি হচ্ছে…');
            download.disabled = true;
            worker.onerror = () => fail('unsupported');
            worker.onmessageerror = () => fail('decode');
            worker.onmessage = ({ data }) => {
                if (!dialog.open || active?.worker !== worker) return;
                if (data?.error || !(data?.blob instanceof Blob) || !data.blob.size) {
                    fail(data?.error || 'encode');
                    return;
                }
                stop();
                download.disabled = false;
                if (lastUrl) URL.revokeObjectURL(lastUrl);
                const url = lastUrl = URL.createObjectURL(data.blob);
                const link = document.createElement('a');
                const stem = file.name.replace(/\.[^.]+$/, '').replace(/[^\p{L}\p{N}_-]+/gu, '_').slice(0,90);
                link.href = url;
                link.download = (stem || 'camlab') + '_fullres.png';
                document.body.append(link);
                link.click();
                link.remove();
                setTimeout(() => {
                    URL.revokeObjectURL(url);
                    if (lastUrl === url) lastUrl = null;
                }, 30000);
                report('ready', `PNG তৈরি হয়েছে: ${data.width} × ${data.height} px। ডাউনলোড অনুরোধ পাঠানো হয়েছে।`);
            };
            worker.postMessage({ file, filter:filter.value });
        } catch (error) {
            stop();
            download.disabled = false;
            report('error', warnings.unsupported);
        }
    });
})();
