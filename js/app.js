/**
 * CAMLAB Web Studio Pro - Master Application Controller
 * Replicates the authentic CAMLAB mobile, web & desktop interface and full functionality:
 * - Multi-device responsive design (Mobile, Tablet, Desktop)
 * - 8-Point intelligent quad crop with real-time magnifying loupe
 * - Authentic camera viewfinder with mode carousel, camera flip & torch
 * - Signature Magic Color & B&W filters with real thumbnails
 * - Multi-page Document Detail & PDF Studio with compression & encryption
 * - Authentic 3-Step ID Card Studio (Front, Back, A4 1:1 Scale Print & Anti-Theft Watermark)
 * - Passport Photo Studio with country presets & suit changer
 * - VIP Promo Banners & Quick Feature Shortcuts (App Style)
 * - Grid View & List View Switcher with Sorting & Drag-and-Drop
 * - Batch Selection Mode (Select All, Merge to PDF, Batch Delete)
 * - Tools Hub with 25+ features (PDF tools, QR code, Book split, Watermark, e-Sign, OCR)
 */

// Global Module Instances
const csEngine = new CamLabEngine();
const passportStudio = new PassportStudio();
const idCardScanner = new IDCardScanner();
const watermarkStudio = new WatermarkSignatureStudio();
const ocrEngine = new OCREngine();

let cropViewInstance = null;
let cameraMediaStream = null;
let currentActiveScreen = 'screen-home';
let activeDocFilterCategory = 'All Docs';

// State management
let currentLanguage = 'bn';
let csViewMode = localStorage.getItem('cs_view_mode') || 'list'; // 'list' (default) or 'grid'
let csDocSort = 'newest'; // 'newest', 'oldest', 'name_asc', 'name_desc'
let isBatchSelectMode = false;
let selectedDocIds = new Set();

let currentFacingMode = 'environment'; // 'environment' (back) or 'user' (front)
let currentFlashMode = 'auto'; // 'auto', 'on', 'off'
let currentFlashTorch = false;
let showCameraGrid = false;
let isCameraBatchMode = true; // Continuous one-by-one scanning with hidden background auto-crop
let activeMenuDocId = null;
let moveTargetDocIds = [];
let pageViewerDocId = null;
let pageViewerIndex = 0;
let ocrPageSelection = null;
let bannerInterval = null;
let currentBannerIdx = 0;

document.addEventListener('DOMContentLoaded', async () => {
    await csEngine.storageReady;
    setupLibraryStorageStatus();
    initCamLabApp();
    document.body.inert = false;
    document.body.dataset.camlabReady = 'true';
});

function initCamLabApp() {
    setupTabNavigation();
    setupHeaderAndSearch();
    setupQuickShortcuts();
    setupDragAndDrop();
    setupViewModeAndSort();
    setupBatchSelectEngine();
    setupBatchUploadHandlers();
    setupFilesScreen();
    setupActionSheets();
    setupPageViewer();
    renderDocumentLibrary();

    setupCameraViewfinder();
    setupCropViewAndLoupe();
    setupFilterScreen();

    setupDocumentDetailScreen();
    setupPDFExportModal();

    setupIDCardScanner();
    setupPassportStudio();
    setupWatermarkAndSignature();
    setupOCR();
    setupToolsHub();
    setupProfileScreen();
    setupAppDownloadCenter();
    setupPinModal();
    setupReceiptTracker();
    setupHtmlToPdfModal();
    setupKeyboardShortcuts();

    renderSuitSelector();
}

/**
 * -------------------------------------------------------------------------
 * BATCH / MULTI-FILE UPLOAD ENGINE
 * Automatically processes multiple images:
 * - Sobel edge detection & auto quad crop
 * - Auto brightness & shadow lifting
 * - CAMLAB signature Magic Color filter
 * - Appends to target document or creates a new multi-page document
 * -------------------------------------------------------------------------
 */
let activeMediaImport = null;
let mediaEpoch = 0;
let cropLoadController = null;
let cropReady = false;
let cropRotationRequest = 0;

function cancelMediaImport(announce = false) {
    const session = activeMediaImport;
    if (!session) return;
    activeMediaImport = null;
    session.queue.cancel();
    document.getElementById('cs-batch-progress-modal').style.display = 'none';
    if (announce) showComfortToast('ইমপোর্ট বাতিল হয়েছে। কোনো পেজ যোগ হয়নি।', 'ℹ️');
}

function setupBatchUploadHandlers() {
    document.getElementById('cs-batch-cancel')?.addEventListener('click', () => cancelMediaImport(true));
    document.getElementById('cs-batch-upload-home')?.addEventListener('change', (e) => {
        const files = Array.from(e.target.files || []);
        e.target.value = '';
        if (files.length === 1) void handleBatchFileUpload(files, null, source => openCropScreen(source, null));
        else if (files.length > 1) void handleBatchFileUpload(files);
    });
    document.getElementById('cs-pdf-import-input')?.addEventListener('change', (e) => {
        const files = Array.from(e.target.files || []);
        e.target.value = '';
        if (!files.length) return;
        const pdfs = files.filter(isLocalPdf);
        const imgs = files.filter(f => f.type.startsWith('image/') && !isLocalPdf(f));
        if (pdfs.length && imgs.length) {
            showComfortToast('PDF আলাদা করে খুলুন, ছবি আলাদা করে ইমপোর্ট করুন। কোনো ফাইল বদলায়নি।', '⚠️');
        } else if (pdfs.length) {
            cancelMediaImport();
            openLocalPdfInReader(pdfs[0], pdfs.length);
        } else if (imgs.length) {
            void handleBatchFileUpload(imgs);
        } else {
            showComfortToast('ফাইলগুলো পড়া যায়নি। কোনো পেজ যোগ হয়নি।', '⚠️');
        }
    });
}

async function handleBatchFileUpload(fileList, targetDocId = null, manual = null, mode = 'docs') {
    const files = Array.from(fileList);
    if (!files.length) return;
    if (files.length > CAMLAB_BATCH_LIMIT || files.reduce((total, f) => total + f.size, 0) > CAMLAB_BATCH_INPUT_BYTES) {
        showComfortToast('এক ব্যাচে সর্বোচ্চ ৫০টি ছবি ও মোট ১৬০ MiB নিন। কোনো পেজ যোগ হয়নি।', '⚠️');
        return;
    }
    const target = targetDocId ? csEngine.documents.find(d => d.id === targetDocId) : null;
    if (targetDocId && !target) return showComfortToast('নির্বাচিত ডকুমেন্ট নেই। কোনো পেজ যোগ হয়নি।', '⚠️');

    cancelMediaImport();
    closeCameraViewfinder();
    closeCropScreen();
    const epoch = ++mediaEpoch;
    const session = { queue: new CamLabMediaQueue(1) };
    activeMediaImport = session;
    const isCurrent = () => activeMediaImport === session && !session.queue.signal.aborted;
    const modal = document.getElementById('cs-batch-progress-modal');
    const bar = document.getElementById('cs-batch-progress-bar');
    const countEl = document.getElementById('cs-batch-progress-count');
    const titleEl = document.getElementById('cs-batch-progress-title');
    const subEl = document.getElementById('cs-batch-progress-sub');
    modal.style.display = 'block';
    bar.style.width = '0%';
    const pages = [];
    let failureCount = 0;
    let outputChars = 0;

    for (const [index, file] of files.entries()) {
        if (!isCurrent()) return;
        countEl.textContent = `${index + 1}/${files.length}`;
        titleEl.textContent = manual ? 'ছবি খোলা হচ্ছে…' : 'ছবি প্রসেস হচ্ছে…';
        subEl.textContent = file.name;
        try {
            const result = await session.queue.add(async signal => {
                const source = await camlabReadImageFile(file, signal);
                signal.throwIfAborted();
                if (manual) {
                    await camlabValidateImage(source, signal);
                    return [source];
                }
                return camlabProcessMedia(csEngine, source, mode, signal, null);
            });
            if (!isCurrent()) return;
            const size = result.reduce((sum, page) => sum + page.length, 0);
            if (outputChars + size > CAMLAB_BATCH_OUTPUT_CHARS || pages.length + result.length > CAMLAB_BATCH_LIMIT) {
                failureCount++;
            } else {
                outputChars += size;
                pages.push(...result);
            }
        } catch (error) {
            if (!isCurrent()) return;
            console.warn('Image import page skipped:', error);
            failureCount++;
        }
        bar.style.width = `${Math.round((index + 1) / files.length * 100)}%`;
    }
    if (!isCurrent()) return;
    activeMediaImport = null;
    modal.style.display = 'none';
    if (pages.length === 0) {
        showComfortToast('কোনো ছবি পড়া বা প্রসেস করা যায়নি। কোনো পেজ যোগ হয়নি।', '⚠️');
        return;
    }
    if (manual) {
        manual(pages[0]);
        return;
    }
    const committed = commitMediaPages(pages, target, mode === 'book' ? 'Book' : 'Batch');
    if (!committed) return;
    if (mediaEpoch === epoch) openDocumentDetail(committed.doc.id, true);
    const editorEpoch = mediaEpoch;
    const saved = await committed.saved;
    if (mediaEpoch === editorEpoch && saved) {
        showComfortToast(failureCount ? `${pages.length}টি পেজ সেভ হয়েছে; ${failureCount}টি ছবি যোগ করা যায়নি।`
            : `${pages.length}টি পেজ বাছাইয়ের ক্রমে সেভ হয়েছে।`, failureCount ? '⚠️' : '📄');
    } else if (mediaEpoch === editorEpoch && failureCount) {
        showComfortToast(`${failureCount}টি ছবি যোগ করা যায়নি। বাকি পরিবর্তন সেভ করার অবস্থা দেখুন।`, '⚠️');
    }
}

function commitMediaPages(pages, target, label) {
    if (target && csEngine.documents.find(d => d.id === target.id) !== target) {
        showComfortToast('নির্বাচিত ডকুমেন্ট বদলেছে বা নেই। কোনো পেজ যোগ হয়নি।', '⚠️');
        return null;
    }
    const doc = target || {
        id: 'doc_' + (globalThis.crypto?.randomUUID?.() || Date.now() + '_' + Math.random().toString(36).slice(2)),
        title: csEngine.generateDefaultDocTitle(label),
        category: label === 'Book' ? 'Book' : 'All Docs',
        date: new Date().toLocaleDateString('bn-BD', { month: 'short', day: 'numeric', year: 'numeric' }),
        locked: false,
        pages: [],
        originalPages: []
    };
    if (Array.isArray(doc.originalPages)) {
        doc.originalPages = doc.pages.map((source, i) => doc.originalPages[i] || source);
        doc.originalPages.push(...pages);
    }
    doc.pages.push(...pages);
    doc.pageCount = doc.pages.length;
    doc.thumbnail = doc.pages[0];
    if (!target) csEngine.documents.unshift(doc);
    return { doc, saved: csEngine.saveToStorage() };
}

/**
 * -------------------------------------------------------------------------
 * 1. BOTTOM TAB BAR NAVIGATION
 * -------------------------------------------------------------------------
 */
function setupTabNavigation() {
    const tabItems = document.querySelectorAll('.cs-tab-item');
    tabItems.forEach(tab => {
        tab.addEventListener('click', () => {
            const screen = tab.dataset.screen;
            if (!screen) return;

            tabItems.forEach(t => t.classList.remove('active'));
            tab.classList.add('active');

            navigateToScreen(screen);
        });
    });

    const fabCamera = document.getElementById('cs-fab-camera');
    if (fabCamera) {
        fabCamera.addEventListener('click', () => {
            openCameraViewfinder('docs');
        });
    }

    const brandHome = document.getElementById('cs-brand-home');
    if (brandHome) {
        brandHome.addEventListener('click', () => {
            navigateToScreen('screen-home');
        });
    }
}

function navigateToScreen(screenId) {
    if (currentActiveScreen !== screenId) {
        cancelMediaImport();
        closeCropScreen();
        closeFilterScreen();
        pageEditTarget = null;
        mediaEpoch++;
    }
    currentActiveScreen = screenId;
    document.querySelectorAll('.cs-screen').forEach(scr => {
        scr.classList.remove('active');
    });

    const target = document.getElementById(screenId);
    if (target) {
        target.classList.add('active');
    }

    // Toggle body class to hide tab bar in document detail mode
    document.body.classList.toggle('in-doc-detail', screenId === 'screen-doc-detail');

    // Update bottom tabbar active item
    document.querySelectorAll('.cs-tab-item').forEach(tab => {
        const active = tab.dataset.screen === screenId;
        tab.classList.toggle('active', active);
        if (active) tab.setAttribute('aria-current', 'page');
        else tab.removeAttribute('aria-current');
    });

    if (screenId === 'screen-home') {
        activeDocFilterCategory = 'All Docs';
        renderDocumentLibrary();
    } else if (screenId === 'screen-files') {
        renderFilesScreen();
    } else if (screenId === 'screen-me') {
        updateMeStorageMeter();
        updateMePinStatusUI();
    } else if (screenId === 'screen-passport') {
        updatePassportCanvasView();
    } else if (screenId === 'screen-idcard') {
        updateIDCardWorkflowView();
    } else if (screenId === 'screen-watermark') {
        loadActiveDocIntoMarkupCanvas();
    } else if (screenId === 'screen-ocr') {
        renderQrHistory();
    }
}

/**
 * -------------------------------------------------------------------------
 * 2. APP HEADER & EXPANDABLE SEARCH (SPEC §2)
 * -------------------------------------------------------------------------
 */
function setupHeaderAndSearch() {
    const searchWrap = document.getElementById('cs-header-search-wrap');
    const searchInput = document.getElementById('cs-doc-search');
    const searchClear = document.getElementById('cs-search-clear');
    const searchToggle = document.getElementById('cs-btn-search-toggle');
    const profileBtn = document.getElementById('cs-btn-header-profile');

    if (searchToggle && searchWrap) {
        searchToggle.addEventListener('click', () => {
            const expanded = searchWrap.classList.toggle('expanded');
            if (expanded && searchInput) {
                searchInput.focus();
            } else if (!expanded && searchInput) {
                searchInput.value = '';
                if (searchClear) searchClear.style.display = 'none';
                renderDocumentLibrary('');
            }
        });
    }

    if (profileBtn) {
        profileBtn.addEventListener('click', () => {
            navigateToScreen('screen-me');
        });
    }

    if (searchInput) {
        searchInput.addEventListener('input', (e) => {
            const query = e.target.value.toLowerCase().trim();
            if (searchClear) searchClear.style.display = query ? 'block' : 'none';
            if (currentActiveScreen !== 'screen-home') {
                navigateToScreen('screen-home');
            }
            renderDocumentLibrary(query);
        });
    }

    if (searchClear) {
        searchClear.addEventListener('click', () => {
            if (searchInput) {
                searchInput.value = '';
                searchClear.style.display = 'none';
                renderDocumentLibrary('');
                searchInput.focus();
            }
        });
    }

    // Apply saved theme (Light default)
    const savedTheme = localStorage.getItem('cs_theme') || 'light';
    document.body.setAttribute('data-theme', savedTheme);
}

function setupCategoryPills() {
    const pills = document.querySelectorAll('.cs-pills-bar .cs-pill');
    pills.forEach(pill => {
        pill.addEventListener('click', () => {
            pills.forEach(p => p.classList.remove('active'));
            pill.classList.add('active');

            activeDocFilterCategory = pill.dataset.category;

            if (activeDocFilterCategory === 'ID Photo') {
                navigateToScreen('screen-passport');
            } else if (activeDocFilterCategory === 'ID Card') {
                navigateToScreen('screen-idcard');
            } else if (activeDocFilterCategory === 'PDF Tools') {
                navigateToScreen('screen-tools');
            } else if (activeDocFilterCategory === 'Watermark') {
                navigateToScreen('screen-watermark');
            } else if (activeDocFilterCategory === 'OCR') {
                navigateToScreen('screen-ocr');
            } else {
                navigateToScreen('screen-home');
                renderDocumentLibrary();
            }
        });
    });
}

/**
 * -------------------------------------------------------------------------
 * 3. AUTHENTIC CAMLAB PROMO BANNER CAROUSEL
 * -------------------------------------------------------------------------
 */
function setupBannerSlider() {
    const slides = document.querySelectorAll('.cs-banner-slide');
    const dots = document.querySelectorAll('.cs-banner-dot');
    if (!slides.length) return;

    function goToSlide(index) {
        currentBannerIdx = (index + slides.length) % slides.length;
        slides.forEach((slide, idx) => {
            slide.classList.toggle('active', idx === currentBannerIdx);
        });
        dots.forEach((dot, idx) => {
            dot.classList.toggle('active', idx === currentBannerIdx);
        });
    }

    dots.forEach(dot => {
        dot.addEventListener('click', () => {
            const idx = parseInt(dot.dataset.idx);
            goToSlide(idx);
            resetBannerTimer();
        });
    });

    slides.forEach(slide => {
        slide.addEventListener('click', () => {
            const action = slide.dataset.action;
            if (action === 'banner-idcard') {
                navigateToScreen('screen-idcard');
            } else if (action === 'banner-pdf') {
                if (csEngine.documents.length) {
                    openPDFExportDialog(csEngine.documents[0].id);
                } else {
                    navigateToScreen('screen-tools');
                }
            } else if (action === 'banner-compress') {
                if (csEngine.documents.length) {
                    openCompressedPdfExport(csEngine.documents[0].id);
                    openDocumentDetail(csEngine.documents[0].id);
                } else {
                    alert('প্রথমে একটি ডকুমেন্ট স্ক্যান করুন!');
                }
            } else {
                navigateToScreen('screen-me');
            }
        });
    });

    function resetBannerTimer() {
        if (bannerInterval) clearInterval(bannerInterval);
        bannerInterval = setInterval(() => {
            goToSlide(currentBannerIdx + 1);
        }, 4500);
    }

    resetBannerTimer();
}

/**
 * -------------------------------------------------------------------------
 * 4. HOME QUICK ACTIONS ROW (SPEC §2 — 8 ITEMS)
 * -------------------------------------------------------------------------
 */
function setupQuickShortcuts() {
    document.querySelectorAll('.cs-shortcut-item').forEach(btn => {
        btn.addEventListener('click', () => {
            const action = btn.dataset.action;
            if (action === 'camera-docs') {
                openCameraViewfinder('docs');
            } else if (action === 'import-image') {
                document.getElementById('cs-batch-upload-home')?.click();
            } else if (action === 'import-pdf') {
                document.getElementById('cs-pdf-import-input')?.click();
            } else if (action === 'tool-idcard') {
                navigateToScreen('screen-idcard');
            } else if (action === 'tool-idphoto') {
                navigateToScreen('screen-passport');
            } else if (action === 'tool-ocr') {
                navigateToScreen('screen-ocr');
            } else if (action === 'tool-pdf-hub' || action === 'all-tools') {
                navigateToScreen('screen-tools');
            }
        });
    });
}

/**
 * -------------------------------------------------------------------------
 * 5. DESKTOP DRAG & DROP ZONE
 * -------------------------------------------------------------------------
 */
function setupDragAndDrop() {
    const dropzone = document.getElementById('cs-desktop-dropzone');
    if (!dropzone) return;

    ['dragenter', 'dragover'].forEach(eventName => {
        window.addEventListener(eventName, (e) => {
            e.preventDefault();
            e.stopPropagation();
            dropzone.classList.add('dragover');
        });
    });

    ['dragleave', 'drop'].forEach(eventName => {
        window.addEventListener(eventName, (e) => {
            e.preventDefault();
            e.stopPropagation();
            dropzone.classList.remove('dragover');
        });
    });

    window.addEventListener('drop', (e) => {
        const dt = e.dataTransfer;
        if (dt && dt.files && dt.files.length) {
            handleBatchFileUpload(dt.files);
        }
    });
}

/**
 * -------------------------------------------------------------------------
 * 6. VIEW MODE SWITCHER & SORT ENGINE
 * -------------------------------------------------------------------------
 */
function setupViewModeAndSort() {
    const viewBtn = document.getElementById('cs-btn-view-toggle');
    const viewIcon = document.getElementById('cs-view-toggle-icon');

    function updateViewButtonUI() {
        if (csViewMode === 'grid') {
            if (viewIcon) viewIcon.textContent = '☰';
        } else {
            if (viewIcon) viewIcon.textContent = '⊞';
        }
    }

    if (viewBtn) {
        updateViewButtonUI();
        viewBtn.addEventListener('click', () => {
            csViewMode = csViewMode === 'grid' ? 'list' : 'grid';
            localStorage.setItem('cs_view_mode', csViewMode);
            updateViewButtonUI();
            renderDocumentLibrary();
        });
    }

    const sortSelect = document.getElementById('cs-doc-sort-select');
    if (sortSelect) {
        sortSelect.addEventListener('change', (e) => {
            csDocSort = e.target.value;
            renderDocumentLibrary();
        });
    }
}

/**
 * -------------------------------------------------------------------------
 * 7. BATCH SELECTION ENGINE (SPEC §2: শেয়ার · মার্জ · সরান · মুছুন)
 * -------------------------------------------------------------------------
 */
function exitBatchSelectMode() {
    isBatchSelectMode = false;
    selectedDocIds.clear();
    const bar = document.getElementById('cs-batch-action-bar');
    const bottomBar = document.getElementById('cs-select-bottom-bar');
    const toggleBtn = document.getElementById('cs-btn-toggle-select-mode');
    if (bar) bar.style.display = 'none';
    if (bottomBar) bottomBar.style.display = 'none';
    if (toggleBtn) {
        toggleBtn.classList.remove('active-teal');
    }
    document.body.classList.remove('in-select-mode');
    renderDocumentLibrary();
}

function setupBatchSelectEngine() {
    const toggleBtn = document.getElementById('cs-btn-toggle-select-mode');
    const bar = document.getElementById('cs-batch-action-bar');
    const bottomBar = document.getElementById('cs-select-bottom-bar');
    const selectAllCheckbox = document.getElementById('cs-batch-select-all');
    const shareBtn = document.getElementById('cs-btn-batch-share');
    const mergeBtn = document.getElementById('cs-btn-batch-merge-pdf');
    const moveBtn = document.getElementById('cs-btn-batch-move');
    const deleteBtn = document.getElementById('cs-btn-batch-delete');
    const cancelBtn = document.getElementById('cs-btn-batch-cancel');

    if (toggleBtn) {
        toggleBtn.addEventListener('click', () => {
            if (isBatchSelectMode) {
                exitBatchSelectMode();
                return;
            }
            isBatchSelectMode = true;
            selectedDocIds.clear();
            if (bar) bar.style.display = 'flex';
            if (bottomBar) bottomBar.style.display = 'grid';
            toggleBtn.classList.add('active-teal');
            document.body.classList.add('in-select-mode');
            updateBatchSelectionUI();
            renderDocumentLibrary();
        });
    }

    if (cancelBtn) {
        cancelBtn.addEventListener('click', exitBatchSelectMode);
    }

    if (selectAllCheckbox) {
        selectAllCheckbox.addEventListener('change', (e) => {
            if (e.target.checked) {
                csEngine.documents.forEach(d => selectedDocIds.add(d.id));
            } else {
                selectedDocIds.clear();
            }
            updateBatchSelectionUI();
            renderDocumentLibrary();
        });
    }

    // Batch Share
    if (shareBtn) {
        shareBtn.addEventListener('click', () => {
            if (!selectedDocIds.size) {
                alert('অনুগ্রহ করে এক বা একাধিক ডকুমেন্ট সিলেক্ট করুন!');
                return;
            }
            const firstId = Array.from(selectedDocIds)[0];
            openShareSheet(firstId);
        });
    }

    // Batch Merge to PDF
    if (mergeBtn) {
        mergeBtn.addEventListener('click', async () => {
            if (!selectedDocIds.size) {
                alert('অনুগ্রহ করে এক বা একাধিক ডকুমেন্ট সিলেক্ট করুন!');
                return;
            }
            const allCanvases = [];
            for (const doc of csEngine.documents.filter(d => selectedDocIds.has(d.id))) {
                for (const pageDataUrl of doc.pages) {
                    const img = await loadImageAsync(pageDataUrl);
                    if (!img) continue;
                    const c = document.createElement('canvas');
                    c.width = img.naturalWidth || 800;
                    c.height = img.naturalHeight || 1100;
                    c.getContext('2d').drawImage(img, 0, 0);
                    allCanvases.push(c);
                }
            }
            if (allCanvases.length) {
                const pageSize = getPreferredPdfPageSize();
                PDFExporter.exportPagesToPDF(allCanvases, `camlab_Merged_${Date.now()}.pdf`, pageSize);
                showComfortToast(`${allCanvases.length} পেজ একত্রিত করে PDF তৈরি হয়েছে!`, '🧩');
                exitBatchSelectMode();
            }
        });
    }

    // Batch Move to Folder
    if (moveBtn) {
        moveBtn.addEventListener('click', () => {
            if (!selectedDocIds.size) {
                alert('অনুগ্রহ করে এক বা একাধিক ডকুমেন্ট সিলেক্ট করুন!');
                return;
            }
            openMoveFolderModal(Array.from(selectedDocIds));
        });
    }

    // Batch Delete (moves to Trash)
    if (deleteBtn) {
        deleteBtn.addEventListener('click', () => {
            if (!selectedDocIds.size) {
                alert('অনুগ্রহ করে এক বা একাধিক ডকুমেন্ট সিলেক্ট করুন!');
                return;
            }
            if (confirm(`আপনি কি নির্বাচিত ${selectedDocIds.size} টি ডকুমেন্ট ট্র্যাশে পাঠাতে চান?`)) {
                Array.from(selectedDocIds).forEach(id => csEngine.deleteDocument(id));
                showAfterLibrarySave('নির্বাচিত ডকুমেন্টগুলো ট্র্যাশে পাঠানো হয়েছে', '🗑️');
                exitBatchSelectMode();
            }
        });
    }
}

function loadImageAsync(src) {
    return new Promise((resolve) => {
        const img = new Image();
        img.onload = () => resolve(img);
        img.onerror = () => resolve(null);
        img.src = src;
    });
}

function getPreferredPdfPageSize() {
    const pref = localStorage.getItem('camlab_pdf_page_size') || 'a4';
    return pref === 'auto' ? 'a4' : pref;
}

function updateBatchSelectionUI() {
    const badge = document.getElementById('cs-batch-selected-count');
    if (badge) {
        badge.textContent = `${selectedDocIds.size} টি নির্বাচিত`;
    }
    const selectAllCheckbox = document.getElementById('cs-batch-select-all');
    if (selectAllCheckbox) {
        selectAllCheckbox.checked = csEngine.documents.length > 0 && selectedDocIds.size === csEngine.documents.length;
    }
}

function getDocTagLabel(doc) {
    if (doc.folderName) return `📁 ${doc.folderName}`;
    const map = {
        'ID Card': 'আইডি কার্ড',
        'ID Photo': 'আইডি ফটো',
        'Book': 'বই',
        'Receipts': 'রসিদ',
        'Official': 'অফিশিয়াল',
        'All Docs': 'ডকুমেন্ট',
        'Document': 'ডকুমেন্ট'
    };
    return map[doc.category] || doc.category || 'ডকুমেন্ট';
}

/**
 * -------------------------------------------------------------------------
 * 8. HOME DOCUMENT LIBRARY (SPEC §2: LIST & GRID WITH ⋮ MENU)
 * -------------------------------------------------------------------------
 */
function renderDocumentLibrary(filterQuery = '') {
    const container = document.getElementById('cs-docs-container');
    const countBadge = document.getElementById('cs-library-count');
    if (!container) return;

    let list = [...csEngine.documents];

    // Search filter (matches Document Name, OCR Text, and Folder Name)
    if (filterQuery) {
        const q = filterQuery.toLowerCase();
        list = list.filter(d =>
            (d.title || '').toLowerCase().includes(q) ||
            (d.ocrText || '').toLowerCase().includes(q) ||
            (d.folderName || '').toLowerCase().includes(q)
        );
    }

    // Sorting (supports newest, oldest, name_asc, name_desc, size_desc, starred)
    if (csDocSort === 'oldest') {
        list.reverse();
    } else if (csDocSort === 'name_asc') {
        list.sort((a, b) => (a.title || '').localeCompare(b.title || ''));
    } else if (csDocSort === 'name_desc') {
        list.sort((a, b) => (b.title || '').localeCompare(a.title || ''));
    } else if (csDocSort === 'size_desc') {
        list.sort((a, b) => csEngine.getDocumentByteSize(b) - csEngine.getDocumentByteSize(a));
    } else if (csDocSort === 'starred') {
        list = list.filter(d => d.starred);
    } else {
        // Keep starred documents pinned at top in default view
        list.sort((a, b) => (b.starred ? 1 : 0) - (a.starred ? 1 : 0));
    }

    // Update counts
    if (countBadge) {
        countBadge.textContent = `${list.length} টি`;
    }
    updateMeStorageMeter();

    // Empty state (Spec §2)
    if (list.length === 0) {
        container.className = 'cs-docs-list';
        container.innerHTML = `
            <div class="cs-empty-docs-state">
                <div class="cs-empty-ico">📄</div>
                <p>ক্যামেরা বাটনে চাপ দিয়ে প্রথম ডকুমেন্ট স্ক্যান করুন</p>
            </div>
        `;
        return;
    }

    // Render Grid vs List
    if (csViewMode === 'grid') {
        container.className = 'cs-docs-grid';
        container.innerHTML = list.map(doc => {
            const isSelected = selectedDocIds.has(doc.id);
            const pCount = doc.pageCount || (doc.pages ? doc.pages.length : 1);
            const isLocked = Boolean(doc.locked);
            return `
                <div class="cs-doc-card ${isSelected ? 'selected' : ''}" data-docid="${escapeHtmlSafe(doc.id)}">
                    ${isBatchSelectMode ? `<input type="checkbox" class="cs-doc-select-checkbox" data-id="${escapeHtmlSafe(doc.id)}" ${isSelected ? 'checked' : ''}>` : ''}
                    <div class="cs-doc-thumb ${isLocked ? 'cs-thumb-locked' : ''}">
                        <img src="${escapeHtmlSafe(doc.thumbnail)}" alt="${escapeHtmlSafe(doc.title)}" loading="lazy" />
                        ${isLocked ? '<div class="cs-thumb-lock-overlay">🔒</div>' : ''}
                        <div class="cs-page-badge">${escapeHtmlSafe(pCount)} পেজ</div>
                    </div>
                    <div class="cs-doc-body">
                        <div class="cs-doc-card-head">
                            <div class="cs-doc-title">${doc.starred ? '⭐ ' : ''}${escapeHtmlSafe(doc.title)}</div>
                            ${!isBatchSelectMode ? `<button class="cs-doc-kebab-btn" data-id="${escapeHtmlSafe(doc.id)}" title="অপশন">⋮</button>` : ''}
                        </div>
                        <div class="cs-doc-meta">
                            <span>${escapeHtmlSafe(doc.date || 'আজ')} • ${escapeHtmlSafe(pCount)} পেজ</span>
                        </div>
                        <div style="display:flex; gap:6px; flex-wrap:wrap; align-items:center;">
                            <span class="cs-doc-tag-chip">${escapeHtmlSafe(getDocTagLabel(doc))}</span>
                            ${isLocked ? '<span class="cs-lock-badge">🔒 লক</span>' : ''}
                        </div>
                    </div>
                </div>
            `;
        }).join('');
    } else {
        container.className = 'cs-docs-list';
        container.innerHTML = list.map(doc => {
            const isSelected = selectedDocIds.has(doc.id);
            const pCount = doc.pageCount || (doc.pages ? doc.pages.length : 1);
            const isLocked = Boolean(doc.locked);
            return `
                <div class="cs-doc-row ${isSelected ? 'selected' : ''}" data-docid="${escapeHtmlSafe(doc.id)}">
                    <div class="cs-row-left">
                        ${isBatchSelectMode ? `<input type="checkbox" class="cs-doc-select-checkbox" data-id="${escapeHtmlSafe(doc.id)}" ${isSelected ? 'checked' : ''} style="position:static; margin-right:6px;">` : ''}
                        <div class="cs-row-thumb ${isLocked ? 'cs-thumb-locked' : ''}">
                            <img src="${escapeHtmlSafe(doc.thumbnail)}" alt="${escapeHtmlSafe(doc.title)}" loading="lazy" />
                            ${isLocked ? '<div class="cs-thumb-lock-overlay">🔒</div>' : ''}
                        </div>
                        <div class="cs-row-details">
                            <div class="cs-row-title">${escapeHtmlSafe(doc.title)}</div>
                            <div class="cs-row-meta">
                                <span>${escapeHtmlSafe(doc.date || 'আজ')} • ${escapeHtmlSafe(pCount)} পেজ</span>
                                <span class="cs-doc-tag-chip">${escapeHtmlSafe(getDocTagLabel(doc))}</span>
                                ${isLocked ? '<span class="cs-lock-badge">🔒 লক</span>' : ''}
                            </div>
                        </div>
                    </div>
                    ${!isBatchSelectMode ? `<button class="cs-doc-kebab-btn" data-id="${escapeHtmlSafe(doc.id)}" title="অপশন">⋮</button>` : ''}
                </div>
            `;
        }).join('');
    }

    // Attach card/row click handlers
    container.querySelectorAll('.cs-doc-card, .cs-doc-row').forEach(el => {
        el.addEventListener('click', (e) => {
            if (e.target.closest('.cs-doc-kebab-btn')) return;
            const docId = el.dataset.docid;
            if (isBatchSelectMode) {
                if (selectedDocIds.has(docId)) selectedDocIds.delete(docId);
                else selectedDocIds.add(docId);
                updateBatchSelectionUI();
                renderDocumentLibrary(filterQuery);
            } else {
                openDocumentDetail(docId);
            }
        });
    });

    // Attach ⋮ kebab menu handlers
    container.querySelectorAll('.cs-doc-kebab-btn').forEach(btn => {
        btn.addEventListener('click', (e) => {
            e.stopPropagation();
            openDocMenuSheet(btn.dataset.id);
        });
    });

    // Checkbox changes in batch select mode
    container.querySelectorAll('.cs-doc-select-checkbox').forEach(cb => {
        cb.addEventListener('click', (e) => {
            e.stopPropagation();
            const id = cb.dataset.id;
            if (cb.checked) selectedDocIds.add(id);
            else selectedDocIds.delete(id);
            updateBatchSelectionUI();
        });
    });
}

/**
 * -------------------------------------------------------------------------
 * 8B. FILES TAB (SPEC §3: FOLDERS, TAGS & TRASH)
 * -------------------------------------------------------------------------
 */
let activeFilesView = null; // null = overview, or { type: 'all'|'folder'|'tag'|'trash', id, title }

const SPEC_TAGS = [
    { key: 'ID Card', label: 'আইডি কার্ড', icon: '🪪' },
    { key: 'ID Photo', label: 'আইডি ফটো', icon: '📸' },
    { key: 'Book', label: 'বই', icon: '📖' },
    { key: 'Receipts', label: 'রসিদ', icon: '🧾' },
    { key: 'Official', label: 'অফিশিয়াল', icon: '🏛️' }
];

function setupFilesScreen() {
    document.getElementById('btn-create-folder')?.addEventListener('click', () => {
        const name = prompt('নতুন ফোল্ডারের নাম লিখুন:');
        if (name && name.trim()) {
            csEngine.createFolder(name.trim());
            renderFilesScreen();
            showComfortToast(`"${name.trim()}" ফোল্ডার তৈরি হয়েছে!`, '📁');
        }
    });

    document.getElementById('btn-files-back')?.addEventListener('click', () => {
        activeFilesView = null;
        renderFilesScreen();
    });

    document.getElementById('btn-empty-trash')?.addEventListener('click', () => {
        if (!csEngine.trashDocuments.length) return;
        if (confirm('ট্র্যাশের সব ডকুমেন্ট স্থায়ীভাবে মুছে ফেলতে চান?')) {
            csEngine.emptyTrash();
            renderFilesScreen();
            showComfortToast('ট্র্যাশ সম্পূর্ণ খালি করা হয়েছে!', '🧹');
        }
    });
}

function openFilesTrashView() {
    activeFilesView = { type: 'trash', id: 'Trash', title: '🗑️ ট্র্যাশ' };
    navigateToScreen('screen-files');
}

