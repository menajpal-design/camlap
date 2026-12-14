/* Offline editable Office Open XML documents. No external runtime or uploads. */
'use strict';
(() => {
    const enc = new TextEncoder();
    const crcTable = Uint32Array.from({ length: 256 }, (_, n) => {
        for (let i = 0; i < 8; i++) n = (n >>> 1) ^ (n & 1 ? 0xedb88320 : 0);
        return n >>> 0;
    });
    function storeZip(files) {
        const local = [], central = [];
        let offset = 0, directorySize = 0;
        for (const [filename, content] of Object.entries(files)) {
            const name = enc.encode(filename), data = enc.encode(content);
            let crc = 0xffffffff;
            for (const byte of data) crc = (crc >>> 8) ^ crcTable[(crc ^ byte) & 255];
            crc = (crc ^ 0xffffffff) >>> 0;
            const entry = new Uint8Array(30 + name.length);
            const record = new Uint8Array(46 + name.length);
            const ev = new DataView(entry.buffer), rv = new DataView(record.buffer);
            ev.setUint32(0, 0x04034b50, true);
            ev.setUint16(4, 20, true); ev.setUint16(6, 0x800, true);
            ev.setUint16(12, 33, true); // 1980-01-01: reproducible archives
            ev.setUint32(14, crc, true);
            ev.setUint32(18, data.length, true); ev.setUint32(22, data.length, true);
            ev.setUint16(26, name.length, true);
            entry.set(name, 30);
            rv.setUint32(0, 0x02014b50, true); rv.setUint16(4, 20, true);
            record.set(entry.subarray(4, 30), 6);
            rv.setUint32(42, offset, true); record.set(name, 46);
            local.push(entry, data);
            central.push(record);
            offset += entry.length + data.length;
            directorySize += record.length;
            if (offset + directorySize > 0xffffffff) throw new RangeError('Office file exceeds ZIP size limit.');
        }
        const end = new Uint8Array(22), view = new DataView(end.buffer);
        view.setUint32(0, 0x06054b50, true);
        view.setUint16(8, central.length, true); view.setUint16(10, central.length, true);
        view.setUint32(12, directorySize, true); view.setUint32(16, offset, true);
        return [...local, ...central, end];
    }
    const decl = '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>';
    const types = 'http://schemas.openxmlformats.org/package/2006/content-types';
    const rel = 'http://schemas.openxmlformats.org/package/2006/relationships';
    const od = 'http://schemas.openxmlformats.org/officeDocument/2006/relationships';
    const wt = 'http://schemas.openxmlformats.org/wordprocessingml/2006/main';
    const st = 'http://schemas.openxmlformats.org/spreadsheetml/2006/main';
    const overrides = (parts) => decl + `<Types xmlns="${types}"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/>` +
        Object.entries(parts).map(([path, type]) => `<Override PartName="/${path}" ContentType="application/vnd.openxmlformats-officedocument.${type}+xml"/>`).join('') + '</Types>';
    const relationship = (kind, target) => decl + `<Relationships xmlns="${rel}"><Relationship Id="rId1" Type="${od}/${kind}" Target="${target}"/></Relationships>`;
    const escapeXml = value => String(value)
        .replace(/[^\u0009\u000A\u000D\u0020-\uD7FF\uE000-\uFFFD\u{10000}-\u{10FFFF}]/gu, '\uFFFD')
        .replace(/[<>&"']/g, c => ({ '<': '&lt;', '>': '&gt;', '&': '&amp;', '"': '&quot;', "'": '&apos;' }[c]));
    const linesOf = text => String(text).replace(/\r\n?/g, '\n').split('\n');
    const wordParagraph = lines => '<w:p><w:r>' + lines.map(line =>
        line.split('\t').map(part => `<w:t xml:space="preserve">${escapeXml(part)}</w:t>`).join('<w:tab/>')
    ).join('<w:br/>') + '</w:r></w:p>';
    function word(text) {
        return wordBody(linesOf(text).map(line => wordParagraph([line])).join(''));
    }
    function wordPages(pages) {
        return wordBody(pages.map(page => {
            const paragraphs = page.paragraphs || linesOf(page.text).map(line => [line]);
            return paragraphs.map(wordParagraph).join('');
        }).join('<w:p><w:r><w:br w:type="page"/></w:r></w:p>'));
    }
    function wordBody(body) {
        return storeZip({
            '[Content_Types].xml': overrides({ 'word/document.xml': 'wordprocessingml.document.main' }),
            '_rels/.rels': relationship('officeDocument', 'word/document.xml'),
            'word/document.xml': decl + `<w:document xmlns:w="${wt}"><w:body>${body}<w:sectPr/></w:body></w:document>`
        });
    }
    function columnName(index) {
        let name = '';
        for (let n = index + 1; n; n = Math.floor((n - 1) / 26)) {
            name = String.fromCharCode(65 + (n - 1) % 26) + name;
        }
        return name;
    }
    function sheet(rows) {
        if (rows.length > 1048576) throw new RangeError('Excel supports at most 1,048,576 rows.');
        const body = rows.map((row, index) => {
            const rowNum = index + 1;
            if (row.length > 16384) throw new RangeError('Excel supports at most 16,384 columns.');
            return `<row r="${rowNum}">` + row.map((value, col) => {
                const raw = String(value ?? '');
                if (raw.length > 32767) throw new RangeError('Excel supports at most 32,767 characters per cell.');
                // Inline strings preserve OCR text literally, including leading zeroes and text starting with "=".
                const escaped = escapeXml(raw.replace(/_(?=x[0-9a-f]{4}_)/gi, '_x005F_'));
                return `<c r="${columnName(col)}${rowNum}" t="inlineStr"><is><t xml:space="preserve">${escaped}</t></is></c>`;
            }).join('') + '</row>';
        }).join('');
        return storeZip({
            '[Content_Types].xml': overrides({
                'xl/workbook.xml': 'spreadsheetml.sheet.main', 'xl/worksheets/sheet1.xml': 'spreadsheetml.worksheet'
            }),
            '_rels/.rels': relationship('officeDocument', 'xl/workbook.xml'),
            'xl/_rels/workbook.xml.rels': relationship('worksheet', 'worksheets/sheet1.xml'),
            'xl/workbook.xml': decl + `<workbook xmlns="${st}" xmlns:r="${od}"><sheets><sheet name="OCR" sheetId="1" r:id="rId1"/></sheets></workbook>`,
            'xl/worksheets/sheet1.xml': decl + `<worksheet xmlns="${st}"><sheetData>${body}</sheetData></worksheet>`
        });
    }
    const api = {
        word, wordPages,
        excelRows: sheet,
        excel: text => sheet(linesOf(text).map(line => line.split('\t'))),
        mime: {
            docx: 'application/vnd.openxmlformats-officedocument.wordprocessingml.document',
            xlsx: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet'
        }
    };
    globalThis.CamLabOfficeExporter = api;
    if (typeof module !== 'undefined') module.exports = api;
})();
