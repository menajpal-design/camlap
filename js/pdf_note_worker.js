/* Bounded native local PDF copy editor. Never retrieves source files over HTTP. */
'use strict';
importScripts('vendor/pdf-lib-1.17.1.min.js');

self.onmessage = async ({ data }) => {
    try {
        const { file, pageNumber, note, operation } = data;
        const { PDFDocument, PDFArray, PDFDict, PDFName, PDFHexString, degrees } = self.PDFLib;
        if (!(file instanceof Blob) || file.size > 12 * 1024 * 1024 || file.size < 8) throw new Error('LIMIT');
        if (!Number.isSafeInteger(pageNumber) || pageNumber < 1) throw new Error('PAGE');
        const rotating = operation === 'rotate';
        if (!rotating && operation !== 'note') throw new Error('UNSUPPORTED');
        if (!rotating && (typeof note !== 'string' || !note.trim() || note.length > 1000)) throw new Error('NOTE');
        const pdf = await PDFDocument.load(await file.arrayBuffer(), { updateMetadata: false, throwOnInvalidObject: true });
        const name = value => PDFName.of(value);
        const objects = pdf.context.enumerateIndirectObjects();
        if (objects.length > 30_000 || pdf.getPageCount() > 200) throw new Error('LIMIT');
        if (pdf.catalog.has(name('Perms'))) throw new Error('SIGNED');
        if (rotating && pdf.catalog.has(name('AcroForm'))) throw new Error('FORM');
        if (rotating && pdf.catalog.has(name('Collection'))) throw new Error('UNSUPPORTED');
        // Indirect roots are already listed; follow direct nested arrays and dictionaries
        // too, including inline field values. Never traverse indirect references again.
        const pending = objects.map(([, obj]) => obj);
        for (let visited = 0; pending.length; visited++) {
            if (visited > 200_000 || pending.length > 200_000) throw new Error('LIMIT');
            const obj = pending.pop();
            const dict = obj instanceof PDFDict ? obj : obj?.dict;
            if (dict instanceof PDFDict) {
                if (dict.get(name('Type')) === name('Sig') || dict.has(name('ByteRange')) ||
                    (dict.get(name('FT')) === name('Sig') && dict.has(name('V')))) throw new Error('SIGNED');
                if (rotating && (dict.get(name('Subtype')) === name('Widget') || dict.has(name('XFA')))) throw new Error('FORM');
                for (const [, value] of dict.entries()) pending.push(value);
            } else if (obj instanceof PDFArray) {
                for (const value of obj.asArray()) pending.push(value);
            }
        }
        if (pageNumber > pdf.getPageCount()) throw new Error('PAGE');
        const page = pdf.getPage(pageNumber - 1);
        if (rotating) {
            const { x, y, width, height } = page.getMediaBox();
            const rotation = page.getRotation().angle; // Includes an inherited page-tree Rotate value.
            if (![x, y, width, height].every(Number.isFinite) || width <= 0 || height <= 0 ||
                !Number.isSafeInteger(rotation) || rotation % 90 !== 0) throw new Error('UNSUPPORTED');
            // Changing the page rotation entry keeps the existing resource and content streams,
            // physical MediaBox, text, and page order; no redraw or rasterization.
            page.setRotation(degrees(((rotation % 360) + 450) % 360));
        } else {
            const box = page.getCropBox();
            const media = page.getMediaBox();
            const left = Math.max(box.x, media.x), lower = Math.max(box.y, media.y);
            const right = Math.min(box.x + box.width, media.x + media.width);
            const upper = Math.min(box.y + box.height, media.y + media.height);
            if (![left, lower, right, upper].every(Number.isFinite) || right - left < 28 || upper - lower < 28) {
                throw new Error('PAGE');
            }
            // 18pt sticky-note icon inside the visible page. Viewer controls the popup.
            const ref = pdf.context.register(pdf.context.obj({
                Type: name('Annot'), Subtype: name('Text'), Rect: [left + 5, upper - 23, left + 23, upper - 5],
                Contents: PDFHexString.fromText(note), Name: name('Comment'),
                C: [1, 0.82, 0.25], Open: false, P: page.ref, T: PDFHexString.fromText('Cam Lab')
            }));
            page.node.addAnnot(ref);
        }
        const bytes = await pdf.save({ addDefaultPage: false, updateFieldAppearances: false, useObjectStreams: false });
        if (bytes.length > 24 * 1024 * 1024) throw new Error('LIMIT');
        self.postMessage({ bytes }, [bytes.buffer]);
    } catch (error) {
        const messages = new Set(['LIMIT', 'SIGNED', 'PAGE', 'NOTE', 'FORM', 'UNSUPPORTED']);
        self.postMessage({ error: messages.has(error.message) ? error.message : 'UNREADABLE' });
    }
};