function renderFilesScreen() {
    const overview = document.getElementById('cs-files-overview');
    const detail = document.getElementById('cs-files-detail');
    if (!overview || !detail) return;

    if (!activeFilesView) {
        overview.style.display = 'block';
        detail.style.display = 'none';

        // 1. Folders list
        const foldersEl = document.getElementById('cs-files-folders-list');
        if (foldersEl) {
            const userFoldersHtml = (csEngine.folders || []).map(f => {
                const cnt = csEngine.documents.filter(d => d.folderId === f.id).length;
                return `
                    <div class="cs-files-item" data-ftype="folder" data-fid="${f.id}" data-ftitle="${f.name}">
                        <div class="cs-files-item-left">
                            <span class="cs-files-ico">📁</span>
                            <span class="cs-files-name">${f.name}</span>
                        </div>
                        <div class="cs-files-item-right">
                            <span class="cs-files-count">${cnt}</span>
                            <button class="cs-folder-del-btn" data-del-folder="${f.id}" title="ফোল্ডার মুছুন">✕</button>
                            <span class="cs-files-chevron">›</span>
                        </div>
                    </div>
                `;
            }).join('');

            foldersEl.innerHTML = `
                <div class="cs-files-item" data-ftype="all" data-fid="all" data-ftitle="সকল ডকুমেন্ট">
                    <div class="cs-files-item-left">
                        <span class="cs-files-ico">📂</span>
                        <span class="cs-files-name">সকল ডকুমেন্ট</span>
                    </div>
                    <div class="cs-files-item-right">
                        <span class="cs-files-count">${csEngine.documents.length}</span>
                        <span class="cs-files-chevron">›</span>
                    </div>
                </div>
                ${userFoldersHtml}
            `;
        }

        // 2. Tags list
        const tagsEl = document.getElementById('cs-files-tags-list');
        if (tagsEl) {
            tagsEl.innerHTML = SPEC_TAGS.map(t => {
                const cnt = csEngine.documents.filter(d => d.category === t.key).length;
                return `
                    <div class="cs-files-item" data-ftype="tag" data-fid="${t.key}" data-ftitle="${t.label}">
                        <div class="cs-files-item-left">
                            <span class="cs-files-ico">${t.icon}</span>
                            <span class="cs-files-name">${t.label}</span>
                        </div>
                        <div class="cs-files-item-right">
                            <span class="cs-files-count">${cnt}</span>
                            <span class="cs-files-chevron">›</span>
                        </div>
                    </div>
                `;
            }).join('');
        }

        // 3. Trash
        const trashEl = document.getElementById('cs-files-trash-card');
        if (trashEl) {
            const trashCnt = (csEngine.trashDocuments || []).length;
            trashEl.innerHTML = `
                <div class="cs-files-item danger" data-ftype="trash" data-fid="Trash" data-ftitle="🗑️ ট্র্যাশ">
                    <div class="cs-files-item-left">
                        <span class="cs-files-ico">🗑️</span>
                        <span class="cs-files-name">ট্র্যাশ</span>
                    </div>
                    <div class="cs-files-item-right">
                        <span class="cs-files-count">${trashCnt}</span>
                        <span class="cs-files-chevron">›</span>
                    </div>
                </div>
            `;
        }

        // Attach clicks
        overview.querySelectorAll('.cs-files-item').forEach(row => {
            row.addEventListener('click', (e) => {
                if (e.target.closest('.cs-folder-del-btn')) return;
                activeFilesView = {
                    type: row.dataset.ftype,
                    id: row.dataset.fid,
                    title: row.dataset.ftitle
                };
                renderFilesScreen();
            });
        });

        overview.querySelectorAll('.cs-folder-del-btn').forEach(btn => {
            btn.addEventListener('click', (e) => {
                e.stopPropagation();
                if (confirm('ফোল্ডারটি মুছে ফেলতে চান? (ভেতরের ডকুমেন্টগুলো সকল ডকুমেন্টে থাকবে)')) {
                    csEngine.deleteFolder(btn.dataset.delFolder);
                    renderFilesScreen();
                    renderDocumentLibrary();
                }
            });
        });
    } else {
        overview.style.display = 'none';
        detail.style.display = 'block';

        const titleEl = document.getElementById('cs-files-detail-title');
        const emptyTrashBtn = document.getElementById('btn-empty-trash');
        const docsContainer = document.getElementById('cs-files-docs-container');
        if (titleEl) titleEl.textContent = activeFilesView.title;
        if (emptyTrashBtn) {
            emptyTrashBtn.style.display = activeFilesView.type === 'trash' && (csEngine.trashDocuments || []).length > 0 ? 'inline-flex' : 'none';
        }

        const isTrash = activeFilesView.type === 'trash';
        let list = [];
        if (isTrash) {
            list = [...(csEngine.trashDocuments || [])];
        } else if (activeFilesView.type === 'all') {
            list = [...csEngine.documents];
        } else if (activeFilesView.type === 'folder') {
            list = csEngine.documents.filter(d => d.folderId === activeFilesView.id);
        } else if (activeFilesView.type === 'tag') {
            list = csEngine.documents.filter(d => d.category === activeFilesView.id);
        }

        if (!docsContainer) return;
        if (list.length === 0) {
            docsContainer.innerHTML = `
                <div class="cs-empty-docs-state">
                    <div class="cs-empty-ico">${isTrash ? '🗑️' : '📁'}</div>
                    <p>${isTrash ? 'ট্র্যাশ খালি আছে' : 'এই ফোল্ডারে কোনো ডকুমেন্ট নেই'}</p>
                </div>
            `;
            return;
        }

        docsContainer.innerHTML = list.map(doc => {
            const pCount = doc.pageCount || (doc.pages ? doc.pages.length : 1);
            const isLocked = Boolean(doc.locked);
            return `
                <div class="cs-doc-row" data-docid="${doc.id}">
                    <div class="cs-row-left">
                        <div class="cs-row-thumb ${isLocked ? 'cs-thumb-locked' : ''}">
                            <img src="${doc.thumbnail}" alt="${doc.title}" loading="lazy" />
                            ${isLocked ? '<div class="cs-thumb-lock-overlay">🔒</div>' : ''}
                        </div>
                        <div class="cs-row-details">
                            <div class="cs-row-title">${doc.title}</div>
                            <div class="cs-row-meta">
                                <span>${doc.date || 'আজ'} • ${pCount} পেজ</span>
                                ${isLocked ? '<span class="cs-lock-badge">🔒 লক</span>' : ''}
                            </div>
                        </div>
                    </div>
                    <div class="cs-row-actions">
                        ${isTrash ? `
                            <button class="cs-action-mini btn-trash-restore" data-id="${doc.id}" style="color:var(--cs-teal);">♻️ রিস্টোর</button>
                            <button class="cs-action-mini btn-trash-perm" data-id="${doc.id}" style="color:#ef4444;">🗑️ মুছুন</button>
                        ` : `
                            <button class="cs-doc-kebab-btn" data-id="${doc.id}" title="অপশন">⋮</button>
                        `}
                    </div>
                </div>
            `;
        }).join('');

        if (isTrash) {
            docsContainer.querySelectorAll('.btn-trash-restore').forEach(btn => {
                btn.addEventListener('click', (e) => {
                    e.stopPropagation();
                    csEngine.restoreFromTrash(btn.dataset.id);
                    showAfterLibrarySave('ডকুমেন্ট রিস্টোর করা হয়েছে!', '♻️');
                    renderFilesScreen();
                    renderDocumentLibrary();
                });
            });
            docsContainer.querySelectorAll('.btn-trash-perm').forEach(btn => {
                btn.addEventListener('click', (e) => {
                    e.stopPropagation();
                    if (confirm('ডকুমেন্টটি স্থায়ীভাবে মুছে ফেলতে চান?')) {
                        csEngine.permanentlyDeleteFromTrash(btn.dataset.id);
                        renderFilesScreen();
                    }
                });
            });
        } else {
            docsContainer.querySelectorAll('.cs-doc-row').forEach(row => {
                row.addEventListener('click', (e) => {
                    if (e.target.closest('.cs-doc-kebab-btn')) return;
                    openDocumentDetail(row.dataset.docid);
                });
            });
            docsContainer.querySelectorAll('.cs-doc-kebab-btn').forEach(btn => {
                btn.addEventListener('click', (e) => {
                    e.stopPropagation();
                    openDocMenuSheet(btn.dataset.id);
                });
            });
        }
    }
}

/**
 * -------------------------------------------------------------------------
 * 8C. ACTION SHEETS (DOC ⋮ MENU, SHARE SHEET, MORE SHEET, MOVE FOLDER)
 * -------------------------------------------------------------------------
 */
function closeAllSheets() {
    document.querySelectorAll('.cs-sheet-overlay.active').forEach(s => s.classList.remove('active'));
}

function openDocMenuSheet(docId) {
    const doc = csEngine.documents.find(d => d.id === docId);
    if (!doc) return;
    activeMenuDocId = docId;
    const titleEl = document.getElementById('cs-doc-menu-title');
    if (titleEl) titleEl.textContent = doc.title;
    const lockBtn = document.getElementById('cs-doc-menu-lock-btn');
    if (lockBtn) {
        lockBtn.innerHTML = doc.locked
            ? '<span>🔓</span> আনলক করুন (পিন সরান)'
            : '<span>🔒</span> পিন লক করুন';
    }
    document.getElementById('cs-doc-menu-sheet')?.classList.add('active');
}

function openShareSheet(docId) {
    activeMenuDocId = docId || csEngine.currentDocId;
    document.getElementById('cs-share-sheet')?.classList.add('active');
}

function openMoreSheet(docId) {
    activeMenuDocId = docId || csEngine.currentDocId;
    const doc = csEngine.documents.find(d => d.id === activeMenuDocId);
    const lockBtn = document.getElementById('cs-more-lock-btn');
    if (lockBtn && doc) {
        lockBtn.innerHTML = doc.locked
            ? '<span>🔓</span><span>আনলক</span>'
            : '<span>🔒</span><span>পিন লক</span>';
    }
    document.getElementById('cs-more-sheet')?.classList.add('active');
}

function openMoveFolderModal(docIds) {
    moveTargetDocIds = Array.isArray(docIds) ? docIds : [docIds];
    const listEl = document.getElementById('cs-move-folder-list');
    if (!listEl) return;

    const userFolders = (csEngine.folders || []).map(f => `
        <button class="cs-sheet-item" data-move-target="${escapeHtmlSafe(f.id)}"><span>📁</span> ${escapeHtmlSafe(f.name)}</button>
    `).join('');

    const tags = SPEC_TAGS.map(t => `
        <button class="cs-sheet-item" data-move-target="${t.key}"><span>${t.icon}</span> ${t.label}</button>
    `).join('');

    listEl.innerHTML = `
        <button class="cs-sheet-item" data-move-target="All Docs"><span>📂</span> সকল ডকুমেন্ট</button>
        ${userFolders}
        ${tags}
    `;

    listEl.querySelectorAll('.cs-sheet-item').forEach(btn => {
        btn.addEventListener('click', () => {
            const target = btn.dataset.moveTarget;
            moveTargetDocIds.forEach(id => csEngine.moveDocumentToFolder(id, target));
            closeAllSheets();
            renderDocumentLibrary();
            if (currentActiveScreen === 'screen-files') renderFilesScreen();
            if (currentActiveScreen === 'screen-doc-detail' && csEngine.currentDocId) {
                openDocumentDetail(csEngine.currentDocId, true);
            }
            if (isBatchSelectMode) exitBatchSelectMode();
            showAfterLibrarySave('ডকুমেন্ট সরানো হয়েছে!', '📁');
        });
    });

    document.getElementById('cs-move-folder-modal')?.classList.add('active');
}

function setupActionSheets() {
    // Backdrop click closes sheet
    document.querySelectorAll('.cs-sheet-overlay').forEach(overlay => {
        overlay.addEventListener('click', (e) => {
            if (e.target === overlay) closeAllSheets();
        });
    });

    // Per-doc ⋮ menu actions
    document.querySelectorAll('#cs-doc-menu-sheet [data-doc-action]').forEach(btn => {
        btn.addEventListener('click', () => {
            const action = btn.dataset.docAction;
            const docId = activeMenuDocId;
            const doc = csEngine.documents.find(d => d.id === docId);
            closeAllSheets();
            if (!doc) return;

            if (action === 'share') {
                openShareSheet(docId);
            } else if (action === 'rename') {
                const newName = prompt('নতুন নাম লিখুন:', doc.title);
                if (newName && newName.trim()) {
                    csEngine.renameDocument(docId, newName.trim());
                    renderDocumentLibrary();
                    if (currentActiveScreen === 'screen-files') renderFilesScreen();
                    showAfterLibrarySave('নাম পরিবর্তন করা হয়েছে!', '✏️');
                }
            } else if (action === 'move') {
                openMoveFolderModal([docId]);
            } else if (action === 'pdf') {
                openPDFExportDialog(docId);
            } else if (action === 'lock') {
                handleToggleDocLock(docId);
            } else if (action === 'delete') {
                if (confirm('ডকুমেন্টটি ট্র্যাশে পাঠাতে চান?')) {
                    csEngine.deleteDocument(docId);
                    renderDocumentLibrary();
                    if (currentActiveScreen === 'screen-files') renderFilesScreen();
                    showAfterLibrarySave('ডকুমেন্ট ট্র্যাশে পাঠানো হয়েছে', '🗑️');
                }
            }
        });
    });

    // Share sheet format actions (PDF / JPG / লং ইমেজ / TXT)
    document.querySelectorAll('#cs-share-sheet [data-share-fmt]').forEach(btn => {
        btn.addEventListener('click', () => {
            const fmt = btn.dataset.shareFmt;
            const doc = csEngine.documents.find(d => d.id === (activeMenuDocId || csEngine.currentDocId)) || csEngine.documents[0];
            closeAllSheets();
            if (!doc) return;

            if (fmt === 'pdf') {
                openPDFExportDialog(doc.id);
            } else if (fmt === 'jpg') {
                doc.pages.forEach((p, idx) => {
                    const a = document.createElement('a');
                    a.href = p;
                    a.download = `${doc.title}_Page_${idx + 1}.jpg`;
                    a.click();
                });
                showComfortToast(`${doc.pages.length} টি পেজ JPG হিসেবে সেভ হয়েছে!`, '🖼️');
            } else if (fmt === 'long_image') {
                PDFExporter.exportLongImage(doc, () => {
                    showComfortToast('লং ইমেজ ডাউনলোড সম্পন্ন!', '📜');
                });
            } else if (fmt === 'txt') {
                const txt = document.getElementById('ocr-output')?.value || `${doc.title}\n(${doc.pages.length} পেজ)`;
                const blob = new Blob([txt], { type: 'text/plain;charset=utf-8' });
                const url = URL.createObjectURL(blob);
                const a = document.createElement('a');
                a.href = url;
                a.download = `${doc.title}.txt`;
                a.click();
                URL.revokeObjectURL(url);
                showComfortToast('TXT ফাইল ডাউনলোড হয়েছে!', '📝');
            }
        });
    });

    // Doc Detail More sheet actions
    document.querySelectorAll('#cs-more-sheet [data-more-action]').forEach(btn => {
        btn.addEventListener('click', async () => {
            const action = btn.dataset.moreAction;
            const doc = csEngine.documents.find(d => d.id === (activeMenuDocId || csEngine.currentDocId));
            closeAllSheets();
            if (!doc) return;

            switch (action) {
                case 'rename': {
                    const newName = prompt('ডকুমেন্টের নতুন নাম:', doc.title);
                    if (newName && newName.trim()) {
                        csEngine.renameDocument(doc.id, newName.trim());
                        openDocumentDetail(doc.id, true);
                    }
                    break;
                }
                case 'move':
                    openMoveFolderModal([doc.id]);
                    break;
                case 'pagenum':
                    openPDFExportDialog(doc.id);
                    const pn = document.getElementById('pdf-opt-page-num');
                    if (pn) pn.checked = true;
                    break;
                case 'password':
                    openPDFExportDialog(doc.id);
                    setTimeout(() => document.getElementById('pdf-opt-password')?.focus(), 150);
                    break;
                case 'compress':
                    openCompressedPdfExport(doc.id);
                    openDocumentDetail(doc.id, true);
                    break;
                case 'watermark':
                    navigateToScreen('screen-watermark');
                    break;
                case 'lock':
                    handleToggleDocLock(doc.id);
                    break;
                case 'open-reader':
                    openDocumentReaderModal(doc.id);
                    break;
                case 'toggle-star': {
                    const isStar = csEngine.toggleStarDocument(doc.id);
                    renderDocumentLibrary();
                    showComfortToast(isStar ? '⭐ ডকুমেন্ট স্টার করা হয়েছে!' : 'স্টার সরানো হয়েছে', '⭐');
                    break;
                }
                case 'duplicate-doc': {
                    const copied = csEngine.duplicateDocument(doc.id);
                    if (copied) {
                        renderDocumentLibrary();
                        showComfortToast(`📋 "${copied.title}" তৈরি করা হয়েছে!`, '📋');
                    }
                    break;
                }
                case 'ai-super':
                    applyImageEnhancementToActiveDoc('aiSuperFilter', '🌟 AI সুপার ফিল্টার সম্পন্ন — ছায়া ও ভাঁজ দূর হয়েছে!', '🌟');
                    break;
                case 'dewarp':
                    applyImageEnhancementToActiveDoc('dewarpCurvedCanvas', '📐 বাঁকা পেজ ফ্ল্যাটেন (কার্ভ ডিওয়ার্প) সম্পন্ন!', '📐');
                    break;
                case 'erase-handwriting':
                    applyImageEnhancementToActiveDoc('eraseHandwriting', 'হাতের লেখা মুছে প্রশ্নপত্র পরিষ্কার করা হয়েছে!', '📝');
                    break;
                case 'remove-watermark':
                    applyImageEnhancementToActiveDoc('removeWatermark', 'ওয়াটারমার্ক সফলভাবে রিমুভ করা হয়েছে!', '🧼');
                    break;
                case 'restore-photo':
                    applyImageEnhancementToActiveDoc('restorePhoto', 'পুরনো ছবি ও ডকুমেন্ট রিস্টোর সম্পন্ন!', '🖼️');
                    break;
                case 'demoire':
                    applyImageEnhancementToActiveDoc('removeMoire', 'স্ক্রিন মোয়ারে লাইন রিমুভ সম্পন্ন!', '📺');
                    break;
                case 'hd-restore':
                    applyImageEnhancementToActiveDoc('hdRestoreSharpen', 'ডকুমেন্ট HD শার্পেন রিস্টোর সম্পন্ন!', '✨');
                    break;
                case 'split': {
                    const pageStr = prompt(`কোন পেজ নম্বরটি আলাদা PDF করতে চান? (1 - ${doc.pages.length})`, '1');
                    if (!pageStr) return;
                    const pIdx = Math.max(1, Math.min(doc.pages.length, parseInt(pageStr) || 1)) - 1;
                    const img = await loadImageAsync(doc.pages[pIdx]);
                    if (img) {
                        const c = document.createElement('canvas');
                        c.width = img.naturalWidth || 800;
                        c.height = img.naturalHeight || 1100;
                        c.getContext('2d').drawImage(img, 0, 0);
                        PDFExporter.exportPagesToPDF([c], `${doc.title}_Page_${pIdx + 1}.pdf`, getPreferredPdfPageSize());
                        showComfortToast(`পেজ ${pIdx + 1} আলাদা PDF হিসেবে সেভ হয়েছে!`, '✂️');
                    }
                    break;
                }
                case 'print': {
                    const canvasList = [];
                    for (const p of doc.pages) {
                        const img = await loadImageAsync(p);
                        if (!img) continue;
                        const c = document.createElement('canvas');
                        c.width = img.naturalWidth || 800;
                        c.height = img.naturalHeight || 1100;
                        c.getContext('2d').drawImage(img, 0, 0);
                        canvasList.push(c);
                    }
                    if (canvasList.length) PDFExporter.printCanvasListAsPDF(canvasList, doc.title);
                    break;
                }
                case 'delete':
                    if (confirm('ডকুমেন্টটি ট্র্যাশে পাঠাতে চান?')) {
                        csEngine.deleteDocument(doc.id);
                        navigateToScreen('screen-home');
                        showAfterLibrarySave('ডকুমেন্ট ট্র্যাশে পাঠানো হয়েছে', '🗑️');
                    }
                    break;
            }
        });
    });

    // Add Page sheet
    document.getElementById('btn-addpage-camera')?.addEventListener('click', () => {
        closeAllSheets();
        openCameraViewfinder('docs', null, csEngine.currentDocId);
    });
    document.getElementById('btn-addpage-gallery')?.addEventListener('click', () => {
        closeAllSheets();
        document.getElementById('docdetail-add-page-upload')?.click();
    });
}

/**
 * -------------------------------------------------------------------------
 * 8D. PAGE VIEWER MODAL (SPEC §7: ক্রপ · ঘোরান · ফিল্টার · OCR · অ্যানোটেট · মুছুন)
 * -------------------------------------------------------------------------
 */
function openPageViewer(docId, pageIdx) {
    const doc = csEngine.documents.find(d => d.id === docId);
    if (!doc || !doc.pages.length) return;
    pageViewerDocId = docId;
    pageViewerIndex = Math.max(0, Math.min(doc.pages.length - 1, pageIdx));
    renderPageViewer();
    document.getElementById('cs-page-viewer-modal')?.classList.add('active');
}

function closePageViewer() {
    mediaEpoch++;
    document.getElementById('cs-page-viewer-modal')?.classList.remove('active');
}

function renderPageViewer() {
    const doc = csEngine.documents.find(d => d.id === pageViewerDocId);
    if (!doc || !doc.pages.length) {
        closePageViewer();
        return;
    }
    if (pageViewerIndex >= doc.pages.length) pageViewerIndex = doc.pages.length - 1;
    const imgEl = document.getElementById('pv-image');
    const titleEl = document.getElementById('pv-page-title');
    if (imgEl) imgEl.src = doc.pages[pageViewerIndex];
    if (titleEl) titleEl.textContent = `পেজ ${pageViewerIndex + 1} / ${doc.pages.length}`;
}

function setupPageViewer() {
    document.getElementById('btn-pv-close')?.addEventListener('click', closePageViewer);
    document.getElementById('btn-pv-prev')?.addEventListener('click', () => {
        if (pageViewerIndex > 0) {
            pageViewerIndex--;
            renderPageViewer();
        }
    });
    document.getElementById('btn-pv-next')?.addEventListener('click', () => {
        const doc = csEngine.documents.find(d => d.id === pageViewerDocId);
        if (doc && pageViewerIndex < doc.pages.length - 1) {
            pageViewerIndex++;
            renderPageViewer();
        }
    });

    document.querySelectorAll('#cs-page-viewer-modal [data-pv-action]').forEach(btn => {
        btn.addEventListener('click', async () => {
            const action = btn.dataset.pvAction;
            const doc = csEngine.documents.find(d => d.id === pageViewerDocId);
            if (!doc || !doc.pages[pageViewerIndex]) return;

            if (action === 'crop') {
                const index = pageViewerIndex;
                const source = doc.pages[index];
                closePageViewer();
                openCropScreen(source, { doc, index, source });
            } else if (action === 'rotate') {
                csEngine.currentDocId = doc.id;
                csEngine.rotatePageInCurrentDocument(pageViewerIndex, () => {
                    renderPageViewer();
                    openDocumentDetail(doc.id, true);
                });
            } else if (action === 'filter') {
                const index = pageViewerIndex;
                const source = doc.pages[index];
                const epoch = ++mediaEpoch;
                const img = await loadImageAsync(source);
                if (!img || epoch !== mediaEpoch || pageViewerDocId !== doc.id ||
                    pageViewerIndex !== index || doc.pages[index] !== source) return;
                pageEditTarget = { doc, index, source };
                const c = document.createElement('canvas');
                c.width = img.naturalWidth || 800;
                c.height = img.naturalHeight || 1100;
                c.getContext('2d').drawImage(img, 0, 0);
                csEngine.baseCroppedCanvas = document.createElement('canvas');
                csEngine.baseCroppedCanvas.width = c.width;
                csEngine.baseCroppedCanvas.height = c.height;
                csEngine.baseCroppedCanvas.getContext('2d').drawImage(c, 0, 0);
                csEngine.processedCanvas = c;
                for (const key of ['brightness','contrast','exposure','saturation','sharpness']) csEngine[key] = 0;
                csEngine.currentFilter = 'original';
                closePageViewer();
                openFilterScreen(c);
            } else if (action === 'ocr') {
                ocrPageSelection = { docId: doc.id, pageIndex: pageViewerIndex, source: doc.pages[pageViewerIndex] };
                closePageViewer();
                navigateToScreen('screen-ocr');
                document.getElementById('btn-run-ocr')?.click();
            } else if (action === 'annotate') {
                closePageViewer();
                navigateToScreen('screen-watermark');
            } else if (action === 'delete') {
                if (confirm(`পেজ ${pageViewerIndex + 1} মুছে ফেলতে চান?`)) {
                    csEngine.currentDocId = doc.id;
                    csEngine.removePageFromCurrentDocument(pageViewerIndex);
                    if (doc.pages.length === 0) {
                        closePageViewer();
                        navigateToScreen('screen-home');
                    } else {
                        renderPageViewer();
                        openDocumentDetail(doc.id, true);
                    }
                }
            }
        });
    });
}

/**
 * -------------------------------------------------------------------------
 * 9. DOCUMENT DETAIL & MULTI-PAGE STUDIO (SPEC §7)
 * -------------------------------------------------------------------------
 */
function setupDocumentDetailScreen() {
    document.getElementById('btn-back-to-home')?.addEventListener('click', () => {
        navigateToScreen('screen-home');
        renderDocumentLibrary();
    });

    const titleInput = document.getElementById('docdetail-title');
    if (titleInput) {
        titleInput.addEventListener('change', (e) => {
            if (csEngine.currentDocId) {
                csEngine.renameDocument(csEngine.currentDocId, e.target.value);
            }
        });
    }

    // Top bar share & more
    document.getElementById('btn-share-current-doc')?.addEventListener('click', () => {
        openShareSheet(csEngine.currentDocId);
    });
    document.getElementById('btn-doc-top-more')?.addEventListener('click', () => {
        openMoreSheet(csEngine.currentDocId);
    });

    // Bottom bar: Share
    document.getElementById('btn-doc-share-sheet')?.addEventListener('click', () => {
        openShareSheet(csEngine.currentDocId);
    });

    // Bottom bar: Add Page (opens Camera/Gallery sheet)
    document.getElementById('btn-doc-add-page')?.addEventListener('click', () => {
        document.getElementById('cs-addpage-sheet')?.classList.add('active');
    });

    // Batch Add Pages from Gallery
    const addPageUpload = document.getElementById('docdetail-add-page-upload');
    if (addPageUpload) {
        addPageUpload.addEventListener('change', (e) => {
            if (e.target.files && e.target.files.length) {
                handleBatchFileUpload(e.target.files, csEngine.currentDocId);
                e.target.value = '';
            }
        });
    }

    // Bottom bar: Signature
    document.getElementById('btn-doc-sign-trigger')?.addEventListener('click', () => {
        navigateToScreen('screen-watermark');
    });

    // Bottom bar: Text/Word (OCR)
    document.getElementById('btn-doc-ocr-trigger')?.addEventListener('click', () => {
        navigateToScreen('screen-ocr');
    });

    // Bottom bar: Edit (opens page 0 in Crop/Enhance)
    document.getElementById('btn-doc-edit-trigger')?.addEventListener('click', () => {
        const doc = csEngine.documents.find(d => d.id === csEngine.currentDocId);
        if (!doc || !doc.pages.length) return;
        openCropScreen(doc.pages[0], { doc, index: 0, source: doc.pages[0] });
    });

    // Bottom bar: More
    document.getElementById('btn-doc-more-sheet')?.addEventListener('click', () => {
        openMoreSheet(csEngine.currentDocId);
    });
}

function openDocumentDetail(docId, bypassPinCheck = false) {
    const doc = csEngine.documents.find(d => d.id === docId);
    if (!doc) return;

    // Module 4: Prompt for PIN before opening locked documents
    if (doc.locked && !bypassPinCheck) {
        requestPinModal({
            title: '🔐 লক করা ডকুমেন্ট খুলুন',
            subtitle: `"${doc.title}" খোলার জন্য আপনার ৪–৬ সংখ্যার পিন দিন:`,
            confirmLabel: 'আনলক ও খুলুন'
        }).then((enteredPin) => {
            if (enteredPin === null) return;
            if (csEngine.verifyMasterPin(enteredPin)) {
                openDocumentDetail(docId, true);
            } else {
                showComfortToast('ভুল পিন! সঠিক পিন দিয়ে আবার চেষ্টা করুন।', '❌');
            }
        });
        return;
    }

    csEngine.currentDocId = docId;
    navigateToScreen('screen-doc-detail');

    const titleInput = document.getElementById('docdetail-title');
    if (titleInput) titleInput.value = doc.title;

    const folderChip = document.getElementById('docdetail-folder-chip');
    if (folderChip) {
        folderChip.textContent = doc.locked ? `${getDocTagLabel(doc)} • 🔒 লক` : getDocTagLabel(doc);
    }

    const counter = document.getElementById('docdetail-page-counter');
    if (counter) counter.textContent = `মোট পেজ: ${doc.pages.length}`;

    const container = document.getElementById('docdetail-pages-container');
    if (!container) return;

    container.innerHTML = doc.pages.map((pageSrc, idx) => `
        <div class="cs-docpage-card" data-page-idx="${idx}" draggable="true" title="ড্র্যাগ করে পেজ সাজান">
            <div class="cs-docpage-thumb">
                <img src="${escapeHtmlSafe(pageSrc)}" alt="Page ${idx + 1}" loading="lazy" />
                <span class="cs-docpage-badge">${idx + 1}</span>
            </div>
            <div class="cs-docpage-footer">
                <span class="cs-docpage-num">পেজ ${idx + 1}</span>
                <div class="cs-docpage-reorder">
                    <button class="cs-action-mini btn-page-up" data-idx="${idx}" title="আগে নিন" ${idx === 0 ? 'disabled' : ''}>◀</button>
                    <button class="cs-action-mini btn-page-down" data-idx="${idx}" title="পরে নিন" ${idx === doc.pages.length - 1 ? 'disabled' : ''}>▶</button>
                    <button class="cs-action-mini btn-page-dup" data-idx="${idx}" title="পেজ কপি করুন">📋</button>
                </div>
            </div>
        </div>
    `).join('');

    let dragFromIdx = null;
    // Tap page card = open Page Viewer; Drag-and-drop = reorder pages
    container.querySelectorAll('.cs-docpage-card').forEach(card => {
        card.addEventListener('click', (e) => {
            if (e.target.closest('button')) return;
            const idx = parseInt(card.dataset.pageIdx) || 0;
            openPageViewer(docId, idx);
        });
        card.addEventListener('dragstart', (e) => {
            dragFromIdx = parseInt(card.dataset.pageIdx);
            card.style.opacity = '0.5';
            if (e.dataTransfer) e.dataTransfer.effectAllowed = 'move';
        });
        card.addEventListener('dragend', () => {
            card.style.opacity = '';
            dragFromIdx = null;
        });
        card.addEventListener('dragover', (e) => {
            e.preventDefault();
            card.style.outline = '2px dashed var(--cs-teal)';
        });
        card.addEventListener('dragleave', () => {
            card.style.outline = '';
        });
        card.addEventListener('drop', (e) => {
            e.preventDefault();
            card.style.outline = '';
            const toIdx = parseInt(card.dataset.pageIdx);
            if (dragFromIdx !== null && !Number.isNaN(toIdx) && dragFromIdx !== toIdx) {
                csEngine.reorderPageInCurrentDocument(dragFromIdx, toIdx);
                openDocumentDetail(docId, true);
                showComfortToast(`পেজ ${dragFromIdx + 1} → ${toIdx + 1} স্থানে সরানো হয়েছে`, '↕️');
            }
        });
    });

    // Duplicate Page button
    container.querySelectorAll('.btn-page-dup').forEach(btn => {
        btn.addEventListener('click', (e) => {
            e.stopPropagation();
            const idx = parseInt(btn.dataset.idx);
            csEngine.duplicatePageInCurrentDocument(idx);
            openDocumentDetail(docId, true);
            showComfortToast(`পেজ ${idx + 1} ডুপ্লিকেট করা হয়েছে!`, '📋');
        });
    });

    // Reorder ◀ / ▶
    container.querySelectorAll('.btn-page-up').forEach(btn => {
        btn.addEventListener('click', (e) => {
            e.stopPropagation();
            csEngine.movePageInCurrentDocument(parseInt(btn.dataset.idx), -1);
            openDocumentDetail(docId, true);
        });
    });

    container.querySelectorAll('.btn-page-down').forEach(btn => {
        btn.addEventListener('click', (e) => {
            e.stopPropagation();
            csEngine.movePageInCurrentDocument(parseInt(btn.dataset.idx), 1);
            openDocumentDetail(docId, true);
        });
    });
}

/**
 * -------------------------------------------------------------------------
 * 10. DEDICATED CAMLAB PDF EXPORT MODAL
 * -------------------------------------------------------------------------
 */
function setupPDFExportModal() {
    const modal = document.getElementById('cs-pdf-export-modal');

    // Compression level pills
    document.querySelectorAll('input[name="pdf_compress"]').forEach(radio => {
        radio.parentElement.addEventListener('click', () => {
            document.querySelectorAll('input[name="pdf_compress"]').forEach(r => {
                r.parentElement.classList.remove('active');
            });
            radio.parentElement.classList.add('active');
            radio.checked = true;
        });
    });

    // Download PDF Button
    const downloadButton = document.getElementById('btn-download-final-pdf');
    downloadButton?.addEventListener('click', async () => {
        const doc = csEngine.documents.find(d => d.id === csEngine.currentDocId) || csEngine.documents[0];
        if (!doc?.pages?.length || downloadButton.disabled) return;

        const qualityMode = document.querySelector('input[name="pdf_compress"]:checked')?.value
            || localStorage.getItem('camlab_pdf_quality') || 'original';
        const jpegQuality = ({ medium: 0.75, low: 0.55 })[qualityMode] || 0.95;
        const addPageNumbers = Boolean(document.getElementById('pdf-opt-page-num')?.checked);
        const watermarkNote = Boolean(document.getElementById('pdf-opt-watermark-note')?.checked);
        const password = document.getElementById('pdf-opt-password')?.value || '';
        const searchable = Boolean(document.getElementById('pdf-opt-searchable')?.checked);
        const status = document.getElementById('pdf-ocr-status');
        status.hidden = false;
        status.textContent = '⏳ PDF তৈরি হচ্ছে...';
        downloadButton.disabled = true;
        try {
            if ((searchable || password.trim()) && !window.jspdf?.jsPDF) {
                throw new Error('এই PDF-এর জন্য PDF লাইব্রেরি দরকার। পেজটি রিলোড করে আবার চেষ্টা করুন।');
            }
            const pageSources = doc.pages.slice();
            const canvases = [];
            const ocrPages = [];
            const missing = [];
            for (const [pageIndex, dataUrl] of pageSources.entries()) {
                const img = await loadImageAsync(dataUrl);
                if (!img) throw new Error(`পেজ ${pageIndex + 1} পড়া যায়নি। PDF সেভ করা হয়নি।`);
                const c = document.createElement('canvas');
                c.width = img.naturalWidth;
                c.height = img.naturalHeight;
                c.getContext('2d').drawImage(img, 0, 0);
                canvases.push(c);

                if (searchable) {
                    const stored = doc.pageOcr?.[pageIndex];
                    if (OCREngine.isRecognizedText(stored)) ocrPages[pageIndex] = stored;
                    else missing.push(pageIndex);
                }
            }

            if (missing.length) {
                let recognized;
                try {
                    recognized = await ocrEngine.recognizePages(missing.map(index => canvases[index]), 'ben+eng',
                        ({ progress }) => {
                            status.textContent = `⏳ বাংলা ও ইংরেজি OCR: ${Math.round(progress * 100)}%`;
                        });
                } catch (err) {
                    console.warn('Searchable PDF OCR failed:', err);
                    throw new Error('OCR চালু হয়নি। ভাষার প্যাক লোড করে আবার চেষ্টা করুন, অথবা OCR বন্ধ করে সাধারণ PDF সেভ করুন।');
                }
                missing.forEach((index, position) => {
                    const recognizedText = recognized[position];
                    ocrPages[index] = recognizedText;
                    if (doc.pages[index] === pageSources[index] && OCREngine.isRecognizedText(recognizedText)) {
                        csEngine.savePageOcrText(doc.id, index, recognizedText, false);
                    }
                });
                csEngine.saveToStorage();
            }
            if (searchable && !ocrPages.some(OCREngine.isRecognizedText)) {
                throw new Error('কোনো পেজে লেখা শনাক্ত হয়নি। সাধারণ PDF সেভ করতে OCR অপশন বন্ধ করুন।');
            }

            await PDFExporter.exportPagesToPDF(canvases, `${doc.title}.pdf`, getPreferredPdfPageSize(), {
                addPageNumbers,
                watermarkNote,
                password,
                jpegQuality,
                ocrPages,
                metadata: {
                    title: doc.title || 'Cam Lab Document',
                    subject: doc.category || 'Scanned Document',
                    author: (JSON.parse(localStorage.getItem('camlab_profile_v1') || '{}').name) || 'Cam Lab User',
                    creator: 'Cam Lab Studio'
                }
            });
            modal.classList.remove('active');
            status.hidden = true;
            if (searchable && canvases.some((_, i) => !OCREngine.isRecognizedText(ocrPages[i]))) {
                showComfortToast('PDF সেভ হয়েছে। লেখা শনাক্ত হওয়া পেজগুলোতে সার্চ করা যাবে।', '📄');
            }
        } catch (error) {
            status.textContent = error.message || 'PDF সেভ করা যায়নি।';
        } finally {
            downloadButton.disabled = false;
        }
    });

    // Print Direct PDF Button
    document.getElementById('btn-print-direct-pdf')?.addEventListener('click', async () => {
        const doc = csEngine.documents.find(d => d.id === csEngine.currentDocId) || csEngine.documents[0];
        if (!doc) return;

        const canvasList = [];
        for (const p of doc.pages) {
            const im = await loadImageAsync(p);
            if (!im) continue;
            const c = document.createElement('canvas');
            c.width = im.naturalWidth || 800;
            c.height = im.naturalHeight || 1100;
            c.getContext('2d').drawImage(im, 0, 0);
            canvasList.push(c);
        }

        modal.classList.remove('active');
        PDFExporter.printCanvasListAsPDF(canvasList, doc.title);
    });
}

