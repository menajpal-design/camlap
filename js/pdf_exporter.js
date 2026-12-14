/**
 * CAMLAB Web - PDF Exporter & Multi-Format Converter (PDF, Word, Excel, PPT, Long Image)
 * Generates multi-page high-resolution PDFs, Word (.doc), Excel (.csv), PPT slides, and Long Stitched Images.
 * Works 100% offline!
 */

class PDFExporter {
    /**
     * Export multiple canvas pages to a single PDF with optional Page Numbers, Verified Seal & Security Note
     */
    static async exportPagesToPDF(canvasList, filename = 'camlab_Document.pdf', pageSize = 'a4', options = {}) {
        if (!canvasList || canvasList.length === 0) return;

        const addPageNumbers = options.addPageNumbers !== undefined ? options.addPageNumbers : true;
        const watermarkNote = Boolean(options.watermarkNote);
        const jpegQuality = Number.isFinite(options.jpegQuality) ? Math.max(0, Math.min(1, options.jpegQuality)) : 0.95;
        const searchablePages = Array.isArray(options.ocrPages) ? options.ocrPages : [];
        const hasText = searchablePages.some(text => typeof text === 'string' && text.trim());
        const password = options.password ? String(options.password).trim() : '';

        // Decorate canvases with page numbers / security header if requested
        const decoratedCanvases = canvasList.map((srcCanvas, idx) => {
            if (!addPageNumbers && !watermarkNote && !password) return srcCanvas;
            const c = document.createElement('canvas');
            c.width = srcCanvas.width || 800;
            c.height = srcCanvas.height || 1100;
            const ctx = c.getContext('2d');
            ctx.drawImage(srcCanvas, 0, 0);

            const fontSize = Math.max(14, Math.round(c.width * 0.018));
            ctx.font = `bold ${fontSize}px sans-serif`;

            if (addPageNumbers) {
                ctx.fillStyle = 'rgba(15, 23, 42, 0.75)';
                ctx.textAlign = 'right';
                ctx.fillText(`Page ${idx + 1} / ${canvasList.length}`, c.width - 24, c.height - 20);
            }
            if (watermarkNote) {
                ctx.fillStyle = 'rgba(0, 168, 132, 0.85)';
                ctx.textAlign = 'left';
                ctx.fillText('Cam Lab • Scanned document', 24, c.height - 20);
            }
            if (password) {
                ctx.fillStyle = 'rgba(220, 38, 38, 0.85)';
                ctx.textAlign = 'center';
                ctx.fillText(`🔒 PROTECTED DOCUMENT [PIN: ${'*'.repeat(Math.min(6, password.length))}]`, c.width / 2, 28);
            }
            return c;
        });

        // Try CDN jsPDF if available
        if (typeof window.jspdf !== 'undefined' && window.jspdf.jsPDF) {
            const { jsPDF } = window.jspdf;
            const pdfOpts = {
                orientation: 'p',
                unit: 'mm',
                format: pageSize,
                putOnlyUsedFonts: true
            };
            if (password) {
                pdfOpts.encryption = {
                    userPassword: password,
                    ownerPassword: password,
                    userPermissions: ['print', 'modify', 'copy']
                };
            }
            const pdf = new jsPDF(pdfOpts);
            if (hasText) {
                if (typeof CAMLAB_PDF_OCR_TTF !== 'string') {
                    throw new Error('PDF-এর বাংলা ফন্ট লোড হয়নি। পেজ রিলোড করে আবার চেষ্টা করুন।');
                }
                pdf.addFileToVFS('CamLab-OCR.ttf', CAMLAB_PDF_OCR_TTF);
                pdf.addFont('CamLab-OCR.ttf', 'CamLabOCR', 'normal');
                pdf.setFont('CamLabOCR', 'normal');
            }
            const meta = options.metadata || {};
            if (typeof pdf.setProperties === 'function') {
                pdf.setProperties({
                    title: meta.title || filename.replace(/\.pdf$/i, ''),
                    subject: meta.subject || 'Cam Lab Scanned Document',
                    author: meta.author || 'Cam Lab User',
                    creator: meta.creator || 'Cam Lab Studio'
                });
            }

            for (let i = 0; i < decoratedCanvases.length; i++) {
                const canvas = decoratedCanvases[i];
                const isLandscape = canvas.width > canvas.height;
                const orientation = isLandscape ? 'l' : 'p';

                if (i === 0) {
                    pdf.deletePage(1);
                    pdf.addPage(pageSize, orientation);
                } else {
                    pdf.addPage(pageSize, orientation);
                }

                const imgData = canvas.toDataURL('image/jpeg', jpegQuality);
                const pageW = pdf.internal.pageSize.getWidth();
                const pageH = pdf.internal.pageSize.getHeight();

                const imgRatio = canvas.width / canvas.height;
                let drawW = pageW;
                let drawH = pageW / imgRatio;

                if (drawH > pageH) {
                    drawH = pageH;
                    drawW = pageH * imgRatio;
                }

                const posX = (pageW - drawW) / 2;
                const posY = (pageH - drawH) / 2;

                pdf.addImage(imgData, 'JPEG', posX, posY, drawW, drawH, undefined, 'FAST');

                // OCR is invisible; the page image remains the visible original.
                // Keep every line inside the page, without the old 65-line cap.
                const pageOcrText = searchablePages[i];
                if (typeof pageOcrText === 'string' && pageOcrText.trim()) {
                    const lines = pageOcrText.normalize('NFC').split(/\r?\n/).map(line => line.trim()).filter(Boolean);
                    const left = posX + Math.min(5, drawW * 0.04);
                    const top = posY + Math.min(5, drawH * 0.04);
                    const availableW = drawW - 2 * (left - posX);
                    const rows = Math.min(4.5, (drawH - 2 * (top - posY)) / (lines.length + 1));
                    pdf.setFontSize(rows * 72 / 25.4 * 0.8);
                    for (const [row, line] of lines.entries()) {
                        const width = pdf.getTextWidth(line);
                        pdf.text(line, left, top + rows * (row + 1), {
                            renderingMode: 'invisible',
                            horizontalScale: width > availableW ? availableW / width : 1
                        });
                    }
                }
            }

            pdf.save(filename);
            return;
        }

        // Never silently strip password protection or a requested text layer.
        if (password || hasText) throw new Error('এই PDF-এর জন্য PDF লাইব্রেরি লোড করা প্রয়োজন।');
        // Native Browser Print to PDF Fallback
        PDFExporter.printCanvasListAsPDF(decoratedCanvases, filename);
    }

