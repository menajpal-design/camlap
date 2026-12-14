/**
 * CAMLAB Web Studio Pro - Core Application Engine
 * Implements full authentic CAMLAB functionality:
 * - Document Library with transactional local persistence
 * - 8-Point Intelligent Crop with Real-time Loupe / Magnifier
 * - Camera Viewfinder with Mode Carousel (Docs, ID Photo, ID Card, Book, To Word, QR Code)
 * - Signature Filters (Magic Color, B&W, B&W 2, Grayscale, Lighten, Original)
 * - Tools Hub with PDF Tools, Compression, QR Scanner, Book Split, Watermark, Signature
 */

class CamLabEngine {
    constructor() {
        this.documents = [];
        this.trashDocuments = [];
        this.folders = [];
        this.currentDocId = null;
        this.currentImage = null; // Image/Canvas currently being processed
        this.activeCameraMode = 'docs'; // 'docs', 'id_photo', 'id_card', 'book', 'whiteboard', 'to_word', 'to_excel', 'ocr', 'qr', 'count'
        this.batchQueue = []; // For batch scanning mode
        this.isBatchMode = false;

        // 8-Point Crop handles
        this.cropPoints = [
            { x: 50, y: 50, id: 'tl' },
            { x: 250, y: 50, id: 't' },
            { x: 450, y: 50, id: 'tr' },
            { x: 450, y: 300, id: 'r' },
            { x: 450, y: 550, id: 'br' },
            { x: 250, y: 550, id: 'b' },
            { x: 50, y: 550, id: 'bl' },
            { x: 50, y: 300, id: 'l' }
        ];
        this.activeDragPoint = null;
        this.cropRotation = 0;

        // Active Enhancement State
        this.currentFilter = localStorage.getItem('camlab_default_filter') || 'magic';
        this.brightness = 0;
        this.contrast = 0;
        this.exposure = 0;
        this.saturation = 0;
        this.sharpness = 0;
        this.baseCroppedCanvas = null;
        this.processedCanvas = null;

        // Signature & Watermark on Doc
        this.docWatermark = null;
        this.docSignature = null;

        this.libraryStorage = new CamLabLibraryStorage();
        this.storageState = 'loading';
        this.storageTail = Promise.resolve();
        this.storageReady = this.initStorage();
        this.pendingSaves = 0;
        this.libraryHasUnsavedChanges = false;
    }

    reportStorageState(state) {
        this.storageState = state;
        window.dispatchEvent(new CustomEvent('camlab-library-storage', { detail: state }));
    }

    async initStorage() {
        try {
            const snapshot = await this.libraryStorage.read();
            if (snapshot) {
                this.documents = snapshot.documents;
                this.trashDocuments = snapshot.trashDocuments;
                this.folders = snapshot.folders;
                this.reportStorageState('ready');
                return;
            }
        } catch (error) {
            console.warn('Cannot open local library', error);
            this.storageReadOnly = true;
        }

        let hasLegacy = false;
        // Recover readable legacy sections independently. Never delete or mutate old keys.
        for (const [key, property] of [
            ['cs_documents', 'documents'], ['cs_trash_documents', 'trashDocuments'], ['camlab_folders', 'folders']
        ]) {
            try {
                const saved = localStorage.getItem(key);
                if (saved === null) continue;
                hasLegacy = true;
                const value = JSON.parse(saved);
                if (!Array.isArray(value)) throw new Error('Invalid legacy library section');
                this[property] = value;
            } catch (error) {
                console.warn('Cannot read legacy library section:', key, error);
                this.storageReadOnly = true;
            }
        }
        if (!hasLegacy && !this.storageReadOnly) this.createSampleDocument(false);
        this.reportStorageState(this.storageReadOnly ? 'readonly' : 'ready');
    }

    saveToStorage() {
        this.libraryHasUnsavedChanges = true;
        // Snapshot immediately, not when the queued transaction happens later.
        let snapshot;
        try {
            snapshot = structuredClone({
                documents: this.documents, trashDocuments: this.trashDocuments, folders: this.folders
            });
        } catch (error) {
            this.reportStorageState('failed');
            console.warn('Cannot prepare library snapshot', error);
            return Promise.resolve(false);
        }
        this.pendingSaves++;
        const write = async () => {
            try {
                await this.storageReady;
                if (this.storageReadOnly) {
                    this.reportStorageState('readonly');
                    return false;
                }
                if (this.storageState === 'conflict') return false;
                this.reportStorageState('saving');
                await this.libraryStorage.write(snapshot);
                if (this.pendingSaves === 1) this.libraryHasUnsavedChanges = false;
                this.reportStorageState('saved');
                return true;
            } catch (error) {
                console.warn('Local library write failed; prior snapshot was not replaced:', error);
                this.reportStorageState(error?.name === 'CamLabLibraryConflict' ? 'conflict' : 'failed');
                return false;
            } finally {
                this.pendingSaves--;
            }
        };
        this.storageTail = this.storageTail.then(write);
        return this.storageTail;
    }

    activeLibrarySizeBytes() {
        try {
            return JSON.stringify([this.documents, this.trashDocuments, this.folders]).length * 2;
        } catch { return 0; }
    }

