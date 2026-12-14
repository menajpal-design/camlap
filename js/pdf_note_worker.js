/* Bounded native local PDF copy editor. Never retrieves source files over HTTP. */
'use strict';
importScripts('vendor/pdf-lib-1.17.1.min.js');

/* Percentages are top-left relative to the visible CropBox. Annotation
 * geometry is bottom-left PDF user space, not browser pixels. */
function addRegionHighlight(pdf, page, region, api) {
    const { PDFArray, PDFNumber, PDFName, PDFHexString } = api;
    const key = value => PDFName.of(value);
    const attr = value => page.node.getInheritableAttribute(key(value));
    const context = pdf.context;
    const lookup = v => context.lookup(v);
    const rawRotate = attr('Rotate');
    const rotation = rawRotate === undefined ? 0 : lookup(rawRotate)?.asNumber?.();
    if (!Number.isSafeInteger(rotation) || rotation % 360 !== 0 || attr('UserUnit') !== undefined) {
        throw new Error('BOUNDS');
    }
    function readBox(value) {
        const a = lookup(value);
        if (!(a instanceof PDFArray) || a.size() !== 4) throw new Error('BOUNDS');
        const v = a.asArray().map(entry => lookup(entry)).map(n => n instanceof PDFNumber ? n.asNumber() : NaN);
        if (v.some(n => !Number.isFinite(n) || Math.abs(n) > 14400) ||
            v[2]-v[0] < 72 || v[2]-v[0] > 14400 || v[3]-v[1] < 72 || v[3]-v[1] > 14400) throw new Error('BOUNDS');
        return v;
    }
    const media = readBox(attr('MediaBox'));
    const cropAttr = attr('CropBox');
    const crop = cropAttr === undefined ? media : readBox(cropAttr);
    const [cx1, cy1, cx2, cy2] = crop;
    if (cx1<media[0] || cy1<media[1] || cx2>media[2] || cy2>media[3]) throw new Error('BOUNDS');
    const [left, top, right, bottom] = Array.isArray(region) ? region : [];
    if (region?.length !== 4 || ![left,top,right,bottom].every(n => Number.isFinite(n) && n>=0 && n<=100) ||
        left>=right || top>=bottom) throw new Error('REGION');
    const cw = cx2-cx1, ch = cy2-cy1;
    const x1 = cx1+cw*left/100, y1 = cy2-ch*bottom/100;
    const x2 = cx1+cw*right/100, y2 = cy2-ch*top/100;
    const w = x2-x1, h = y2-y1;
    if (w < 3 || h < 3) throw new Error('REGION');
    const appearance = context.register(context.flateStream(
        `q /HL gs 1 0.878431 0.125490 rg 0 0 ${w.toFixed(6)} ${h.toFixed(6)} re f Q\n`,
        { Type: key('XObject'), Subtype: key('Form'), FormType: 1, BBox: [0,0,w,h],
            Resources: { ExtGState: { HL: { Type: key('ExtGState'), BM: key('Multiply'), ca: .36 } } } }
    ));
    const annotation = context.register(context.obj({
        Type: key('Annot'), Subtype: key('Highlight'), Rect: [x1,y1,x2,y2],
        QuadPoints: [x1,y2,x2,y2,x1,y1,x2,y1], C: [1,224/255,32/255], CA: .36, F: 4,
        AP: { N: appearance }, P: page.ref, T: PDFHexString.fromText('Cam Lab')
    }));
    // addAnnot() normalizes the PDFPageLeaf and may wrap existing content streams.
    // Replace only this page's annotation-array reference, rather than mutating
    // a possibly shared array or touching the page contents/resources.
    const prior = page.node.get(key('Annots'));
    const existing = prior === undefined ? null : lookup(prior);
    if (prior !== undefined && !(existing instanceof PDFArray)) throw new Error('UNSUPPORTED');
    page.node.set(key('Annots'), context.obj([...(existing?.asArray() || []), annotation]));
}