function openCompressedPdfExport(docId) {
    openPDFExportDialog(docId);
    document.getElementById('pdf-comp-low')?.click();
}

function openPDFExportDialog(docId) {
    const doc = csEngine.documents.find(d => d.id === docId) || csEngine.documents[0];
    if (!doc) return;

    csEngine.currentDocId = doc.id;
    const modal = document.getElementById('cs-pdf-export-modal');
    if (!modal) return;
    modal.classList.add('active');

    // Sync default quality from Me tab setting
    const defQual = localStorage.getItem('camlab_pdf_quality') || 'original';
    document.querySelectorAll('input[name="pdf_compress"]').forEach(r => {
        const match = r.value === defQual;
        r.checked = match;
        r.parentElement.classList.toggle('active', match);
    });

    document.getElementById('pdf-doc-name-display').textContent = `${doc.title}.pdf`;
    document.getElementById('pdf-page-count-display').textContent = `${doc.pages.length} টি পেজ অন্তর্ভুক্ত`;

    // Estimate file size
    const estMb = ((doc.pages.length * 450) / 1024).toFixed(1);
    document.getElementById('pdf-est-size-display').textContent = `~${estMb} MB`;
}

/**
 * -------------------------------------------------------------------------
 * 11. AUTHENTIC 3-STEP ID CARD SCANNER WORKFLOW
 * -------------------------------------------------------------------------
 */
function setupIDCardScanner() {
    // Template selection (NID, Driver License, Passport)
    document.querySelectorAll('.cs-template-btn[data-tmpl]').forEach(btn => {
        btn.addEventListener('click', () => {
            document.querySelectorAll('.cs-template-btn[data-tmpl]').forEach(b => b.classList.remove('active'));
            btn.classList.add('active');
            const tmpl = btn.dataset.tmpl;
            idCardScanner.setTemplate(tmpl);
            updateIDCardWorkflowView();
        });
    });

    // Camera open specifically for ID Card
    document.getElementById('btn-idcard-open-cam')?.addEventListener('click', () => {
        openCameraViewfinder('id_card');
    });

    // Step file upload
    const fileInput = document.getElementById('idcard-step-upload');
    if (fileInput) {
        fileInput.addEventListener('change', (e) => {
            const file = e.target.files[0];
            fileInput.value = '';
            if (!file) return;
            if (file.size > 15 * 1024 * 1024) {
                showComfortToast('ছবির ফাইল ১৫ মেগাবাইটের মধ্যে দিন।', '⚠️');
                return;
            }
            const side = idCardScanner.currentStep === 1 ? 'front' : 'back';
            const version = ++idCardScanner.captureVersion;
            const reader = new FileReader();
            reader.onerror = () => {
                if (version === idCardScanner.captureVersion) showComfortToast('ছবি খোলা যায়নি।', '⚠️');
            };
            reader.onload = () => {
                if (version !== idCardScanner.captureVersion) return;
                idCardScanner.loadSide(side, reader.result, handleIDSideLoaded);
            };
            reader.readAsDataURL(file);
        });
    }

    // Watermark text change
    const wmInput = document.getElementById('idcard-watermark-text');
    if (wmInput) {
        wmInput.addEventListener('input', (e) => {
            idCardScanner.antiTheftWatermark = e.target.value;
            updateIDCardA4Preview();
        });
    }

    // Layout mode
    const layoutSel = document.getElementById('idcard-layout-mode');
    if (layoutSel) {
        layoutSel.addEventListener('change', (e) => {
            idCardScanner.layout = e.target.value;
            updateIDCardA4Preview();
        });
    }

    // Filter mode
    const filterSel = document.getElementById('idcard-filter-mode');
    if (filterSel) {
        filterSel.addEventListener('change', (e) => {
            idCardScanner.setFilter(e.target.value);
            updateIDCardWorkflowView();
        });
    }

    // Download A4 PDF
    document.getElementById('btn-idcard-pdf-download')?.addEventListener('click', () => {
        try { idCardScanner.downloadA4PDF(); }
        catch (error) { showComfortToast(error.message, '⚠️'); }
    });

    // Print A4 Sheet
    document.getElementById('btn-idcard-print')?.addEventListener('click', () => {
        const sheet = idCardScanner.generateA4Sheet();
        if (sheet) PDFExporter.printCanvasListAsPDF([sheet], 'ID Card Copy A4', '210mm 297mm');
        else showComfortToast(idCardScanner.getA4Layout().error, '⚠️');
    });

    // Retake button
    document.getElementById('btn-idcard-retake')?.addEventListener('click', () => {
        idCardScanner.reset();
        updateIDCardWorkflowView();
    });
}

function handleIDSideLoaded(canvas) {
    if (canvas) updateIDCardWorkflowView();
    else showComfortToast('ছবি খোলা যায়নি বা ১৬ মেগাপিক্সেলের বেশি।', '⚠️');
}

function updateIDCardWorkflowView() {
    const step1 = document.getElementById('idstep-1-indicator');
    const step2 = document.getElementById('idstep-2-indicator');
    const step3 = document.getElementById('idstep-3-indicator');
    const captureView = document.getElementById('idcard-capture-view');
    const a4View = document.getElementById('idcard-a4-view');
    const captureTitle = document.getElementById('idcard-capture-title');

    // Update Indicators
    if (step1) step1.classList.toggle('active', idCardScanner.currentStep >= 1);
    if (step2) step2.classList.toggle('active', idCardScanner.currentStep >= 2);
    if (step3) step3.classList.toggle('active', idCardScanner.currentStep >= 3);

    // Front / Back preview thumbnails
    const frontBox = document.getElementById('idcard-front-preview-box');
    if (frontBox) {
        frontBox.innerHTML = idCardScanner.frontCanvas ?
            `<img src="${idCardScanner.frontCanvas.toDataURL()}" style="max-height:100%; max-width:100%; border-radius:4px;" />` :
            `<span class="cs-placeholder-text">খালি</span>`;
    }

    const backBox = document.getElementById('idcard-back-preview-box');
    if (backBox) {
        backBox.innerHTML = idCardScanner.backCanvas ?
            `<img src="${idCardScanner.backCanvas.toDataURL()}" style="max-height:100%; max-width:100%; border-radius:4px;" />` :
            `<span class="cs-placeholder-text">খালি</span>`;
    }

    if (idCardScanner.currentStep < 3) {
        if (captureView) captureView.style.display = 'block';
        if (a4View) a4View.style.display = 'none';

        if (captureTitle) {
            if (idCardScanner.currentStep === 1) {
                captureTitle.textContent = 'কার্ডের সামনের পাতা ফ্রেমের মাঝে রাখুন (Front Side)';
            } else {
                captureTitle.textContent = 'কার্ডটি উল্টে পেছনের পাতা ফ্রেমের মাঝে রাখুন (Back Side)';
            }
        }
    } else {
        if (captureView) captureView.style.display = 'none';
        if (a4View) {
            a4View.style.display = 'grid';
            updateIDCardA4Preview();
        }
    }
}

function updateIDCardA4Preview() {
    const container = document.getElementById('idcard-a4-canvas-container');
    if (!container) return;

    idCardScanner.antiTheftWatermark = document.getElementById('idcard-watermark-text').value;
    const sheet = idCardScanner.generateA4Sheet();
    container.replaceChildren();
    if (!sheet) { container.textContent = idCardScanner.getA4Layout().error; return; }
    sheet.style.maxWidth = '100%';
    sheet.style.maxHeight = '480px';
    sheet.style.boxShadow = '0 10px 30px rgba(0,0,0,0.5)';
    sheet.style.borderRadius = '4px';
    container.appendChild(sheet);
}

/**
 * -------------------------------------------------------------------------
 * 12. CONTINUOUS AUTO-CROP CAMERA VIEWFINDER, BACKGROUND QUEUE & COMPLETE BAR
 * -------------------------------------------------------------------------
 */
let cameraDetectTimer = null;
let consecutiveDetections = 0;
let autoCaptureActive = false; // Manual shutter click only — never auto-click

// Continuous Scanning & Background Auto-Crop Session State
let cameraSessionPages = [];
let cameraBatchSession = null;
let cameraRequest = 0;
let pendingBgCount = 0;
let cameraTargetDocId = null;
let prevFrameGray = null;
let lastCapturedGray = null;
let captureCooldownUntil = 0;
let latestDetectedCorners = null;
let webMissedFrames = 0;
let pageEditTarget = null;

function syncAutoCaptureUI() {
    const autoCapBtn = document.getElementById('cs-btn-toggle-autocapture');
    if (autoCapBtn) {
        autoCapBtn.classList.toggle('active', autoCaptureActive);
        autoCapBtn.textContent = autoCaptureActive ? '⚙ অটো: চালু' : '⚙ অটো: বন্ধ';
    }
    const meSwitch = document.getElementById('setting-auto-capture');
    if (meSwitch) meSwitch.checked = autoCaptureActive;
}

function updateSingleBatchUI() {
    const btnSingle = document.getElementById('cs-btn-mode-single');
    const btnBatch = document.getElementById('cs-btn-mode-batch');
    const completeBtn = document.getElementById('cs-btn-camera-complete');
    const flipBtn = document.getElementById('cs-btn-camera-flip');

    if (btnSingle) btnSingle.classList.toggle('active', !isCameraBatchMode);
    if (btnBatch) btnBatch.classList.toggle('active', isCameraBatchMode);
    if (completeBtn) {
        completeBtn.style.display = (isCameraBatchMode || cameraSessionPages.length > 0) ? 'inline-flex' : 'none';
    }
    if (flipBtn) {
        flipBtn.style.display = (isCameraBatchMode && cameraSessionPages.length > 0) ? 'none' : 'flex';
    }
}

function setupCameraViewfinder() {
    const video = document.getElementById('cs-camera-video');
    const shutterBtn = document.getElementById('cs-btn-shutter');
    const closeBtn = document.getElementById('cs-btn-close-camera');
    const importInput = document.getElementById('cs-camera-import-file');
    const autoCapBtn = document.getElementById('cs-btn-toggle-autocapture');
    const flipBtn = document.getElementById('cs-btn-camera-flip');
    const torchBtn = document.getElementById('cs-btn-camera-torch');
    const flashLabel = document.getElementById('cs-flash-label');
    const gridBtn = document.getElementById('cs-btn-camera-grid');
    const gridOverlay = document.getElementById('cs-camera-grid-overlay');
    const completeBtn = document.getElementById('cs-btn-camera-complete');
    const undoBtn = document.getElementById('cs-btn-camera-undo');
    const btnSingle = document.getElementById('cs-btn-mode-single');
    const btnBatch = document.getElementById('cs-btn-mode-batch');

    // Single / Batch toggle
    if (btnSingle) {
        btnSingle.addEventListener('click', () => {
            if (cameraBatchSession?.queue.pending || cameraSessionPages.length) {
                showCameraBgToast('আগের ব্যাচটি আগে শেষ করুন বা বাতিল করুন।', false);
                return;
            }
            isCameraBatchMode = false;
            updateSingleBatchUI();
        });
    }
    if (btnBatch) {
        btnBatch.addEventListener('click', () => {
            isCameraBatchMode = true;
            updateSingleBatchUI();
        });
    }
    updateSingleBatchUI();

    // Camera Flip (Rear / Front Switch)
    if (flipBtn) {
        flipBtn.addEventListener('click', () => {
            currentFacingMode = currentFacingMode === 'environment' ? 'user' : 'environment';
            closeCameraViewfinder(false);
            openCameraViewfinder(csEngine.activeCameraMode, currentFacingMode, cameraTargetDocId, true);
        });
    }

    // Flash mode cycle: auto -> on -> off (Spec §4)
    if (torchBtn) {
        torchBtn.addEventListener('click', async () => {
            const modes = ['auto', 'on', 'off'];
            const labels = { auto: 'অটো', on: 'অন', off: 'অফ' };
            currentFlashMode = modes[(modes.indexOf(currentFlashMode) + 1) % modes.length];
            if (flashLabel) flashLabel.textContent = labels[currentFlashMode];
            torchBtn.setAttribute('aria-label', 'ফ্ল্যাশ: ' + labels[currentFlashMode]);
            torchBtn.style.color = currentFlashMode === 'on' ? '#10B981' : (currentFlashMode === 'off' ? '#94A3B8' : '#FFFFFF');

            if (cameraMediaStream) {
                const track = cameraMediaStream.getVideoTracks()[0];
                try {
                    const capabilities = track?.getCapabilities ? track.getCapabilities() : {};
                    if (capabilities.torch) {
                        currentFlashTorch = currentFlashMode === 'on';
                        await track.applyConstraints({ advanced: [{ torch: currentFlashTorch }] });
                    }
                } catch (err) {
                    console.warn('Torch error:', err);
                }
            }
        });
    }

    // Grid Guidelines Toggle
    if (gridBtn && gridOverlay) {
        gridBtn.addEventListener('click', () => {
            showCameraGrid = !showCameraGrid;
            gridOverlay.style.display = showCameraGrid ? 'block' : 'none';
            gridBtn.setAttribute('aria-pressed', String(showCameraGrid));
            gridBtn.style.color = showCameraGrid ? '#10B981' : '#FFFFFF';
        });
    }

    // Auto-capture toggle (persisted in localStorage, synced with Me tab)
    if (autoCapBtn) {
        syncAutoCaptureUI();
        autoCapBtn.addEventListener('click', () => {
            autoCaptureActive = !autoCaptureActive;
            localStorage.setItem('camlab_auto_capture', String(autoCaptureActive));
            syncAutoCaptureUI();
            consecutiveDetections = 0;
        });
    }

    // 10-Mode Carousel (Spec §4)
    const modeButtons = document.querySelectorAll('.cs-camera-mode-btn');
    modeButtons.forEach(btn => {
        btn.addEventListener('click', () => {
            if (btn.dataset.mode !== csEngine.activeCameraMode &&
                    (cameraBatchSession?.queue.pending || cameraSessionPages.length)) {
                showCameraBgToast('মোড বদলানোর আগে ব্যাচটি শেষ করুন বা বাতিল করুন।', false);
                return;
            }
            modeButtons.forEach(b => b.classList.remove('active'));
            btn.classList.add('active');
            btn.scrollIntoView({ behavior: 'smooth', inline: 'center', block: 'nearest' });

            const mode = btn.dataset.mode;
            csEngine.activeCameraMode = mode;
            updateCameraModeGuides(mode);
            consecutiveDetections = 0;
        });
    });

    // Shutter Button
    if (shutterBtn) {
        shutterBtn.addEventListener('click', () => {
            if (!video || video.readyState < 2 || cameraBatchSession?.finalizing) return;
            const mode = csEngine.activeCameraMode;

            // Single-shot modes or when Single ('একক') is selected
            const singleOnlyModes = ['id_photo', 'id_card', 'ocr', 'qr', 'to_word', 'to_excel', 'count'];
            if (!isCameraBatchMode || singleOnlyModes.includes(mode)) {
                triggerCameraShutterFlash();
                const snapCanvas = document.createElement('canvas');
                snapCanvas.width = video.videoWidth || 1280;
                snapCanvas.height = video.videoHeight || 720;
                const ctx = snapCanvas.getContext('2d');
                ctx.drawImage(video, 0, 0, snapCanvas.width, snapCanvas.height);
                const dataUrl = snapCanvas.toDataURL('image/jpeg', 0.94);
                if (!dataUrl.startsWith('data:image/jpeg;base64,')) return;
                const targetId = cameraTargetDocId;
                closeCameraViewfinder();
                handleCapturedImage(dataUrl, mode, targetId);
                return;
            }

            // Batch mode: continuous background capture
            if (triggerContinuousCameraCapture(latestDetectedCorners)) {
                captureCooldownUntil = Date.now() + 1800;
                consecutiveDetections = 0;
            }
        });
    }

    // Undo Last Scanned Page in Current Batch Session
    if (undoBtn) {
        undoBtn.addEventListener('click', (e) => {
            e.stopPropagation();
            if (cameraBatchSession?.finalizing) return;
            if (cameraSessionPages.length > 0) {
                cameraBatchSession.bytes -= cameraSessionPages.pop().length;
                lastCapturedGray = null;
                updateCameraSessionUI();
                showCameraBgToast('↩️ সর্বশেষ পেজটি বাদ দেওয়া হয়েছে', false, 1800);
            }
        });
    }

    // Complete Button: Finish Batch Session
    if (completeBtn) {
        completeBtn.addEventListener('click', () => {
            finalizeContinuousCameraSession();
        });
    }

    if (importInput) {
        importInput.addEventListener('change', (e) => {
            const files = Array.from(e.target.files || []);
            e.target.value = '';
            if (!files.length || !cameraBatchSession || cameraBatchSession.finalizing) return;
            const mode = csEngine.activeCameraMode;
            const fullSession = document.getElementById('cs-camera-overlay')?.classList.contains('active');
            const isBatchMode = isCameraBatchMode && ['docs', 'book', 'whiteboard'].includes(mode);
            if (fullSession && (cameraBatchSession.queue.pending || cameraSessionPages.length)) {
                if (files.length + cameraBatchSession.queue.pending > 12 ||
                        files.reduce((sum, file) => sum + file.size, 0) > CAMLAB_BATCH_INPUT_BYTES ||
                        files.length + cameraBatchSession.accepted > CAMLAB_BATCH_LIMIT) {
                    showCameraBgToast('ব্যাচের সীমা ছাড়িয়েছে। কম ছবি বাছাই করুন। কোনো নতুন ফাইল যোগ হয়নি।', false);
                    return;
                }
                if (!isBatchMode) {
                    showCameraBgToast('আগের ব্যাচটি আগে শেষ করুন বা বাতিল করুন।', false);
                    return;
                }
                for (const file of files) enqueueCameraCapture(file, mode);
                return;
            }
            const targetId = cameraTargetDocId;
            if (files.length > 1) {
                if (['id_photo', 'id_card', 'ocr', 'qr', 'to_word', 'to_excel', 'count'].includes(mode)) {
                    showComfortToast('এই মোডে একবারে একটি ছবি নিন। কোনো পেজ যোগ হয়নি।', '⚠️');
                    return;
                }
                void handleBatchFileUpload(files, targetId, null, mode);
            } else {
                void handleBatchFileUpload(files, targetId, source => handleCapturedImage(source, mode, targetId));
            }
        });
    }

    if (closeBtn) {
        closeBtn.addEventListener('click', () => {
            if (cameraSessionPages.length > 0 || pendingBgCount > 0) {
                if (confirm(`আপনি ${cameraSessionPages.length}টি পেজ স্ক্যান করেছেন। সেভ করতে "OK" চাপুন অথবা বাতিল করতে "Cancel" চাপুন।`)) {
                    finalizeContinuousCameraSession();
                    return;
                }
            }
            cameraSessionPages = [];
            pendingBgCount = 0;
            closeCameraViewfinder();
        });
    }
}

function updateCameraModeGuides(mode) {
    const faceGuide = document.getElementById('cs-biometric-face-guide');
    const liveFrame = document.getElementById('cs-camera-live-frame');
    const bookGuide = document.getElementById('cs-book-split-guide');
    const quadCanvas = document.getElementById('cs-camera-quad-canvas');

    if (faceGuide) {
        faceGuide.style.display = mode === 'id_photo' ? 'block' : 'none';
    }
    if (liveFrame) {
        liveFrame.style.display = mode === 'id_photo' ? 'none' : 'flex';
        liveFrame.classList.remove('detected');
    }
    if (bookGuide) {
        bookGuide.style.display = mode === 'book' ? 'block' : 'none';
    }
    if (quadCanvas && mode === 'id_photo') {
        const qCtx = quadCanvas.getContext('2d');
        qCtx.clearRect(0, 0, quadCanvas.width, quadCanvas.height);
    }
}

function updateCameraSessionUI() {
    const thumbWrap = document.getElementById('cs-camera-thumb-wrap');
    const galleryLbl = document.getElementById('cs-camera-gallery-label');
    const lastThumb = document.getElementById('cs-camera-last-thumb');
    const badge = document.getElementById('cs-camera-page-badge');
    const completeBtn = document.getElementById('cs-btn-camera-complete');
    const completeCount = document.getElementById('cs-camera-complete-count');

    const count = cameraSessionPages.length;
    if (completeCount) completeCount.textContent = count;

    if (completeBtn) {
        completeBtn.disabled = Boolean(cameraBatchSession?.finalizing) || (count === 0 && pendingBgCount === 0);
        if (pendingBgCount > 0) {
            completeBtn.innerHTML = `⏳ প্রসেস হচ্ছে... (<span id="cs-camera-complete-count">${count}</span>)`;
        } else {
            completeBtn.innerHTML = `✓ সম্পন্ন (<span id="cs-camera-complete-count">${count}</span>)`;
        }
    }

    if (thumbWrap && lastThumb && badge) {
        if (count > 0) {
            thumbWrap.style.display = 'block';
            if (galleryLbl) galleryLbl.style.display = 'none';
            lastThumb.src = cameraSessionPages[count - 1];
            badge.textContent = count;
        } else {
            thumbWrap.style.display = 'none';
            if (galleryLbl) galleryLbl.style.display = 'flex';
        }
    }
    updateSingleBatchUI();
}

let bgToastHideTimer = null;
function showCameraBgToast(message, showSpinner = true, autoHideMs = 0) {
    const toast = document.getElementById('cs-camera-bg-toast');
    const textEl = document.getElementById('cs-camera-bg-toast-text');
    const spinner = document.getElementById('cs-camera-bg-spinner');
    if (!toast || !textEl) return;

    if (bgToastHideTimer) {
        clearTimeout(bgToastHideTimer);
        bgToastHideTimer = null;
    }

    textEl.textContent = message;
    if (spinner) spinner.style.display = showSpinner ? 'inline-block' : 'none';
    toast.style.display = 'flex';

    if (autoHideMs > 0 && pendingBgCount === 0) {
        bgToastHideTimer = setTimeout(() => {
            if (pendingBgCount === 0) toast.style.display = 'none';
        }, autoHideMs);
    }
}

function triggerCameraShutterFlash() {
    const flashEl = document.getElementById('cs-camera-shutter-flash');
    if (!flashEl) return;
    flashEl.classList.add('flash');
    setTimeout(() => {
        flashEl.classList.remove('flash');
    }, 160);
}

/**
 * Draw real-time detected green boundary polygon around page/book on #cs-camera-quad-canvas
 */
function drawLiveCameraQuad(corners320, isSteadyLock = false) {
    const quadCanvas = document.getElementById('cs-camera-quad-canvas');
    const video = document.getElementById('cs-camera-video');
    if (!quadCanvas || !video) return;

    const rect = quadCanvas.getBoundingClientRect();
    if (rect.width === 0 || rect.height === 0) return;

    if (quadCanvas.width !== Math.round(rect.width) || quadCanvas.height !== Math.round(rect.height)) {
        quadCanvas.width = Math.round(rect.width);
        quadCanvas.height = Math.round(rect.height);
    }

    const ctx = quadCanvas.getContext('2d');
    ctx.clearRect(0, 0, quadCanvas.width, quadCanvas.height);

    if (!corners320 || corners320.length < 8) return;

    // Map 320x240 coordinates to video object-fit: cover display coordinates
    const vw = video.videoWidth || 1280;
    const vh = video.videoHeight || 720;
    const cw = quadCanvas.width;
    const ch = quadCanvas.height;

    const scale = Math.max(cw / vw, ch / vh);
    const dispW = vw * scale;
    const dispH = vh * scale;
    const offsetX = (cw - dispW) / 2;
    const offsetY = (ch - dispH) / 2;

    const mapPt = (pt) => ({
        x: offsetX + (pt.x / 320) * dispW,
        y: offsetY + (pt.y / 240) * dispH
    });

    const tl = mapPt(corners320[0]);
    const tr = mapPt(corners320[2]);
    const br = mapPt(corners320[4]);
    const bl = mapPt(corners320[6]);

    ctx.save();
    ctx.beginPath();
    ctx.moveTo(tl.x, tl.y);
    ctx.lineTo(tr.x, tr.y);
    ctx.lineTo(br.x, br.y);
    ctx.lineTo(bl.x, bl.y);
    ctx.closePath();

    ctx.fillStyle = isSteadyLock ? 'rgba(0, 230, 184, 0.24)' : 'rgba(0, 196, 154, 0.14)';
    ctx.fill();

    ctx.lineWidth = isSteadyLock ? 3.5 : 2.5;
    ctx.strokeStyle = isSteadyLock ? '#00FFBB' : '#00C49A';
    ctx.shadowColor = 'rgba(0, 255, 187, 0.6)';
    ctx.shadowBlur = 10;
    ctx.stroke();

    // If Book mode, draw center spine split line inside the detected book quad
    if (csEngine.activeCameraMode === 'book') {
        const topMid = { x: (tl.x + tr.x) / 2, y: (tl.y + tr.y) / 2 };
        const btmMid = { x: (bl.x + br.x) / 2, y: (bl.y + br.y) / 2 };
        ctx.beginPath();
        ctx.setLineDash([7, 5]);
        ctx.moveTo(topMid.x, topMid.y);
        ctx.lineTo(btmMid.x, btmMid.y);
        ctx.strokeStyle = '#FFD166';
        ctx.lineWidth = 2.5;
        ctx.stroke();
        ctx.setLineDash([]);
    }

    // Draw corner handles
    [tl, tr, br, bl].forEach(p => {
        ctx.beginPath();
        ctx.arc(p.x, p.y, 6, 0, Math.PI * 2);
        ctx.fillStyle = '#00FFBB';
        ctx.fill();
        ctx.lineWidth = 2;
        ctx.strokeStyle = '#ffffff';
        ctx.stroke();
    });

    ctx.restore();
}

/**
 * Capture frame and auto-crop in background WITHOUT closing camera
 */
function enqueueCameraCapture(source, mode, corners = null) {
    const session = cameraBatchSession;
    if (!session || session.finalizing || session.queue.signal.aborted) return false;
    if (session.accepted >= CAMLAB_BATCH_LIMIT) {
        showCameraBgToast('এক ব্যাচে সর্বোচ্চ ৫০টি ক্যাপচার। এই ব্যাচটি শেষ করুন।', false);
        return false;
    }
    const job = session.queue.add(async signal => {
        const dataUrl = source instanceof File ? await camlabReadImageFile(source, signal) : source;
        const result = await camlabProcessMedia(csEngine, dataUrl, mode, signal, corners);
        const size = result.reduce((sum, page) => sum + page.length, 0);
        if (session.bytes + size > CAMLAB_BATCH_OUTPUT_CHARS || cameraSessionPages.length + result.length > CAMLAB_BATCH_LIMIT) {
            throw new Error('Camera batch output limit reached');
        }
        return { result, size };
    });
    if (!job) {
        showCameraBgToast('১২টি ক্যাপচার অপেক্ষায় আছে। কিছুক্ষণ অপেক্ষা করুন।', false);
        return false;
    }

    session.accepted++;
    pendingBgCount = session.queue.pending;
    updateCameraSessionUI();
    const current = () => cameraBatchSession === session && !session.queue.signal.aborted;
    void job.then(({ result, size }) => {
        if (!current()) return;
        session.bytes += size;
        cameraSessionPages.push(...result);
    }, error => {
        if (!current()) return;
        console.warn('Camera batch page failed:', error);
        session.failures++;
        showCameraBgToast('একটি ক্যাপচার প্রসেস করা যায়নি। সেটি যোগ হয়নি।', false);
    }).finally(() => {
        if (!current()) return;
        pendingBgCount = session.queue.pending;
        updateCameraSessionUI();
    });
    return true;
}

function triggerContinuousCameraCapture(detectedCorners320 = null) {
    const video = document.getElementById('cs-camera-video');
    if (!video || video.readyState < 2 || !video.videoWidth || !video.videoHeight) return false;
    if (!cameraBatchSession || cameraBatchSession.finalizing || cameraBatchSession.queue.pending >= 12) {
        showCameraBgToast('পেজ প্রসেস হচ্ছে। অপেক্ষা করুন।', false);
        return false;
    }

    try {
        const canvas = document.createElement('canvas');
        canvas.width = video.videoWidth;
        canvas.height = video.videoHeight;
        canvas.getContext('2d').drawImage(video, 0, 0, canvas.width, canvas.height);
        const source = canvas.toDataURL('image/jpeg', 0.94);
        const corners = detectedCorners320?.length === 8 ? detectedCorners320.map(point => ({
            ...point, x: point.x * canvas.width / 320, y: point.y * canvas.height / 240
        })) : null;
        if (!enqueueCameraCapture(source, csEngine.activeCameraMode, corners)) return false;
        triggerCameraShutterFlash();
        showCameraBgToast('পেজটি প্রসেসের জন্য যোগ হয়েছে।', true);
        return true;
    } catch (error) {
        console.warn('Could not capture camera frame', error);
        showCameraBgToast('ছবি তোলা যায়নি। আবার চেষ্টা করুন।', false);
        return false;
    }
}

async function finalizeContinuousCameraSession() {
    const session = cameraBatchSession;
    if (!session || session.finalizing) return;
    session.finalizing = true;
    document.getElementById('cs-btn-camera-complete').disabled = true;
    stopCameraDetectionLoop();
    if (session.queue.pending) showCameraBgToast('পেজ প্রসেস শেষ হচ্ছে…', true);

    await session.queue.tail;
    if (cameraBatchSession !== session || session.queue.signal.aborted) return;
    if (!cameraSessionPages.length) {
        session.finalizing = false;
        if (cameraMediaStream) startCameraDetectionLoop();
        updateCameraSessionUI();
        showCameraBgToast('কোনো পেজ প্রসেস হয়নি। আবার চেষ্টা করুন।', false);
        return;
    }
    const pages = [...cameraSessionPages];
    const label = csEngine.activeCameraMode === 'book' ? 'Book' : 'Batch';
    const failures = session.failures;
    const target = session.target;
    closeCameraViewfinder();
    mediaEpoch++;
    const committed = commitMediaPages(pages, target, label);
    if (!committed) return;
    openDocumentDetail(committed.doc.id, true);
    const epoch = mediaEpoch;
    const saved = await committed.saved;
    if (saved && epoch === mediaEpoch) {
        showComfortToast(failures ? `${pages.length}টি পেজ সেভ হয়েছে; ${failures}টি ক্যাপচার যোগ হয়নি।`
            : `${pages.length}টি পেজ সেভ হয়েছে।`, failures ? '⚠️' : '📄');
    }
}