    createFolder(name) {
        const clean = (name || '').trim();
        if (!clean) return null;
        const folder = {
            id: 'folder_' + Date.now(),
            name: clean,
            createdAt: Date.now()
        };
        this.folders = this.folders || [];
        this.folders.push(folder);
        this.saveToStorage();
        return folder;
    }

    deleteFolder(folderId) {
        this.folders = (this.folders || []).filter(f => f.id !== folderId);
        // Unassign docs in this folder back to All Docs
        this.documents.forEach(d => {
            if (d.folderId === folderId) delete d.folderId;
        });
        this.saveToStorage();
    }

    renameFolder(folderId, newName) {
        const clean = (newName || '').trim();
        if (!clean) return false;
        const folder = (this.folders || []).find(f => f.id === folderId);
        if (!folder) return false;
        folder.name = clean;
        this.documents.forEach(d => {
            if (d.folderId === folderId) d.folderName = clean;
        });
        this.saveToStorage();
        return true;
    }

    toggleStarDocument(docId) {
        const doc = this.documents.find(d => d.id === docId);
        if (!doc) return false;
        doc.starred = !doc.starred;
        doc.updatedAt = Date.now();
        this.saveToStorage();
        return doc.starred;
    }

    duplicateDocument(docId) {
        const doc = this.documents.find(d => d.id === docId);
        if (!doc) return null;
        const copy = JSON.parse(JSON.stringify(doc));
        copy.id = 'doc_' + Date.now() + '_' + Math.floor(Math.random() * 1000);
        copy.title = `${doc.title} (কপি)`;
        copy.date = new Date().toLocaleDateString('bn-BD', { month: 'short', day: 'numeric', year: 'numeric' });
        copy.createdAt = Date.now();
        copy.updatedAt = Date.now();
        this.documents.unshift(copy);
        this.saveToStorage();
        return copy;
    }

    savePageOcrText(docId, pageIndex, text, persist = true) {
        const doc = this.documents.find(d => d.id === docId);
        if (!doc || !Number.isInteger(pageIndex) || pageIndex < 0 || pageIndex >= doc.pages.length) return false;
        if (!Array.isArray(doc.pageOcr)) doc.pageOcr = [];
        doc.pageOcr[pageIndex] = String(text || '').trim();
        this.refreshDocumentOcrText(doc);
        doc.updatedAt = Date.now();
        if (persist) this.saveToStorage();
        return true;
    }

    refreshDocumentOcrText(doc) {
        doc.ocrText = (doc.pageOcr || []).filter(value => typeof value === 'string'
            && value.trim() && !value.trimStart().startsWith('[CAMLAB OCR ফলাফল]')).join('\n\n');
    }

    getDocumentByteSize(doc) {
        if (!doc || !Array.isArray(doc.pages)) return 0;
        let bytes = 0;
        for (const p of doc.pages) {
            if (typeof p === 'string') bytes += Math.round((p.length * 3) / 4);
        }
        return bytes;
    }

    getStorageStats() {
        let usedBytes = 0;
        try {
            for (let i = 0; i < localStorage.length; i++) {
                const k = localStorage.key(i);
                const v = localStorage.getItem(k) || '';
                usedBytes += (k.length + v.length) * 2;
            }
        } catch (_) {}
        const quotaBytes = 5 * 1024 * 1024; // ~5 MB typical localStorage quota
        return {
            usedBytes,
            quotaBytes,
            usedPct: Math.min(100, Math.round((usedBytes / quotaBytes) * 100)),
            docCount: (this.documents || []).length,
            trashCount: (this.trashDocuments || []).length,
            folderCount: (this.folders || []).length
        };
    }