self.onmessage = async ({ data }) => {
    try {
        const { file, pageNumber, note, operation, region } = data;
        const { PDFDocument, PDFArray, PDFDict, PDFName, PDFNumber, PDFNull, PDFHexString, degrees } = self.PDFLib;
        if (!(file instanceof Blob) || file.size > 12 * 1024 * 1024 || file.size < 8) throw new Error('LIMIT');
        if (!Number.isSafeInteger(pageNumber) || pageNumber < 1) throw new Error('PAGE');
        const rotating = operation === 'rotate', highlighting = operation === 'highlight';
        if (!rotating && !highlighting && operation !== 'note') throw new Error('UNSUPPORTED');
        if (operation === 'note' && (typeof note !== 'string' || !note.trim() || note.length > 1000)) throw new Error('NOTE');
        const pdf = await PDFDocument.load(await file.arrayBuffer(), { updateMetadata: false, throwOnInvalidObject: true });
        const name = value => PDFName.of(value);
        const objects = pdf.context.enumerateIndirectObjects();
        if (objects.length > 30_000 || pdf.getPageCount() > 200) throw new Error('LIMIT');
        if (pdf.catalog.has(name('Perms'))) throw new Error('SIGNED');
        const restricted = rotating || highlighting;
        if (restricted && pdf.catalog.has(name('AcroForm'))) throw new Error('FORM');
        if (restricted && pdf.catalog.has(name('Collection'))) throw new Error('UNSUPPORTED');
        const activeKeys = ['AA','JS','JavaScript','EmbeddedFiles','RichMedia','EF'].map(name);
        const lookupSafe = item => item === undefined ? undefined : pdf.context.lookup(item);
        // A literal inline destination such as [pageRef /FitH null] is an
        // ordinary startup zoom, not an action. Refuse all other OpenActions.
        const fitModes = new Map([['XYZ',5], ['Fit',2], ['FitH',3], ['FitV',3], ['FitR',6],
            ['FitB',2], ['FitBH',3], ['FitBV',3]].map(([k,n]) => [name(k),n]));
        const localDestination = raw => {
            const destination = lookupSafe(raw);
            if (!(destination instanceof PDFArray) || destination.size()<2 || destination.size()>6) return false;
            const values = destination.asArray().map(lookupSafe);
            return values[0] instanceof PDFDict && lookupSafe(values[0].get(name('Type'))) === name('Page') &&
                fitModes.get(values[1]) === values.length &&
                values.slice(2).every(v => v === PDFNull || (v instanceof PDFNumber && Number.isFinite(v.asNumber())));
        };
        const activeActions = new Set(['JavaScript','Launch','URI','SubmitForm','ImportData','ResetForm','GoToR','GoToE',
            'Rendition','Sound','Movie','Hide','SetOCGState','Named'].map(name));
        // Indirect roots are already listed; follow direct nested arrays and dictionaries
        // too, including inline field values. Never traverse indirect references again.
        const pending = objects.map(([, obj]) => obj);
        for (let visited = 0; pending.length; visited++) {
            if (visited > 200_000 || pending.length > 200_000) throw new Error('LIMIT');
            const obj = pending.pop();
            const dict = obj instanceof PDFDict ? obj : obj?.dict;
            if (dict instanceof PDFDict) {
                const type = lookupSafe(dict.get(name('Type'))), subtype = lookupSafe(dict.get(name('Subtype')));
                if (type === name('Sig') || dict.has(name('ByteRange')) ||
                    (lookupSafe(dict.get(name('FT'))) === name('Sig') && dict.has(name('V')))) throw new Error('SIGNED');
                if (restricted && (subtype === name('Widget') || dict.has(name('XFA')))) throw new Error('FORM');
                if (highlighting && (activeKeys.some(k => dict.has(k)) ||
                    (dict.has(name('OpenAction')) && !localDestination(dict.get(name('OpenAction')))) ||
                    activeActions.has(lookupSafe(dict.get(name('S')))) ||
                    [name('EmbeddedFile'), name('Action')].includes(type) ||
                    [name('FileAttachment'), name('Sound'), name('Movie'), name('RichMedia'), name('Screen'), name('3D')]
                        .includes(subtype))) throw new Error('ACTIVE');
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
        } else if (highlighting) {
            addRegionHighlight(pdf, page, region, self.PDFLib);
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
        const messages = new Set(['LIMIT', 'SIGNED', 'PAGE', 'NOTE', 'FORM', 'UNSUPPORTED', 'BOUNDS', 'REGION', 'ACTIVE']);
        self.postMessage({ error: messages.has(error.message) ? error.message : 'UNREADABLE' });
    }
};