function startCameraDetectionLoop() {
    stopCameraDetectionLoop();
    const video = document.getElementById('cs-camera-video');
    const liveFrame = document.getElementById('cs-camera-live-frame');
    const statusText = document.getElementById('cs-camera-status-text');
    if (!video) return;

    if (window.AiDocDetector) {
        window.AiDocDetector.init();
    }

    const offCanvas = document.createElement('canvas');
    offCanvas.width = 320;
    offCanvas.height = 240;
    const offCtx = offCanvas.getContext('2d', { willReadFrequently: true });
    let frameBusy = false;
    const request = cameraRequest;
    const session = cameraBatchSession;

    cameraDetectTimer = setInterval(async () => {
        if (frameBusy || !cameraMediaStream || video.readyState < 2 || request !== cameraRequest || session?.finalizing) return;

        const mode = csEngine.activeCameraMode;
        if (mode === 'id_photo') {
            if (liveFrame) liveFrame.classList.remove('detected');
            drawLiveCameraQuad(null);
            return;
        }

        frameBusy = true;
        try {
            offCtx.drawImage(video, 0, 0, 320, 240);

            // Stage 0 (Primary): Offline Neural AI Corner Detector (DocAligner ONNX)
            let aiRes = null;
            if (window.AiDocDetector && window.AiDocDetector.isReady()) {
                aiRes = await window.AiDocDetector.detectCorners(offCanvas);
            }
            if (request !== cameraRequest || session !== cameraBatchSession || session?.finalizing ||
                mode !== csEngine.activeCameraMode) return;

            // Compute frame motion & fallback classical analysis when AI is warming up or unsure
            let analysis;
            if (aiRes && aiRes.detected && aiRes.corners && aiRes.corners.length === 8) {
                const imgD = offCtx.getImageData(0, 0, 320, 240).data;
                const currGray = new Uint8Array(320 * 240);
                for (let i = 0, j = 0; i < imgD.length; i += 4, j++) {
                    currGray[j] = (77 * imgD[i] + 150 * imgD[i + 1] + 29 * imgD[i + 2]) >> 8;
                }
                let motionScore = 0;
                if (prevFrameGray && prevFrameGray.length === currGray.length) {
                    let diffSum = 0, samples = 0;
                    for (let i = 0; i < currGray.length; i += 8) {
                        diffSum += Math.abs(currGray[i] - prevFrameGray[i]);
                        samples++;
                    }
                    motionScore = samples > 0 ? diffSum / samples : 0;
                }
                let diffFromLastCapture = 100;
                if (lastCapturedGray && lastCapturedGray.length === currGray.length) {
                    let diffSum = 0, samples = 0;
                    for (let i = 0; i < currGray.length; i += 8) {
                        diffSum += Math.abs(currGray[i] - lastCapturedGray[i]);
                        samples++;
                    }
                    diffFromLastCapture = samples > 0 ? diffSum / samples : 100;
                }
                analysis = {
                    corners: aiRes.corners,
                    detected: true,
                    isSteady: motionScore < 9.5,
                    motionScore,
                    diffFromLastCapture,
                    grayBuffer: currGray,
                    isAi: true
                };
            } else {
                analysis = ImageProcessor.analyzeLiveFrame(offCanvas, prevFrameGray, lastCapturedGray);
            }
            prevFrameGray = analysis.grayBuffer;

            // Cooldown right after capturing a page so user can flip page or place next document
            if (Date.now() < captureCooldownUntil) {
                consecutiveDetections = 0;
                if (liveFrame) liveFrame.classList.remove('detected');
                drawLiveCameraQuad(analysis.detected ? analysis.corners : null, false);
                if (statusText) {
                    statusText.textContent = `প্রসেস সম্পন্ন: ${cameraSessionPages.length}টি; অপেক্ষায়: ${pendingBgCount}টি`;
                }
                return;
            }

            if (analysis.detected) {
                webMissedFrames = 0;
                if (latestDetectedCorners && latestDetectedCorners.length === analysis.corners.length) {
                    // Adaptive Kalman/Deadband smoothing: steady hand -> smooth lock, fast move -> snappy follow
                    let maxDelta = 0;
                    for (let idx = 0; idx < analysis.corners.length; idx++) {
                        const dx = Math.abs(analysis.corners[idx].x - latestDetectedCorners[idx].x);
                        const dy = Math.abs(analysis.corners[idx].y - latestDetectedCorners[idx].y);
                        if (dx > maxDelta) maxDelta = dx;
                        if (dy > maxDelta) maxDelta = dy;
                    }
                    const alpha = maxDelta < 3 ? 0.15 : (maxDelta < 12 ? 0.45 : 0.80);
                    const invA = 1 - alpha;
                    latestDetectedCorners = analysis.corners.map((pt, idx) => ({
                        x: Math.round(latestDetectedCorners[idx].x * invA + pt.x * alpha),
                        y: Math.round(latestDetectedCorners[idx].y * invA + pt.y * alpha),
                        id: pt.id
                    }));
                } else {
                    latestDetectedCorners = analysis.corners;
                }

                // Prevent re-capturing the exact same unmoved page right after an auto-capture
                if (lastCapturedGray && analysis.diffFromLastCapture < 9.5) {
                    drawLiveCameraQuad(latestDetectedCorners, false);
                    if (liveFrame) liveFrame.classList.remove('detected');
                    if (statusText) {
                        statusText.textContent = `✓ এই পেজটি স্ক্যান হয়েছে — পরের পৃষ্ঠা উল্টান বা কমপ্লিট চাপুন`;
                    }
                    return;
                } else if (lastCapturedGray && analysis.diffFromLastCapture >= 9.5) {
                    // User changed the page or moved a new document into view!
                    lastCapturedGray = null;
                }

                if (analysis.isSteady) {
                    consecutiveDetections++;
                } else {
                    consecutiveDetections = Math.max(1, consecutiveDetections - 1);
                }

                drawLiveCameraQuad(latestDetectedCorners, consecutiveDetections >= 2);
                if (liveFrame) liveFrame.classList.add('detected');

                const modeLabel = mode === 'book' ? 'বইয়ের ২ পৃষ্ঠা' : (analysis.isAi ? '✨ AI ডকুমেন্ট সীমানা' : 'ডকুমেন্ট সীমানা');
                if (statusText) {
                    statusText.textContent = `${modeLabel} শনাক্ত হয়েছে — ছবি তুলতে শাটার বাটনে চাপুন`;
                }
            } else {
                webMissedFrames++;
                if (webMissedFrames >= 3) {
                    latestDetectedCorners = null;
                    consecutiveDetections = 0;
                    if (liveFrame) liveFrame.classList.remove('detected');
                    drawLiveCameraQuad(null);
                } else if (latestDetectedCorners) {
                    drawLiveCameraQuad(latestDetectedCorners, false);
                }

                // If user removed the old page, clear lastCapturedGray so next page is ready
                if (lastCapturedGray && analysis.diffFromLastCapture > 11) {
                    lastCapturedGray = null;
                }

                if (statusText) {
                    if (cameraSessionPages.length > 0) {
                        statusText.textContent = `${cameraSessionPages.length}টি পেজ স্ক্যান হয়েছে — পরের ডকুমেন্ট ধরুন অথবা "✓ কমপ্লিট" চাপুন`;
                    } else {
                        statusText.textContent = mode === 'book'
                            ? 'বইয়ের দুটি পৃষ্ঠা ফ্রেমের ভেতর ধরুন — অটো ক্রপ ও স্প্লিট হবে'
                            : 'ডকুমেন্ট বা বইয়ের পেজ ফ্রেমের ভেতর ধরুন (AI Auto-Crop Active)';
                    }
                }
            }
        } catch (e) {
            // Frame processing catch
        } finally {
            frameBusy = false;
        }
    }, 200);
}

function stopCameraDetectionLoop() {
    if (cameraDetectTimer) {
        clearInterval(cameraDetectTimer);
        cameraDetectTimer = null;
    }
    consecutiveDetections = 0;
    webMissedFrames = 0;
    latestDetectedCorners = null;
}

function openCameraViewfinder(defaultMode = 'docs', facing = null, targetDocId = null, preserveSession = false) {
    const modal = document.getElementById('cs-camera-overlay');
    const video = document.getElementById('cs-camera-video');

    if (!preserveSession || !cameraBatchSession) {
        cancelMediaImport();
        closeCropScreen();
        closeCameraViewfinder();
        mediaEpoch++;
        const target = targetDocId ? csEngine.documents.find(doc => doc.id === targetDocId) : null;
        if (targetDocId && !target) return;
        cameraBatchSession = { queue: new CamLabMediaQueue(), target, bytes: 0, accepted: 0, failures: 0, finalizing: false };
        cameraTargetDocId = targetDocId || null;
        prevFrameGray = null;
        lastCapturedGray = null;
        captureCooldownUntil = 0;
        const toast = document.getElementById('cs-camera-bg-toast');
        if (toast) toast.style.display = 'none';
    }
    updateCameraSessionUI();

    if (facing) currentFacingMode = facing;
    else currentFacingMode = defaultMode === 'id_photo' ? 'user' : 'environment';

    csEngine.activeCameraMode = defaultMode;
    document.querySelectorAll('.cs-camera-mode-btn').forEach(btn => {
        const isActive = btn.dataset.mode === defaultMode;
        btn.classList.toggle('active', isActive);
        if (isActive) {
            setTimeout(() => btn.scrollIntoView({ behavior: 'auto', inline: 'center', block: 'nearest' }), 50);
        }
    });
    updateCameraModeGuides(defaultMode);
    syncAutoCaptureUI();
    updateSingleBatchUI();

    const request = ++cameraRequest;
    const fallback = () => {
        if (request !== cameraRequest) return;
        document.getElementById('cs-camera-import-file')?.click();
    };
    if (!navigator.mediaDevices?.getUserMedia) return fallback();
    navigator.mediaDevices.getUserMedia({
        video: {
            width: { ideal: 1920 },
            height: { ideal: 1080 },
            facingMode: currentFacingMode
        }
    }).then(stream => {
        if (request !== cameraRequest) { stream.getTracks().forEach(track => track.stop()); return; }
        cameraMediaStream = stream;
        video.srcObject = stream;
        void video.play().catch(() => {});
        modal.classList.add('active');
        startCameraDetectionLoop();
    }).catch(fallback);
}

function closeCameraViewfinder(hideModal = true) {
    cameraRequest++;
    stopCameraDetectionLoop();
    if (cameraMediaStream) {
        cameraMediaStream.getTracks().forEach(t => t.stop());
        cameraMediaStream = null;
    }
    const video = document.getElementById('cs-camera-video');
    if (video) video.srcObject = null;
    if (hideModal) {
        cameraBatchSession?.queue.cancel();
        cameraBatchSession = null;
        cameraSessionPages = [];
        pendingBgCount = 0;
        cameraTargetDocId = null;
        const modal = document.getElementById('cs-camera-overlay');
        if (modal) modal.classList.remove('active');
    }
}

function openBookSpreadReview(source = null, targetId = null) {
    const target = targetId ? csEngine.documents.find(doc => doc.id === targetId) : null;
    if (targetId && !target) {
        showComfortToast('নির্বাচিত ডকুমেন্ট নেই। কোনো পেজ যোগ হয়নি।', '⚠️');
        return;
    }
    const epoch = ++mediaEpoch;
    CamLabBookReview.open(source, {
        camera: () => openCameraViewfinder('book', null, targetId),
        save(pages) {
            if (epoch !== mediaEpoch) return false;
            const committed = commitMediaPages(pages, target, 'Book');
            if (!committed) return false;
            openDocumentDetail(committed.doc.id, true);
            const activeEpoch = mediaEpoch;
            committed.saved.then(saved => {
                if (saved && activeEpoch === mediaEpoch) showComfortToast('বাম ও ডান পাতা এই ক্রমে সেভ হয়েছে।', '📄');
            });
            return true;
        }
    });
}

function handleCapturedImage(dataUrl, mode = csEngine.activeCameraMode, targetId = null) {
    if (mode === 'id_photo') {
        navigateToScreen('screen-passport');
        passportStudio.loadImage(dataUrl, (analysis) => {
            onPassportImageLoaded(analysis);
        });
    } else if (mode === 'id_card') {
        navigateToScreen('screen-idcard');
        idCardScanner.loadSide(idCardScanner.currentStep === 1 ? 'front' : 'back', dataUrl, handleIDSideLoaded);
    } else if (mode === 'book') {
        openBookSpreadReview(dataUrl, targetId);
    } else if (mode === 'ocr' || mode === 'to_word' || mode === 'to_excel') {
        const modeTag = mode === 'to_word' ? 'Word' : (mode === 'to_excel' ? 'Excel' : 'OCR');
        const tempDoc = {
            id: 'doc_' + Date.now(),
            title: csEngine.generateDefaultDocTitle(modeTag),
            date: new Date().toLocaleDateString('bn-BD', { month: 'short', day: 'numeric', year: 'numeric' }),
            category: 'Official',
            locked: false,
            pages: [dataUrl],
            pageCount: 1,
            thumbnail: dataUrl
        };
        csEngine.documents.unshift(tempDoc);
        csEngine.currentDocId = tempDoc.id;
        csEngine.saveToStorage();
        navigateToScreen('screen-ocr');
        showComfortToast('OCR টেক্সট বের করা হচ্ছে...', '🔤');
        const epoch = mediaEpoch;
        setTimeout(() => {
            if (epoch === mediaEpoch && csEngine.currentDocId === tempDoc.id) document.getElementById('btn-run-ocr')?.click();
        }, 250);
    } else if (mode === 'qr') {
        navigateToScreen('screen-ocr');
        const epoch = mediaEpoch;
        const img = new Image();
        img.onload = async () => {
            if ('BarcodeDetector' in window) {
                try {
                    const detector = new BarcodeDetector({ formats: ['qr_code', 'code_128', 'ean_13'] });
                    const codes = await detector.detect(img);
                    if (epoch !== mediaEpoch) return;
                    if (codes.length > 0) {
                        const val = codes.map(c => c.rawValue).join('\n');
                        const out = document.getElementById('ocr-output');
                        if (out) out.value = val;
                        const inp = document.getElementById('qr-custom-input');
                        if (inp) inp.value = codes[0].rawValue;
                        addQrHistoryItem(codes[0].rawValue, 'scanned');
                        showComfortToast('QR কোড ডিকোড সম্পন্ন!', '🏁');
                        return;
                    }
                } catch (err) {
                    console.warn('QR decode error:', err);
                }
            }
            if (epoch === mediaEpoch) showComfortToast('QR কোড পাওয়া যায়নি বা ব্রাউজারে সাপোর্ট নেই', '🏁');
        };
        img.src = dataUrl;
    } else if (mode === 'count') {
        openObjectCounterModal({ pages: [dataUrl] });
    } else {
        // Smart Scan (docs) & Whiteboard -> Crop -> Enhance -> Doc
        const doc = targetId ? csEngine.documents.find(item => item.id === targetId) : null;
        if (targetId && !doc) return showComfortToast('নির্বাচিত ডকুমেন্ট নেই। কোনো পেজ যোগ হয়নি।', '⚠️');
        openCropScreen(dataUrl, doc ? { doc, index: null } : null);
    }
}

/**
 * -------------------------------------------------------------------------
 * 13. 8-POINT INTELLIGENT CROP VIEW & MAGNIFYING LOUPE (SPEC §5)
 * -------------------------------------------------------------------------
 */
function setupCropViewAndLoupe() {
    const canvas = document.getElementById('cs-crop-canvas');
    const loupe = document.getElementById('cs-crop-loupe');
    if (!canvas) return;

    cropViewInstance = new CropView(canvas, loupe);

    // Retake: close crop & reopen camera
    document.getElementById('cs-btn-crop-retake')?.addEventListener('click', () => {
        pageEditTarget = null;
        closeCropScreen();
        openCameraViewfinder(csEngine.activeCameraMode || 'docs');
    });

    // Rotate 90°
    document.getElementById('cs-btn-crop-rotate')?.addEventListener('click', () => {
        if (!cropReady || !cropLoadController) return;
        const signal = cropLoadController.signal;
        const request = ++cropRotationRequest;
        csEngine.rotateCropImage(() => !signal.aborted && request === cropRotationRequest,
            () => cropViewInstance.render());
    });

    // Full ⇄ Auto toggle (Spec §5)
    const toggleFullBtn = document.getElementById('cs-btn-crop-toggle-full');
    const toggleFullLabel = document.getElementById('cs-crop-toggle-label');
    if (toggleFullBtn) {
        toggleFullBtn.addEventListener('click', () => {
            if (!cropReady) return;
            const mode = toggleFullBtn.dataset.mode || 'auto';
            if (mode === 'auto') {
                csEngine.fullPageCrop();
                toggleFullBtn.dataset.mode = 'full';
                if (toggleFullLabel) toggleFullLabel.textContent = 'অটো';
            } else {
                csEngine.autoDetectCrop();
                toggleFullBtn.dataset.mode = 'auto';
                if (toggleFullLabel) toggleFullLabel.textContent = 'সম্পূর্ণ';
            }
            cropViewInstance.render();
        });
    }

    document.getElementById('cs-btn-crop-done')?.addEventListener('click', () => {
        if (!cropReady) return;
        const warpedCanvas = csEngine.executeCrop();
        if (!warpedCanvas) return;
        closeCropScreen();
        openFilterScreen(warpedCanvas);
    });

    document.getElementById('cs-btn-crop-close')?.addEventListener('click', () => {
        pageEditTarget = null;
        closeCropScreen();
    });
}

function openCropScreen(imageSrc, target = null) {
    cancelMediaImport();
    closeCropScreen();
    pageEditTarget = target;
    mediaEpoch++;
    const screen = document.getElementById('cs-crop-screen');
    const toggleFullBtn = document.getElementById('cs-btn-crop-toggle-full');
    const toggleFullLabel = document.getElementById('cs-crop-toggle-label');
    const done = document.getElementById('cs-btn-crop-done');
    const nav = document.getElementById('cs-crop-batch-nav');
    if (toggleFullBtn) toggleFullBtn.dataset.mode = 'auto';
    if (toggleFullLabel) toggleFullLabel.textContent = 'সম্পূর্ণ';
    if (nav) nav.style.display = 'none';
    done.disabled = true;
    document.getElementById('cs-crop-canvas').style.pointerEvents = 'none';
    screen.classList.add('active');
    document.getElementById('cs-btn-crop-close').focus({preventScroll:true});
    document.getElementById('cs-crop-canvas').getContext('2d').clearRect(
        0, 0, document.getElementById('cs-crop-canvas').width, document.getElementById('cs-crop-canvas').height);
    const controller = new AbortController();
    cropLoadController = controller;
    const timeout = setTimeout(() => {
        if (controller.signal.aborted) return;
        closeCropScreen();
        showComfortToast('ছবি খোলার সময়সীমা পেরিয়েছে। কোনো পেজ বদলায়নি।', '⚠️');
    }, 30000);
    controller.signal.addEventListener('abort', () => clearTimeout(timeout), { once: true });
    csEngine.startNewScan(imageSrc, ready => {
        clearTimeout(timeout);
        if (controller.signal.aborted) return;
        if (!ready) {
            closeCropScreen();
            showComfortToast('ছবি খোলা যায়নি। কোনো পেজ বদলায়নি।', '⚠️');
            return;
        }
        cropViewInstance.setEngine(csEngine);
        cropReady = true;
        document.getElementById('cs-crop-canvas').style.pointerEvents = '';
        done.disabled = false;
    }, controller.signal);
}

function closeCropScreen() {
    cropLoadController?.abort();
    cropLoadController = null;
    cropReady = false;
    const screen = document.getElementById('cs-crop-screen');
    if (screen) screen.classList.remove('active');
}


/**
 * -------------------------------------------------------------------------
 * 14. ENHANCE / FILTER SCREEN (SPEC §6: 7 LIVE FILTER THUMBNAILS + ROTATE)
 * -------------------------------------------------------------------------
 */
function renderFilterLiveThumbnails() {
    if (!csEngine.baseCroppedCanvas) return;
    const src = csEngine.baseCroppedCanvas;
    document.querySelectorAll('.cs-filter-thumb-canvas').forEach(thumbCanvas => {
        const filterKey = thumbCanvas.dataset.filterThumb;
        const ctx = thumbCanvas.getContext('2d');
        const tw = thumbCanvas.width;
        const th = thumbCanvas.height;
        ctx.clearRect(0, 0, tw, th);
        ctx.drawImage(src, 0, 0, tw, th);
        if (filterKey && filterKey !== 'original') {
            try {
                const imgData = ctx.getImageData(0, 0, tw, th);
                ImageProcessor.applyFilter(imgData, filterKey);
                ctx.putImageData(imgData, 0, 0);
            } catch (e) { /* ignore */ }
        }
    });
}

let filterBeforePreview = false;

function setupFilterScreen() {
    const filterCards = document.querySelectorAll('.cs-filter-thumb-card');

    filterCards.forEach(card => {
        card.addEventListener('click', () => {
            filterCards.forEach(c => {
                const active = c === card;
                c.classList.toggle('active', active);
                c.setAttribute('aria-pressed', String(active));
            });

            const filterName = card.dataset.filter;
            csEngine.applyFilter(filterName);
            renderFilterCanvasPreview();
        });
    });

    const brightSlider = document.getElementById('cs-filter-brightness');
    const contrastSlider = document.getElementById('cs-filter-contrast');
    if (brightSlider) {
        brightSlider.addEventListener('input', (e) => {
            csEngine.brightness = parseInt(e.target.value) || 0;
            csEngine.applyFilter(csEngine.currentFilter);
            renderFilterCanvasPreview();
        });
    }
    if (contrastSlider) {
        contrastSlider.addEventListener('input', (e) => {
            csEngine.contrast = parseInt(e.target.value) || 0;
            csEngine.applyFilter(csEngine.currentFilter);
            renderFilterCanvasPreview();
        });
    }
    document.getElementById('cs-filter-exposure')?.addEventListener('input', (e) => {
        csEngine.exposure = parseInt(e.target.value) || 0;
        csEngine.applyFilter(csEngine.currentFilter);
        renderFilterCanvasPreview();
    });
    document.getElementById('cs-filter-saturation')?.addEventListener('input', (e) => {
        csEngine.saturation = parseInt(e.target.value) || 0;
        csEngine.applyFilter(csEngine.currentFilter);
        renderFilterCanvasPreview();
    });
    document.getElementById('cs-filter-sharpness')?.addEventListener('input', (e) => {
        csEngine.sharpness = parseInt(e.target.value) || 0;
        csEngine.applyFilter(csEngine.currentFilter);
        renderFilterCanvasPreview();
    });

    // One keyboard-focus boundary for the crop and filter stages.
    document.addEventListener('keydown', event => {
        if (event.key !== 'Tab') return;
        const stage = document.querySelector('#cs-filter-screen.active') || document.querySelector('#cs-crop-screen.active');
        if (!stage) return;
        const controls = [...stage.querySelectorAll('button:not(:disabled), input:not(:disabled), summary')]
            .filter(control => control.getClientRects().length > 0 &&
                (!control.closest('details:not([open])') || control.tagName === 'SUMMARY'));
        const first = controls[0], last = controls.at(-1);
        if (!first) return;
        if ((!stage.contains(document.activeElement)) || (event.shiftKey && document.activeElement === first) ||
            (!event.shiftKey && document.activeElement === last)) {
            event.preventDefault();
            (event.shiftKey ? last : first).focus();
        }
    });

    document.getElementById('cs-btn-filter-compare').addEventListener('click', () => {
        if (!csEngine.baseCroppedCanvas || !csEngine.processedCanvas) return;
        renderFilterCanvasPreview(!filterBeforePreview);
    });

    document.getElementById('cs-btn-filter-apply-all')?.addEventListener('click', async () => {
        const doc = pageEditTarget?.doc;
        if (!doc || doc.locked || !csEngine.documents.includes(doc) || doc.pages.length < 2) return;
        if (!confirm(`“${doc.title}” ডকুমেন্টের সব ${doc.pages.length}টি পেজে ফিল্টার প্রয়োগ করবেন?`)) return;
        const opts = {
            brightness: csEngine.brightness || 0,
            contrast: csEngine.contrast || 0,
            exposure: csEngine.exposure || 0,
            saturation: csEngine.saturation || 0,
            sharpness: csEngine.sharpness || 0
        };
        const filterKey = csEngine.currentFilter || 'magic';
        const epoch = mediaEpoch;
        const prior = doc.pages.slice();
        const stillCurrent = () => mediaEpoch === epoch && pageEditTarget?.doc === doc && !doc.locked &&
            csEngine.documents.includes(doc) && doc.pages.length === prior.length &&
            doc.pages.every((page,i) => page === prior[i]);
        const srcList = prior.map((source, i) => doc.originalPages?.[i] || source);
        const next = [];
        let outputChars = 0;
        for (const source of srcList) {
            const img = await loadImageAsync(source);
            if (!stillCurrent() || !img) {
                showComfortToast('পেজ বা ডকুমেন্ট বদলেছে অথবা খোলা যায়নি। কোনো পেজ লেখা হয়নি।', '⚠️');
                return;
            }
            const c = document.createElement('canvas');
            c.width = img.naturalWidth || img.width;
            c.height = img.naturalHeight || img.height;
            const ctx = c.getContext('2d');
            ctx.drawImage(img, 0, 0, c.width, c.height);
            const imgData = ctx.getImageData(0, 0, c.width, c.height);
            ImageProcessor.applyFilter(imgData, filterKey, opts);
            ctx.putImageData(imgData, 0, 0);
            const output = c.toDataURL('image/jpeg', 0.90);
            c.width = c.height = 0;
            if (!output.startsWith('data:image/jpeg;base64,')) {
                showComfortToast('ফিল্টারের ছবি তৈরি হয়নি। কোনো পেজ লেখা হয়নি।', '⚠️');
                return;
            }
            outputChars += output.length;
            if (outputChars > CAMLAB_BATCH_OUTPUT_CHARS) {
                showComfortToast('পেজগুলোর আকার বেশি। কোনো পেজ লেখা হয়নি।', '⚠️');
                return;
            }
            next.push(output);
        }
        if (!stillCurrent()) return;
        doc.originalPages = srcList;
        doc.pages = next;
        // A tone-only batch filter must not erase recognized or manually corrected text.
        doc.thumbnail = doc.pages[0];
        doc.updatedAt = Date.now();
        csEngine.saveToStorage();
        showAfterLibrarySave(`সব ${doc.pages.length}টি পেজে ফিল্টার সেভ হয়েছে।`, '📑');
        pageEditTarget = null;
        closeFilterScreen();
        openDocumentDetail(doc.id, true);
    });

    // Rotate 90° on Enhance screen (Spec §6)
    document.getElementById('cs-btn-filter-rotate')?.addEventListener('click', () => {
        csEngine.rotateProcessedCanvas();
        renderFilterCanvasPreview();
        renderFilterLiveThumbnails();
    });

    // Modules 1 & 2 on Enhance / Filter Screen
    const applyEnhanceCanvasOp = (methodName, msg, icon) => {
        if (!csEngine.processedCanvas) return;
        ImageProcessor[methodName](csEngine.processedCanvas);
        if (csEngine.baseCroppedCanvas) {
            csEngine.baseCroppedCanvas.width = csEngine.processedCanvas.width;
            csEngine.baseCroppedCanvas.height = csEngine.processedCanvas.height;
            csEngine.baseCroppedCanvas.getContext('2d').drawImage(csEngine.processedCanvas, 0, 0);
        }
        renderFilterCanvasPreview();
        renderFilterLiveThumbnails();
        showComfortToast(msg, icon);
    };

    document.getElementById('cs-btn-filter-erase-hw')?.addEventListener('click', () => {
        applyEnhanceCanvasOp('eraseHandwriting', 'হাতের লেখা মুছে প্রশ্নপত্র পরিষ্কার করা হয়েছে!', '📝');
    });
    document.getElementById('cs-btn-filter-demoire')?.addEventListener('click', () => {
        applyEnhanceCanvasOp('removeMoire', 'স্ক্রিন মোয়ারে লাইন রিমুভ সম্পন্ন!', '📺');
    });
    document.getElementById('cs-btn-filter-hd')?.addEventListener('click', () => {
        applyEnhanceCanvasOp('hdRestoreSharpen', 'HD শার্পেন ও রিস্টোর সম্পন্ন!', '✨');
    });

    const handleSaveAndOpen = () => {
        const titleInput = document.getElementById('cs-doc-title-input');
        const title = titleInput ? titleInput.value : null;

        const target = pageEditTarget;
        if (target) {
            const doc = csEngine.documents.find(d => d.id === target.doc.id);
            if (doc !== target.doc || (target.index !== null && doc.pages[target.index] !== target.source)) {
                showComfortToast('এই পেজ বা ডকুমেন্ট বদলে গেছে। আবার খুলুন; কোনো পেজ লেখা হয়নি।', '⚠️');
                return;
            }
            if (target.index !== null && csEngine.processedCanvas) {
                doc.pages[target.index] = csEngine.processedCanvas.toDataURL('image/jpeg', 0.92);
                if (doc.pageOcr?.[target.index]) csEngine.savePageOcrText(doc.id, target.index, '', false);
                doc.thumbnail = doc.pages[0];
                csEngine.saveToStorage();
                pageEditTarget = null;
                closeFilterScreen();
                openDocumentDetail(doc.id, true);
                return;
            }
        }

        pageEditTarget = null;
        csEngine.currentDocId = target?.doc?.id || null;
        const savedDoc = csEngine.saveActivePageToLibrary(title);
        if (!savedDoc) return;
        closeFilterScreen();
        openDocumentDetail(savedDoc.id, true);
    };

    document.getElementById('cs-btn-filter-done')?.addEventListener('click', handleSaveAndOpen);
    document.getElementById('cs-btn-filter-next')?.addEventListener('click', handleSaveAndOpen);

    document.getElementById('cs-btn-filter-recrop')?.addEventListener('click', () => {
        closeFilterScreen();
        if (csEngine.currentImage) {
            openCropScreen(csEngine.currentImage.src, pageEditTarget);
        }
    });

    document.getElementById('cs-btn-filter-back')?.addEventListener('click', closeFilterScreen);
}

function openFilterScreen(canvas) {
    const screen = document.getElementById('cs-filter-screen');
    if (!screen) return;

    // Pre-fill default document title respecting Auto Doc Naming Prefix
    const titleInput = document.getElementById('cs-doc-title-input');
    if (titleInput) {
        if (pageEditTarget?.doc) {
            const existing = csEngine.documents.find(d => d.id === csEngine.currentDocId);
            titleInput.value = existing ? existing.title : csEngine.generateDefaultDocTitle();
        } else {
            titleInput.value = csEngine.generateDefaultDocTitle();
        }
    }

    for (const key of ['brightness','contrast','exposure','saturation','sharpness']) {
        const slider = document.getElementById('cs-filter-' + key);
        if (slider) slider.value = csEngine[key] || 0;
    }
    document.querySelectorAll('.cs-filter-thumb-card').forEach(card => {
        const active = card.dataset.filter === csEngine.currentFilter;
        card.classList.toggle('active', active);
        card.setAttribute('aria-pressed', String(active));
    });
    document.getElementById('cs-filter-adjustments').open = false;
    const target = pageEditTarget?.doc;
    document.getElementById('cs-btn-filter-apply-all').hidden = !target || target.locked || target.pages.length < 2;
    screen.classList.add('active');
    screen.querySelector('.cs-filter-carousel').scrollLeft = 0;
    renderFilterCanvasPreview();
    renderFilterLiveThumbnails();
    document.getElementById('cs-btn-filter-back').focus({preventScroll:true});
}

function renderFilterCanvasPreview(showBefore = false) {
    const container = document.getElementById('cs-filter-viewport-wrap');
    if (!container || !csEngine.processedCanvas) return;
    filterBeforePreview = showBefore && Boolean(csEngine.baseCroppedCanvas);
    const canvas = filterBeforePreview ? csEngine.baseCroppedCanvas : csEngine.processedCanvas;
    container.replaceChildren(canvas);
    document.getElementById('cs-btn-filter-compare').setAttribute('aria-pressed', String(filterBeforePreview));
    document.getElementById('cs-filter-preview-status').textContent = filterBeforePreview ? 'আসল প্রিভিউ' : 'সম্পাদিত প্রিভিউ';
}

function closeFilterScreen() {
    const screen = document.getElementById('cs-filter-screen');
    if (screen) screen.classList.remove('active');
}

/**
 * -------------------------------------------------------------------------
 * 15. PASSPORT & ID PHOTO STUDIO
 * -------------------------------------------------------------------------
 */
function syncPassportSlidersFromState() {
    const zoomEl = document.getElementById('passport-zoom');
    const zoomVal = document.getElementById('passport-zoom-val');
    if (zoomEl) {
        const clampedZoom = Math.min(3, Math.max(0.3, passportStudio.state.scale)).toFixed(2);
        zoomEl.value = clampedZoom;
        if (zoomVal) zoomVal.textContent = clampedZoom;
    }

    const rotEl = document.getElementById('passport-rotate');
    const rotVal = document.getElementById('passport-rotate-val');
    if (rotEl) {
        rotEl.value = Math.round(passportStudio.state.rotation || 0);
        if (rotVal) rotVal.textContent = `${Math.round(passportStudio.state.rotation || 0)}°`;
    }
}

function updatePassportAnalysisUI(analysis) {
    if (!analysis) return;
    const aiBar = document.getElementById('passport-ai-bar');
    if (aiBar) aiBar.style.display = 'flex';

    const faceBadge = document.getElementById('passport-face-badge');
    if (faceBadge) {
        faceBadge.className = `cs-ai-chip ${analysis.faceDetected ? 'ok' : 'warn'}`;
        faceBadge.textContent = analysis.faceDetected
            ? `🎯 মুখ, গলা ও কাঁধ শনাক্ত (${analysis.confidence}%)`
            : '⚠️ মুখ অস্পষ্ট — মাউস ড্র্যাগ করে ফ্রেম ঠিক করুন';
    }

    const btnMale = document.getElementById('btn-gender-male');
    const btnFemale = document.getElementById('btn-gender-female');
    if (btnMale && btnFemale) {
        btnMale.classList.toggle('active', analysis.gender === 'male');
        btnFemale.classList.toggle('active', analysis.gender === 'female');
    }

    const attireBadge = document.getElementById('passport-attire-badge');
    if (attireBadge) {
        const activeSuit = passportStudio.state.selectedSuit !== 'none';
        attireBadge.className = `cs-ai-chip ${(!analysis.needsFormalSuit || activeSuit) ? 'ok' : 'warn'}`;
        attireBadge.textContent = activeSuit
            ? '👔 ফরমাল স্যুট পরানো হয়েছে ✓'
            : `👕 ${analysis.attireLabelBn || 'পোশাক বিশ্লেষণ সম্পন্ন'}`;
    }
}

function onPassportImageLoaded(analysis) {
    document.getElementById('passport-bg-status').textContent = '';

    const emptyState = document.getElementById('passport-empty-state');
    const previewCanvas = document.getElementById('passport-canvas');
    if (emptyState) emptyState.style.display = 'none';
    if (previewCanvas) previewCanvas.style.display = 'block';

    syncPassportSlidersFromState();
    updatePassportAnalysisUI(analysis);
    renderSuitSelector();
    updatePassportCanvasView();

    if (analysis?.faceDetected) {
        showComfortToast(
            `${analysis.genderLabelBn} • মুখ ও গলা অটো-ক্রপ সম্পন্ন!`,
            '✨',
            3000
        );
    }
}

function getPrintSheetLayoutSummaryText() {
    const ps = passportStudio.printState;
    const { sheetWidthMm, sheetHeightMm, rows: rowsUsed, cols, effPhotoW, effPhotoH, error } = passportStudio.getPaperMetrics();
    if (error) return error;
    const total = rowsUsed * cols;
    const orientBn = ps.sheetOrientation === 'landscape' ? 'ল্যান্ডস্কিপ' : 'সোজা';
    const tileBn = ps.tileLandscapeOnSheet ? ' • ছবি ল্যান্ডস্কিপ (৯০°)' : '';
    const paperLabel = ps.paperSize === 'custom'
        ? `কাস্টম (${Math.round(sheetWidthMm)}×${Math.round(sheetHeightMm)} মিমি, ${orientBn})`
        : `${ps.paperSize.toUpperCase()} (${Math.round(sheetWidthMm)}×${Math.round(sheetHeightMm)} মিমি, ${orientBn})`;
    return `${paperLabel}${tileBn} • ${effPhotoW} × ${effPhotoH} মিমি • ${cols}টি × ${rowsUsed} সারি = ${total}টি ছবি`;
}

function updateSheetOrientationAndCustomUI() {
    const ps = passportStudio.printState;
    const isCustom = ps.paperSize === 'custom';
    const inlineWrap = document.getElementById('inline-custom-sheet-wrap');
    const modalWrap = document.getElementById('modal-custom-sheet-wrap');
    if (inlineWrap) inlineWrap.style.display = isCustom ? 'inline-flex' : 'none';
    if (modalWrap) modalWrap.style.display = isCustom ? 'inline-flex' : 'none';

    const { sheetWidthMm, sheetHeightMm } = passportStudio.getPaperMetrics();
    ['inline-sheet-w', 'modal-sheet-w'].forEach(id => {
        const el = document.getElementById(id);
        if (el && document.activeElement !== el && Number.isFinite(sheetWidthMm)) el.value = sheetWidthMm;
    });
    ['inline-sheet-h', 'modal-sheet-h'].forEach(id => {
        const el = document.getElementById(id);
        if (el && document.activeElement !== el && Number.isFinite(sheetHeightMm)) el.value = sheetHeightMm;
    });

    const isLand = ps.sheetOrientation === 'landscape';
    ['inline-sheet-orient-portrait', 'modal-sheet-orient-portrait'].forEach(id => {
        document.getElementById(id)?.classList.toggle('active', !isLand);
    });
    ['inline-sheet-orient-landscape', 'modal-sheet-orient-landscape'].forEach(id => {
        document.getElementById(id)?.classList.toggle('active', isLand);
    });

    const isTileLand = Boolean(ps.tileLandscapeOnSheet);
    ['inline-tile-upright', 'modal-tile-upright'].forEach(id => {
        document.getElementById(id)?.classList.toggle('active', !isTileLand);
    });
    ['inline-tile-landscape', 'modal-tile-landscape'].forEach(id => {
        document.getElementById(id)?.classList.toggle('active', isTileLand);
    });

    for (const [key, ...ids] of [
        ['paperSize', 'inline-sheet-paper', 'sheet-paper-size'],
        ['photosPerRow', 'inline-sheet-per-row', 'sheet-photos-per-row'],
        ['rowCount', 'inline-sheet-rows', 'sheet-row-count'],
        ['marginMm', 'passport-print-margin'],
        ['gapMm', 'passport-print-gap']
    ]) for (const id of ids) {
        const el = document.getElementById(id);
        if (el && el !== document.activeElement) el.value = String(ps[key]);
    }
    document.getElementById('sheet-cut-lines').checked = ps.showCutLines;
    document.getElementById('sheet-border').checked = ps.hasBorder;

}