    static sanitizeFilename(name, fallback = 'camlab_document') {
        const cleaned = String(name || '').replace(/[<>:"/\\|?*\x00-\x1F]/g, '_').trim();
        return (cleaned || fallback).slice(0, 100);
    }

    static validateUploadFile(file, maxMb = 25) {
        if (!file) return { ok: false, reason: 'কোনো ফাইল নির্বাচন করা হয়নি।' };
        const allowed = ['image/jpeg', 'image/png', 'image/webp', 'image/bmp', 'image/gif', 'application/pdf'];
        if (file.type && !allowed.includes(file.type) && !file.type.startsWith('image/')) {
            return { ok: false, reason: `অসমর্থিত ফাইল ফরম্যাট: ${file.type}` };
        }
        if (file.size > maxMb * 1024 * 1024) {
            return { ok: false, reason: `ফাইল সাইজ ${maxMb} MB-এর বেশি হতে পারবে না।` };
        }
        return { ok: true };
    }

    exportVaultBackupJson() {
        return JSON.stringify({
            app: 'camlab',
            version: '6.86.0',
            exportedAt: new Date().toISOString(),
            folders: this.folders || [],
            documents: this.documents || [],
            trashDocuments: this.trashDocuments || []
        }, null, 2);
    }

    async importVaultBackupJson(jsonText) {
        const parsed = JSON.parse(jsonText);
        const validDoc = doc => doc && typeof doc.id === 'string' &&
            typeof doc.title === 'string' && Array.isArray(doc.pages) &&
            doc.pages.every(source => typeof source === 'string' && /^data:image\/(?:jpeg|png|webp|bmp|gif);base64,/i.test(source));
        const validFolder = folder => folder && typeof folder.id === 'string' && typeof folder.name === 'string';
        if (!parsed || !Array.isArray(parsed.documents) ||
                !parsed.documents.every(validDoc) ||
                (parsed.trashDocuments !== undefined && (!Array.isArray(parsed.trashDocuments) ||
                    !parsed.trashDocuments.every(validDoc))) ||
                (parsed.folders !== undefined && (!Array.isArray(parsed.folders) || !parsed.folders.every(validFolder)))) {
            throw new Error('Invalid Cam Lab backup');
        }
        const ids = new Set([...this.documents, ...this.trashDocuments].map(doc => doc.id));
        let skipped = 0;
        let imported = 0;
        for (const [incoming, target] of [
            [parsed.documents, this.documents], [parsed.trashDocuments || [], this.trashDocuments]
        ]) {
            for (const doc of incoming) {
                if (ids.has(doc.id)) { skipped++; continue; }
                // Never trust an unrelated thumbnail/data URL from a backup.
                target.push({ ...doc, thumbnail: doc.pages[0] || '' });
                ids.add(doc.id);
                imported++;
            }
        }
        const folderIds = new Set(this.folders.map(folder => folder.id));
        let folders = 0;
        for (const folder of parsed.folders || []) {
            if (!folderIds.has(folder.id)) {
                this.folders.push(folder);
                folderIds.add(folder.id);
                folders++;
            }
        }
        return { imported, skipped, saved: imported || folders ? await this.saveToStorage() : true };
    }

    moveDocumentToFolder(docId, target) {
        const doc = this.documents.find(d => d.id === docId);
        if (!doc) return;
        if (target && target.startsWith('folder_')) {
            doc.folderId = target;
            const f = (this.folders || []).find(x => x.id === target);
            if (f) doc.folderName = f.name;
        } else {
            delete doc.folderId;
            delete doc.folderName;
            doc.category = target || 'All Docs';
        }
        this.saveToStorage();
    }

    emptyTrash() {
        this.trashDocuments = [];
        this.saveToStorage();
    }

    /**
     * Module 4: Master PIN & Document Privacy Lock helpers
     */
    getMasterPin() {
        return (localStorage.getItem('camlab_master_pin') || '').trim();
    }

    hasMasterPin() {
        return /^\d{4,6}$/.test(this.getMasterPin());
    }

    setMasterPin(pin) {
        const clean = String(pin || '').trim();
        if (!clean) {
            localStorage.removeItem('camlab_master_pin');
            return true;
        }
        if (!/^\d{4,6}$/.test(clean)) return false;
        localStorage.setItem('camlab_master_pin', clean);
        return true;
    }

    verifyMasterPin(inputPin) {
        const saved = this.getMasterPin();
        if (!saved) return true;
        return String(inputPin || '').trim() === saved;
    }

    setDocumentLocked(docId, locked) {
        const doc = this.documents.find(d => d.id === docId);
        if (!doc) return false;
        doc.locked = Boolean(locked);
        this.saveToStorage();
        return doc.locked;
    }

    /**
     * Module 8: Auto Document Naming Prefix (default 'camlab_')
     */
    getDocNamePrefix() {
        const saved = localStorage.getItem('camlab_doc_prefix');
        if (saved === null) return 'camlab_';
        const trimmed = saved.trim();
        return trimmed.length > 0 ? saved : 'camlab_';
    }

    setDocNamePrefix(prefix) {
        const clean = String(prefix ?? '').trim();
        const finalPrefix = clean.length > 0 ? clean : 'camlab_';
        localStorage.setItem('camlab_doc_prefix', finalPrefix);
        return finalPrefix;
    }

    generateDefaultDocTitle(tag = '') {
        const prefix = this.getDocNamePrefix();
        const now = new Date();
        const pad = (n) => String(n).padStart(2, '0');
        const dateStamp = `${now.getFullYear()}${pad(now.getMonth() + 1)}${pad(now.getDate())}_${pad(now.getHours())}${pad(now.getMinutes())}`;
        return tag ? `${prefix}${tag}_${dateStamp}` : `${prefix}${dateStamp}`;
    }

    createSampleDocument(persist = true) {
        const sampleCanvas = document.createElement('canvas');
        sampleCanvas.width = 600;
        sampleCanvas.height = 800;
        const ctx = sampleCanvas.getContext('2d');

        // Draw sample paper
        ctx.fillStyle = '#ffffff';
        ctx.fillRect(0, 0, 600, 800);

        // Header banner
        ctx.fillStyle = '#00a884';
        ctx.fillRect(0, 0, 600, 90);

        ctx.fillStyle = '#ffffff';
        ctx.font = 'bold 26px sans-serif';
        ctx.fillText('camlab Studio Welcome Note', 30, 55);

        ctx.fillStyle = '#1e293b';
        ctx.font = '18px sans-serif';
        ctx.fillText('Welcome to camlab Studio Pro!', 40, 150);
        ctx.fillText('স্বাগতম! ক্যামল্যাব (camlab) স্টুডিও প্রো-তে।', 40, 185);

        ctx.font = '14px sans-serif';
        ctx.fillStyle = '#475569';
        ctx.fillText('• 100% Smart Document, Book & Passport Studio', 40, 240);
        ctx.fillText('• Signature Magic Color, B&W, and Grayscale filters', 40, 275);
        ctx.fillText('• Intelligent 8-Point Quad Crop with Live Zoom Magnifier', 40, 310);
        ctx.fillText('• AI Passport Photo Studio, Auto Suit & A4 Print Sheet', 40, 345);
        ctx.fillText('• ID Card 2-Sided Scanner (A4 1:1 Scale)', 40, 380);
        ctx.fillText('• Digital Signatures, Security Watermarks & OCR Text', 40, 415);

        // Official camlab Stamp in bottom right
        ctx.strokeStyle = '#00a884';
        ctx.lineWidth = 3;
        ctx.strokeRect(380, 650, 180, 80);
        ctx.fillStyle = '#00a884';
        ctx.font = 'bold 16px sans-serif';
        ctx.textAlign = 'center';
        ctx.fillText('VERIFIED ORIGINAL', 470, 685);
        ctx.font = '12px sans-serif';
        ctx.fillText('camlab Studio Pro', 470, 710);
        ctx.textAlign = 'left';

        const dataUrl = sampleCanvas.toDataURL('image/jpeg', 0.85);

        this.documents.push({
            id: 'doc_' + Date.now(),
            title: 'Welcome to camlab',
            category: 'All Docs',
            date: new Date().toLocaleDateString('bn-BD', { month: 'short', day: 'numeric', year: 'numeric' }),
            pageCount: 1,
            locked: false,
            thumbnail: dataUrl,
            pages: [dataUrl]
        });
        if (persist) this.saveToStorage();
    }

    /**
     * Start new document from an image src with Hybrid Neural AI + Classical Corner Detection
     */
    startNewScan(imageSrc, callback, signal) {
        const img = new Image();
        img.crossOrigin = 'anonymous';
        img.onerror = () => { if (!signal?.aborted) callback?.(false); };
        img.onload = async () => {
            if (signal?.aborted) return;
            if (!img.width || !img.height || img.width * img.height > CAMLAB_MAX_INPUT_PIXELS) {
                callback?.(false);
                return;
            }
            const autoCropEnabled = localStorage.getItem('camlab_auto_crop') !== 'false';
            let corners;
            if (autoCropEnabled && window.AiDocDetector?.isReady()) {
                try {
                    const result = await window.AiDocDetector.detectCorners(img, true);
                    if (result?.detected && result.corners?.length === 8) corners = result.corners;
                } catch (_) {}
            }
            if (signal?.aborted) return;
            // Publish image and geometry together only for the current crop session.
            this.currentImage = img;
            this.cropRotation = 0;
            if (corners) this.cropPoints = corners;
            else if (autoCropEnabled) this.autoDetectCrop();
            else this.fullPageCrop();
            callback?.(true);
        };
        img.src = imageSrc;
    }

    /**
     * Automatic Document Corner & Boundary Detection
     */
    autoDetectCrop() {
        if (!this.currentImage) return;
        try {
            this.cropPoints = ImageProcessor.detectDocumentCorners(this.currentImage);
        } catch (e) {
            console.warn('Auto corner detect fallback:', e);
            this.setupInitial8CropPoints(this.currentImage.width, this.currentImage.height);
        }
    }

    /**
     * Fully Automatic Pipeline: Detects Corners (Neural AI primary + Classical fallback),
     * Perspective-Crops with foreshortening correction, and Applies Magic/Auto Shadow Removal.
     */
    autoProcessAndCropImage(imageSrc, callback, preDetectedCorners = null, { signal, strict = false } = {}) {
        const img = new Image();
        img.crossOrigin = 'anonymous';
        img.onerror = () => {
            console.error('Failed to load image for auto process');
            if (callback) callback(null);
        };
        img.onload = async () => {
            try {
                if (signal?.aborted) return;
                if (!img.width || !img.height || img.width * img.height > CAMLAB_MAX_INPUT_PIXELS) {
                    callback?.(null);
                    return;
                }
                const autoCropEnabled = localStorage.getItem('camlab_auto_crop') !== 'false';
                const defFilter = localStorage.getItem('camlab_default_filter') || 'magic';
                let warped = null;

                const srcCanvas = document.createElement('canvas');
                srcCanvas.width = img.width;
                srcCanvas.height = img.height;
                const sCtx = srcCanvas.getContext('2d');
                sCtx.drawImage(img, 0, 0);

                if (autoCropEnabled) {
                    let corners8 = preDetectedCorners;
                    if ((!corners8 || corners8.length < 8) && window.AiDocDetector && window.AiDocDetector.isReady()) {
                        try {
                            const aiRes = await window.AiDocDetector.detectCorners(img, true);
                            if (aiRes && aiRes.detected && aiRes.corners && aiRes.corners.length === 8) {
                                corners8 = aiRes.corners;
                            }
                        } catch (_) {}
                    }
                    if (signal?.aborted) return;
                    if (!corners8 || corners8.length < 8) {
                        try {
                            corners8 = ImageProcessor.detectDocumentCorners(img);
                        } catch (e) {
                            console.warn('Auto corner detect failed:', e);
                        }
                    }
                    if (!corners8 || corners8.length < 8) {
                        const padX = img.width * 0.04;
                        const padY = img.height * 0.04;
                        corners8 = [
                            { x: padX, y: padY, id: 'tl' },
                            { x: img.width / 2, y: padY, id: 't' },
                            { x: img.width - padX, y: padY, id: 'tr' },
                            { x: img.width - padX, y: img.height / 2, id: 'r' },
                            { x: img.width - padX, y: img.height - padY, id: 'br' },
                            { x: img.width / 2, y: img.height - padY, id: 'b' },
                            { x: padX, y: img.height - padY, id: 'bl' },
                            { x: padX, y: img.height / 2, id: 'l' }
                        ];
                    }
                    const corners = [corners8[0], corners8[2], corners8[4], corners8[6]];

                    const topW = Math.hypot(corners[1].x - corners[0].x, corners[1].y - corners[0].y);
                    const btmW = Math.hypot(corners[2].x - corners[3].x, corners[2].y - corners[3].y);
                    const lftH = Math.hypot(corners[3].x - corners[0].x, corners[3].y - corners[0].y);
                    const rgtH = Math.hypot(corners[2].x - corners[1].x, corners[2].y - corners[1].y);

                    const maxW = Math.max(topW, btmW), minW = Math.max(1, Math.min(topW, btmW));
                    const maxH = Math.max(lftH, rgtH), minH = Math.max(1, Math.min(lftH, rgtH));
                    const wSkew = Math.min(1.45, Math.sqrt(maxW / minW));
                    const hSkew = Math.min(1.45, Math.sqrt(maxH / minH));

                    const targetW = Math.max(100, Math.min(2400, Math.round(maxW * hSkew)));
                    const targetH = Math.max(100, Math.min(2400, Math.round(maxH * wSkew)));

                    warped = ImageProcessor.perspectiveWarp(srcCanvas, corners, targetW, targetH);
                }
                if (!warped) warped = srcCanvas;

                // Apply default filter
                if (defFilter !== 'original') {
                    const wCtx = warped.getContext('2d');
                    let imgData = wCtx.getImageData(0, 0, warped.width, warped.height);
                    ImageProcessor.applyFilter(imgData, defFilter);
                    wCtx.putImageData(imgData, 0, 0);
                }

                if (callback) callback(warped);
            } catch (err) {
                console.error('Error auto-processing image:', err);
                if (strict || signal?.aborted) { callback?.(null); return; }
                const fallbackCanvas = document.createElement('canvas');
                fallbackCanvas.width = img.width;
                fallbackCanvas.height = img.height;
                fallbackCanvas.getContext('2d').drawImage(img, 0, 0);
                if (callback) callback(fallbackCanvas);
            }
        };
        img.src = imageSrc;
    }

    /**
     * Initialize 8 crop control points around image with 5% inset
     */
    setupInitial8CropPoints(w, h) {
        const padX = w * 0.05;
        const padY = h * 0.05;
        this.cropPoints = [
            { x: padX, y: padY, id: 'tl' },
            { x: w / 2, y: padY, id: 't' },
            { x: w - padX, y: padY, id: 'tr' },
            { x: w - padX, y: h / 2, id: 'r' },
            { x: w - padX, y: h - padY, id: 'br' },
            { x: w / 2, y: h - padY, id: 'b' },
            { x: padX, y: h - padY, id: 'bl' },
            { x: padX, y: h / 2, id: 'l' }
        ];
    }

    /**
     * Set crop to full image bounds
     */
    fullPageCrop() {
        if (!this.currentImage) return;
        const w = this.currentImage.width;
        const h = this.currentImage.height;

        this.cropPoints = [
            { x: 0, y: 0, id: 'tl' },
            { x: w / 2, y: 0, id: 't' },
            { x: w, y: 0, id: 'tr' },
            { x: w, y: h / 2, id: 'r' },
            { x: w, y: h, id: 'br' },
            { x: w / 2, y: h, id: 'b' },
            { x: 0, y: h, id: 'bl' },
            { x: 0, y: h / 2, id: 'l' }
        ];
    }

    /**
     * Rotate current crop image by 90 degrees
     */
    rotateCropImage(shouldApply = () => true, onReady = () => {}) {
        if (!this.currentImage) return;

        const src = this.currentImage;
        const rotCanvas = document.createElement('canvas');
        rotCanvas.width = src.height;
        rotCanvas.height = src.width;

        const ctx = rotCanvas.getContext('2d');
        ctx.translate(rotCanvas.width / 2, rotCanvas.height / 2);
        ctx.rotate((90 * Math.PI) / 180);
        ctx.drawImage(src, -src.width / 2, -src.height / 2);

        const newImg = new Image();
        newImg.onload = () => {
            if (!shouldApply()) return;
            this.currentImage = newImg;
            this.setupInitial8CropPoints(newImg.width, newImg.height);
            onReady();
        };
        newImg.src = rotCanvas.toDataURL('image/jpeg', 0.95);
    }

    /**
     * Complete crop and rectify document using 4 corners [TL, TR, BR, BL]
     */
    executeCrop() {
        if (!this.currentImage) return null;

        const c = this.cropPoints;
        const corners = [
            c[0], // TL
            c[2], // TR
            c[4], // BR
            c[6]  // BL
        ];

        // Average dimensions of the quad
        const topW = Math.hypot(corners[1].x - corners[0].x, corners[1].y - corners[0].y);
        const btmW = Math.hypot(corners[2].x - corners[3].x, corners[2].y - corners[3].y);
        const lftH = Math.hypot(corners[3].x - corners[0].x, corners[3].y - corners[0].y);
        const rgtH = Math.hypot(corners[2].x - corners[1].x, corners[2].y - corners[1].y);

        const targetW = Math.round(Math.max(topW, btmW));
        const targetH = Math.round(Math.max(lftH, rgtH));

        const srcCanvas = document.createElement('canvas');
        srcCanvas.width = this.currentImage.width;
        srcCanvas.height = this.currentImage.height;
        const sCtx = srcCanvas.getContext('2d');
        sCtx.drawImage(this.currentImage, 0, 0);

        // Perspective warp homography
        const warped = ImageProcessor.perspectiveWarp(srcCanvas, corners, targetW, targetH);
        this.baseCroppedCanvas = document.createElement('canvas');
        this.baseCroppedCanvas.width = warped.width;
        this.baseCroppedCanvas.height = warped.height;
        this.baseCroppedCanvas.getContext('2d').drawImage(warped, 0, 0);

        this.processedCanvas = warped;
        for (const key of ['brightness','contrast','exposure','saturation','sharpness']) this[key] = 0;

        // Apply default filter
        const defFilter = localStorage.getItem('camlab_default_filter') || 'magic';
        this.applyFilter(defFilter);
        return this.processedCanvas;
    }

    /**
     * Apply signature CAMLAB filters (magic, bw, bw2, grayscale, lighten, original)
     */
    applyFilter(filterName) {
        if (!this.processedCanvas) return;
        this.currentFilter = filterName;

        const ctx = this.processedCanvas.getContext('2d');
        const w = this.processedCanvas.width;
        const h = this.processedCanvas.height;

        if (this.baseCroppedCanvas) {
            ctx.drawImage(this.baseCroppedCanvas, 0, 0);
        }

        let imgData = ctx.getImageData(0, 0, w, h);
        ImageProcessor.applyFilter(imgData, filterName, {
            brightness: this.brightness,
            contrast: this.contrast,
            exposure: this.exposure,
            saturation: this.saturation,
            sharpness: this.sharpness
        });
        ctx.putImageData(imgData, 0, 0);
    }

    /**
     * Rotate cropped & processed canvas 90 degrees clockwise on Enhance screen
     */
    rotateProcessedCanvas() {
        if (!this.baseCroppedCanvas) return;
        const src = this.baseCroppedCanvas;
        const rot = document.createElement('canvas');
        rot.width = src.height;
        rot.height = src.width;
        const rCtx = rot.getContext('2d');
        rCtx.translate(rot.width / 2, rot.height / 2);
        rCtx.rotate(Math.PI / 2);
        rCtx.drawImage(src, -src.width / 2, -src.height / 2);
        this.baseCroppedCanvas = rot;

        this.processedCanvas = document.createElement('canvas');
        this.processedCanvas.width = rot.width;
        this.processedCanvas.height = rot.height;
        this.processedCanvas.getContext('2d').drawImage(rot, 0, 0);
        this.applyFilter(this.currentFilter);
    }

    /**
     * Save active processed page into document library (or append to existing active doc)
     */
    saveActivePageToLibrary(title = null) {
        if (!this.processedCanvas) return;

        const dataUrl = this.processedCanvas.toDataURL('image/jpeg', 0.92);
        const origUrl = this.baseCroppedCanvas ? this.baseCroppedCanvas.toDataURL('image/jpeg', 0.90) : dataUrl;

        // If currently editing an existing document, append the page!
        if (this.currentDocId) {
            const existing = this.documents.find(d => d.id === this.currentDocId);
            if (existing) {
                existing.pages.push(dataUrl);
                if (!Array.isArray(existing.originalPages)) existing.originalPages = [...existing.pages];
                else existing.originalPages.push(origUrl);
                existing.pageCount = existing.pages.length;
                existing.updatedAt = Date.now();
                this.saveToStorage();
                return existing;
            }
        }

        const defaultTitle = (title && title.trim() && title.trim() !== 'camlab Document')
            ? title.trim()
            : this.generateDefaultDocTitle();

        const newDoc = {
            id: 'doc_' + Date.now(),
            title: defaultTitle,
            category: this.activeCameraMode === 'id_photo' ? 'ID Photo' : (this.activeCameraMode === 'id_card' ? 'ID Card' : (this.activeCameraMode === 'book' ? 'Book' : 'All Docs')),
            date: new Date().toLocaleDateString('bn-BD', { month: 'short', day: 'numeric', year: 'numeric' }),
            createdAt: Date.now(),
            updatedAt: Date.now(),
            starred: false,
            pageCount: 1,
            locked: false,
            thumbnail: dataUrl,
            pages: [dataUrl],
            originalPages: [origUrl],
            pageOcr: []
        };

        this.documents.unshift(newDoc);
        this.currentDocId = newDoc.id;
        this.saveToStorage();
        return newDoc;
    }

    /**
     * Add an additional page to an existing document
     */
    addPageToCurrentDocument(dataUrl) {
        if (!this.currentDocId) return;
        const doc = this.documents.find(d => d.id === this.currentDocId);
        if (doc) {
            doc.pages.push(dataUrl);
            doc.pageCount = doc.pages.length;
            this.saveToStorage();
            return doc;
        }
    }

    /**
     * Reorder page inside current document (direction: -1 for up/left, +1 for down/right)
     */
    movePageInCurrentDocument(pageIndex, direction) {
        if (!this.currentDocId) return;
        const doc = this.documents.find(d => d.id === this.currentDocId);
        if (!doc) return;
        const targetIndex = pageIndex + direction;
        if (targetIndex < 0 || targetIndex >= doc.pages.length) return;
        return this.reorderPageInCurrentDocument(pageIndex, targetIndex);
    }

    reorderPageInCurrentDocument(fromIndex, toIndex) {
        if (!this.currentDocId) return null;
        const doc = this.documents.find(d => d.id === this.currentDocId);
        if (!doc || fromIndex === toIndex || fromIndex < 0 || toIndex < 0 || fromIndex >= doc.pages.length || toIndex >= doc.pages.length) return null;
        if (Array.isArray(doc.originalPages)) {
            doc.originalPages = doc.pages.map((source, index) => doc.originalPages[index] || source);
            const [original] = doc.originalPages.splice(fromIndex, 1);
            doc.originalPages.splice(toIndex, 0, original);
        }
        if (Array.isArray(doc.pageOcr)) {
            // OCR can be sparse. Pad before moving the image and its own text.
            doc.pageOcr = doc.pages.map((_, index) => doc.pageOcr[index] || '');
            const [ocr] = doc.pageOcr.splice(fromIndex, 1);
            doc.pageOcr.splice(toIndex, 0, ocr);
            this.refreshDocumentOcrText(doc);
        }
        const [moved] = doc.pages.splice(fromIndex, 1);
        doc.pages.splice(toIndex, 0, moved);
        doc.thumbnail = doc.pages[0];
        doc.updatedAt = Date.now();
        this.saveToStorage();
        return doc;
    }

    duplicatePageInCurrentDocument(pageIndex) {
        if (!this.currentDocId) return null;
        const doc = this.documents.find(d => d.id === this.currentDocId);
        if (!doc || pageIndex < 0 || pageIndex >= doc.pages.length) return null;
        if (Array.isArray(doc.originalPages)) {
            doc.originalPages = doc.pages.map((source, index) => doc.originalPages[index] || source);
            doc.originalPages.splice(pageIndex + 1, 0, doc.originalPages[pageIndex]);
        }
        if (Array.isArray(doc.pageOcr)) {
            doc.pageOcr = doc.pages.map((_, index) => doc.pageOcr[index] || '');
            doc.pageOcr.splice(pageIndex + 1, 0, doc.pageOcr[pageIndex]);
            this.refreshDocumentOcrText(doc);
        }
        doc.pages.splice(pageIndex + 1, 0, doc.pages[pageIndex]);
        doc.pageCount = doc.pages.length;
        doc.updatedAt = Date.now();
        this.saveToStorage();
        return doc;
    }

    /**
     * Rotate a specific page by 90 degrees clockwise in current document
     */
    rotatePageInCurrentDocument(pageIndex, callback) {
        if (!this.currentDocId) return;
        const doc = this.documents.find(d => d.id === this.currentDocId);
        if (!doc || !doc.pages[pageIndex]) return;
        const img = new Image();
        img.onload = () => {
            const c = document.createElement('canvas');
            c.width = img.height;
            c.height = img.width;
            const ctx = c.getContext('2d');
            ctx.translate(c.width / 2, c.height / 2);
            ctx.rotate(Math.PI / 2);
            ctx.drawImage(img, -img.width / 2, -img.height / 2);
            doc.pages[pageIndex] = c.toDataURL('image/jpeg', 0.92);
            doc.thumbnail = doc.pages[0];
            this.saveToStorage();
            if (callback) callback();
        };
        img.src = doc.pages[pageIndex];
    }

    /**
     * Remove a page from current document
     */
    removePageFromCurrentDocument(pageIndex) {
        if (!this.currentDocId) return;
        const doc = this.documents.find(d => d.id === this.currentDocId);
        if (doc && pageIndex >= 0 && pageIndex < doc.pages.length) {
            doc.pages.splice(pageIndex, 1);
            if (Array.isArray(doc.originalPages)) doc.originalPages.splice(pageIndex, 1);
            if (Array.isArray(doc.pageOcr)) {
                doc.pageOcr.splice(pageIndex, 1);
                this.refreshDocumentOcrText(doc);
            }
            doc.pageCount = doc.pages.length;
            if (doc.pages.length > 0) {
                doc.thumbnail = doc.pages[0];
            }
            this.saveToStorage();
            return doc;
        }
    }

    /**
     * Delete document by ID (Moves to Trash / Recycle Bin first)
     */
    deleteDocument(id) {
        const doc = this.documents.find(d => d.id === id);
        if (doc) {
            this.trashDocuments = this.trashDocuments || [];
            this.trashDocuments.unshift(doc);
        }
        this.documents = this.documents.filter(d => d.id !== id);
        this.saveToStorage();
    }

    restoreFromTrash(id) {
        const doc = (this.trashDocuments || []).find(d => d.id === id);
        if (doc) {
            this.documents.unshift(doc);
            this.trashDocuments = this.trashDocuments.filter(d => d.id !== id);
            this.saveToStorage();
        }
    }

    permanentlyDeleteFromTrash(id) {
        this.trashDocuments = (this.trashDocuments || []).filter(d => d.id !== id);
        this.saveToStorage();
    }

    /**
     * Rename document
     */
    renameDocument(id, newTitle) {
        const found = this.documents.find(d => d.id === id);
        if (found) {
            found.title = newTitle;
            this.saveToStorage();
        }
    }

    /**
     * Book Scanner: Auto-detect & perspective-crop the outer book boundary first,
     * then split into 2 pages (Left & Right) with center spine gutter trim and Magic Color
     */
    splitBookPages(imageSrc, callback, preDetectedCorners = null, { signal } = {}) {
        const img = new Image();
        img.crossOrigin = 'anonymous';
        img.onerror = () => callback?.(null, null);
        img.onload = async () => {
            try {
                if (signal?.aborted) return;
                if (!img.width || !img.height || img.width * img.height > CAMLAB_MAX_INPUT_PIXELS) {
                    callback?.(null, null);
                    return;
                }
                let corners8 = preDetectedCorners;
                if ((!corners8 || corners8.length < 8) && window.AiDocDetector && window.AiDocDetector.isReady()) {
                    try {
                        const aiRes = await window.AiDocDetector.detectCorners(img, true);
                        if (aiRes && aiRes.detected && aiRes.corners && aiRes.corners.length === 8) {
                            corners8 = aiRes.corners;
                        }
                    } catch (_) {}
                }
                if (signal?.aborted) return;
                if (!corners8 || corners8.length < 8) {
                    try {
                        corners8 = ImageProcessor.detectDocumentCorners(img);
                    } catch (e) {
                        console.warn('Book auto corner detect failed:', e);
                    }
                }
                if (!corners8 || corners8.length < 8) {
                    const padX = img.width * 0.04;
                    const padY = img.height * 0.04;
                    corners8 = [
                        { x: padX, y: padY, id: 'tl' },
                        { x: img.width / 2, y: padY, id: 't' },
                        { x: img.width - padX, y: padY, id: 'tr' },
                        { x: img.width - padX, y: img.height / 2, id: 'r' },
                        { x: img.width - padX, y: img.height - padY, id: 'br' },
                        { x: img.width / 2, y: img.height - padY, id: 'b' },
                        { x: padX, y: img.height - padY, id: 'bl' },
                        { x: padX, y: img.height / 2, id: 'l' }
                    ];
                }

                const corners = [corners8[0], corners8[2], corners8[4], corners8[6]];
                const topW = Math.hypot(corners[1].x - corners[0].x, corners[1].y - corners[0].y);
                const btmW = Math.hypot(corners[2].x - corners[3].x, corners[2].y - corners[3].y);
                const lftH = Math.hypot(corners[3].x - corners[0].x, corners[3].y - corners[0].y);
                const rgtH = Math.hypot(corners[2].x - corners[1].x, corners[2].y - corners[1].y);

                const targetW = Math.max(120, Math.round(Math.max(topW, btmW)));
                const targetH = Math.max(120, Math.round(Math.max(lftH, rgtH)));

                const srcCanvas = document.createElement('canvas');
                srcCanvas.width = img.width;
                srcCanvas.height = img.height;
                srcCanvas.getContext('2d').drawImage(img, 0, 0);

                // First perspective-crop the outer book boundary
                let bookCanvas = ImageProcessor.perspectiveWarp(srcCanvas, corners, targetW, targetH);
                if (!bookCanvas) bookCanvas = srcCanvas;

                const w = bookCanvas.width;
                const h = bookCanvas.height;
                const spineTrim = Math.round(w * 0.015);
                const halfW = Math.max(50, Math.round((w / 2) - spineTrim));

                // Left Page (trimmed before center spine shadow)
                const leftCanvas = document.createElement('canvas');
                leftCanvas.width = halfW;
                leftCanvas.height = h;
                const lCtx = leftCanvas.getContext('2d');
                lCtx.drawImage(bookCanvas, 0, 0, halfW, h, 0, 0, halfW, h);

                // Right Page (trimmed after center spine shadow)
                const rightCanvas = document.createElement('canvas');
                rightCanvas.width = halfW;
                rightCanvas.height = h;
                const rCtx = rightCanvas.getContext('2d');
                rCtx.drawImage(bookCanvas, Math.round(w / 2) + spineTrim, 0, halfW, h, 0, 0, halfW, h);

                // Apply Auto Brightness & Magic Color to both pages
                const lData = lCtx.getImageData(0, 0, halfW, h);
                ImageProcessor.autoBrightnessNormalize(lData);
                ImageProcessor.applyFilter(lData, 'magic');
                lCtx.putImageData(lData, 0, 0);

                const rData = rCtx.getImageData(0, 0, halfW, h);
                ImageProcessor.autoBrightnessNormalize(rData);
                ImageProcessor.applyFilter(rData, 'magic');
                rCtx.putImageData(rData, 0, 0);

                if (callback) callback(leftCanvas, rightCanvas);
            } catch (err) {
                console.error('Error splitting book pages:', err);
                callback?.(null, null);
            }
        };
        img.src = imageSrc;
    }


}

