/* Cam Lab browser-local app shell and optional OCR/PDF and page detection assets. */
(() => {
    const button = document.getElementById('camlab-offline-prepare');
    const status = document.getElementById('camlab-offline-status');
    const scope = new URL('../', document.currentScript.src);
    const hasWorker = 'serviceWorker' in navigator;

    const send = (action, progress) => new Promise((resolve, reject) => {
        if (!navigator.serviceWorker.controller) return reject(new Error('No offline controller'));
        const channel = new MessageChannel();
        const timer = setTimeout(() => {
            channel.port1.close();
            reject(new Error('Offline worker response timed out'));
        }, 180000);
        channel.port1.onmessage = ({ data }) => {
            if (data.type === 'progress') return progress?.(data);
            clearTimeout(timer);
            channel.port1.close();
            if (data.type === 'error') reject(new Error('Offline preparation failed'));
            else resolve(data);
        };
        navigator.serviceWorker.controller.postMessage(action, [channel.port2]);
    });

    const getPaths = () => {
        if (!hasWorker || !navigator.serviceWorker.controller) return null;
        const path = new URL('__camlab_ocr/', scope).href;
        return {
            workerPath: path + 'worker.min.js',
            corePath: path + 'tesseract-core-lstm.wasm.js',
            langPath: path,
            workerBlobURL: false
        };
    };
    window.CamLabOffline = {
        ocrPaths: getPaths,
        neuralRuntimePath: () => hasWorker && navigator.serviceWorker.controller
            ? new URL('__camlab_ocr/', scope).href : null
    };

    const render = ({ ready }) => {
        status.dataset.state = ready ? 'ready' : 'shell-ready';
        status.textContent = ready
            ? 'অফলাইনে Cam Lab, পেজের সীমানা শনাক্তকরণ, বাংলা–ইংরেজি OCR ও PDF প্রস্তুত।'
            : 'Cam Lab অফলাইনে খুলবে। পেজ শনাক্তকরণ, OCR ও PDF-এর প্রথম ডাউনলোডে ইন্টারনেট লাগবে।';
        button.disabled = ready || !navigator.onLine;
    };

    const update = async () => {
        if (!navigator.serviceWorker.controller) return;
        try { render(await send('camlab-offline-status')); }
        catch { status.textContent = 'অফলাইন ফাইলের অবস্থা যাচাই করা যায়নি।'; }
    };

    if (!hasWorker || !window.isSecureContext) {
        status.textContent = 'এই ঠিকানায় অফলাইন চালু করা যায়নি। HTTPS বা localhost থেকে Cam Lab খুলুন।';
        return;
    }
    button.addEventListener('click', async () => {
        button.disabled = true;
        status.dataset.state = 'downloading';
        status.textContent = 'অফলাইন ফাইল ডাউনলোড হচ্ছে…';
        try {
            render(await send('camlab-offline-prepare', ({ count, total }) => {
                status.textContent = `অফলাইন ফাইল ডাউনলোড: ${count}/${total}`;
            }));
        } catch {
            status.textContent = 'অফলাইন ফাইল নামেনি। সংযোগ ও ব্রাউজারের জায়গা দেখে আবার চেষ্টা করুন।';
            status.dataset.state = 'error';
            button.disabled = !navigator.onLine;
        }
    });
    navigator.serviceWorker.addEventListener('controllerchange', update);
    window.addEventListener('online', update);
    window.addEventListener('offline', update);
    const showInstallFailure = () => {
        if (navigator.serviceWorker.controller) return;
        status.dataset.state = 'error';
        status.textContent = 'অফলাইন Cam Lab প্রস্তুত হয়নি। সংযোগ দেখে পেজটি আবার খুলুন।';
    };
    navigator.serviceWorker.register(new URL('sw.js', scope)).then(registration => {
        const installing = registration.installing;
        if (installing) {
            const checkInstall = () => {
                if (installing.state === 'redundant') showInstallFailure();
            };
            installing.addEventListener('statechange', checkInstall);
            checkInstall();
        }
        return update();
    }).catch(showInstallFailure);
})();