function syncPrintSheetControls(source = 'inline') {
    const pairs = [
        { inlineId: 'inline-sheet-paper', modalId: 'sheet-paper-size', key: 'paperSize', isInt: false },
        { inlineId: 'inline-sheet-per-row', modalId: 'sheet-photos-per-row', key: 'photosPerRow', isInt: true },
        { inlineId: 'inline-sheet-rows', modalId: 'sheet-row-count', key: 'rowCount', isInt: false }
    ];

    pairs.forEach(({ inlineId, modalId, key, isInt }) => {
        const inlineEl = document.getElementById(inlineId);
        const modalEl = document.getElementById(modalId);
        const activeEl = source === 'modal' ? modalEl : inlineEl;
        if (!activeEl) return;

        const rawVal = activeEl.value;
        passportStudio.printState[key] = isInt ? (parseInt(rawVal) || 1) : rawVal;

        if (inlineEl && inlineEl.value !== rawVal) inlineEl.value = rawVal;
        if (modalEl && modalEl.value !== rawVal) modalEl.value = rawVal;
    });

    updateSheetOrientationAndCustomUI();
    renderInlineA4SheetPreview();
    if (document.getElementById('print-modal')?.classList.contains('active')) {
        renderPrintSheetModal();
    }
}

function exportOrPrintPassportSheet(action) {
    if (!passportStudio.rawImage) {
        alert('প্রথমে একটি ছবি আপলোড বা ক্যামেরায় তুলুন!');
        return;
    }
    const layout = passportStudio.getPaperMetrics();
    if (layout.error) {
        showComfortToast(layout.error, '⚠️');
        return;
    }
    if (action === 'pdf') {
        try {
            passportStudio.downloadExactPrintPDF(layout);
            passportStudio.savePrintSettings();
        } catch (error) {
            showComfortToast(error.message, '⚠️');
        }
        return;
    }
    const sheet = passportStudio.generatePrintSheet(layout);
    if (!sheet) return;
    const paper = passportStudio.printState.paperSize;
    if (action === 'jpg') {
        PDFExporter.downloadCanvasImage(sheet, `camlab_Passport_${paper}.jpg`, 'image/jpeg', 0.96);
    } else if (action === 'print') {
        PDFExporter.printCanvasListAsPDF([sheet], `camlab Passport ${paper} Print`, `${layout.sheetWidthMm}mm ${layout.sheetHeightMm}mm`);
    }

}

function renderInlineA4SheetPreview() {
    const inlineCanvas = document.getElementById('passport-inline-sheet-canvas');
    const summaryEl = document.getElementById('inline-sheet-summary');
    if (summaryEl) summaryEl.textContent = getPrintSheetLayoutSummaryText();
    if (!inlineCanvas) return;

    const sheet = passportStudio.generatePrintSheet();
    if (!sheet) {
        inlineCanvas.width = inlineCanvas.height = 0;
        return;
    }

    inlineCanvas.width = sheet.width;
    inlineCanvas.height = sheet.height;
    inlineCanvas.getContext('2d').drawImage(sheet, 0, 0);
}

function setupPassportStudio() {
    const uploadInput = document.getElementById('passport-upload');
    const previewCanvas = document.getElementById('passport-canvas');

    const presetSelect = document.getElementById('passport-preset-select');
    if (presetSelect) {
        presetSelect.innerHTML = PASSPORT_PRESETS.map(p =>
            `<option value="${p.id}">${p.country} - ${p.name_bn}</option>`
        ).join('');

        presetSelect.addEventListener('change', (e) => {
            const val = e.target.value;
            const customWrap = document.getElementById('custom-size-inputs');
            if (val === 'custom') {
                if (customWrap) customWrap.style.display = 'grid';
            } else {
                if (customWrap) customWrap.style.display = 'none';
                passportStudio.setPreset(val);
                syncPassportSlidersFromState();
                updatePassportCanvasView();
            }
        });
    }

    const customApply = () => {
        const w = parseFloat(document.getElementById('custom-width').value) || 35;
        const h = parseFloat(document.getElementById('custom-height').value) || 45;
        passportStudio.setPreset('custom', w, h);
        syncPassportSlidersFromState();
        updatePassportCanvasView();
    };
    document.getElementById('custom-width')?.addEventListener('input', customApply);
    document.getElementById('custom-height')?.addEventListener('input', customApply);

    if (uploadInput) {
        uploadInput.addEventListener('change', (e) => {
            const file = e.target.files[0];
            if (!file) return;
            const reader = new FileReader();
            reader.onload = (evt) => {
                passportStudio.loadImage(evt.target.result, (analysis) => {
                    onPassportImageLoaded(analysis);
                });
            };
            reader.readAsDataURL(file);
        });
    }

    document.getElementById('btn-passport-camera')?.addEventListener('click', () => {
        openCameraViewfinder('id_photo');
    });

    // Gender detection & manual toggle
    const handleGenderSwitch = (gender) => {
        passportStudio.setGender(gender);
        updatePassportAnalysisUI(passportStudio.analysis);
        renderSuitSelector();
        updatePassportCanvasView();
    };
    document.getElementById('btn-gender-male')?.addEventListener('click', () => handleGenderSwitch('male'));
    document.getElementById('btn-gender-female')?.addEventListener('click', () => handleGenderSwitch('female'));

    // One-click Auto Crop (Face + Neck + Upper Chest)
    document.getElementById('btn-auto-crop-face')?.addEventListener('click', () => {
        if (!passportStudio.rawImage) return;
        passportStudio.autoFrameHeadNeckChest();
        syncPassportSlidersFromState();
        updatePassportCanvasView();
        showComfortToast('মুখ, গলা ও বুকের অংশ পাসপোর্ট মাপে ক্রপ করা হয়েছে!', '✨');
    });

    // One-click Auto Formal Suit matching Male/Female
    document.getElementById('btn-auto-fit-suit')?.addEventListener('click', () => {
        if (!passportStudio.rawImage) return;
        passportStudio.applyAutoFormalSuit();
        const suitControls = document.getElementById('suit-adjust-controls');
        if (suitControls) suitControls.style.display = 'flex';
        updatePassportAnalysisUI(passportStudio.analysis);
        renderSuitSelector();
        updatePassportCanvasView();
        showComfortToast('ফরমাল স্যুট স্বয়ংক্রিয়ভাবে বসানো হয়েছে!', '👔');
    });

    const bindSlider = (id, property) => {
        const el = document.getElementById(id);
        const valDisplay = document.getElementById(`${id}-val`);
        if (!el) return;
        el.addEventListener('input', (e) => {
            const v = parseFloat(e.target.value);
            passportStudio.state[property] = v;
            if (valDisplay) valDisplay.textContent = property === 'rotation' ? `${v}°` : v;
            updatePassportCanvasView();
        });
    };

    // Single Photo Portrait / Landscape & 90° Rotation
    const setPhotoOrientUI = (orient) => {
        passportStudio.setPhotoOrientation(orient);
        document.getElementById('btn-photo-orient-portrait')?.classList.toggle('active', orient !== 'landscape');
        document.getElementById('btn-photo-orient-landscape')?.classList.toggle('active', orient === 'landscape');
        const cw = document.getElementById('custom-width');
        const ch = document.getElementById('custom-height');
        if (cw) cw.value = passportStudio.currentPreset.widthMm;
        if (ch) ch.value = passportStudio.currentPreset.heightMm;
        syncPassportSlidersFromState();
        updatePassportCanvasView();
    };
    document.getElementById('btn-photo-orient-portrait')?.addEventListener('click', () => setPhotoOrientUI('portrait'));
    document.getElementById('btn-photo-orient-landscape')?.addEventListener('click', () => setPhotoOrientUI('landscape'));
    document.getElementById('btn-passport-rotate-90')?.addEventListener('click', () => {
        if (!passportStudio.rawImage) return;
        passportStudio.rotate90();
        updatePassportCanvasView();
    });

    bindSlider('passport-zoom', 'scale');
    bindSlider('passport-rotate', 'rotation');
    bindSlider('passport-brightness', 'brightness');
    bindSlider('passport-contrast', 'contrast');
    bindSlider('passport-smooth', 'skinSmoothing');

    const bgStatus = document.getElementById('passport-bg-status');
    const colorInput = document.getElementById('passport-custom-color');
    let requestedBgColor = null;
    PassportOutline.bind({
        snapshot: () => passportStudio.snapshotOutline(),
        current: ref => passportStudio.isCurrentOutline(ref),
        commit: (ref, canvas, color) => {
            if (!passportStudio.applyOutline(ref, canvas, color)) return false;
            document.getElementById('btn-passport-compare-bg').setAttribute('aria-pressed', 'false');
            updatePassportCanvasView();
            bgStatus.textContent = 'আপনার আঁকা সীমার বাইরের পটভূমি বদলেছে। মুখ, চুল ও পোশাকের কিনারা দেখে তারপর নামান।';
            return true;
        }
    });
    const applyBgCutoutWithColor = (colorHex, force = false) => {
        requestedBgColor = colorHex;
        if (!passportStudio.rawImage) {
            bgStatus.textContent = 'রং বাছা হয়েছে। ছবি আপলোড করে পটভূমি বদলান।';
            return;
        }
        const tol = document.getElementById('bg-tolerance').valueAsNumber;
        const result = passportStudio.applyPlainBackground(colorHex, tol, force);
        if (!result.ok) {
            bgStatus.textContent = (result.error === 'size'
                ? 'পটভূমি বদলাতে সর্বোচ্চ ৪ মেগাপিক্সেলের (প্রতি দিক ৪০৯৬ পিক্সেল) ছবি দিন।'
                : 'মুখ ও পোশাক নিরাপদে আলাদা করা যায়নি। ভিন্ন রঙের একরঙা দেয়ালের সামনে আবার ছবি তুলুন, অথবা আসল পটভূমিই রাখুন।') + ' আগের ছবি বদলায়নি।';
            return;
        }
        updatePassportCanvasView();
        colorInput.value = colorHex.toLowerCase();
        document.querySelectorAll('.passport-color-dot').forEach(dot =>
            dot.classList.toggle('active', dot.dataset.color.toLowerCase() === colorInput.value));
        bgStatus.textContent = 'পটভূমি বদলেছে। চুল ও পোশাকের কিনারা দেখে তারপর ছবি নামান।';
    };

    document.querySelectorAll('.passport-color-dot').forEach(dot => {
        dot.addEventListener('click', () => applyBgCutoutWithColor(dot.dataset.color));
    });
    colorInput.addEventListener('input', event => applyBgCutoutWithColor(event.target.value));

    document.getElementById('toggle-guidelines')?.addEventListener('change', (e) => {
        passportStudio.state.showBiometricGuide = e.target.checked;
        updatePassportCanvasView();
    });

    document.getElementById('btn-magic-bg')?.addEventListener('click', () => {
        if (!passportStudio.rawImage) {
            alert('অনুগ্রহ করে প্রথমে একটি ছবি আপলোড করুন!');
            return;
        }
        applyBgCutoutWithColor(requestedBgColor || passportStudio.state.bgColor, true);
    });

    document.getElementById('btn-passport-compare-bg')?.addEventListener('click', event => {
        const button = event.currentTarget;
        if (!passportStudio.rawImage || !passportStudio.bgCutoutEnabled) return;
        button.setAttribute('aria-pressed', String(button.getAttribute('aria-pressed') !== 'true'));
        updatePassportCanvasView({ refreshPrint: false });
    });

    document.getElementById('btn-reset-bg')?.addEventListener('click', () => {
        if (!passportStudio.rawImage) return;
        passportStudio.resetOriginalBackground();
        updatePassportCanvasView();
        bgStatus.textContent = 'আসল পটভূমি ফিরিয়ে আনা হয়েছে।';
    });

    if (previewCanvas) {
        setupCanvasInteractions(previewCanvas);
    }

    document.getElementById('btn-download-single')?.addEventListener('click', async event => {
        const button = event.currentTarget;
        const status = document.getElementById('passport-file-status');
        const dpiInput = document.getElementById('passport-file-dpi');
        const maxInput = document.getElementById('passport-file-max');
        if (!passportStudio.rawImage) { status.textContent = 'আগে একটি ছবি বেছে নিন।'; return; }
        if (!dpiInput.checkValidity() || !maxInput.checkValidity() || !Number.isInteger(dpiInput.valueAsNumber)) {
            status.textContent = 'DPI ৭২–৬০০ এবং ফাইলের সীমা ১–২০৪৮০ KiB দিন।';
            return;
        }
        const format = document.getElementById('passport-file-format').value;
        const dpi = dpiInput.valueAsNumber, maxKiB = maxInput.value === '' ? null : maxInput.valueAsNumber;
        const source = passportStudio.rawImage;
        const filename = `camlab_Passport_${passportStudio.currentPreset.id}.${format}`;
        button.disabled = true;
        status.textContent = 'ছবি তৈরি হচ্ছে…';
        try {
            // Independent target: export must never change the comparison or print preview.
            const target = document.createElement('canvas');
            const photo = passportStudio.renderCroppedPhoto({ target, dpi });
            const file = await PassportFile.build(photo, { format, dpi, maxKiB });
            if (source !== passportStudio.rawImage) { status.textContent = 'ছবি বদলেছে। আবার ডাউনলোড চাপুন।'; return; }
            PassportFile.download(file, filename);
            status.textContent = `${photo.width} × ${photo.height} px · ${dpi} DPI · ${(file.size / 1024).toFixed(1)} KiB`;
        } catch (err) {
            status.textContent = err.message;
        } finally {
            button.disabled = false;
        }
    });

    const openPrintModal = () => {
        if (!passportStudio.rawImage) {
            alert('প্রথমে একটি ছবি আপলোড বা ক্যামেরায় তুলুন!');
            return;
        }
        document.getElementById('print-modal')?.classList.add('active');
        renderPrintSheetModal();
    };
    document.getElementById('btn-preview-sheet')?.addEventListener('click', openPrintModal);
    document.getElementById('btn-open-full-print-modal')?.addEventListener('click', openPrintModal);

    // Inline A4 Sheet controls
    ['inline-sheet-paper', 'inline-sheet-per-row', 'inline-sheet-rows'].forEach(id => {
        document.getElementById(id)?.addEventListener('change', () => syncPrintSheetControls('inline'));
    });

    // Modal A4 Sheet controls
    ['sheet-paper-size', 'sheet-photos-per-row', 'sheet-row-count'].forEach(id => {
        document.getElementById(id)?.addEventListener('change', () => syncPrintSheetControls('modal'));
    });

    // Sheet Orientation toggles (inline + modal)
    const setSheetOrient = (orient) => {
        passportStudio.printState.sheetOrientation = orient === 'landscape' ? 'landscape' : 'portrait';
        if (passportStudio.printState.paperSize === 'custom') {
            const cw = parseFloat(passportStudio.printState.customSheetWidthMm) || 210;
            const ch = parseFloat(passportStudio.printState.customSheetHeightMm) || 297;
            passportStudio.printState.customSheetWidthMm = orient === 'landscape' ? Math.max(cw, ch) : Math.min(cw, ch);
            passportStudio.printState.customSheetHeightMm = orient === 'landscape' ? Math.min(cw, ch) : Math.max(cw, ch);
        }
        updateSheetOrientationAndCustomUI();
        renderInlineA4SheetPreview();
        if (document.getElementById('print-modal')?.classList.contains('active')) renderPrintSheetModal();
    };
    ['inline-sheet-orient-portrait', 'modal-sheet-orient-portrait'].forEach(id => {
        document.getElementById(id)?.addEventListener('click', () => setSheetOrient('portrait'));
    });
    ['inline-sheet-orient-landscape', 'modal-sheet-orient-landscape'].forEach(id => {
        document.getElementById(id)?.addEventListener('click', () => setSheetOrient('landscape'));
    });

    const setTileOrient = (tileLandscape) => {
        passportStudio.printState.tileLandscapeOnSheet = tileLandscape;
        updateSheetOrientationAndCustomUI();
        renderInlineA4SheetPreview();
        if (document.getElementById('print-modal')?.classList.contains('active')) renderPrintSheetModal();
    };
    ['inline-tile-upright', 'modal-tile-upright'].forEach(id => {
        document.getElementById(id)?.addEventListener('click', () => setTileOrient(false));
    });
    ['inline-tile-landscape', 'modal-tile-landscape'].forEach(id => {
        document.getElementById(id)?.addEventListener('click', () => setTileOrient(true));
    });

    const bindCustomSheetInputs = (wId, hId) => {
        const apply = () => {
            const w = document.getElementById(wId).valueAsNumber;
            const h = document.getElementById(hId).valueAsNumber;
            passportStudio.printState.paperSize = 'custom';
            passportStudio.printState.customSheetWidthMm = w;
            passportStudio.printState.customSheetHeightMm = h;
            passportStudio.printState.sheetOrientation = w > h ? 'landscape' : 'portrait';
            updateSheetOrientationAndCustomUI();
            renderInlineA4SheetPreview();
            if (document.getElementById('print-modal')?.classList.contains('active')) renderPrintSheetModal();
        };
        document.getElementById(wId)?.addEventListener('input', apply);
        document.getElementById(hId)?.addEventListener('input', apply);
    };
    bindCustomSheetInputs('inline-sheet-w', 'inline-sheet-h');
    bindCustomSheetInputs('modal-sheet-w', 'modal-sheet-h');
    const applySizeUI = () => {
        const preset = passportStudio.currentPreset;
        presetSelect.value = preset.id;
        document.getElementById('custom-size-inputs').style.display = preset.id === 'custom' ? 'grid' : 'none';
        document.getElementById('custom-width').value = preset.widthMm;
        document.getElementById('custom-height').value = preset.heightMm;
        document.getElementById('btn-photo-orient-portrait').classList.toggle('active', preset.widthMm <= preset.heightMm);
        document.getElementById('btn-photo-orient-landscape').classList.toggle('active', preset.widthMm > preset.heightMm);
        updateSheetOrientationAndCustomUI();
        updatePassportCanvasView();
    };
    const printStatus = document.getElementById('passport-print-status');
    document.getElementById('passport-a4-four-preset').addEventListener('click', () => {
        passportStudio.setPreset('custom', 37.592, 50.292);
        Object.assign(passportStudio.printState, { paperSize: 'A4', sheetOrientation: 'landscape',
            tileLandscapeOnSheet: false, photosPerRow: 4, rowCount: 'full', marginMm: 6, gapMm: 3.5, showCutLines: true });
        applySizeUI();
        printStatus.textContent = passportStudio.savePrintSettings()
            ? 'A4 সেটিংস Last Size-এ সেভ হয়েছে।' : 'A4 সেটিংস প্রয়োগ হয়েছে, তবে সেভ করা যায়নি।';
    });
    document.getElementById('passport-print-save').addEventListener('click', () => {
        printStatus.textContent = passportStudio.getPaperMetrics().error ||
            (passportStudio.savePrintSettings() ? 'Last Size সেভ হয়েছে।' : 'সেটিংস সেভ করা যায়নি।');
    });
    document.getElementById('passport-print-last').addEventListener('click', () => {
        if (passportStudio.restorePrintSettings()) {
            applySizeUI();
            printStatus.textContent = 'Last Size প্রয়োগ করা হয়েছে।';
        } else printStatus.textContent = 'কোনো সেভ করা সেটিংস নেই।';
    });
    for (const [id, key] of [['passport-print-margin', 'marginMm'], ['passport-print-gap', 'gapMm']]) {
        document.getElementById(id).addEventListener('input', event => {
            passportStudio.printState[key] = event.target.valueAsNumber;
            printStatus.textContent = '';
            renderInlineA4SheetPreview();
        });
    }
    if (passportStudio.restorePrintSettings()) applySizeUI();
    else renderInlineA4SheetPreview();

    updateSheetOrientationAndCustomUI();

    document.getElementById('sheet-cut-lines')?.addEventListener('change', (e) => {
        passportStudio.printState.showCutLines = e.target.checked;
        renderPrintSheetModal();
        renderInlineA4SheetPreview();
    });
    document.getElementById('sheet-border')?.addEventListener('change', (e) => {
        passportStudio.printState.hasBorder = e.target.checked;
        renderPrintSheetModal();
        renderInlineA4SheetPreview();
    });

    // Export / Direct Print actions (inline + modal)
    document.getElementById('btn-direct-print-passport')?.addEventListener('click', () => exportOrPrintPassportSheet('print'));
    document.getElementById('btn-print-passport-now')?.addEventListener('click', () => exportOrPrintPassportSheet('print'));
    document.getElementById('btn-inline-download-pdf')?.addEventListener('click', () => exportOrPrintPassportSheet('pdf'));
    document.getElementById('btn-download-sheet-pdf')?.addEventListener('click', () => exportOrPrintPassportSheet('pdf'));
    document.getElementById('btn-inline-download-jpg')?.addEventListener('click', () => exportOrPrintPassportSheet('jpg'));
    document.getElementById('btn-download-sheet-img')?.addEventListener('click', () => exportOrPrintPassportSheet('jpg'));
}

function updatePassportCanvasView({ refreshPrint = true } = {}) {
    const previewCanvas = document.getElementById('passport-canvas');
    if (!previewCanvas) return;
    const compare = document.getElementById('btn-passport-compare-bg');
    const compareStatus = document.getElementById('passport-compare-status');
    if (compare) {
        compare.disabled = !passportStudio.rawImage || !passportStudio.bgCutoutEnabled;
        if (compare.disabled) compare.setAttribute('aria-pressed', 'false');
    }
    const originalBackground = compare?.getAttribute('aria-pressed') === 'true';
    if (compareStatus) {
        compareStatus.textContent = originalBackground ? 'প্রিভিউতে আসল পটভূমি। ডাউনলোড ও প্রিন্টে বদলানো পটভূমি থাকবে।' : '';
    }
    if (!passportStudio.rawImage) {
        if (refreshPrint) renderInlineA4SheetPreview();
        return;
    }

    const cropped = passportStudio.renderCroppedPhoto({ target: previewCanvas, originalBackground });
    if (!cropped) return;
    passportStudio.drawBiometricGuidelines(previewCanvas.getContext('2d'), cropped.width, cropped.height);

    const dimBadge = document.getElementById('passport-dimensions-badge');
    if (dimBadge) {
        dimBadge.textContent = `${passportStudio.currentPreset.widthMm} × ${passportStudio.currentPreset.heightMm} mm | ${cropped.width} × ${cropped.height} px (${passportStudio.currentPreset.dpi} DPI)`;
    }

    if (refreshPrint) renderInlineA4SheetPreview();
}

function renderSuitSelector() {
    const container = document.getElementById('suits-container');
    if (!container) return;

    const detectedGender = passportStudio.analysis?.gender || 'male';
    const sortedSuits = [...SUIT_TEMPLATES].sort((a, b) => {
        if (a.id === 'none') return -1;
        if (b.id === 'none') return 1;
        const aMatch = a.gender === detectedGender ? 0 : 1;
        const bMatch = b.gender === detectedGender ? 0 : 1;
        return aMatch - bMatch;
    });

    container.innerHTML = sortedSuits.map(suit => `
        <div class="suit-card ${passportStudio.state.selectedSuit === suit.id ? 'active' : ''}" data-suit="${suit.id}">
            <div class="suit-thumb">
                ${suit.svg ? suit.svg : '<div style="font-size:24px;">🚫</div>'}
            </div>
            <span>${currentLanguage === 'bn' ? suit.name_bn : suit.name_en}</span>
        </div>
    `).join('');

    container.querySelectorAll('.suit-card').forEach(card => {
        card.addEventListener('click', () => {
            container.querySelectorAll('.suit-card').forEach(c => c.classList.remove('active'));
            card.classList.add('active');
            passportStudio.state.selectedSuit = card.dataset.suit;

            const suitControls = document.getElementById('suit-adjust-controls');
            if (suitControls) {
                suitControls.style.display = card.dataset.suit === 'none' ? 'none' : 'flex';
            }
            updatePassportAnalysisUI(passportStudio.analysis);
            updatePassportCanvasView();
        });
    });

    const suitScaleEl = document.getElementById('suit-scale');
    const suitYPosEl = document.getElementById('suit-y-pos');
    if (suitScaleEl && !suitScaleEl.dataset.bound) {
        suitScaleEl.dataset.bound = '1';
        suitScaleEl.addEventListener('input', (e) => {
            passportStudio.state.suitState.scale = parseFloat(e.target.value);
            updatePassportCanvasView();
        });
    }
    if (suitYPosEl && !suitYPosEl.dataset.bound) {
        suitYPosEl.dataset.bound = '1';
        suitYPosEl.addEventListener('input', (e) => {
            const h = passportStudio.getPixelHeight();
            passportStudio.state.suitState.y = h * (parseFloat(e.target.value) / 100);
            updatePassportCanvasView();
        });
    }
}

function renderPrintSheetModal() {
    const sheetCanvas = passportStudio.generatePrintSheet();
    const container = document.getElementById('print-sheet-preview-wrap');
    const summaryEl = document.getElementById('sheet-modal-summary');
    if (summaryEl) summaryEl.textContent = getPrintSheetLayoutSummaryText();
    if (!container) return;
    container.replaceChildren();
    if (!sheetCanvas) return;
    sheetCanvas.style.maxWidth = '100%';
    sheetCanvas.style.maxHeight = '450px';
    sheetCanvas.style.boxShadow = '0 8px 24px rgba(0,0,0,0.3)';
    container.appendChild(sheetCanvas);
}

function setupCanvasInteractions(canvas) {
    let isDown = false;
    let startX = 0, startY = 0;

    const onStart = (clientX, clientY) => {
        isDown = true;
        startX = clientX;
        startY = clientY;
    };

    const onMove = (clientX, clientY) => {
        if (!isDown || !passportStudio.rawImage) return;
        const dx = clientX - startX;
        const dy = clientY - startY;

        passportStudio.state.offsetX += dx;
        passportStudio.state.offsetY += dy;

        startX = clientX;
        startY = clientY;
        updatePassportCanvasView();
    };

    const onEnd = () => { isDown = false; };

    canvas.addEventListener('mousedown', (e) => onStart(e.clientX, e.clientY));
    window.addEventListener('mousemove', (e) => onMove(e.clientX, e.clientY));
    window.addEventListener('mouseup', onEnd);

    canvas.addEventListener('touchstart', (e) => {
        if (e.touches.length === 1) onStart(e.touches[0].clientX, e.touches[0].clientY);
    }, { passive: true });
    window.addEventListener('touchmove', (e) => {
        if (e.touches.length === 1) onMove(e.touches[0].clientX, e.touches[0].clientY);
    }, { passive: true });
    window.addEventListener('touchend', onEnd);
}

/**
 * -------------------------------------------------------------------------
 * 16. WATERMARK, SIGNATURE, SMART ERASER & MARKUP STUDIO
 * -------------------------------------------------------------------------
 */
function setupWatermarkAndSignature() {
    const sigPad = document.getElementById('signature-pad');
    if (sigPad) {
        const undo = document.getElementById('btn-undo-sig');
        const redo = document.getElementById('btn-redo-sig');
        const clear = document.getElementById('btn-clear-sig');
        const download = document.getElementById('btn-download-sig');
        const stamp = document.getElementById('btn-stamp-signature');
        const status = document.getElementById('signature-status');
        const cursor = document.getElementById('signature-cursor');
        watermarkStudio.initSignaturePad(sigPad, {
            onChange: () => {
                const active = !!watermarkStudio.signatureActive;
                const ink = watermarkStudio.signatureBounds;
                undo.disabled = active || !watermarkStudio.signatureUndo.length;
                redo.disabled = active || !watermarkStudio.signatureRedo.length;
                clear.disabled = download.disabled = stamp.disabled = active || !ink;
                status.textContent = active ? 'আঁকা চলছে।' : ink ? 'স্বচ্ছ PNG নামাতে পারবেন।' : 'প্রথমে স্বাক্ষর আঁকুন।';
            },
            onCursor: p => {
                cursor.hidden = !p;
                if (p) {
                    cursor.style.left = p.x * 100 + '%';
                    cursor.style.top = p.y * 100 + '%';
                }
            }
        });
        undo.addEventListener('click', () => watermarkStudio.signatureHistory());
        redo.addEventListener('click', () => watermarkStudio.signatureHistory(true));
        download.addEventListener('click', () => {
            const copy = watermarkStudio.trimmedSignature();
            if (copy) PDFExporter.downloadCanvasImage(copy, 'camlab-signature.png', 'image/png');
        });
    }

    const docMarkupCanvas = document.getElementById('doc-markup-canvas');
    if (docMarkupCanvas) {
        watermarkStudio.initDocumentMarkupCanvas(docMarkupCanvas);
    }

    const penSizeEl = document.getElementById('sig-pen-size');
    if (penSizeEl) {
        watermarkStudio.penSize = parseInt(penSizeEl.value) || 6;
    }

    // Toggle between Direct Document Markup (Mosaic/Doodle) and Signature Pad
    const tabDocBtn = document.getElementById('btn-markup-tab-doc');
    const tabSigBtn = document.getElementById('btn-markup-tab-sig');
    const docWrap = document.getElementById('doc-markup-wrap');
    const sigWrap = document.getElementById('sig-pad-wrap');
    const switchMarkupTab = (tab) => {
        const isDoc = tab === 'doc';
        if (tabDocBtn) {
            tabDocBtn.classList.toggle('active', isDoc);
            tabDocBtn.setAttribute('aria-pressed', String(isDoc));
        }
        if (tabSigBtn) {
            tabSigBtn.classList.toggle('active', !isDoc);
            tabSigBtn.setAttribute('aria-pressed', String(!isDoc));
        }
        if (docWrap) docWrap.style.display = isDoc ? 'block' : 'none';
        if (sigWrap) sigWrap.style.display = isDoc ? 'none' : 'block';
        if (isDoc) loadActiveDocIntoMarkupCanvas();
    };
    tabDocBtn?.addEventListener('click', () => switchMarkupTab('doc'));
    tabSigBtn?.addEventListener('click', () => {
        switchMarkupTab('sig');
        if (watermarkStudio.drawMode === 'mosaic') document.querySelector('.pen-color-dot[data-mode="pen"]')?.click();
    });

    document.getElementById('btn-clear-sig')?.addEventListener('click', () => {
        watermarkStudio.clearSignature();
    });

    const mosaicBtn = document.getElementById('btn-mode-mosaic');
    document.querySelectorAll('.pen-color-dot').forEach(dot => {
        dot.addEventListener('click', () => {
            document.querySelectorAll('.pen-color-dot').forEach(d => {
                d.classList.toggle('active', d === dot);
                d.setAttribute('aria-pressed', String(d === dot));
            });
            mosaicBtn?.classList.remove('active');
            mosaicBtn?.setAttribute('aria-pressed', 'false');
            watermarkStudio.setDrawMode(dot.dataset.mode || 'pen', dot.dataset.color);
        });
    });

    // Module 3: Mosaic / Blur Redaction Brush (14x14 pixel blocks)
    mosaicBtn?.addEventListener('click', () => {
        document.querySelectorAll('.pen-color-dot').forEach(d => {
            d.classList.remove('active');
            d.setAttribute('aria-pressed', 'false');
        });
        mosaicBtn.classList.add('active');
        mosaicBtn.setAttribute('aria-pressed', 'true');
        watermarkStudio.setDrawMode('mosaic');
        switchMarkupTab('doc');
        showComfortToast('🔲 মোজাইক ব্লার ব্রাশ সক্রিয় — গোপন নম্বরের ওপর ঘষুন', '🔲', 2400);
    });

    document.getElementById('sig-pen-size')?.addEventListener('input', (e) => {
        watermarkStudio.penSize = parseInt(e.target.value) || 6;
    });

    document.getElementById('btn-markup-reload')?.addEventListener('click', () => {
        loadActiveDocIntoMarkupCanvas(true);
        showComfortToast('ডকুমেন্ট ক্যানভাসে লোড হয়েছে!', '🖼️');
    });

    document.getElementById('btn-markup-undo')?.addEventListener('click', () => {
        if (!watermarkStudio.undoDocumentMarkup()) {
            showComfortToast('আনডু করার মতো আর কোনো ধাপ নেই', '↩️', 1800);
        }
    });

    document.getElementById('btn-markup-reset')?.addEventListener('click', () => {
        watermarkStudio.resetDocumentMarkup();
        showComfortToast('ক্যানভাস রিসেট করা হয়েছে', '🧹', 1800);
    });

    document.getElementById('btn-save-doc-markup')?.addEventListener('click', () => {
        const doc = csEngine.documents.find(d => d.id === csEngine.currentDocId) || csEngine.documents[0];
        if (!doc || !watermarkStudio.markupCanvas || !watermarkStudio.markupBaseDataUrl) {
            alert('দয়া করে প্রথমে একটি ডকুমেন্ট স্ক্যান করুন!');
            return;
        }
        doc.pages[0] = watermarkStudio.markupCanvas.toDataURL('image/jpeg', 0.92);
        doc.thumbnail = doc.pages[0];
        watermarkStudio.markupBaseDataUrl = doc.pages[0];
        csEngine.saveToStorage();
        showAfterLibrarySave('মার্কআপ ও মোজাইক ব্লার ডকুমেন্টে সেভ হয়েছে!', '💾');
        openDocumentDetail(doc.id, true);
    });

    // Modules 1 & 2 buttons inside Watermark/Edit Studio
    document.getElementById('btn-erase-handwriting')?.addEventListener('click', () => {
        applyImageEnhancementToActiveDoc('eraseHandwriting', 'হাতের লেখা মুছে প্রশ্নপত্র পরিষ্কার করা হয়েছে!', '📝');
    });
    document.getElementById('btn-demoire-clean')?.addEventListener('click', () => {
        applyImageEnhancementToActiveDoc('removeMoire', 'স্ক্রিন মোয়ারে লাইন সফলভাবে রিমুভ হয়েছে!', '📺');
    });
    document.getElementById('btn-hd-restore-clean')?.addEventListener('click', () => {
        applyImageEnhancementToActiveDoc('hdRestoreSharpen', 'ডকুমেন্ট HD শার্পেন ও রিস্টোর সম্পন্ন!', '✨');
    });

    document.getElementById('btn-apply-watermark')?.addEventListener('click', () => {
        const doc = csEngine.documents.find(d => d.id === csEngine.currentDocId) || csEngine.documents[0];
        if (!doc) {
            alert('দয়া করে প্রথমে একটি ডকুমেন্ট স্ক্যান করুন!');
            return;
        }

        const text = document.getElementById('watermark-text').value;
        const opacity = parseFloat(document.getElementById('watermark-opacity').value);
        const color = document.getElementById('watermark-color').value;
        const repeat = document.getElementById('watermark-repeat').checked;

        const img = new Image();
        img.onload = () => {
            const c = document.createElement('canvas');
            c.width = img.width;
            c.height = img.height;
            const ctx = c.getContext('2d');
            ctx.drawImage(img, 0, 0);

            WatermarkSignatureStudio.applyWatermark(c, text, { opacity, color, repeat });
            doc.pages[0] = c.toDataURL('image/jpeg', 0.9);
            doc.thumbnail = doc.pages[0];
            csEngine.saveToStorage();
            showAfterLibrarySave('ওয়াটারমার্ক সফলভাবে ডকুমেন্টে যুক্ত হয়েছে!', '🛡️');
            openDocumentDetail(doc.id, true);
        };
        img.src = doc.pages[0];
    });

    // Official Seal / Stamp Buttons (APPROVED, VERIFIED, CONFIDENTIAL, PAID)
    document.querySelectorAll('.btn-official-stamp').forEach(btn => {
        btn.addEventListener('click', () => {
            const doc = csEngine.documents.find(d => d.id === csEngine.currentDocId) || csEngine.documents[0];
            if (!doc) {
                alert('দয়া করে প্রথমে একটি ডকুমেন্ট স্ক্যান করুন!');
                return;
            }
            const stampLabel = btn.dataset.stamp || 'VERIFIED';
            const colorMap = {
                APPROVED: '#16a34a',
                VERIFIED: '#00a884',
                CONFIDENTIAL: '#dc2626',
                PAID: '#2563eb'
            };
            const stampColor = colorMap[stampLabel] || '#00a884';

            const img = new Image();
            img.onload = () => {
                const c = document.createElement('canvas');
                c.width = img.width;
                c.height = img.height;
                const ctx = c.getContext('2d');
                ctx.drawImage(img, 0, 0);

                ctx.save();
                const boxW = Math.round(c.width * 0.34);
                const boxH = Math.round(boxW * 0.36);
                const cx = c.width - boxW / 2 - 45;
                const cy = c.height - boxH / 2 - 55;
                ctx.translate(cx, cy);
                ctx.rotate((-12 * Math.PI) / 180);
                ctx.strokeStyle = stampColor;
                ctx.lineWidth = Math.max(3, Math.round(c.width * 0.006));
                ctx.strokeRect(-boxW / 2, -boxH / 2, boxW, boxH);
                ctx.strokeRect(-boxW / 2 + 6, -boxH / 2 + 6, boxW - 12, boxH - 12);
                ctx.fillStyle = stampColor;
                ctx.font = `900 ${Math.round(boxH * 0.38)}px sans-serif`;
                ctx.textAlign = 'center';
                ctx.textBaseline = 'middle';
                ctx.fillText(stampLabel, 0, -6);
                ctx.font = `bold ${Math.round(boxH * 0.18)}px sans-serif`;
                ctx.fillText(`camlab • ${new Date().toLocaleDateString()}`, 0, boxH * 0.25);
                ctx.restore();

                doc.pages[0] = c.toDataURL('image/jpeg', 0.92);
                doc.thumbnail = doc.pages[0];
                csEngine.saveToStorage();
                showComfortToast(`${stampLabel} অফিসিয়াল সীল বসানো হয়েছে!`, '🏛️');
                openDocumentDetail(doc.id, true);
            };
            img.src = doc.pages[0];
        });
    });

    // Add Custom Text Box Overlay onto Document
    document.getElementById('btn-add-textbox')?.addEventListener('click', () => {
        const doc = csEngine.documents.find(d => d.id === csEngine.currentDocId) || csEngine.documents[0];
        const textVal = document.getElementById('custom-textbox-input')?.value?.trim();
        if (!doc) {
            alert('দয়া করে প্রথমে একটি ডকুমেন্ট স্ক্যান করুন!');
            return;
        }
        if (!textVal) {
            alert('ডকুমেন্টে বসানোর জন্য টেক্সট লিখুন!');
            return;
        }

        const img = new Image();
        img.onload = () => {
            const c = document.createElement('canvas');
            c.width = img.width;
            c.height = img.height;
            const ctx = c.getContext('2d');
            ctx.drawImage(img, 0, 0);

            const fontSize = Math.max(18, Math.round(c.width * 0.028));
            ctx.font = `bold ${fontSize}px sans-serif`;
            const pad = 14;
            const textW = ctx.measureText(textVal).width;
            const boxX = 40;
            const boxY = c.height - fontSize - 60;

            ctx.fillStyle = 'rgba(255, 255, 255, 0.92)';
            ctx.fillRect(boxX - pad, boxY - fontSize, textW + pad * 2, fontSize + pad * 1.4);
            ctx.strokeStyle = '#0f172a';
            ctx.lineWidth = 2;
            ctx.strokeRect(boxX - pad, boxY - fontSize, textW + pad * 2, fontSize + pad * 1.4);
            ctx.fillStyle = '#0f172a';
            ctx.fillText(textVal, boxX, boxY);

            doc.pages[0] = c.toDataURL('image/jpeg', 0.92);
            doc.thumbnail = doc.pages[0];
            csEngine.saveToStorage();
            showComfortToast('টেক্সট বক্স ডকুমেন্টে যুক্ত করা হয়েছে!', '🔤');
            openDocumentDetail(doc.id, true);
        };
        img.src = doc.pages[0];
    });

    // Preview a paper-cleaned copy without replacing the selected record.
    document.getElementById('btn-smart-eraser-clean')?.addEventListener('click', async () => {
        const doc = csEngine.documents.find(item => item.id === csEngine.currentDocId);
        if (doc?.locked) {
            const pin = await requestPinModal({
                title: 'লক করা ডকুমেন্ট', subtitle: 'পেজের কপি তৈরির আগে মাস্টার পিন দিন।',
                confirmLabel: 'প্রিভিউ দেখুন'
            });
            if (pin === null || csEngine.currentDocId !== doc.id || !csEngine.documents.includes(doc)) return;
            if (!csEngine.verifyMasterPin(pin)) {
                showComfortToast('পিন সঠিক হয়নি।', '🔒');
                return;
            }
        }
        if (!CamLabPaperCleanup.open(doc)) {
            showComfortToast('পেজের ছায়া কমাতে আগে একটি ডকুমেন্ট খুলুন।', '📄');
        }
    });

    document.getElementById('btn-stamp-signature')?.addEventListener('click', () => {
        if (!watermarkStudio.signatureBounds || watermarkStudio.signatureActive) return;
        const doc = csEngine.documents.find(d => d.id === csEngine.currentDocId) || csEngine.documents[0];
        if (!doc) {
            alert('দয়া করে প্রথমে একটি ডকুমেন্ট স্ক্যান করুন!');
            return;
        }

        const img = new Image();
        img.onload = () => {
            const c = document.createElement('canvas');
            c.width = img.width;
            c.height = img.height;
            const ctx = c.getContext('2d');
            ctx.drawImage(img, 0, 0);

            const sigW = Math.round(c.width * 0.28);
            const sigH = Math.round(sigW * (sigPad.height / sigPad.width));
            const posX = c.width - sigW - 40;
            const posY = c.height - sigH - 40;

            ctx.drawImage(sigPad, posX, posY, sigW, sigH);
            doc.pages[0] = c.toDataURL('image/jpeg', 0.9);
            doc.thumbnail = doc.pages[0];
            csEngine.saveToStorage();
            showComfortToast('স্বাক্ষর / মার্কআপ ডকুমেন্টে স্ট্যাম্প করা হয়েছে!', '🖋️');
            openDocumentDetail(doc.id, true);
        };
        img.src = doc.pages[0];
    });
}