    /**
     * Clean native print-to-PDF window that prompts user to "Save as PDF"
     */
    static printCanvasListAsPDF(canvasList, title = 'camlab Document', pageCssSize = 'auto') {
        const printWin = window.open('', '_blank');
        if (!printWin) {
            alert('অনুগ্রহ করে পপ-আপ অনুমোদন করুন যাতে PDF তৈরি হতে পারে।');
            return;
        }

        let imagesHtml = '';
        for (const canvas of canvasList) {
            const dataUrl = canvas.toDataURL('image/jpeg', 0.95);
            imagesHtml += `<div class="page"><img src="${dataUrl}" /></div>`;
        }

        const safeTitle = String(title).replace(/[&<>]/g, char => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;' })[char]);
        printWin.document.write(`
            <!DOCTYPE html>
            <html>
            <head>
                <title>${safeTitle}</title>
                <style>
                    @page { size: ${pageCssSize}; margin: 0; }
                    body { margin: 0; padding: 0; background: #fff; font-family: sans-serif; }
                    .page { page-break-after: always; width: 100vw; height: 100vh; display: flex; align-items: center; justify-content: center; }
                    img { max-width: 100%; max-height: 100%; object-fit: contain; }
                    @media print {
                        .no-print { display: none; }
                    }
                </style>
            </head>
            <body>
                <div class="no-print" style="position:fixed; top:10px; right:10px; background:#1e293b; color:#fff; padding:10px 18px; border-radius:8px; font-weight:bold; cursor:pointer; box-shadow:0 4px 12px rgba(0,0,0,0.3); z-index:9999;" onclick="window.print()">
                    🖨️ প্রিন্ট করুন অথবা "Save as PDF" সিলেক্ট করুন
                </div>
                ${imagesHtml}
                <script>
                    window.onload = function() {
                        setTimeout(function() { window.print(); }, 400);
                    };
                </script>
            </body>
            </html>
        `);
        printWin.document.close();
    }

    /**
     * Download canvas as high-resolution PNG / JPG
     */
    static downloadCanvasImage(canvas, filename = 'passport_photo.png', format = 'image/png', quality = 1.0) {
        const link = document.createElement('a');
        link.download = filename;
        link.href = canvas.toDataURL(format, quality);
        link.click();
    }

    /**
     * Export Document (Pages + OCR Text) to Editable Microsoft Word (.doc)
     */
    static exportDocumentToWord(doc, extractedText = '') {
        if (!doc) return;
        const pagesHtml = (doc.pages || []).map((dataUrl, i) => `
            <div style="margin-bottom:24px; page-break-after:always;">
                <h3 style="color:#00a884; font-family:Arial,sans-serif;">Page ${i + 1} — ${doc.title}</h3>
                <p><img src="${dataUrl}" style="max-width:620px; height:auto; border:1px solid #cbd5e1;" /></p>
            </div>
        `).join('');

        const textBlock = extractedText
            ? `<div style="margin-top:16px; padding:16px; border:1px solid #00a884; background:#f8fafc;">
                 <h3 style="color:#0f172a;">Extracted OCR Text:</h3>
                 <pre style="white-space:pre-wrap; font-family:'Hind Siliguri', Arial, sans-serif; font-size:12pt;">${extractedText}</pre>
               </div>`
            : '';

        const wordContent = `
            <html xmlns:o="urn:schemas-microsoft-com:office:office"
                  xmlns:w="urn:schemas-microsoft-com:office:word"
                  xmlns="http://www.w3.org/TR/REC-html40">
            <head><meta charset="utf-8"><title>${doc.title}</title></head>
            <body style="font-family:Arial, sans-serif;">
                <h1 style="color:#00a884;">${doc.title}</h1>
                <p style="color:#64748b;">Generated by camlab Studio • Date: ${doc.date || new Date().toLocaleDateString()}</p>
                ${textBlock}
                ${pagesHtml}
            </body>
            </html>
        `;

        const blob = new Blob(['\ufeff', wordContent], { type: 'application/msword;charset=utf-8' });
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = `${(doc.title || 'camlab_Doc').replace(/\s+/g, '_')}.doc`;
        a.click();
        URL.revokeObjectURL(url);
    }

    /**
     * Export Document / OCR Text to Microsoft Excel (.csv with UTF-8 BOM)
     */
    static exportDocumentToExcel(doc, extractedText = '') {
        const rows = [
            ['SL', 'Document Title', 'Category', 'Page / Line', 'Content / Details', 'Date']
        ];

        if (extractedText && extractedText.trim().length > 0) {
            const lines = extractedText.split(/\r?\n/).filter(l => l.trim().length > 0);
            lines.forEach((line, idx) => {
                const cols = line.split(/\t|,|\s{2,}/).map(s => s.trim()).filter(Boolean);
                if (cols.length > 1) {
                    rows.push([String(idx + 1), doc?.title || 'camlab OCR', doc?.category || 'Table', `Row ${idx + 1}`, ...cols]);
                } else {
                    rows.push([String(idx + 1), doc?.title || 'camlab OCR', doc?.category || 'Text', `Line ${idx + 1}`, line.trim(), doc?.date || '']);
                }
            });
        } else if (doc && doc.pages) {
            doc.pages.forEach((_, idx) => {
                rows.push([
                    String(idx + 1),
                    doc.title || 'camlab Document',
                    doc.category || 'Document',
                    `Page ${idx + 1}`,
                    `Scanned High-Resolution Page ${idx + 1}`,
                    doc.date || new Date().toLocaleDateString()
                ]);
            });
        }

        const csvString = rows.map(r =>
            r.map(cell => `"${String(cell ?? '').replace(/"/g, '""')}"`).join(',')
        ).join('\r\n');

        const blob = new Blob(['\ufeff' + csvString], { type: 'text/csv;charset=utf-8' });
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = `${(doc?.title || 'camlab_Table').replace(/\s+/g, '_')}.csv`;
        a.click();
        URL.revokeObjectURL(url);
    }

    /**
     * Export Document to PPT Presentation Slide Deck (.ppt.html)
     */
    static exportDocumentToPPT(doc) {
        if (!doc || !doc.pages || !doc.pages.length) return;
        const slidesHtml = doc.pages.map((p, idx) => `
            <section class="slide">
                <div class="slide-header">
                    <span>${doc.title}</span>
                    <span>Slide ${idx + 1} / ${doc.pages.length}</span>
                </div>
                <div class="slide-body">
                    <img src="${p}" alt="Slide ${idx + 1}">
                </div>
            </section>
        `).join('');

        const html = `<!DOCTYPE html>
<html>
<head>
<meta charset="utf-8">
<title>${doc.title} - camlab Presentation</title>
<style>
  body { margin:0; background:#0f172a; color:#fff; font-family:sans-serif; }
  .slide { width:92vw; max-width:1100px; height:84vh; margin:3vh auto; background:#1e293b; border-radius:16px; display:flex; flex-direction:column; overflow:hidden; box-shadow:0 15px 40px rgba(0,0,0,0.5); page-break-after:always; }
  .slide-header { padding:14px 24px; background:#00a884; color:#fff; font-weight:bold; display:flex; justify-content:space-between; }
  .slide-body { flex:1; display:flex; align-items:center; justify-content:center; padding:20px; background:#fff; }
  .slide-body img { max-width:100%; max-height:100%; object-fit:contain; }
</style>
</head>
<body>${slidesHtml}</body>
</html>`;

        const blob = new Blob([html], { type: 'text/html;charset=utf-8' });
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = `${(doc.title || 'camlab_Slides').replace(/\s+/g, '_')}_Slides.html`;
        a.click();
        URL.revokeObjectURL(url);
    }

    /**
     * Stitch all pages of a document vertically into a single Long Image (.jpg)
     */
    static exportLongImage(doc, callback) {
        if (!doc || !doc.pages || !doc.pages.length) return;
        const loadedImages = [];
        let count = 0;

        doc.pages.forEach((src, idx) => {
            const img = new Image();
            img.onload = () => {
                loadedImages[idx] = img;
                count++;
                if (count === doc.pages.length) {
                    const targetW = 900;
                    const gap = 24;
                    let totalH = gap;
                    const scaledHeights = loadedImages.map(im => {
                        const h = Math.round((im.height / Math.max(1, im.width)) * targetW);
                        totalH += h + gap;
                        return h;
                    });

                    const longCanvas = document.createElement('canvas');
                    longCanvas.width = targetW + gap * 2;
                    longCanvas.height = totalH;
                    const ctx = longCanvas.getContext('2d');
                    ctx.fillStyle = '#f1f5f9';
                    ctx.fillRect(0, 0, longCanvas.width, longCanvas.height);

                    let y = gap;
                    loadedImages.forEach((im, i) => {
                        const sh = scaledHeights[i];
                        ctx.fillStyle = '#ffffff';
                        ctx.fillRect(gap, y, targetW, sh);
                        ctx.drawImage(im, gap, y, targetW, sh);
                        y += sh + gap;
                    });

                    PDFExporter.downloadCanvasImage(
                        longCanvas,
                        `${(doc.title || 'camlab').replace(/\s+/g, '_')}_LongImage.jpg`,
                        'image/jpeg',
                        0.92
                    );
                    if (callback) callback();
                }
            };
            img.src = src;
        });
    }

    /**
     * Module 8: Render Bengali/English Plain Text or HTML into crisp multi-page A4 canvases
     * 100% offline, never taints canvas, supports headings, bold, lists, tables, horizontal rules & auto pagination.
     */
    static renderTextOrHtmlToA4Canvases(title = 'camlab Note', rawContent = '', options = {}) {
        const pageW = 1240;
        const pageH = 1754;
        const marginX = 96;
        const marginTop = 96;
        const marginBottom = 104;
        const contentW = pageW - marginX * 2;
        const baseFontPx = options.fontSize || 26;
        const fontFamily = '"Hind Siliguri", "Segoe UI", "Inter", sans-serif';

        // Parse input into structured drawable blocks
        const blocks = [];
        const trimmed = String(rawContent || '').trim();
        const looksLikeHtml = /<\/?[a-z][\s\S]*>/i.test(trimmed);

        if (looksLikeHtml && typeof DOMParser !== 'undefined') {
            const parser = new DOMParser();
            const parsed = parser.parseFromString(trimmed, 'text/html');
            parsed.querySelectorAll('script, style, iframe, object, embed').forEach(el => el.remove());

            const walk = (node) => {
                if (!node) return;
                if (node.nodeType === Node.TEXT_NODE) {
                    const txt = (node.textContent || '').replace(/\s+/g, ' ').trim();
                    if (txt) blocks.push({ type: 'p', text: txt });
                    return;
                }
                if (node.nodeType !== Node.ELEMENT_NODE) return;
                const tag = node.tagName.toLowerCase();
                if (tag === 'hr') {
                    blocks.push({ type: 'hr' });
                } else if (tag === 'br') {
                    blocks.push({ type: 'spacer' });
                } else if (['h1', 'h2', 'h3', 'h4', 'h5', 'h6'].includes(tag)) {
                    const txt = (node.textContent || '').replace(/\s+/g, ' ').trim();
                    if (txt) blocks.push({ type: tag === 'h1' ? 'h1' : (tag === 'h2' ? 'h2' : 'h3'), text: txt });
                } else if (tag === 'li') {
                    const txt = (node.textContent || '').replace(/\s+/g, ' ').trim();
                    if (txt) blocks.push({ type: 'li', text: txt });
                } else if (tag === 'tr') {
                    const cells = Array.from(node.querySelectorAll('th, td')).map(c => (c.textContent || '').replace(/\s+/g, ' ').trim());
                    if (cells.length) {
                        const isHeader = Boolean(node.querySelector('th'));
                        blocks.push({ type: 'row', cells, isHeader });
                    }
                } else if (tag === 'pre' || tag === 'code') {
                    const lines = (node.textContent || '').split(/\r?\n/);
                    lines.forEach(l => blocks.push({ type: 'code', text: l }));
                } else if (tag === 'blockquote') {
                    const txt = (node.textContent || '').replace(/\s+/g, ' ').trim();
                    if (txt) blocks.push({ type: 'quote', text: txt });
                } else if (['p', 'b', 'strong'].includes(tag) && !node.querySelector('p, div, ul, ol, table, h1, h2, h3, h4, h5, h6')) {
                    const txt = (node.textContent || '').replace(/\s+/g, ' ').trim();
                    if (txt) blocks.push({ type: (tag === 'b' || tag === 'strong') ? 'bold' : 'p', text: txt });
                } else {
                    const hasBlockChild = Array.from(node.children || []).some(ch =>
                        ['div', 'p', 'h1', 'h2', 'h3', 'h4', 'h5', 'h6', 'ul', 'ol', 'li', 'table', 'thead', 'tbody', 'tr', 'hr', 'pre', 'blockquote', 'section', 'article', 'header'].includes(ch.tagName.toLowerCase())
                    );
                    if (!hasBlockChild && tag !== 'body') {
                        const txt = (node.textContent || '').replace(/\s+/g, ' ').trim();
                        if (txt) blocks.push({ type: 'p', text: txt });
                    } else {
                        Array.from(node.childNodes).forEach(walk);
                    }
                }
            };
            walk(parsed.body);
        } else {
            const lines = String(rawContent || '').split(/\r?\n/);
            lines.forEach(line => {
                const t = line.trim();
                if (!t) {
                    blocks.push({ type: 'spacer' });
                } else if (/^#{1}\s+/.test(t)) {
                    blocks.push({ type: 'h1', text: t.replace(/^#\s+/, '') });
                } else if (/^#{2}\s+/.test(t)) {
                    blocks.push({ type: 'h2', text: t.replace(/^##\s+/, '') });
                } else if (/^#{3,}\s+/.test(t)) {
                    blocks.push({ type: 'h3', text: t.replace(/^#+\s+/, '') });
                } else if (/^[-*•]\s+/.test(t)) {
                    blocks.push({ type: 'li', text: t.replace(/^[-*•]\s+/, '') });
                } else if (/^---+$/.test(t)) {
                    blocks.push({ type: 'hr' });
                } else {
                    blocks.push({ type: 'p', text: line });
                }
            });
        }

        if (blocks.length === 0) {
            blocks.push({ type: 'p', text: '(খালি নোট)' });
        }

        const canvases = [];
        let canvas = null;
        let ctx = null;
        let y = marginTop;

        const createNewPage = (isFirst) => {
            canvas = document.createElement('canvas');
            canvas.width = pageW;
            canvas.height = pageH;
            ctx = canvas.getContext('2d');
            ctx.fillStyle = '#FFFFFF';
            ctx.fillRect(0, 0, pageW, pageH);
            canvases.push(canvas);
            y = marginTop;

            if (isFirst && title && title.trim()) {
                ctx.fillStyle = '#00A884';
                ctx.fillRect(marginX, y, 8, 44);
                ctx.fillStyle = '#0F172A';
                ctx.font = `700 ${Math.round(baseFontPx * 1.45)}px ${fontFamily}`;
                ctx.textBaseline = 'top';
                ctx.fillText(title.trim().slice(0, 60), marginX + 22, y + 2);
                y += Math.round(baseFontPx * 1.85);

                ctx.fillStyle = '#64748B';
                ctx.font = `500 ${Math.round(baseFontPx * 0.72)}px ${fontFamily}`;
                ctx.fillText(`camlab • ${new Date().toLocaleDateString('bn-BD', { year: 'numeric', month: 'long', day: 'numeric' })}`, marginX + 22, y - 4);
                y += Math.round(baseFontPx * 1.15);

                ctx.strokeStyle = '#CBD5E1';
                ctx.lineWidth = 2;
                ctx.beginPath();
                ctx.moveTo(marginX, y);
                ctx.lineTo(pageW - marginX, y);
                ctx.stroke();
                y += 28;
            }
        };

        const ensureSpace = (neededH) => {
            if (!canvas || (y + neededH > pageH - marginBottom)) {
                createNewPage(false);
            }
        };

        const wrapText = (text, maxWidth, fontSpec) => {
            ctx.font = fontSpec;
            const words = String(text || '').split(/\s+/);
            const lines = [];
            let current = '';
            for (const word of words) {
                const candidate = current ? `${current} ${word}` : word;
                if (ctx.measureText(candidate).width <= maxWidth) {
                    current = candidate;
                } else {
                    if (current) lines.push(current);
                    if (ctx.measureText(word).width > maxWidth) {
                        // Character-level wrap for unbroken long URLs/tokens
                        let chunk = '';
                        for (const ch of word) {
                            if (ctx.measureText(chunk + ch).width > maxWidth && chunk) {
                                lines.push(chunk);
                                chunk = ch;
                            } else {
                                chunk += ch;
                            }
                        }
                        current = chunk;
                    } else {
                        current = word;
                    }
                }
            }
            if (current) lines.push(current);
            return lines.length ? lines : [''];
        };

        createNewPage(true);

        for (const blk of blocks) {
            if (blk.type === 'spacer') {
                y += Math.round(baseFontPx * 0.75);
                continue;
            }
            if (blk.type === 'hr') {
                ensureSpace(30);
                ctx.strokeStyle = '#CBD5E1';
                ctx.lineWidth = 2;
                ctx.beginPath();
                ctx.moveTo(marginX, y + 10);
                ctx.lineTo(pageW - marginX, y + 10);
                ctx.stroke();
                y += 28;
                continue;
            }
            if (blk.type === 'row') {
                const cols = blk.cells.length;
                const colW = contentW / Math.max(1, cols);
                const rowH = Math.round(baseFontPx * 1.9);
                ensureSpace(rowH + 6);
                ctx.fillStyle = blk.isHeader ? '#E2E8F0' : '#F8FAFC';
                ctx.fillRect(marginX, y, contentW, rowH);
                ctx.strokeStyle = '#CBD5E1';
                ctx.lineWidth = 1.5;
                ctx.strokeRect(marginX, y, contentW, rowH);
                ctx.fillStyle = '#0F172A';
                ctx.font = `${blk.isHeader ? '700' : '400'} ${Math.round(baseFontPx * 0.88)}px ${fontFamily}`;
                ctx.textBaseline = 'middle';
                blk.cells.forEach((cell, idx) => {
                    const cx = marginX + idx * colW;
                    if (idx > 0) {
                        ctx.beginPath();
                        ctx.moveTo(cx, y);
                        ctx.lineTo(cx, y + rowH);
                        ctx.stroke();
                    }
                    const truncated = cell.length > 36 ? cell.slice(0, 35) + '…' : cell;
                    ctx.fillText(truncated, cx + 12, y + rowH / 2, colW - 24);
                });
                ctx.textBaseline = 'top';
                y += rowH;
                continue;
            }

            let fontSize = baseFontPx;
            let weight = '400';
            let color = '#1E293B';
            let indent = 0;
            let bullet = false;
            let isQuote = false;
            let family = fontFamily;

            if (blk.type === 'h1') { fontSize = Math.round(baseFontPx * 1.45); weight = '700'; color = '#0F172A'; y += 10; }
            else if (blk.type === 'h2') { fontSize = Math.round(baseFontPx * 1.24); weight = '700'; color = '#00896C'; y += 8; }
            else if (blk.type === 'h3') { fontSize = Math.round(baseFontPx * 1.1); weight = '700'; color = '#0F172A'; y += 6; }
            else if (blk.type === 'bold') { weight = '700'; color = '#0F172A'; }
            else if (blk.type === 'li') { indent = 34; bullet = true; }
            else if (blk.type === 'quote') { indent = 28; isQuote = true; color = '#475569'; }
            else if (blk.type === 'code') { fontSize = Math.round(baseFontPx * 0.86); family = 'Consolas, monospace'; indent = 16; color = '#0F172A'; }

            const fontSpec = `${weight} ${fontSize}px ${family}`;
            const lineH = Math.round(fontSize * 1.52);
            const lines = wrapText(blk.text, contentW - indent, fontSpec);

            lines.forEach((ln, liIdx) => {
                ensureSpace(lineH);
                if (bullet && liIdx === 0) {
                    ctx.fillStyle = '#00A884';
                    ctx.beginPath();
                    ctx.arc(marginX + 14, y + fontSize * 0.55, 5, 0, Math.PI * 2);
                    ctx.fill();
                }
                if (isQuote) {
                    ctx.fillStyle = '#00A884';
                    ctx.fillRect(marginX + 6, y, 5, lineH - 4);
                }
                ctx.fillStyle = color;
                ctx.font = fontSpec;
                ctx.textBaseline = 'top';
                ctx.fillText(ln, marginX + indent, y);
                y += lineH;
            });

            y += Math.round(fontSize * 0.38);
        }

        return canvases;
    }

    static async exportTextOrHtmlToPDF(title, rawContent, filename = 'camlab_Note.pdf', options = {}) {
        const canvases = PDFExporter.renderTextOrHtmlToA4Canvases(title, rawContent, options);
        await PDFExporter.exportPagesToPDF(canvases, filename, 'a4', {
            addPageNumbers: true,
            watermarkNote: false
        });
        return canvases;
    }
}