/**
 * -------------------------------------------------------------------------
 * 17. OCR TEXT EXTRACTION, WORD/EXCEL & QR GENERATOR
 * -------------------------------------------------------------------------
 */
function setupOCR() {
    const ocrBtn = document.getElementById('btn-run-ocr');
    const ocrOutput = document.getElementById('ocr-output');
    const progressBar = document.getElementById('ocr-progress-bar');
    const copyBtn = document.getElementById('btn-copy-ocr');
    const wordCountBadge = document.getElementById('ocr-word-count');
    const glossaryButton = document.getElementById('btn-ocr-glossary');
    const glossaryPreview = document.getElementById('ocr-glossary-preview');
    const glossaryResult = document.getElementById('ocr-glossary-result');
    let structuredPage = null;

    const updateWordCount = () => {
        if (!ocrOutput || !wordCountBadge) return;
        const txt = ocrOutput.value.trim();
        const words = txt ? txt.split(/\s+/).length : 0;
        wordCountBadge.textContent = `${words} শব্দ (${txt.length} অক্ষর)`;
        refreshGlossary();
    };
    ocrOutput?.addEventListener('input', () => { structuredPage = null; updateWordCount(); });

    if (ocrBtn) {
        ocrBtn.addEventListener('click', async () => {
            const doc = csEngine.documents.find(d => d.id === csEngine.currentDocId) || csEngine.documents[0];
            if (!doc) {
                alert('দয়া করে প্রথমে একটি ডকুমেন্ট স্ক্যান করুন!');
                return;
            }

            const langSel = document.getElementById('ocr-lang-select')?.value || 'ben+eng';
            progressBar.style.display = 'block';
            progressBar.style.width = '20%';
            ocrBtn.disabled = true;
            ocrBtn.innerHTML = '⏳ টেক্সট রিকগনিশন চলছে...';

            const selected = ocrPageSelection;
            ocrPageSelection = null;
            const pageIndex = selected?.docId === doc.id && doc.pages[selected.pageIndex] === selected.source
                ? selected.pageIndex : 0;
            const source = doc.pages[pageIndex];
            const originalOutput = ocrOutput.value;
            try {
                const img = source && await loadImageAsync(source);
                if (!img) throw new Error('Unable to read OCR page');
                const c = document.createElement('canvas');
                c.width = img.naturalWidth;
                c.height = img.naturalHeight;
                c.getContext('2d').drawImage(img, 0, 0);
                const [result] = await ocrEngine.recognizeStructuredPages([c], langSel, (progress) => {
                    progressBar.style.width = `${Math.round(progress.progress * 100)}%`;
                });
                const { text } = result;
                if (doc.pages[pageIndex] !== source || !csEngine.documents.includes(doc)) {
                    showComfortToast('ডকুমেন্ট বদলেছে। আবার OCR চালান।', '⚠️');
                    return;
                }
                csEngine.savePageOcrText(doc.id, pageIndex, text);
                if (ocrOutput.value !== originalOutput) return; // Do not overwrite text edited during recognition.
                structuredPage = result;
                ocrOutput.value = text;
                updateWordCount();
                if (!text) showComfortToast('এই পেজে লেখা শনাক্ত হয়নি।', '📄');
            } catch (err) {
                showComfortToast('OCR চালু হয়নি। ভাষার প্যাক লোড করে আবার চেষ্টা করুন।', '⚠️');
            } finally {
                ocrBtn.disabled = false;
                ocrBtn.innerHTML = '🔍 টেক্সট এক্সট্রাক্ট করুন (Run OCR)';
                setTimeout(() => { progressBar.style.display = 'none'; }, 800);
            }
        });
    }

    // Search inside OCR Text
    document.getElementById('ocr-search-input')?.addEventListener('input', (e) => {
        const q = e.target.value.trim();
        if (!q || !ocrOutput || !ocrOutput.value) return;
        const idx = ocrOutput.value.toLowerCase().indexOf(q.toLowerCase());
        if (idx >= 0) {
            ocrOutput.focus();
            ocrOutput.setSelectionRange(idx, idx + q.length);
        }
    });

    // Clean / Format OCR Text
    document.getElementById('btn-ocr-clean')?.addEventListener('click', () => {
        if (!ocrOutput || !ocrOutput.value) return;
        ocrOutput.value = ocrOutput.value
            .replace(/[ \t]+/g, ' ')
            .replace(/\n{3,}/g, '\n\n')
            .trim();
        updateWordCount();
        showComfortToast('টেক্সট লাইন ও স্পেসিং সুন্দরভাবে ফরম্যাট করা হয়েছে!', '✨');
    });

    // Separate, read-only glossary; never append generated text to OCR.
    function refreshGlossary() {
        if (!glossaryPreview || glossaryPreview.hidden || !glossaryResult) return;
        const dict = {
            document: 'ডকুমেন্ট / দলিল',
            passport: 'পাসপোর্ট',
            name: 'নাম',
            date: 'তারিখ',
            signature: 'স্বাক্ষর',
            verified: 'যাচাইকৃত',
            invoice: 'চালান / বিল',
            total: 'মোট',
            amount: 'পরিমাণ',
            national: 'জাতীয়',
            card: 'কার্ড',
            government: 'সরকার',
            bangladesh: 'বাংলাদেশ',
            address: 'ঠিকানা',
            phone: 'ফোন নম্বর'
        };
        const raw = ocrOutput?.value ?? '';
        const pairs = Object.entries(dict)
            .filter(([term]) => new RegExp(`\\b${term}\\b`, 'i').test(raw))
            .map(([term, meaning]) => `${term} = ${meaning}`);
        glossaryResult.textContent = pairs.join('\n') || 'পরিচিত শব্দ পাওয়া যায়নি।';
    }

    glossaryButton?.addEventListener('click', () => {
        if (!glossaryPreview) return;
        glossaryPreview.hidden = !glossaryPreview.hidden;
        glossaryButton.setAttribute('aria-expanded', String(!glossaryPreview.hidden));
        refreshGlossary();
    });

    if (copyBtn) {
        copyBtn.addEventListener('click', () => {
            if (!ocrOutput.value) return;
            navigator.clipboard.writeText(ocrOutput.value).then(() => {
                const orig = copyBtn.innerHTML;
                copyBtn.innerHTML = '✅ কপি সম্পন্ন!';
                setTimeout(() => { copyBtn.innerHTML = orig; }, 2000);
            });
        });
    }

    document.getElementById('btn-download-ocr-txt')?.addEventListener('click', () => {
        if (!ocrOutput.value) return;
        const blob = new Blob([ocrOutput.value], { type: 'text/plain;charset=utf-8' });
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = 'camlab_Extracted_Text.txt';
        a.click();
        URL.revokeObjectURL(url);
    });

    document.getElementById('btn-download-ocr-word')?.addEventListener('click', () => {
        const text = ocrOutput?.value ?? '';
        exportEditableOcr('Word', null, text,
            structuredPage?.text === text && structuredPage.paragraphs ? [structuredPage] : null);
    });

    document.getElementById('btn-download-ocr-excel')?.addEventListener('click', () => {
        exportEditableOcr('Excel', null, ocrOutput?.value ?? '');
    });

    // Custom QR Code Generator inside OCR/Tools screen
    document.getElementById('btn-generate-qr')?.addEventListener('click', () => {
        const inputVal = document.getElementById('qr-custom-input')?.value?.trim() || 'https://menajpal-design.github.io/camlap/';
        const wrap = document.getElementById('qr-generated-wrap');
        const qrCanvas = document.getElementById('qr-custom-canvas');
        if (wrap) wrap.style.display = 'block';
        if (qrCanvas) {
            drawCustomQRCodeOnCanvas(qrCanvas, inputVal);
            addQrHistoryItem(inputVal, 'generated');
            showComfortToast('QR কোড সফলভাবে তৈরি হয়েছে!', '🏁');
        }
    });

    document.getElementById('btn-save-qr-img')?.addEventListener('click', () => {
        const qrCanvas = document.getElementById('qr-custom-canvas');
        if (qrCanvas) {
            PDFExporter.downloadCanvasImage(qrCanvas, `camlab_QR_${Date.now()}.png`, 'image/png');
        }
    });

    document.getElementById('btn-clear-qr-history')?.addEventListener('click', () => {
        const hist = getQrHistory();
        if (!hist.length) return;
        if (confirm('সমস্ত QR হিস্ট্রি মুছে ফেলতে চান?')) {
            localStorage.removeItem('camlab_qr_history');
            renderQrHistory();
            showComfortToast('QR হিস্ট্রি পরিষ্কার করা হয়েছে!', '🗑️');
        }
    });

    // Real QR Code Image Scanner (uses native BarcodeDetector API)
    document.getElementById('qr-scan-upload')?.addEventListener('change', async (e) => {
        const file = e.target.files?.[0];
        if (!file) return;
        const img = new Image();
        img.onload = async () => {
            if ('BarcodeDetector' in window) {
                try {
                    const detector = new BarcodeDetector({ formats: ['qr_code', 'code_128', 'ean_13'] });
                    const codes = await detector.detect(img);
                    if (codes.length > 0) {
                        const val = codes.map(c => c.rawValue).join('\n');
                        if (ocrOutput) ocrOutput.value = val;
                        const inp = document.getElementById('qr-custom-input');
                        if (inp) inp.value = codes[0].rawValue;
                        addQrHistoryItem(codes[0].rawValue, 'scanned');
                        showComfortToast('QR কোড স্ক্যান সম্পন্ন!', '🏁');
                        return;
                    }
                    alert('ছবিতে কোনো স্পষ্ট QR বা বারকোড পাওয়া যায়নি।');
                    return;
                } catch (err) {
                    console.warn('BarcodeDetector error:', err);
                }
            }
            alert('এই ব্রাউজারে অফলাইন BarcodeDetector সমর্থিত নয় — Android camlab.apk অ্যাপের ইন-অ্যাপ QR স্ক্যানার ব্যবহার করুন।');
        };
        img.src = URL.createObjectURL(file);
        e.target.value = '';
    });

    renderQrHistory();
}

function drawCustomQRCodeOnCanvas(canvas, text) {
    if (window.CamLabQR) {
        window.CamLabQR.drawToCanvas(canvas, text || 'https://menajpal-design.github.io/camlap/', '#0F172A', '#FFFFFF');
    }
}

/**
 * -------------------------------------------------------------------------
 * 18. TOOLS HUB (ALL 7 FEATURE GROUPS — 25+ TOOLS)
 * -------------------------------------------------------------------------
 */
function exportEditableOcr(format, doc, editedText, structuredPages, successMessage) {
    try {
        const saved = format === 'Word'
            ? PDFExporter.exportDocumentToWord(doc, editedText, structuredPages)
            : PDFExporter.exportDocumentToExcel(doc, editedText);
        if (!saved) {
            showComfortToast('আগে OCR চালিয়ে লেখা বের করুন।', '⚠️');
            return;
        }
        showComfortToast(successMessage || `${format} ফাইল ডাউনলোড শুরু হয়েছে!`, '⬇️');
    } catch (error) {
        console.error('Office export failed', error);
        showComfortToast('ফাইল তৈরি হয়নি। লেখার আকার ছোট করে আবার চেষ্টা করুন।', '⚠️');
    }
}

// Export exactly the selected document, recognizing any uncached pages first.
const activeOfficeExports = new Set();
async function exportDocumentOffice(format, doc) {
    if (!doc?.pages?.length) {
        showComfortToast('আগে একটি ডকুমেন্ট স্ক্যান করুন।', '⚠️');
        return;
    }
    if (activeOfficeExports.has(doc.id)) return;
    activeOfficeExports.add(doc.id);
    const sources = doc.pages.slice();
    const pages = sources.map((_, index) => doc.pageOcr?.[index]);
    const wordLayout = format === 'Word';
    const currentDocument = () => sources.length === doc.pages.length
        && sources.every((source, i) => doc.pages[i] === source) && csEngine.documents.includes(doc);
    const missing = sources.reduce((out, _, index) => {
        // Cached OCR is plain text; refresh it only for Word layout.
        if (wordLayout || !OCREngine.isRecognizedText(pages[index])) out.push(index);
        return out;
    }, []);
    let structuredPages;
    try {
        if (missing.length) {
            showComfortToast('ডকুমেন্টের লেখা শনাক্ত করা হচ্ছে...', '⏳');
            const canvases = missing.map(index => async () => {
                const image = await loadImageAsync(sources[index]);
                if (!image) throw new Error('Unable to read page ' + (index + 1));
                const canvas = document.createElement('canvas');
                canvas.width = image.naturalWidth;
                canvas.height = image.naturalHeight;
                canvas.getContext('2d').drawImage(image, 0, 0);
                return canvas;
            });
            if (wordLayout) structuredPages = await ocrEngine.recognizeStructuredPages(canvases, 'ben+eng');
            const results = structuredPages ? structuredPages.map(page => page.text)
                : await ocrEngine.recognizePages(canvases, 'ben+eng');
            if (!currentDocument()) {
                showComfortToast('ডকুমেন্ট বদলেছে। আবার এক্সপোর্ট করুন।', '⚠️');
                return;
            }
            let changed = false;
            missing.forEach((index, i) => {
                const fresh = results[i];
                if (OCREngine.isRecognizedText(fresh)) {
                    pages[index] = fresh;
                    if (!OCREngine.isRecognizedText(doc.pageOcr?.[index])) {
                        changed = csEngine.savePageOcrText(doc.id, index, fresh, false) || changed;
                    }
                } else if (structuredPages && OCREngine.isRecognizedText(pages[index])) {
                    structuredPages[index] = { text: pages[index], paragraphs: null };
                }
            });
            if (changed) csEngine.saveToStorage();
        }
        exportEditableOcr(format, doc, pages.map(text => OCREngine.isRecognizedText(text) ? text : '').join('\n\n'),
            structuredPages);
    } catch (error) {
        console.warn('Document OCR unavailable for Office export', error);
        if (wordLayout && currentDocument() && pages.every(text => OCREngine.isRecognizedText(text))) {
            exportEditableOcr('Word', doc, pages.join('\n\n'), pages.map(text => ({ text, paragraphs: null })),
                'নতুন OCR বিন্যাস পাওয়া যায়নি। আগে শনাক্ত লেখা দিয়ে Word ডাউনলোড শুরু হয়েছে।');
        } else {
            showComfortToast('লেখা শনাক্ত করা যায়নি। পেজ ও OCR ভাষার প্যাক পরীক্ষা করুন।', '⚠️');
        }
    } finally {
        activeOfficeExports.delete(doc.id);
    }
}

function setupToolsHub() {
    document.querySelectorAll('.cs-tool-item').forEach(tool => {
        tool.addEventListener('click', () => {
            const action = tool.dataset.action;
            const activeDoc = csEngine.documents.find(d => d.id === csEngine.currentDocId) || csEngine.documents[0];
            switch (action) {
                case 'tool-idphoto':
                    navigateToScreen('screen-passport');
                    break;
                case 'tool-idcard':
                    navigateToScreen('screen-idcard');
                    break;
                case 'tool-camera-doc':
                    openCameraViewfinder('docs');
                    break;
                case 'tool-book':
                    openBookSpreadReview();
                    break;
                case 'tool-whiteboard':
                    openCameraViewfinder('whiteboard');
                    break;
                case 'tool-qr':
                    navigateToScreen('screen-ocr');
                    document.getElementById('qr-custom-input')?.focus();
                    break;
                case 'tool-stamp':
                    navigateToScreen('screen-watermark');
                    document.getElementById('btn-markup-tab-sig')?.click();
                    document.getElementById('signature-pad')?.focus();
                    break;
                case 'tool-watermark':
                case 'tool-eraser':
                case 'tool-annotate':
                    navigateToScreen('screen-watermark');
                    break;
                case 'tool-ocr':
                    navigateToScreen('screen-ocr');
                    break;
                case 'tool-doc-reader':
                    openDocumentReaderModal(activeDoc ? activeDoc.id : null);
                    break;
                case 'tool-ai-super':
                    applyImageEnhancementToActiveDoc('aiSuperFilter', '🌟 AI সুপার ফিল্টার সম্পন্ন — ছায়া ও ভাঁজ দূর হয়েছে!', '🌟');
                    break;
                case 'tool-dewarp':
                    applyImageEnhancementToActiveDoc('dewarpCurvedCanvas', '📐 বাঁকা পেজ ফ্ল্যাটেন (কার্ভ ডিওয়ার্প) সম্পন্ন!', '📐');
                    break;
                case 'tool-erase-handwriting':
                    applyImageEnhancementToActiveDoc('eraseHandwriting', 'হাতের লেখা মুছে প্রশ্নপত্র পরিষ্কার করা হয়েছে!', '📝');
                    break;
                case 'tool-remove-watermark':
                    applyImageEnhancementToActiveDoc('removeWatermark', 'ওয়াটারমার্ক সফলভাবে রিমুভ করা হয়েছে!', '🧼');
                    break;
                case 'tool-restore-photo':
                    applyImageEnhancementToActiveDoc('restorePhoto', 'পুরনো ছবি ও ডকুমেন্ট রিস্টোর সম্পন্ন!', '🖼️');
                    break;
                case 'tool-demoire':
                    applyImageEnhancementToActiveDoc('removeMoire', 'স্ক্রিন মোয়ারে লাইন সফলভাবে রিমুভ হয়েছে!', '📺');
                    break;
                case 'tool-hd-restore':
                    applyImageEnhancementToActiveDoc('hdRestoreSharpen', 'ডকুমেন্ট HD শার্পেন ও রিস্টোর সম্পন্ন!', '✨');
                    break;
                case 'tool-receipt':
                    openReceiptTrackerModal();
                    break;
                case 'tool-html-pdf':
                    openHtmlToPdfModal();
                    break;
                case 'tool-to-word':
                    void exportDocumentOffice('Word', activeDoc);
                    break;
                case 'tool-table-ocr':
                    CamLabTableOcr.open();
                    break;
                case 'tool-to-excel':
                    void exportDocumentOffice('Excel', activeDoc);
                    break;
                case 'tool-to-ppt':
                    if (!activeDoc) { alert('প্রথমে একটি ডকুমেন্ট স্ক্যান করুন!'); return; }
                    if (tool.dataset.exporting === 'true') return;
                    tool.dataset.exporting = 'true';
                    PDFExporter.exportDocumentToPPT(activeDoc).then(saved => {
                        showComfortToast(saved ? 'PowerPoint ফাইল ডাউনলোড শুরু হয়েছে!' : 'ডকুমেন্টে কোনো পেজ নেই।', saved ? '📽️' : '⚠️');
                    }).catch(error => {
                        console.error('PowerPoint export failed', error);
                        showComfortToast('PowerPoint ফাইল তৈরি করা যায়নি।', '⚠️');
                    }).finally(() => { delete tool.dataset.exporting; });
                    break;
                case 'tool-long-image':
                    if (!activeDoc) { alert('প্রথমে একটি ডকুমেন্ট স্ক্যান করুন!'); return; }
                    PDFExporter.exportLongImage(activeDoc, () => {
                        showComfortToast('Long Image ডাউনলোড সম্পন্ন!', '🖼️');
                    });
                    break;
                case 'tool-pdf-to-jpg':
                    if (!activeDoc) { alert('প্রথমে একটি ডকুমেন্ট স্ক্যান করুন!'); return; }
                    activeDoc.pages.forEach((p, idx) => {
                        const a = document.createElement('a');
                        a.href = p;
                        a.download = `${activeDoc.title}_Page_${idx + 1}.jpg`;
                        a.click();
                    });
                    showComfortToast(`${activeDoc.pages.length} টি পেজ JPG হিসেবে ডাউনলোড হয়েছে!`, '🗂️');
                    break;
                case 'tool-collage':
                    if (!activeDoc || activeDoc.pages.length === 0) { alert('কোলাজ তৈরির জন্য প্রথমে ডকুমেন্ট বা ছবি স্ক্যান করুন!'); return; }
                    createDocumentCollagePdf(activeDoc);
                    break;
                case 'tool-count':
                    openObjectCounterModal(activeDoc);
                    break;
                case 'tool-pdfsplit':
                case 'tool-reorder':
                    if (!activeDoc) { alert('প্রথমে একটি ডকুমেন্ট স্ক্যান করুন!'); return; }
                    openDocumentDetail(activeDoc.id);
                    showComfortToast('পেজগুলো আগে/পরে সরান, ঘোরান বা আলাদা PDF করুন', '✂️');
                    break;
                case 'tool-pagenum':
                case 'tool-pdfpassword':
                    if (!activeDoc) { alert('প্রথমে একটি ডকুমেন্ট স্ক্যান করুন!'); return; }
                    openPDFExportDialog(activeDoc.id);
                    if (action === 'tool-pdfpassword') {
                        setTimeout(() => document.getElementById('pdf-opt-password')?.focus(), 150);
                    }
                    break;
                case 'tool-compress':
                    if (!activeDoc) {
                        alert('কম্প্রেস করার মতো কোনো ডকুমেন্ট নেই!');
                        return;
                    }
                    openCompressedPdfExport(activeDoc.id);
                    break;
                case 'tool-pdfmerge':
                    if (csEngine.documents.length === 0) {
                        alert('প্রথমে এক বা একাধিক ডকুমেন্ট স্ক্যান করুন!');
                        return;
                    }
                    (async () => {
                        const allPages = [];
                        for (const d of csEngine.documents) {
                            for (const p of d.pages) {
                                const im = await new Promise((resolve) => {
                                    const img = new Image();
                                    img.onload = () => resolve(img);
                                    img.onerror = () => resolve(null);
                                    img.src = p;
                                });
                                if (im) {
                                    const c = document.createElement('canvas');
                                    c.width = im.naturalWidth || 800;
                                    c.height = im.naturalHeight || 1100;
                                    c.getContext('2d').drawImage(im, 0, 0);
                                    allPages.push(c);
                                }
                            }
                        }
                        if (allPages.length > 0) {
                            PDFExporter.exportPagesToPDF(allPages, 'Merged_camlab_Docs.pdf', 'a4');
                            showComfortToast(`${allPages.length} পেজ মার্জ করে PDF তৈরি হয়েছে!`, '🧩');
                        }
                    })();
                    break;
                case 'tool-import-image':
                    document.getElementById('cs-batch-upload-home')?.click();
                    break;
                case 'tool-import-pdf':
                    document.getElementById('cs-pdf-import-input')?.click();
                    break;
                case 'tool-trash':
                    openFilesTrashView();
                    break;
                case 'tool-backup-export':
                    exportVaultBackupFile();
                    break;
                default:
                    openCameraViewfinder('docs');
            }
        });
    });
}

function showAfterLibrarySave(message, icon) {
    // Capture the matching queued save; report success only on its transaction's completion.
    void csEngine.storageTail.then(saved => { if (saved) showComfortToast(message, icon); });
}

function setupLibraryStorageStatus() {
    const banner = document.getElementById('camlab-storage-notice');
    const message = document.getElementById('camlab-storage-notice-message');
    const backup = document.getElementById('camlab-storage-backup');
    const retry = document.getElementById('camlab-storage-retry');
    if (!banner || !message || !backup || !retry) return;
    const warnings = {
        failed: 'লোকাল সেভ হয়নি। আগের সেভ নিরাপদ; বর্তমান পরিবর্তন শুধু এই ট্যাবে আছে। ব্যাকআপ রাখুন বা আবার চেষ্টা করুন।',
        readonly: 'এই ব্রাউজারে লোকাল লাইব্রেরি লেখা যাচ্ছে না। বর্তমান পরিবর্তন শুধু এই ট্যাবে থাকে; বন্ধ করার আগে ব্যাকআপ রাখুন।',
        conflict: 'অন্য ট্যাবে লাইব্রেরি বদলেছে। এই ট্যাবের পরিবর্তন সেভ করে আগের তথ্য প্রতিস্থাপন করা হয়নি। ব্যাকআপ নিয়ে পেজটি আবার খুলুন।'
    };
    let warningState = '';
    const render = state => {
        document.body.dataset.libraryStorage = state;
        if (state === 'saving' && warningState) return;
        warningState = warnings[state] ? state : '';
        banner.hidden = !warningState;
        message.textContent = warnings[state] || '';
        retry.hidden = state !== 'failed';
    };
    render(csEngine.storageState);
    window.addEventListener('camlab-library-storage', ({ detail }) => render(detail));
    backup.addEventListener('click', exportVaultBackupFile);
    retry.addEventListener('click', () => { void csEngine.saveToStorage(); });
    window.addEventListener('beforeunload', event => {
        if (!csEngine.pendingSaves && !(csEngine.libraryHasUnsavedChanges && warnings[warningState])) return;
        event.preventDefault();
        event.returnValue = '';
    });
}

function exportVaultBackupFile() {
    const payload = {
        app: 'camlab',
        version: '6.84.0',
        exportedAt: new Date().toISOString(),
        documents: csEngine.documents,
        trashDocuments: csEngine.trashDocuments || [],
        folders: csEngine.folders || []
    };
    const blob = new Blob([JSON.stringify(payload, null, 2)], { type: 'application/json;charset=utf-8' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = `camlab_Vault_Backup_${new Date().toISOString().slice(0, 10)}.camlab.json`;
    a.click();
    URL.revokeObjectURL(url);
    showComfortToast('ব্যাকআপ ফাইল (.camlab.json) ডাউনলোড হয়েছে!', '💾');
}

function updateMeStorageMeter() {
    const docCountBadge = document.getElementById('me-doc-count');
    const barFill = document.getElementById('me-storage-bar-fill');
    const cacheSizeEl = document.getElementById('me-cache-size');
    const totalBytes = csEngine.activeLibrarySizeBytes();
    const usedMb = (totalBytes / (1024 * 1024)).toFixed(2);
    const pct = Math.min(100, Math.max(4, Math.round((totalBytes / (5 * 1024 * 1024)) * 100)));
    if (docCountBadge) {
        docCountBadge.textContent = `${csEngine.documents.length} টি ডকুমেন্ট • ${usedMb} MB`;
    }
    if (barFill) {
        barFill.style.width = `${pct}%`;
    }
    if (cacheSizeEl) {
        cacheSizeEl.textContent = formatBytesBn(estimateAppCacheBytes());
    }
}

/**
 * -------------------------------------------------------------------------
 * 19. ME / PROFILE, BACKUP & APP SETTINGS (SPEC §9)
 * -------------------------------------------------------------------------
 */
function setupProfileScreen() {
    updateMeStorageMeter();
    updateMePinStatusUI();

    // Local editable name
    const nameInput = document.getElementById('me-local-name');
    if (nameInput) {
        nameInput.value = localStorage.getItem('camlab_user_name') || 'camlab ব্যবহারকারী';
        nameInput.addEventListener('change', (e) => {
            const val = e.target.value.trim() || 'camlab ব্যবহারকারী';
            localStorage.setItem('camlab_user_name', val);
            showComfortToast('প্রোফাইল নাম সেভ করা হয়েছে!', '👤');
        });
    }

    // Module 8: Auto Doc Naming Prefix
    const prefixInput = document.getElementById('setting-doc-prefix');
    if (prefixInput) {
        prefixInput.value = csEngine.getDocNamePrefix();
        prefixInput.addEventListener('change', (e) => {
            const saved = csEngine.setDocNamePrefix(e.target.value);
            prefixInput.value = saved;
            showComfortToast(`ডকুমেন্ট প্রিফিক্স সেভ হয়েছে: ${saved}`, '🏷️');
        });
    }

    // Module 8: Cache Deep Clean
    document.getElementById('btn-me-cache-clean')?.addEventListener('click', () => {
        cleanAppCache();
    });

    // Module 4: Master PIN Set / Change / Clear
    document.getElementById('btn-me-set-pin')?.addEventListener('click', () => {
        promptAndSetMasterPin();
    });
    document.getElementById('btn-me-clear-pin')?.addEventListener('click', async () => {
        if (!csEngine.hasMasterPin()) return;
        const entered = await requestPinModal({
            title: '🔓 মাস্টার পিন মুছুন',
            subtitle: 'মাস্টার পিন সরাতে বর্তমান ৪–৬ সংখ্যার পিন দিন (লক করা ডকুমেন্ট আনলক হবে):',
            confirmLabel: 'পিন মুছুন'
        });
        if (entered === null) return;
        if (!csEngine.verifyMasterPin(entered)) {
            showComfortToast('ভুল পিন! মাস্টার পিন মোছা যায়নি।', '❌');
            return;
        }
        csEngine.setMasterPin('');
        csEngine.documents.forEach(d => { d.locked = false; });
        csEngine.saveToStorage();
        updateMePinStatusUI();
        renderDocumentLibrary();
        showAfterLibrarySave('মাস্টার পিন সরানো হয়েছে ও সব ডকুমেন্ট আনলক হয়েছে।', '🔓');
    });

    document.getElementById('btn-vault-backup-export')?.addEventListener('click', exportVaultBackupFile);

    document.getElementById('vault-backup-import-input')?.addEventListener('change', async (e) => {
        const file = e.target.files?.[0];
        e.target.value = '';
        if (!file) return;
        try {
            const result = await csEngine.importVaultBackupJson(await file.text());
            renderDocumentLibrary();
            updateMeStorageMeter();
            if (result.saved) showComfortToast(`${result.imported}টি ডকুমেন্ট যোগ হয়েছে। আগের ${result.skipped}টি একই আইডির রেকর্ড বদলানো হয়নি।`, '📂');
        } catch (err) {
            showComfortToast('ব্যাকআপ পড়া যায়নি। বর্তমান লাইব্রেরি বদলায়নি।', '⚠️');
        }
    });

    // Default Filter
    const defFilterSel = document.getElementById('setting-default-filter');
    if (defFilterSel) {
        defFilterSel.value = localStorage.getItem('camlab_default_filter') || 'magic';
        defFilterSel.addEventListener('change', (e) => {
            localStorage.setItem('camlab_default_filter', e.target.value);
            csEngine.currentFilter = e.target.value;
            showComfortToast('ডিফল্ট ফিল্টার সেভ করা হয়েছে!', '⚙️');
        });
    }

    // Auto-crop toggle (persisted & respected)
    const autoCropChk = document.getElementById('setting-auto-crop');
    if (autoCropChk) {
        autoCropChk.checked = localStorage.getItem('camlab_auto_crop') !== 'false';
        autoCropChk.addEventListener('change', (e) => {
            localStorage.setItem('camlab_auto_crop', String(e.target.checked));
            showComfortToast(e.target.checked ? 'অটো-ক্রপ চালু করা হয়েছে' : 'অটো-ক্রপ বন্ধ করা হয়েছে', '✂️');
        });
    }

    // Auto-capture toggle (persisted & synced with camera)
    const autoCapChk = document.getElementById('setting-auto-capture');
    if (autoCapChk) {
        autoCapChk.checked = autoCaptureActive;
        autoCapChk.addEventListener('change', (e) => {
            autoCaptureActive = e.target.checked;
            localStorage.setItem('camlab_auto_capture', String(autoCaptureActive));
            syncAutoCaptureUI();
            showComfortToast(autoCaptureActive ? 'অটো-ক্যাপচার চালু করা হয়েছে' : 'অটো-ক্যাপচার বন্ধ করা হয়েছে', '📷');
        });
    }

    // PDF Page Size (A4 / Letter / Auto)
    const pdfSizeSel = document.getElementById('setting-pdf-pagesize');
    if (pdfSizeSel) {
        pdfSizeSel.value = localStorage.getItem('camlab_pdf_page_size') || 'a4';
        pdfSizeSel.addEventListener('change', (e) => {
            localStorage.setItem('camlab_pdf_page_size', e.target.value);
            showComfortToast(`PDF পেজ সাইজ: ${e.target.value.toUpperCase()}`, '📄');
        });
    }

    // PDF Quality
    const pdfQualSel = document.getElementById('setting-default-quality');
    if (pdfQualSel) {
        pdfQualSel.value = localStorage.getItem('camlab_pdf_quality') || 'original';
        pdfQualSel.addEventListener('change', (e) => {
            localStorage.setItem('camlab_pdf_quality', e.target.value);
            showComfortToast('PDF কোয়ালিটি সেভ করা হয়েছে!', '⚙️');
        });
    }

    // Dark Mode toggle
    const darkChk = document.getElementById('setting-dark-mode');
    if (darkChk) {
        darkChk.checked = (localStorage.getItem('cs_theme') || 'light') === 'dark';
        darkChk.addEventListener('change', (e) => {
            const next = e.target.checked ? 'dark' : 'light';
            document.body.setAttribute('data-theme', next);
            localStorage.setItem('cs_theme', next);
        });
    }
}

/**
 * -------------------------------------------------------------------------
 * 20. DESKTOP KEYBOARD SHORTCUTS
 * -------------------------------------------------------------------------
 */
function setupKeyboardShortcuts() {
    document.addEventListener('keydown', (e) => {
        // ESC to close any modal, camera, or crop screen
        if (e.key === 'Escape') {
            cancelMediaImport(true);
            closeCameraViewfinder();
            closeCropScreen();
            closeFilterScreen();
            closePageViewer();
            closeAllSheets();
            document.querySelectorAll('.modal-overlay.active').forEach(m => m.classList.remove('active'));
            CamLabObjectCounter.close();
            ['cs-receipt-modal', 'cs-htmlpdf-modal'].forEach(id => {
                const el = document.getElementById(id);
                if (el) el.style.display = 'none';
            });
            if (_pinModalResolver) closePinModalWith(null);
        }

        // Ctrl + O or Cmd + O to Import / Upload
        if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'o') {
            e.preventDefault();
            const uploader = document.getElementById('cs-batch-upload-home');
            if (uploader) uploader.click();
        }

        // Ctrl + S or Cmd + S to Export PDF
        if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 's') {
            e.preventDefault();
            if (csEngine.currentDocId) {
                openPDFExportDialog(csEngine.currentDocId);
            } else if (csEngine.documents.length) {
                openPDFExportDialog(csEngine.documents[0].id);
            }
        }

        // Ctrl + F or Cmd + F to Focus Search
        if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'f') {
            e.preventDefault();
            const searchInput = document.getElementById('cs-doc-search');
            if (searchInput) searchInput.focus();
        }

        // Spacebar to capture in Camera view
        if (e.code === 'Space' && document.getElementById('cs-camera-overlay')?.classList.contains('active')) {
            e.preventDefault();
            document.getElementById('cs-btn-shutter')?.click();
        }
    });
}

/**
 * -------------------------------------------------------------------------
 * 21. MOBILE & DESKTOP APP DOWNLOAD CENTER, PWA INSTALLER & COMFORT TOAST
 * -------------------------------------------------------------------------
 */
let deferredInstallPrompt = null;
let comfortToastTimer = null;

window.addEventListener('beforeinstallprompt', (e) => {
    e.preventDefault();
    deferredInstallPrompt = e;
});

function showComfortToast(message, icon = '✅', duration = 3200) {
    const toast = document.getElementById('cs-comfort-toast');
    const iconEl = document.getElementById('cs-comfort-toast-icon');
    const msgEl = document.getElementById('cs-comfort-toast-msg');
    if (!toast || !msgEl) return;

    if (comfortToastTimer) clearTimeout(comfortToastTimer);
    if (iconEl) iconEl.textContent = icon;
    msgEl.textContent = message;
    toast.style.display = 'flex';

    comfortToastTimer = setTimeout(() => {
        toast.style.display = 'none';
    }, duration);
}

function setupAppDownloadCenter() {
    // Open Modal triggers
    document.getElementById('cs-btn-header-get-app')?.addEventListener('click', () => openAppDownloadModal());
    document.getElementById('cs-btn-home-dl-center')?.addEventListener('click', () => openAppDownloadModal());
    document.getElementById('cs-btn-me-open-dl-modal')?.addEventListener('click', () => openAppDownloadModal());
    // Tab bar download button
    document.getElementById('cs-tab-btn-download')?.addEventListener('click', () => openAppDownloadModal());

    // Quick Home & Profile Mobile/Desktop Download Buttons
    document.getElementById('cs-btn-home-dl-mobile')?.addEventListener('click', () => {
        openAppDownloadModal();
        triggerAppDownload('android-apk');
    });
    document.getElementById('cs-btn-home-dl-desktop')?.addEventListener('click', () => {
        openAppDownloadModal();
        triggerAppDownload('windows-exe');
    });
    document.getElementById('cs-btn-me-dl-mobile')?.addEventListener('click', () => {
        openAppDownloadModal();
        triggerAppDownload('android-apk');
    });
    document.getElementById('cs-btn-me-dl-desktop')?.addEventListener('click', () => {
        openAppDownloadModal();
        triggerAppDownload('windows-exe');
    });

    // Modal internal action buttons
    document.getElementById('cs-btn-close-app-dl-modal')?.addEventListener('click', () => {
        document.getElementById('cs-app-download-modal')?.classList.remove('active');
    });

    // Modal internal action feedback for real APK / EXE downloads
    document.getElementById('btn-dl-android-apk')?.addEventListener('click', () => showAppDownloadFeedback('android-apk'));
    document.getElementById('btn-dl-windows-exe')?.addEventListener('click', () => showAppDownloadFeedback('windows-exe'));

    // Hide all app download prompts if opened inside standalone / WebView / installed app
    const isStandaloneApp = window.matchMedia?.('(display-mode: standalone)')?.matches ||
        window.navigator.standalone === true ||
        /;\s*wv\)/i.test(navigator.userAgent);
    if (isStandaloneApp) {
        document.querySelectorAll('#cs-btn-header-get-app, .cs-simple-dl-pills, #cs-tab-btn-download, .cs-profile-dl-panel')
            .forEach(el => { el.style.display = 'none'; });
    }

    // Copy Link button
    document.getElementById('btn-copy-app-link')?.addEventListener('click', () => {
        const urlInput = document.getElementById('cs-app-share-url');
        const link = urlInput ? urlInput.value : window.location.href;
        if (navigator.clipboard && navigator.clipboard.writeText) {
            navigator.clipboard.writeText(link).then(() => {
                showComfortToast('অ্যাপ ডাউনলোড লিংক কপি করা হয়েছে!', '📋');
            });
        } else if (urlInput) {
            urlInput.select();
            document.execCommand('copy');
            showComfortToast('অ্যাপ ডাউনলোড লিংক কপি করা হয়েছে!', '📋');
        }
    });
}

function openAppDownloadModal() {
    const modal = document.getElementById('cs-app-download-modal');
    if (!modal) return;

    const urlInput = document.getElementById('cs-app-share-url');
    const liveUrl = (window.location.protocol.startsWith('http'))
        ? window.location.href
        : 'https://menajpal-design.github.io/camlap/';
    if (urlInput) urlInput.value = liveUrl;

    modal.classList.add('active');
    drawAppQRCode(liveUrl);
}

function showAppDownloadFeedback(type) {
    const progressBox = document.getElementById('cs-app-dl-progress-box');
    const statusText = document.getElementById('cs-app-dl-status-text');
    const percentText = document.getElementById('cs-app-dl-percent');
    const bar = document.getElementById('cs-app-dl-bar');

    const isApk = type === 'android-apk';
    const fileName = isApk ? 'camlab.apk' : 'camlab.exe';

    if (progressBox) progressBox.style.display = 'block';
    if (statusText) {
        statusText.innerHTML = `📦 সর্বশেষ <strong>${fileName}</strong> ডাউনলোড শুরু হচ্ছে... (<a href="https://github.com/menajpal-design/camlap/releases/latest" target="_blank" style="color:var(--cs-teal); text-decoration:underline;">GitHub Releases</a>)`;
    }
    if (percentText) percentText.textContent = '100%';
    if (bar) bar.style.width = '100%';

    showComfortToast(`${fileName} ডাউনলোড শুরু হয়েছে!`, '📦', 3500);
}

function triggerAppDownload(type) {
    const isApk = type === 'android-apk';
    const fileName = isApk ? 'camlab.apk' : 'camlab.exe';
    const targetUrl = isApk
        ? 'https://github.com/menajpal-design/camlap/releases/latest/download/camlab.apk'
        : 'https://github.com/menajpal-design/camlap/releases/latest/download/camlab.exe';

    showAppDownloadFeedback(isApk ? 'android-apk' : 'windows-exe');

    const a = document.createElement('a');
    a.href = targetUrl;
    a.download = fileName;
    a.target = '_blank';
    document.body.appendChild(a);
    a.click();
    document.body.removeChild(a);
}

/**
 * Draw crisp scannable QR matrix on #cs-app-qr-canvas for scanning with mobile phone
 */
function drawAppQRCode(text) {
    const canvas = document.getElementById('cs-app-qr-canvas');
    if (!canvas) return;
    if (window.CamLabQR) {
        window.CamLabQR.drawToCanvas(canvas, text || 'https://menajpal-design.github.io/camlap/', '#0F172A', '#FFFFFF');
    }
}

/**
 * Create a 2-in-1 or 4-in-1 A4 Collage PDF from document pages
 */
async function createDocumentCollagePdf(doc) {
    const pages = doc.pages || [];
    if (!pages.length) return;
    const cols = pages.length <= 2 ? 1 : 2;
    const rows = pages.length === 1 ? 1 : 2;
    const perSheet = cols * rows;
    const sheets = [];

    for (let s = 0; s < pages.length; s += perSheet) {
        const sheet = document.createElement('canvas');
        sheet.width = 1240;
        sheet.height = 1754;
        const ctx = sheet.getContext('2d');
        ctx.fillStyle = '#FFFFFF';
        ctx.fillRect(0, 0, sheet.width, sheet.height);

        const pad = 40;
        const cellW = (sheet.width - pad * (cols + 1)) / cols;
        const cellH = (sheet.height - pad * (rows + 1)) / rows;

        for (let k = 0; k < perSheet && s + k < pages.length; k++) {
            const img = await new Promise(res => {
                const i = new Image();
                i.onload = () => res(i);
                i.onerror = () => res(null);
                i.src = pages[s + k];
            });
            if (!img) continue;
            const col = k % cols;
            const row = Math.floor(k / cols);
            const rx = pad + col * (cellW + pad);
            const ry = pad + row * (cellH + pad);
            const sc = Math.min(cellW / img.width, cellH / img.height);
            const dw = img.width * sc, dh = img.height * sc;
            ctx.drawImage(img, rx + (cellW - dw) / 2, ry + (cellH - dh) / 2, dw, dh);
            ctx.strokeStyle = '#CBD5E1';
            ctx.lineWidth = 2;
            ctx.strokeRect(rx, ry, cellW, cellH);
        }
        sheets.push(sheet);
    }
    await PDFExporter.exportPagesToPDF(sheets, `${doc.title}_Collage_A4.pdf`, 'a4');
    showComfortToast('কোলাজ A4 PDF ডাউনলোড সম্পন্ন!', '🧩');
}

/**
 * Interactive & Auto Object Counter Modal (camlab Count Tool)
 */
function openObjectCounterModal(activeDoc) {
    CamLabObjectCounter.open(activeDoc);
}

/**
 * -------------------------------------------------------------------------
 * 22. MODULES 1 & 2: ERASE HANDWRITING, DE-MOIRÉ & HD RESTORE SHARED HELPER
 * -------------------------------------------------------------------------
 */
function applyImageEnhancementToActiveDoc(processorMethod, successMsg, icon = '✨') {
    const doc = csEngine.documents.find(d => d.id === csEngine.currentDocId) || csEngine.documents[0];
    if (!doc || !doc.pages || !doc.pages.length) {
        alert('দয়া করে প্রথমে একটি ডকুমেন্ট স্ক্যান করুন!');
        return;
    }
    const fn = ImageProcessor[processorMethod];
    if (typeof fn !== 'function') return;

    const img = new Image();
    img.onload = () => {
        const c = document.createElement('canvas');
        c.width = img.naturalWidth || img.width || 800;
        c.height = img.naturalHeight || img.height || 1100;
        const ctx = c.getContext('2d');
        ctx.drawImage(img, 0, 0, c.width, c.height);

        fn(c);

        doc.pages[0] = c.toDataURL('image/jpeg', 0.92);
        doc.thumbnail = doc.pages[0];
        csEngine.saveToStorage();
        if (currentActiveScreen === 'screen-watermark') {
            watermarkStudio.loadDocumentIntoMarkup(doc.pages[0]);
        }
        showAfterLibrarySave(successMsg, icon);
        openDocumentDetail(doc.id, true);
    };
    img.src = doc.pages[0];
}

/**
 * Module 3 Helper: Load Active Document into Direct Document Markup / Mosaic Canvas
 */
function loadActiveDocIntoMarkupCanvas(forceReload = false) {
    const doc = csEngine.documents.find(d => d.id === csEngine.currentDocId) || csEngine.documents[0];
    if (!doc || !doc.pages || !doc.pages.length) return;
    if (!forceReload && watermarkStudio.markupBaseDataUrl === doc.pages[0]) return;
    watermarkStudio.loadDocumentIntoMarkup(doc.pages[0]);
}

/**
 * -------------------------------------------------------------------------
 * 23. MODULE 4: DOCUMENT PIN LOCK MODAL & MASTER PIN MANAGEMENT
 * -------------------------------------------------------------------------
 */
let _pinModalResolver = null;

function closePinModalWith(value) {
    const modal = document.getElementById('cs-pin-modal');
    if (modal) modal.style.display = 'none';
    const resolver = _pinModalResolver;
    _pinModalResolver = null;
    if (resolver) resolver(value);
}

function setupPinModal() {
    const modal = document.getElementById('cs-pin-modal');
    const input = document.getElementById('pin-modal-input');
    const errEl = document.getElementById('pin-modal-error');
    const confirmBtn = document.getElementById('btn-pin-confirm');
    const cancelBtn = document.getElementById('btn-pin-cancel');
    const closeBtn = document.getElementById('btn-close-pin-modal');

    const submitPin = () => {
        const val = (input?.value || '').trim();
        if (!/^\d{4,6}$/.test(val)) {
            if (errEl) {
                errEl.textContent = 'অনুগ্রহ করে ৪ থেকে ৬ সংখ্যার (0-9) পিন দিন।';
                errEl.style.display = 'block';
            }
            input?.focus();
            return;
        }
        closePinModalWith(val);
    };

    confirmBtn?.addEventListener('click', submitPin);
    cancelBtn?.addEventListener('click', () => closePinModalWith(null));
    closeBtn?.addEventListener('click', () => closePinModalWith(null));
    modal?.addEventListener('click', (e) => {
        if (e.target === modal) closePinModalWith(null);
    });
    input?.addEventListener('input', () => {
        input.value = input.value.replace(/\D/g, '').slice(0, 6);
        if (errEl) errEl.style.display = 'none';
    });
    input?.addEventListener('keydown', (e) => {
        if (e.key === 'Enter') {
            e.preventDefault();
            submitPin();
        }
    });
}

function requestPinModal({ title = '🔐 পিন দিন', subtitle = 'আপনার ৪–৬ সংখ্যার অফলাইন পিন দিন:', confirmLabel = 'নিশ্চিত করুন' } = {}) {
    return new Promise((resolve) => {
        const modal = document.getElementById('cs-pin-modal');
        const titleEl = document.getElementById('pin-modal-title');
        const subEl = document.getElementById('pin-modal-subtitle');
        const input = document.getElementById('pin-modal-input');
        const errEl = document.getElementById('pin-modal-error');
        const confirmBtn = document.getElementById('btn-pin-confirm');
        if (!modal || !input) {
            const fallback = prompt(`${title}\n${subtitle}`);
            resolve(fallback ? fallback.trim() : null);
            return;
        }
        if (_pinModalResolver) _pinModalResolver(null);
        _pinModalResolver = resolve;

        if (titleEl) titleEl.textContent = title;
        if (subEl) subEl.textContent = subtitle;
        if (confirmBtn) confirmBtn.textContent = confirmLabel;
        if (errEl) errEl.style.display = 'none';
        input.value = '';
        modal.style.display = 'flex';
        setTimeout(() => input.focus(), 60);
    });
}

function updateMePinStatusUI() {
    const statusEl = document.getElementById('me-pin-status');
    const setBtn = document.getElementById('btn-me-set-pin');
    const clearBtn = document.getElementById('btn-me-clear-pin');
    const hasPin = csEngine.hasMasterPin();
    if (statusEl) {
        statusEl.textContent = hasPin ? '✅ মাস্টার পিন সক্রিয় আছে' : 'পিন সেট করা নেই';
        statusEl.style.color = hasPin ? 'var(--cs-teal)' : 'var(--cs-text-dim)';
    }
    if (setBtn) setBtn.textContent = hasPin ? '🔐 পিন পরিবর্তন' : '🔐 পিন সেট';
    if (clearBtn) clearBtn.style.display = hasPin ? 'inline-flex' : 'none';
}

async function promptAndSetMasterPin() {
    if (csEngine.hasMasterPin()) {
        const current = await requestPinModal({
            title: '🔐 বর্তমান পিন যাচাই',
            subtitle: 'নতুন পিন সেট করতে বর্তমান ৪–৬ সংখ্যার পিন দিন:',
            confirmLabel: 'পরবর্তী'
        });
        if (current === null) return false;
        if (!csEngine.verifyMasterPin(current)) {
            showComfortToast('বর্তমান পিনটি সঠিক নয়!', '❌');
            return false;
        }
    }
    const newPin = await requestPinModal({
        title: '🔐 নতুন মাস্টার পিন সেট করুন',
        subtitle: 'ডকুমেন্ট সুরক্ষার জন্য একটি ৪–৬ সংখ্যার অফলাইন পিন দিন:',
        confirmLabel: 'পিন সেভ করুন'
    });
    if (newPin === null) return false;
    if (csEngine.setMasterPin(newPin)) {
        updateMePinStatusUI();
        showComfortToast('মাস্টার পিন সফলভাবে সেট করা হয়েছে!', '🔐');
        return true;
    }
    return false;
}

async function handleToggleDocLock(docId) {
    const doc = csEngine.documents.find(d => d.id === docId);
    if (!doc) return;

    if (!doc.locked) {
        if (!csEngine.hasMasterPin()) {
            const created = await promptAndSetMasterPin();
            if (!created) return;
        }
        csEngine.setDocumentLocked(docId, true);
        renderDocumentLibrary();
        if (currentActiveScreen === 'screen-files') renderFilesScreen();
        if (currentActiveScreen === 'screen-doc-detail' && csEngine.currentDocId === docId) {
            openDocumentDetail(docId, true);
        }
        showComfortToast(`"${doc.title}" পিন লক করা হয়েছে!`, '🔒');
    } else {
        const entered = await requestPinModal({
            title: '🔓 ডকুমেন্ট আনলক করুন',
            subtitle: `"${doc.title}" থেকে পিন লক সরাতে আপনার পিন দিন:`,
            confirmLabel: 'আনলক করুন'
        });
        if (entered === null) return;
        if (!csEngine.verifyMasterPin(entered)) {
            showComfortToast('ভুল পিন! আনলক করা যায়নি।', '❌');
            return;
        }
        csEngine.setDocumentLocked(docId, false);
        renderDocumentLibrary();
        if (currentActiveScreen === 'screen-files') renderFilesScreen();
        if (currentActiveScreen === 'screen-doc-detail' && csEngine.currentDocId === docId) {
            openDocumentDetail(docId, true);
        }
        showComfortToast(`"${doc.title}" আনলক করা হয়েছে!`, '🔓');
    }
}

/**
 * -------------------------------------------------------------------------
 * 24. MODULE 5: RECEIPT / INVOICE EXPENSE TRACKER (camlab_receipts)
 * -------------------------------------------------------------------------
 */
function getSavedReceipts() {
    try {
        const raw = localStorage.getItem('camlab_receipts');
        const arr = raw ? JSON.parse(raw) : [];
        return Array.isArray(arr) ? arr : [];
    } catch (e) {
        return [];
    }
}

function saveReceiptsList(list) {
    try {
        localStorage.setItem('camlab_receipts', JSON.stringify(list || []));
    } catch (e) {
        console.warn('Could not save receipts:', e);
    }
}

function normalizeBengaliDigits(str) {
    const bn = '০১২৩৪৫৬৭৮৯';
    return String(str || '').replace(/[০-৯]/g, ch => String(bn.indexOf(ch)));
}

function parseReceiptText(rawText) {
    const normalized = normalizeBengaliDigits(rawText || '');
    const lines = normalized.split(/\r?\n/).map(l => l.trim()).filter(Boolean);

    // 1. Date extraction
    let dateStr = new Date().toISOString().slice(0, 10);
    const isoMatch = normalized.match(/\b(20\d{2})[-/.](\d{1,2})[-/.](\d{1,2})\b/);
    const dmyMatch = normalized.match(/\b(\d{1,2})[-/.](\d{1,2})[-/.](20\d{2}|\d{2})\b/);
    if (isoMatch) {
        dateStr = `${isoMatch[1]}-${isoMatch[2].padStart(2, '0')}-${isoMatch[3].padStart(2, '0')}`;
    } else if (dmyMatch) {
        const yr = dmyMatch[3].length === 2 ? `20${dmyMatch[3]}` : dmyMatch[3];
        const m = Math.min(12, Math.max(1, parseInt(dmyMatch[2], 10)));
        const d = Math.min(31, Math.max(1, parseInt(dmyMatch[1], 10)));
        dateStr = `${yr}-${String(m).padStart(2, '0')}-${String(d).padStart(2, '0')}`;
    }

    // 2. Currency detection
    const currency = /(\$|USD)/i.test(normalized) && !/(৳|BDT|Tk\.?|টাকা)/i.test(normalized) ? '$' : '৳';

    // 3. Total Amount extraction (priority keyword match first, fallback to largest currency value)
    let amount = '';
    const totalRegex = /(?:grand\s*total|net\s*total|total\s*payable|total\s*amount|payable|amount\s*due|সর্বমোট|মোট\s*টাকা|মোট\s*বিল|মোট|total|amount)[^\d৳$]*?(?:৳|\$|BDT|Tk\.?|USD)?\s*([\d,]+(?:\.\d{1,2})?)/i;
    let bestKeywordAmount = null;
    for (const line of lines) {
        const m = line.match(totalRegex);
        if (m && m[1]) {
            const num = parseFloat(m[1].replace(/,/g, ''));
            if (!isNaN(num) && num > 0) {
                bestKeywordAmount = num;
            }
        }
    }
    if (bestKeywordAmount !== null) {
        amount = bestKeywordAmount.toFixed(2);
    } else {
        const curMatches = [...normalized.matchAll(/(?:৳|\$|BDT|Tk\.?|USD)\s*([\d,]+(?:\.\d{1,2})?)|([\d,]+(?:\.\d{1,2})?)\s*(?:৳|\$|BDT|Tk\.?|টাকা)/gi)];
        let maxNum = 0;
        for (const m of curMatches) {
            const val = parseFloat((m[1] || m[2] || '').replace(/,/g, ''));
            if (!isNaN(val) && val > maxNum && val < 1e9) maxNum = val;
        }
        if (maxNum === 0) {
            const decMatches = [...normalized.matchAll(/\b(\d{1,7}(?:,\d{3})*(?:\.\d{2}))\b/g)];
            for (const m of decMatches) {
                const val = parseFloat(m[1].replace(/,/g, ''));
                if (!isNaN(val) && val > maxNum) maxNum = val;
            }
        }
        if (maxNum > 0) amount = maxNum.toFixed(2);
    }

    // 4. Merchant extraction (first clean header line)
    let merchant = '';
    for (const line of lines) {
        const cleaned = line.replace(/^[*=\-#_]+|[*=\-#_]+$/g, '').trim();
        if (cleaned.length < 3) continue;
        if (/^(date|time|invoice|receipt|bill|tel|phone|mobile|vat|bin|cash|total|মোট|তারিখ)/i.test(cleaned)) continue;
        if (/^\d[\d\s\-/:.]+$/.test(cleaned)) continue;
        merchant = cleaned.slice(0, 60);
        break;
    }

    return {
        merchant: merchant || 'রসিদ / বিল',
        date: dateStr,
        amount,
        currency
    };
}

function escapeHtmlSafe(str) {
    return String(str ?? '')
        .replace(/&/g, '&amp;')
        .replace(/</g, '&lt;')
        .replace(/>/g, '&gt;')
        .replace(/"/g, '&quot;');
}

function renderReceiptList() {
    const listEl = document.getElementById('receipt-list-container');
    const totalEl = document.getElementById('receipt-total-display');
    const countEl = document.getElementById('receipt-count-display');
    const receipts = getSavedReceipts();

    let sumBdt = 0;
    let sumUsd = 0;
    receipts.forEach(r => {
        const v = parseFloat(r.amount) || 0;
        if (r.currency === '$') sumUsd += v;
        else sumBdt += v;
    });

    if (countEl) countEl.textContent = String(receipts.length);
    if (totalEl) {
        const parts = [];
        if (sumBdt > 0 || sumUsd === 0) parts.push(`৳ ${sumBdt.toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`);
        if (sumUsd > 0) parts.push(`$ ${sumUsd.toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`);
        totalEl.textContent = `মোট খরচ: ${parts.join('  +  ')}`;
    }

    if (!listEl) return;
    if (receipts.length === 0) {
        listEl.innerHTML = `<div style="text-align:center; padding:18px; font-size:0.82rem; color:var(--cs-text-dim);">এখনো কোনো রসিদ সংরক্ষণ করা হয়নি। উপরে রসিদ স্ক্যান বা পেস্ট করে সেভ করুন।</div>`;
        return;
    }

    listEl.innerHTML = receipts.map(r => {
        const amtNum = parseFloat(r.amount) || 0;
        const amtFmt = amtNum.toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
        return `
            <div class="cs-receipt-item">
                <div class="cs-receipt-item-main">
                    <div class="cs-receipt-item-title">${escapeHtmlSafe(r.merchant)}</div>
                    <div class="cs-receipt-item-meta">${escapeHtmlSafe(r.date)} • ${escapeHtmlSafe(r.category || 'অন্যান্য')}</div>
                </div>
                <div class="cs-receipt-item-amt">${escapeHtmlSafe(r.currency || '৳')} ${amtFmt}</div>
                <button type="button" class="cs-icon-btn cs-compact-btn danger btn-del-receipt" data-rid="${escapeHtmlSafe(r.id)}" title="মুছুন" style="padding:4px 8px;">🗑️</button>
            </div>
        `;
    }).join('');

    listEl.querySelectorAll('.btn-del-receipt').forEach(btn => {
        btn.addEventListener('click', () => {
            const rid = btn.dataset.rid;
            const next = getSavedReceipts().filter(x => x.id !== rid);
            saveReceiptsList(next);
            renderReceiptList();
            showComfortToast('রসিদ এন্ট্রি মুছে ফেলা হয়েছে', '🗑️', 2000);
        });
    });
}

function exportReceiptsToCsv() {
    const receipts = getSavedReceipts();
    if (!receipts.length) {
        alert('এক্সপোর্ট করার মতো কোনো রসিদ নেই!');
        return;
    }
    const rows = [
        ['SL', 'Date', 'Merchant / Title', 'Category', 'Currency', 'Amount']
    ];
    let totalBdt = 0, totalUsd = 0;
    receipts.forEach((r, idx) => {
        const amt = parseFloat(r.amount) || 0;
        if (r.currency === '$') totalUsd += amt;
        else totalBdt += amt;
        rows.push([
            String(idx + 1),
            r.date || '',
            r.merchant || '',
            r.category || 'অন্যান্য',
            r.currency || '৳',
            amt.toFixed(2)
        ]);
    });
    if (totalBdt > 0 || totalUsd === 0) {
        rows.push(['', '', 'মোট খরচ (Total BDT)', '', '৳', totalBdt.toFixed(2)]);
    }
    if (totalUsd > 0) {
        rows.push(['', '', 'মোট খরচ (Total USD)', '', '$', totalUsd.toFixed(2)]);
    }
    const csv = rows.map(r => r.map(cell => `"${String(cell ?? '').replace(/"/g, '""')}"`).join(',')).join('\r\n');
    const blob = new Blob(['\ufeff' + csv], { type: 'text/csv;charset=utf-8' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = `${csEngine.getDocNamePrefix()}Receipts_${new Date().toISOString().slice(0, 10)}.csv`;
    a.click();
    URL.revokeObjectURL(url);
    showComfortToast('রসিদ খরচের তালিকা Excel (.csv) হিসেবে ডাউনলোড হয়েছে!', '📊');
}

function openReceiptTrackerModal() {
    const modal = document.getElementById('cs-receipt-modal');
    if (!modal) return;
    const dateInput = document.getElementById('receipt-date');
    if (dateInput && !dateInput.value) {
        dateInput.value = new Date().toISOString().slice(0, 10);
    }
    renderReceiptList();
    modal.style.display = 'flex';
}

function setupReceiptTracker() {
    const modal = document.getElementById('cs-receipt-modal');
    if (!modal) return;

    const applyParsedFields = (text) => {
        const parsed = parseReceiptText(text);
        const merchEl = document.getElementById('receipt-merchant');
        const dateEl = document.getElementById('receipt-date');
        const amtEl = document.getElementById('receipt-amount');
        const curEl = document.getElementById('receipt-currency');
        if (merchEl) merchEl.value = parsed.merchant;
        if (dateEl && parsed.date) dateEl.value = parsed.date;
        if (amtEl && parsed.amount) amtEl.value = parsed.amount;
        if (curEl) curEl.value = parsed.currency;
    };

    const runReceiptOcrOnImageSrc = (src) => {
        const statusEl = document.getElementById('receipt-ocr-status');
        const rawEl = document.getElementById('receipt-raw-text');
        if (statusEl) statusEl.textContent = '⏳ রসিদ OCR হচ্ছে...';
        const img = new Image();
        img.onload = async () => {
            const c = document.createElement('canvas');
            c.width = img.naturalWidth || img.width || 800;
            c.height = img.naturalHeight || img.height || 1000;
            c.getContext('2d').drawImage(img, 0, 0, c.width, c.height);
            try {
                const text = await ocrEngine.recognizeText(c, 'eng+ben', (p) => {
                    if (statusEl) statusEl.textContent = `⏳ OCR ${Math.round((p.progress || 0) * 100)}%`;
                });
                if (rawEl) rawEl.value = text;
                applyParsedFields(text);
                if (statusEl) statusEl.textContent = '✅ পার্স সম্পন্ন';
                showComfortToast('রসিদ থেকে তারিখ, দোকান ও টাকা শনাক্ত করা হয়েছে!', '🧾');
            } catch (err) {
                if (statusEl) statusEl.textContent = '⚠️ OCR ব্যর্থ — ম্যানুয়ালি লিখুন';
            }
        };
        img.src = src;
    };

    document.getElementById('btn-close-receipt-modal')?.addEventListener('click', () => { modal.style.display = 'none'; });
    modal.addEventListener('click', (e) => { if (e.target === modal) modal.style.display = 'none'; });

    document.getElementById('receipt-image-upload')?.addEventListener('change', (e) => {
        const file = e.target.files?.[0];
        if (!file) return;
        const reader = new FileReader();
        reader.onload = (ev) => runReceiptOcrOnImageSrc(ev.target.result);
        reader.readAsDataURL(file);
        e.target.value = '';
    });

    document.getElementById('btn-receipt-from-active-doc')?.addEventListener('click', () => {
        const doc = csEngine.documents.find(d => d.id === csEngine.currentDocId) || csEngine.documents[0];
        if (!doc || !doc.pages?.length) {
            alert('প্রথমে একটি রসিদ বা ডকুমেন্ট স্ক্যান করুন!');
            return;
        }
        runReceiptOcrOnImageSrc(doc.pages[0]);
    });

    document.getElementById('btn-receipt-parse-text')?.addEventListener('click', () => {
        const raw = document.getElementById('receipt-raw-text')?.value || '';
        if (!raw.trim()) {
            alert('প্রথমে রসিদের লেখা পেস্ট করুন বা ছবি স্ক্যান করুন!');
            return;
        }
        applyParsedFields(raw);
        showComfortToast('রসিদের তথ্য অটো-পার্স সম্পন্ন!', '✨');
    });

    document.getElementById('btn-receipt-save')?.addEventListener('click', () => {
        const merchant = (document.getElementById('receipt-merchant')?.value || '').trim() || 'রসিদ / বিল';
        const date = document.getElementById('receipt-date')?.value || new Date().toISOString().slice(0, 10);
        const amount = parseFloat(document.getElementById('receipt-amount')?.value || '0');
        const currency = document.getElementById('receipt-currency')?.value || '৳';
        const category = document.getElementById('receipt-category')?.value || 'অন্যান্য';
        const rawText = (document.getElementById('receipt-raw-text')?.value || '').trim();

        if (isNaN(amount) || amount <= 0) {
            alert('অনুগ্রহ করে সঠিক টাকার পরিমাণ (Amount) লিখুন!');
            document.getElementById('receipt-amount')?.focus();
            return;
        }

        const list = getSavedReceipts();
        list.unshift({
            id: 'rcpt_' + Date.now(),
            merchant,
            date,
            amount: amount.toFixed(2),
            currency,
            category,
            rawText
        });
        saveReceiptsList(list);
        renderReceiptList();

        // Reset quick inputs for next receipt
        const merchEl = document.getElementById('receipt-merchant');
        const amtEl = document.getElementById('receipt-amount');
        const rawEl = document.getElementById('receipt-raw-text');
        if (merchEl) merchEl.value = '';
        if (amtEl) amtEl.value = '';
        if (rawEl) rawEl.value = '';
        showComfortToast('খরচ সফলভাবে সেভ হয়েছে!', '🧾');
    });

    document.getElementById('btn-receipt-export-csv')?.addEventListener('click', exportReceiptsToCsv);
}

/**
 * -------------------------------------------------------------------------
 * 25. MODULE 7: QR CODE HISTORY (camlab_qr_history)
 * -------------------------------------------------------------------------
 */
function getQrHistory() {
    try {
        const raw = localStorage.getItem('camlab_qr_history');
        const arr = raw ? JSON.parse(raw) : [];
        return Array.isArray(arr) ? arr : [];
    } catch (e) {
        return [];
    }
}

function addQrHistoryItem(text, type = 'generated') {
    const clean = String(text || '').trim();
    if (!clean) return;
    const list = getQrHistory().filter(item => !(item.text === clean && item.type === type));
    list.unshift({
        id: 'qr_' + Date.now() + '_' + Math.floor(Math.random() * 999),
        text: clean,
        type: type === 'scanned' ? 'scanned' : 'generated',
        date: new Date().toLocaleString('bn-BD', { month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit' })
    });
    try {
        localStorage.setItem('camlab_qr_history', JSON.stringify(list.slice(0, 50)));
    } catch (e) { /* ignore */ }
    renderQrHistory();
}

function renderQrHistory() {
    const listEl = document.getElementById('qr-history-list');
    const countEl = document.getElementById('qr-history-count');
    const items = getQrHistory();
    if (countEl) countEl.textContent = String(items.length);
    if (!listEl) return;

    if (items.length === 0) {
        listEl.innerHTML = `<div style="font-size:0.76rem; color:var(--cs-text-dim); text-align:center; padding:10px;">এখনো কোনো QR হিস্ট্রি নেই</div>`;
        return;
    }

    listEl.innerHTML = items.map((item, idx) => {
        const isUrl = /^https?:\/\//i.test(item.text);
        const typeLabel = item.type === 'scanned' ? '📷 স্ক্যান' : '📤 তৈরি';
        return `
            <div class="cs-qr-history-item" data-qr-idx="${idx}">
                <div style="min-width:0; flex:1;">
                    <div class="cs-qr-history-text">${escapeHtmlSafe(item.text)}</div>
                    <div class="cs-qr-history-meta">${typeLabel} • ${escapeHtmlSafe(item.date || '')}</div>
                </div>
                <div class="cs-qr-history-actions">
                    <button type="button" class="cs-icon-btn btn-qr-hist-copy" data-qr-idx="${idx}" title="কপি" style="padding:3px 7px; font-size:0.72rem;">📋</button>
                    <button type="button" class="cs-icon-btn btn-qr-hist-regen" data-qr-idx="${idx}" title="পুনরায় QR তৈরি" style="padding:3px 7px; font-size:0.72rem;">🔄</button>
                    ${isUrl ? `<a href="${escapeHtmlSafe(item.text)}" target="_blank" rel="noopener noreferrer" class="cs-icon-btn" title="লিংক খুলুন" style="padding:3px 7px; font-size:0.72rem; text-decoration:none;" onclick="event.stopPropagation();">🔗</a>` : ''}
                    <button type="button" class="cs-icon-btn danger btn-qr-hist-del" data-qr-idx="${idx}" title="মুছুন" style="padding:3px 7px; font-size:0.72rem;">✕</button>
                </div>
            </div>
        `;
    }).join('');

    const regenerateFromItem = (item) => {
        const inp = document.getElementById('qr-custom-input');
        const out = document.getElementById('ocr-output');
        const wrap = document.getElementById('qr-generated-wrap');
        const qrCanvas = document.getElementById('qr-custom-canvas');
        if (inp) inp.value = item.text;
        if (out) out.value = item.text;
        if (wrap) wrap.style.display = 'block';
        if (qrCanvas) drawCustomQRCodeOnCanvas(qrCanvas, item.text);
        showComfortToast('QR কোড পুনরায় তৈরি করা হয়েছে!', '🏁', 2000);
    };

    listEl.querySelectorAll('.cs-qr-history-item').forEach(row => {
        row.addEventListener('click', (e) => {
            if (e.target.closest('button') || e.target.closest('a')) return;
            const item = items[parseInt(row.dataset.qrIdx, 10)];
            if (item) regenerateFromItem(item);
        });
    });

    listEl.querySelectorAll('.btn-qr-hist-copy').forEach(btn => {
        btn.addEventListener('click', (e) => {
            e.stopPropagation();
            const item = items[parseInt(btn.dataset.qrIdx, 10)];
            if (!item) return;
            if (navigator.clipboard?.writeText) {
                navigator.clipboard.writeText(item.text).then(() => showComfortToast('QR টেক্সট কপি হয়েছে!', '📋', 1800));
            }
        });
    });

    listEl.querySelectorAll('.btn-qr-hist-regen').forEach(btn => {
        btn.addEventListener('click', (e) => {
            e.stopPropagation();
            const item = items[parseInt(btn.dataset.qrIdx, 10)];
            if (item) regenerateFromItem(item);
        });
    });

    listEl.querySelectorAll('.btn-qr-hist-del').forEach(btn => {
        btn.addEventListener('click', (e) => {
            e.stopPropagation();
            const idx = parseInt(btn.dataset.qrIdx, 10);
            const next = getQrHistory();
            next.splice(idx, 1);
            try { localStorage.setItem('camlab_qr_history', JSON.stringify(next)); } catch (err) { /* ignore */ }
            renderQrHistory();
        });
    });
}

/**
 * -------------------------------------------------------------------------
 * 26. MODULE 8: TEXT / HTML -> A4 PDF & CACHE DEEP CLEAN
 * -------------------------------------------------------------------------
 */
function sanitizeHtmlForPreview(raw) {
    const trimmed = String(raw || '').trim();
    if (!trimmed) return '<span style="color:#94A3B8;">প্রিভিউ দেখতে উপরে টেক্সট বা HTML লিখুন...</span>';
    if (!/<\/?[a-z][\s\S]*>/i.test(trimmed)) {
        return escapeHtmlSafe(trimmed).replace(/\r?\n/g, '<br>');
    }
    try {
        const doc = new DOMParser().parseFromString(trimmed, 'text/html');
        doc.querySelectorAll('script, style, iframe, object, embed, link, meta').forEach(el => el.remove());
        doc.querySelectorAll('*').forEach(el => {
            Array.from(el.attributes).forEach(attr => {
                const name = attr.name.toLowerCase();
                if (name.startsWith('on') || (name === 'href' && /^\s*javascript:/i.test(attr.value))) {
                    el.removeAttribute(attr.name);
                }
            });
        });
        return doc.body.innerHTML;
    } catch (e) {
        return escapeHtmlSafe(trimmed).replace(/\r?\n/g, '<br>');
    }
}

function openHtmlToPdfModal() {
    const modal = document.getElementById('cs-htmlpdf-modal');
    if (!modal) return;
    const titleEl = document.getElementById('htmlpdf-title');
    if (titleEl && !titleEl.value.trim()) {
        titleEl.value = csEngine.generateDefaultDocTitle('Note');
    }
    const inputEl = document.getElementById('htmlpdf-input');
    const previewEl = document.getElementById('htmlpdf-preview');
    if (previewEl && inputEl) {
        previewEl.innerHTML = sanitizeHtmlForPreview(inputEl.value);
    }
    modal.style.display = 'flex';
}

function setupHtmlToPdfModal() {
    const modal = document.getElementById('cs-htmlpdf-modal');
    if (!modal) return;
    const titleEl = document.getElementById('htmlpdf-title');
    const inputEl = document.getElementById('htmlpdf-input');
    const previewEl = document.getElementById('htmlpdf-preview');
    const fontSel = document.getElementById('htmlpdf-fontsize');

    const updatePreview = () => {
        if (previewEl && inputEl) {
            previewEl.innerHTML = sanitizeHtmlForPreview(inputEl.value);
        }
    };

    inputEl?.addEventListener('input', updatePreview);
    document.getElementById('btn-close-htmlpdf-modal')?.addEventListener('click', () => { modal.style.display = 'none'; });
    modal.addEventListener('click', (e) => { if (e.target === modal) modal.style.display = 'none'; });

    document.getElementById('btn-htmlpdf-tpl-note')?.addEventListener('click', () => {
        if (titleEl) titleEl.value = `${csEngine.getDocNamePrefix()}মিটিং_নোট`;
        if (inputEl) {
            inputEl.value = `# আজকের মিটিং সারসংক্ষেপ\n\nতারিখ: ${new Date().toLocaleDateString('bn-BD')}\n\n## আলোচ্য বিষয়সমূহ\n- ডকুমেন্ট স্ক্যানিং ও আর্কাইভ আপডেট\n- মাসিক রসিদ ও খরচের হিসাব মিলিয়ে নেওয়া\n- আগামী সপ্তাহের কাজের তালিকা চূড়ান্ত করা\n\n---\nনোট প্রস্তুতকারী: camlab ব্যবহারকারী`;
        }
        updatePreview();
    });

    document.getElementById('btn-htmlpdf-tpl-html')?.addEventListener('click', () => {
        if (titleEl) titleEl.value = `${csEngine.getDocNamePrefix()}Invoice`;
        if (inputEl) {
            inputEl.value = `<h1>অফিশিয়াল বিল / ইনভয়েস</h1>\n<p>প্রতিষ্ঠান: <b>camlab ডিজিটাল স্টুডিও</b></p>\n<table>\n  <tr><th>বিবরণ</th><th>পরিমাণ</th><th>মূল্য (৳)</th></tr>\n  <tr><td>ডকুমেন্ট স্ক্যান ও PDF</td><td>১০ পেজ</td><td>২০০.০০</td></tr>\n  <tr><td>পাসপোর্ট ফটো A4 প্রিন্ট</td><td>১ শিট</td><td>১০০.০০</td></tr>\n  <tr><th>মোট</th><th></th><th>৩০০.০০</th></tr>\n</table>\n<p>ধন্যবাদ!</p>`;
        }
        updatePreview();
    });

    document.getElementById('btn-htmlpdf-clear')?.addEventListener('click', () => {
        if (inputEl) inputEl.value = '';
        updatePreview();
    });

    document.getElementById('btn-htmlpdf-export')?.addEventListener('click', async () => {
        const content = inputEl?.value || '';
        if (!content.trim()) {
            alert('প্রথমে কিছু টেক্সট বা HTML লিখুন!');
            return;
        }
        const title = (titleEl?.value || '').trim() || csEngine.generateDefaultDocTitle('Note');
        const fontSize = parseInt(fontSel?.value, 10) || 26;
        const safeFile = title.replace(/[^\w\u0980-\u09FF\-]+/g, '_') + '.pdf';
        await PDFExporter.exportTextOrHtmlToPDF(title, content, safeFile, { fontSize });
        showComfortToast('A4 PDF সফলভাবে ডাউনলোড হয়েছে!', '📄');
    });

    document.getElementById('btn-htmlpdf-print')?.addEventListener('click', () => {
        const content = inputEl?.value || '';
        if (!content.trim()) {
            alert('প্রথমে কিছু টেক্সট বা HTML লিখুন!');
            return;
        }
        const title = (titleEl?.value || '').trim() || csEngine.generateDefaultDocTitle('Note');
        const fontSize = parseInt(fontSel?.value, 10) || 26;
        const canvases = PDFExporter.renderTextOrHtmlToA4Canvases(title, content, { fontSize });
        PDFExporter.printCanvasListAsPDF(canvases, title);
    });

    document.getElementById('btn-htmlpdf-save-doc')?.addEventListener('click', () => {
        const content = inputEl?.value || '';
        if (!content.trim()) {
            alert('প্রথমে কিছু টেক্সট বা HTML লিখুন!');
            return;
        }
        const title = (titleEl?.value || '').trim() || csEngine.generateDefaultDocTitle('Note');
        const fontSize = parseInt(fontSel?.value, 10) || 26;
        const canvases = PDFExporter.renderTextOrHtmlToA4Canvases(title, content, { fontSize });
        const pages = canvases.map(c => c.toDataURL('image/jpeg', 0.92));
        const newDoc = {
            id: 'doc_' + Date.now(),
            title,
            category: 'Official',
            date: new Date().toLocaleDateString('bn-BD', { month: 'short', day: 'numeric', year: 'numeric' }),
            pageCount: pages.length,
            locked: false,
            thumbnail: pages[0],
            pages
        };
        csEngine.documents.unshift(newDoc);
        csEngine.currentDocId = newDoc.id;
        csEngine.saveToStorage();
        modal.style.display = 'none';
        renderDocumentLibrary();
        openDocumentDetail(newDoc.id, true);
        showAfterLibrarySave(`"${title}" (${pages.length} পেজ) লাইব্রেরিতে সেভ হয়েছে!`, '📚');
    });
}

function formatBytesBn(bytes) {
    const b = Math.max(0, Number(bytes) || 0);
    if (b < 1024) return `${b} B`;
    if (b < 1024 * 1024) return `${(b / 1024).toFixed(1)} KB`;
    return `${(b / (1024 * 1024)).toFixed(2)} MB`;
}

function estimateAppCacheBytes() {
    let bytes = 0;
    try {
        for (let i = 0; i < sessionStorage.length; i++) {
            const k = sessionStorage.key(i);
            bytes += ((k || '').length + (sessionStorage.getItem(k) || '').length) * 2;
        }
    } catch (e) { /* ignore */ }
    try {
        for (let i = 0; i < localStorage.length; i++) {
            const k = localStorage.key(i) || '';
            if (/^(camlab_cache_|cs_cache_|camlab_tmp_|cs_tmp_)/.test(k)) {
                bytes += (k.length + (localStorage.getItem(k) || '').length) * 2;
            }
        }
    } catch (e) { /* ignore */ }

    // Estimate in-memory working buffers & temp canvases
    const estCanvas = (c) => (c && c.width && c.height) ? c.width * c.height * 4 : 0;
    bytes += estCanvas(csEngine.baseCroppedCanvas);
    bytes += estCanvas(csEngine.processedCanvas);
    bytes += estCanvas(passportStudio.cutoutCanvas);
    bytes += (watermarkStudio.markupUndoStack || []).reduce((acc, imgD) => acc + (imgD?.data?.length || 0), 0);
    bytes += (cameraSessionPages || []).reduce((acc, s) => acc + (s?.length || 0), 0);
    if (prevFrameGray) bytes += prevFrameGray.length;
    if (lastCapturedGray) bytes += lastCapturedGray.length;
    return bytes;
}

async function cleanAppCache() {
    const beforeBytes = estimateAppCacheBytes();
    try { sessionStorage.clear(); } catch (e) { /* ignore */ }

    // Remove only temporary cache keys from localStorage; never touch saved docs/folders/receipts/settings
    try {
        const tempKeys = [];
        for (let i = 0; i < localStorage.length; i++) {
            const k = localStorage.key(i) || '';
            if (/^(camlab_cache_|cs_cache_|camlab_tmp_|cs_tmp_)/.test(k)) tempKeys.push(k);
        }
        tempKeys.forEach(k => localStorage.removeItem(k));
    } catch (e) { /* ignore */ }

    // Clear browser Cache API temp caches if supported
    if (typeof caches !== 'undefined' && caches.keys) {
        try {
            const keys = await caches.keys();
            await Promise.all(keys.filter(k => /^camlab-ai-models-v\d+$/.test(k)).map(k => caches.delete(k)));
        } catch (e) { /* ignore */ }
    }

    // Release temporary in-memory image working buffers (saved docs in csEngine.documents remain untouched!)
    csEngine.baseCroppedCanvas = null;
    csEngine.processedCanvas = null;
    csEngine.currentImage = null;
    passportStudio.cutoutCanvas = null;
    passportStudio.bgCutoutSource = null;
    passportStudio.bgCutoutEnabled = false;
    document.getElementById('passport-bg-status').textContent = '';
    watermarkStudio.markupUndoStack = [];
    cancelMediaImport();
    closeCameraViewfinder();
    closeCropScreen();
    prevFrameGray = null;
    lastCapturedGray = null;

    updateMeStorageMeter();
    showComfortToast(`ক্যাশ পরিষ্কার সম্পন্ন! (${formatBytesBn(beforeBytes)} মুক্ত হয়েছে — সেভ করা ডকুমেন্ট নিরাপদ)`, '🧹', 3500);
}

/* =========================================================================
 * BUILT-IN OFFLINE DOCUMENT READER CONTROLLER (PDF / TXT / HTML / CSV / IMG)
 * ========================================================================= */
const _readerState = {
    mode: 'empty', // 'pages' | 'text' | 'pdf' | 'empty'
    key: 'default',
    title: '📖 ডকুমেন্ট রিডার',
    pages: [],
    text: '',
    pdfUrl: null,
    pdfSource: null,
    pdfName: '',
    pdfSelectionCount: 0,
    pageIdx: 0,
    zoom: 100,
    theme: 'day',
    speaking: false,
    wired: false
};

function isLocalPdf(file) {
    return file.type === 'application/pdf' || /\.pdf$/i.test(file.name);
}

function _releaseReaderPdf() {
    cancelReaderPdfEdit();
    _readerState.pdfSource = null;
    if (_readerState.pdfUrl) URL.revokeObjectURL(_readerState.pdfUrl);
    _readerState.pdfUrl = null;
    _readerState.pdfName = '';
    _readerState.pdfSelectionCount = 0;
    if (_readerState.mode === 'pdf') _readerState.mode = 'empty';
}

let readerFileRequest = 0;
async function openLocalPdfInReader(file, selectionCount = 1) {
    const request = ++readerFileRequest;
    try {
        const header = new TextDecoder().decode(await file.slice(0, 1024).arrayBuffer());
        if (request !== readerFileRequest) return;
        if (!/%PDF-\d+\.\d+/.test(header)) throw new Error('Missing PDF signature');
        _releaseReaderPdf();
        // Change MIME when necessary, never rewrite or upload document bytes.
        const blob = file.type === 'application/pdf' ? file : file.slice(0, file.size, 'application/pdf');
        _readerState.pdfSource = blob;
        _readerState.pdfUrl = URL.createObjectURL(blob);
        _readerState.pdfName = file.name;
        _readerState.pdfSelectionCount = selectionCount;
        _readerState.key = 'local_pdf';
        _readerState.title = '📖 ' + file.name;
        _readerState.mode = 'pdf';
        _readerState.pageIdx = 0;
        openDocumentReaderModal();
    } catch (error) {
        if (request === readerFileRequest) {
            showComfortToast('ফাইলটি PDF হিসেবে খোলা যায়নি। লাইব্রেরিতে কোনো ফাইল যোগ হয়নি।', '⚠️');
        }
    }
}

function _getReaderBookmarks() {
    try { return JSON.parse(localStorage.getItem('camlab_reader_bookmarks') || '{}'); }
    catch (_) { return {}; }
}

function _saveReaderBookmarks(obj) {
    try { localStorage.setItem('camlab_reader_bookmarks', JSON.stringify(obj)); } catch (_) { }
}

function _stopReaderTts() {
    if (typeof window !== 'undefined' && window.speechSynthesis) {
        try { window.speechSynthesis.cancel(); } catch (_) { }
    }
    _readerState.speaking = false;
    const btn = document.getElementById('btn-reader-tts');
    if (btn) btn.textContent = '🔊 শুনুন';
}

function _applyReaderTheme(theme) {
    _readerState.theme = theme;
    const shell = document.getElementById('reader-shell');
    const body = document.getElementById('reader-body');
    const bg = theme === 'sepia' ? '#F5ECD7' : (theme === 'dark' ? '#0F172A' : '#FFFFFF');
    const fg = theme === 'sepia' ? '#3B2F2F' : (theme === 'dark' ? '#F1F5F9' : '#0F172A');
    if (shell) { shell.style.background = bg; shell.style.color = fg; }
    if (body) { body.style.background = bg; body.style.color = fg; }
    ['day', 'sepia', 'dark'].forEach(t => {
        const b = document.getElementById('btn-reader-theme-' + t);
        if (b) b.classList.toggle('cs-btn-teal-solid', t === theme);
    });
}

function _renderReaderContent() {
    const body = document.getElementById('reader-body');
    const titleEl = document.getElementById('reader-doc-title');
    const pageInfo = document.getElementById('reader-page-info');
    const zoomEl = document.getElementById('reader-zoom-pct');
    const bmBtn = document.getElementById('btn-reader-bookmark');
    if (!body) return;

    if (titleEl) titleEl.textContent = _readerState.title;
    if (zoomEl) zoomEl.textContent = _readerState.zoom + '%';

    const bms = _getReaderBookmarks();
    const isBm = bms[_readerState.key] === _readerState.pageIdx && _readerState.mode !== 'empty';
    if (bmBtn) bmBtn.classList.toggle('cs-btn-teal-solid', isBm);

    const pdf = _readerState.mode === 'pdf' && _readerState.pdfUrl;
    const note = document.getElementById('reader-pdf-notice');
    const noteText = document.getElementById('reader-pdf-notice-text');
    const download = document.getElementById('reader-pdf-download');
    if (note) note.hidden = !pdf;
    if (noteText && pdf) noteText.textContent =
        'মূল PDF লাইব্রেরিতে সেভ হয়নি এবং অপরিবর্তিত থাকবে। চাইলে আলাদা কপিতে পেজ ঘোরান, নোট দিন বা হাইলাইট করুন।'
        + (_readerState.pdfSelectionCount > 1 ? ' প্রথম PDFটি খোলা হয়েছে; বাকি PDF আলাদা করে খুলুন।' : '');
    if (download) {
        if (pdf) {
            download.href = _readerState.pdfUrl;
            download.download = _readerState.pdfName;
        } else {
            download.removeAttribute('href');
        }
    }
    for (const id of ['btn-reader-copy', 'btn-reader-tts', 'btn-reader-bookmark',
            'btn-reader-prev', 'btn-reader-next', 'btn-reader-zoom-in', 'btn-reader-zoom-out', 'reader-search-input']) {
        const el = document.getElementById(id);
        if (el) el.disabled = Boolean(pdf); // use browser-native PDF controls
    }

    if (_readerState.mode === 'pages' && _readerState.pages.length > 0) {
        const src = _readerState.pages[_readerState.pageIdx];
        body.innerHTML = `<img src="${escapeHtmlSafe(src)}" alt="Page" style="width:${_readerState.zoom}%; max-width:none; border-radius:8px; box-shadow:0 4px 18px rgba(0,0,0,0.18);">`;
        if (pageInfo) pageInfo.textContent = `পেজ ${_readerState.pageIdx + 1} / ${_readerState.pages.length}`;
    } else if (_readerState.mode === 'pdf' && _readerState.pdfUrl) {
        const iframe = document.createElement('iframe');
        iframe.src = _readerState.pdfUrl;
        iframe.title = _readerState.pdfName;
        iframe.style.cssText = 'width:100%; flex:1; min-height:60vh; border:0; border-radius:8px; background:#fff;';
        body.replaceChildren(iframe);
        if (pageInfo) pageInfo.textContent = 'PDF ভিউয়ার';
    } else if (_readerState.mode === 'text') {
        const q = (document.getElementById('reader-search-input')?.value || '').trim();
        let safe = _readerState.text.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
        if (q) {
            const esc = q.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
            safe = safe.replace(new RegExp(esc, 'gi'), m => `<mark style="background:#FDE047;color:#0F172A;padding:0 2px;border-radius:3px;">${m}</mark>`);
        }
        const fontPx = Math.round(15 * (_readerState.zoom / 100));
        body.innerHTML = `<pre style="width:100%; max-width:760px; white-space:pre-wrap; word-break:break-word; font-family:inherit; font-size:${fontPx}px; line-height:1.65; margin:0;">${safe}</pre>`;
        if (pageInfo) pageInfo.textContent = 'টেক্সট মোড';
    } else {
        body.innerHTML = `<div style="margin:auto; text-align:center; color:#64748B;">📖 পড়ার জন্য উপরে '📂 ফাইল' চাপুন (PDF, TXT, HTML, CSV বা যেকোনো ছবি)</div>`;
        if (pageInfo) pageInfo.textContent = 'পেজ 0 / 0';
    }
}

const readerPdfRegionEdges = ['left','top','right','bottom'];
function readerPdfRegion() {
    return readerPdfRegionEdges.map(edge => document.getElementById('reader-pdf-region-' + edge).valueAsNumber);
}
function validReaderPdfRegion(region) {
    return region.every(n => Number.isFinite(n) && n>=0 && n<=100) && region[0]<region[2] && region[1]<region[3];
}
function renderReaderPdfRegion() {
    const rect = document.getElementById('reader-pdf-region-rect');
    const region = readerPdfRegion();
    rect.style.display = validReaderPdfRegion(region) ? '' : 'none';
    if (rect.style.display === 'none') return;
    const [l,t,r,b] = region;
    for (const [key,value] of Object.entries({x:l,y:t,width:r-l,height:b-t})) rect.setAttribute(key,value);
}
let readerPdfEdit = null;
function cancelReaderPdfEdit() {
    if (readerPdfEdit) {
        clearTimeout(readerPdfEdit.timer);
        readerPdfEdit.worker.terminate();
        readerPdfEdit = null;
    }
    document.getElementById('reader-pdf-note-save').disabled = false;
    document.getElementById('reader-pdf-rotate-save').disabled = false;
    document.getElementById('reader-pdf-highlight-save').disabled = false;
    document.getElementById('reader-pdf-highlight-settings').open = false;
    readerPdfRegionEdges.forEach((edge,i) => { document.getElementById('reader-pdf-region-' + edge).value = [10,10,50,20][i]; });
    renderReaderPdfRegion();
    document.getElementById('reader-pdf-note-page').value = '1';
    document.getElementById('reader-pdf-note-text').value = '';
    document.getElementById('reader-pdf-note-status').textContent = '';
    document.getElementById('reader-pdf-notes').open = false;
}

function exportReaderPdfEdit(operation) {
    const rotating = operation === 'rotate', highlighting = operation === 'highlight';
    const source = _readerState.mode === 'pdf' && _readerState.pdfSource;
    if (!source || readerPdfEdit) return;
    const pageNumber = document.getElementById('reader-pdf-note-page').valueAsNumber;
    const note = document.getElementById('reader-pdf-note-text').value.trim();
    const status = document.getElementById('reader-pdf-note-status');
    const region = highlighting ? readerPdfRegion() : null;
    const buttons = ['reader-pdf-note-save', 'reader-pdf-rotate-save', 'reader-pdf-highlight-save'].map(id => document.getElementById(id));
    const setBusy = busy => buttons.forEach(button => { button.disabled = busy; });
    const errors = {
        LIMIT: 'সম্পাদনার জন্য সর্বোচ্চ ১২ MiB ও ২০০ পেজের PDF ব্যবহার করুন।',
        PAGE: 'এই পেজে কাজ করা যায়নি। সঠিক পেজ নম্বর দিন।',
        NOTE: '১–১০০০ অক্ষরের নোট লিখুন।',
        SIGNED: 'ডিজিটাল স্বাক্ষর থাকা PDF সম্পাদনা করা হয়নি।',
        FORM: 'ফর্মযুক্ত PDF এইভাবে সম্পাদনা সমর্থিত নয়। মূল ফাইল বদলায়নি।',
        ACTIVE: 'সক্রিয় লিংক, স্ক্রিপ্ট বা সংযুক্তি থাকা PDF-এ হাইলাইট যোগ করা হয়নি।',
        BOUNDS: 'ঘোরানো, অস্বাভাবিক ইউনিট বা অনির্ভরযোগ্য পেজ সীমানার PDF-এ হাইলাইট সমর্থিত নয়।',
        REGION: '০–১০০% সীমার মধ্যে অন্তত ৩ × ৩ PDF পয়েন্টের অঞ্চল দিন।',
        UNSUPPORTED: 'এই PDF-এর কাঠামো বা পেজের মাপ সমর্থিত নয়। কোনো কপি তৈরি হয়নি।',
        UNREADABLE: 'PDF পড়া যায়নি। নষ্ট বা পাসওয়ার্ড দেওয়া ফাইলের কপি তৈরি হয়নি।',
        RUNTIME: 'PDF সম্পাদনা টুল কাজ শেষ করতে পারেনি। কোনো কপি তৈরি হয়নি।'
    };
    if (source.size > 12 * 1024 * 1024) { status.textContent = errors.LIMIT; return; }
    if (!Number.isSafeInteger(pageNumber) || pageNumber < 1 || pageNumber > 200) { status.textContent = errors.PAGE; return; }
    if (operation === 'note' && (!note || note.length > 1000)) { status.textContent = errors.NOTE; return; }
    if (highlighting && !validReaderPdfRegion(region)) { status.textContent = errors.REGION; return; }
    try {
        const worker = new Worker('js/pdf_note_worker.js');
        const filename = (_readerState.pdfName.replace(/\.pdf$/i, '') || 'CamLab') + (rotating ? '-rotated.pdf' : highlighting ? '-highlight.pdf' : '-note.pdf');
        const job = { worker, timer: 0 };
        const finish = ({ bytes, error }) => {
            if (readerPdfEdit !== job || _readerState.pdfSource !== source) return;
            clearTimeout(job.timer);
            worker.terminate();
            readerPdfEdit = null;
            setBusy(false);
            if (!(bytes instanceof Uint8Array)) { status.textContent = errors[error] || errors.RUNTIME; return; }
            const url = URL.createObjectURL(new Blob([bytes], { type: 'application/pdf' }));
            const link = document.createElement('a');
            link.href = url;
            link.download = filename;
            link.click();
            setTimeout(() => URL.revokeObjectURL(url), 15000);
            status.textContent = rotating ? 'পেজ ঘোরানো আলাদা PDF-এর ডাউনলোড শুরু হয়েছে।'
                : highlighting ? 'হাইলাইটসহ আলাদা PDF-এর ডাউনলোড শুরু হয়েছে।'
                : 'নোটসহ আলাদা PDF-এর ডাউনলোড শুরু হয়েছে।';
        };
        readerPdfEdit = job;
        job.timer = setTimeout(() => finish({ error: 'RUNTIME' }), 15000);
        worker.onmessage = event => finish(event.data);
        worker.onerror = () => finish({ error: 'RUNTIME' });
        setBusy(true);
        status.textContent = 'PDF কপি তৈরি হচ্ছে…';
        try { worker.postMessage({ file: source, pageNumber, note, operation, region }); }
        catch { finish({ error: 'RUNTIME' }); }
    } catch { status.textContent = errors.RUNTIME; }
}

function _wireDocumentReaderOnce() {
    if (_readerState.wired) return;
    _readerState.wired = true;
    document.getElementById('reader-pdf-note-save')?.addEventListener('click', () => exportReaderPdfEdit('note'));
    document.getElementById('reader-pdf-rotate-save')?.addEventListener('click', () => exportReaderPdfEdit('rotate'));
    document.getElementById('reader-pdf-highlight-save').addEventListener('click', () => exportReaderPdfEdit('highlight'));
    readerPdfRegionEdges.forEach(edge => document.getElementById('reader-pdf-region-' + edge).addEventListener('input', renderReaderPdfRegion));

    document.getElementById('btn-reader-close')?.addEventListener('click', () => {
        _stopReaderTts();
        readerFileRequest++;
        _releaseReaderPdf();
        _renderReaderContent();
        const m = document.getElementById('cs-reader-modal');
        if (m) m.style.display = 'none';
    });

    document.getElementById('btn-reader-theme-day')?.addEventListener('click', () => _applyReaderTheme('day'));
    document.getElementById('btn-reader-theme-sepia')?.addEventListener('click', () => _applyReaderTheme('sepia'));
    document.getElementById('btn-reader-theme-dark')?.addEventListener('click', () => _applyReaderTheme('dark'));

    document.getElementById('btn-reader-zoom-out')?.addEventListener('click', () => {
        _readerState.zoom = Math.max(60, _readerState.zoom - 20);
        _renderReaderContent();
    });
    document.getElementById('btn-reader-zoom-in')?.addEventListener('click', () => {
        _readerState.zoom = Math.min(220, _readerState.zoom + 20);
        _renderReaderContent();
    });

    document.getElementById('btn-reader-prev')?.addEventListener('click', () => {
        if (_readerState.mode === 'pages' && _readerState.pageIdx > 0) {
            _readerState.pageIdx--;
            _renderReaderContent();
        }
    });
    document.getElementById('btn-reader-next')?.addEventListener('click', () => {
        if (_readerState.mode === 'pages' && _readerState.pageIdx < _readerState.pages.length - 1) {
            _readerState.pageIdx++;
            _renderReaderContent();
        }
    });

    document.getElementById('reader-search-input')?.addEventListener('input', () => {
        if (_readerState.mode === 'text') _renderReaderContent();
    });

    document.getElementById('btn-reader-bookmark')?.addEventListener('click', () => {
        if (_readerState.mode === 'empty') return;
        const bms = _getReaderBookmarks();
        if (bms[_readerState.key] === _readerState.pageIdx) {
            delete bms[_readerState.key];
            showComfortToast('বুকমার্ক সরানো হয়েছে', '🔖');
        } else {
            bms[_readerState.key] = _readerState.pageIdx;
            showComfortToast(`পেজ ${_readerState.pageIdx + 1} বুকমার্ক করা হয়েছে!`, '🔖');
        }
        _saveReaderBookmarks(bms);
        _renderReaderContent();
    });

    document.getElementById('btn-reader-copy')?.addEventListener('click', async () => {
        const txt = _readerState.mode === 'text' ? _readerState.text : (document.getElementById('ocr-output')?.value || '');
        if (!txt.trim()) {
            showComfortToast('কপি করার জন্য টেক্সট নেই — OCR ব্যবহার করুন', 'ℹ️');
            return;
        }
        try {
            await navigator.clipboard.writeText(txt);
            showComfortToast('টেক্সট কপি হয়েছে!', '📋');
        } catch (_) {
            alert(txt.slice(0, 1200));
        }
    });

    document.getElementById('btn-reader-tts')?.addEventListener('click', () => {
        if (_readerState.speaking) {
            _stopReaderTts();
            return;
        }
        if (!window.speechSynthesis) {
            showComfortToast('এই ব্রাউজারে ভয়েস রিড-অ্যালাউড সাপোর্ট নেই', 'ℹ️');
            return;
        }
        const txt = _readerState.mode === 'text' ? _readerState.text : (document.getElementById('ocr-output')?.value || _readerState.title);
        if (!txt || !txt.trim()) return;
        const u = new SpeechSynthesisUtterance(txt.slice(0, 3500));
        u.lang = /[\u0980-\u09FF]/.test(txt) ? 'bn-BD' : 'en-US';
        u.onend = () => _stopReaderTts();
        u.onerror = () => _stopReaderTts();
        _readerState.speaking = true;
        const btn = document.getElementById('btn-reader-tts');
        if (btn) btn.textContent = '⏹️ থামুন';
        window.speechSynthesis.cancel();
        window.speechSynthesis.speak(u);
    });

    document.getElementById('reader-file-input')?.addEventListener('change', (e) => {
        const file = e.target.files?.[0];
        if (!file) return;
        e.target.value = '';
        if (isLocalPdf(file)) {
            void openLocalPdfInReader(file);
            return;
        }
        _stopReaderTts();
        const request = ++readerFileRequest;
        _releaseReaderPdf();
        _readerState.key = 'file_' + file.name;
        _readerState.title = '📖 ' + file.name;
        _readerState.pageIdx = 0;
        const nameLow = file.name.toLowerCase();
        if (file.type.startsWith('image/')) {
            const r = new FileReader();
            r.onload = (ev) => {
                if (request !== readerFileRequest) return;
                _readerState.pages = [ev.target.result];
                _readerState.mode = 'pages';
                _renderReaderContent();
            };
            r.readAsDataURL(file);
        } else {
            const r = new FileReader();
            r.onload = (ev) => {
                if (request !== readerFileRequest) return;
                let txt = String(ev.target.result || '');
                if (nameLow.endsWith('.html') || nameLow.endsWith('.htm') || nameLow.endsWith('.doc')) {
                    const tmp = document.createElement('div');
                    tmp.innerHTML = txt;
                    txt = tmp.textContent || tmp.innerText || txt;
                }
                _readerState.text = txt;
                _readerState.mode = 'text';
                _renderReaderContent();
            };
            r.readAsText(file);
        }
        e.target.value = '';
    });
}

function openDocumentReaderModal(docId = null) {
    _wireDocumentReaderOnce();
    _stopReaderTts();
    const modal = document.getElementById('cs-reader-modal');
    if (!modal) return;
    _readerState.zoom = 100;

    if (docId) {
        readerFileRequest++;
        _releaseReaderPdf();
        const doc = csEngine.documents.find(d => d.id === docId);
        if (doc && doc.pages && doc.pages.length > 0) {
            _readerState.mode = 'pages';
            _readerState.key = 'doc_' + doc.id;
            _readerState.title = '📖 ' + doc.title;
            _readerState.pages = doc.pages;
            const bms = _getReaderBookmarks();
            const savedIdx = bms[_readerState.key];
            _readerState.pageIdx = (typeof savedIdx === 'number' && savedIdx >= 0 && savedIdx < doc.pages.length) ? savedIdx : 0;
        }
    } else if (_readerState.mode === 'empty' && csEngine.documents.length > 0) {
        const first = csEngine.documents[0];
        if (first && first.pages && first.pages.length > 0) {
            _readerState.mode = 'pages';
            _readerState.key = 'doc_' + first.id;
            _readerState.title = '📖 ' + first.title;
            _readerState.pages = first.pages;
            _readerState.pageIdx = 0;
        }
    }

    _applyReaderTheme(_readerState.theme);
    _renderReaderContent();
    modal.style.display = 'flex';
}
