package com.camlab.studio;

import java.io.IOException;
import java.io.OutputStream;
import java.nio.charset.StandardCharsets;
import java.util.zip.ZipEntry;
import java.util.zip.ZipOutputStream;

/** Writes editable OCR text as standard OOXML packages, without network access. */
final class NativeOfficeWriter {
    static final String DOCX = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
    static final String XLSX = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    private static final String XML = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>";
    private static final String REL = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/";
    private static final String PKG_REL = "http://schemas.openxmlformats.org/package/2006/relationships";

    private NativeOfficeWriter() {}

    static void writeDocx(OutputStream target, String title, String text) throws IOException {
        try (ZipOutputStream out = new ZipOutputStream(target)) {
            entry(out, "[Content_Types].xml", types(
                    override("/word/document.xml", "wordprocessingml.document.main")));
            entry(out, "_rels/.rels", relationships("officeDocument", "word/document.xml"));
            StringBuilder body = new StringBuilder(XML).append(
                    "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body>");
            if (title != null && !title.trim().isEmpty()) appendParagraph(body, title, true);
            for (String line : lines(text)) appendParagraph(body, line, false);
            body.append("<w:sectPr><w:pgSz w:w=\"11906\" w:h=\"16838\"/>"
                    + "<w:pgMar w:top=\"1440\" w:right=\"1440\" w:bottom=\"1440\" w:left=\"1440\" "
                    + "w:header=\"720\" w:footer=\"720\" w:gutter=\"0\"/></w:sectPr></w:body></w:document>");
            entry(out, "word/document.xml", body.toString());
        }
    }

    static void writeXlsx(OutputStream target, String text) throws IOException {
        try (ZipOutputStream out = new ZipOutputStream(target)) {
            entry(out, "[Content_Types].xml", types(override("/xl/workbook.xml",
                    "spreadsheetml.sheet.main") + override("/xl/worksheets/sheet1.xml", "spreadsheetml.worksheet")));
            entry(out, "_rels/.rels", relationships("officeDocument", "xl/workbook.xml"));
            entry(out, "xl/_rels/workbook.xml.rels", relationships("worksheet", "worksheets/sheet1.xml"));
            entry(out, "xl/workbook.xml", XML +
                    "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" "
                    + "xmlns:r=\"" + REL.substring(0, REL.length() - 1) + "\">"
                    + "<sheets><sheet name=\"OCR\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
            out.putNextEntry(new ZipEntry("xl/worksheets/sheet1.xml"));
            write(out, XML + "<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>");
            String[] lines = lines(text);
            if (lines.length > 1_048_576) throw new IOException("Too many Excel rows");
            for (int row = 0; row < lines.length; row++) {
                int rowNumber = row + 1;
                // OCR spaces are heuristic; punctuation (including commas) is not a delimiter.
                // Explicit tabs take precedence and may represent empty columns.
                String[] cells = lines[row].contains("\t") ? lines[row].split("\t", -1) : lines[row].split(" {2,}", -1);
                if (cells.length > 16_384) throw new IOException("Too many Excel columns");
                StringBuilder cellsXml = new StringBuilder().append("<row r=\"").append(rowNumber).append("\">");
                for (int col = 0; col < cells.length; col++) {
                    if (cells[col].length() > 32_767) throw new IOException("Excel cell exceeds 32767 characters");
                    // Inline text (never a spreadsheet formula, even when starting with '=').
                    cellsXml.append("<c r=\"").append(column(col + 1)).append(rowNumber)
                            .append("\" t=\"inlineStr\"><is><t xml:space=\"preserve\">")
                            .append(xml(cells[col])).append("</t></is></c>");
                }
                write(out, cellsXml.append("</row>").toString());
            }
            write(out, "</sheetData></worksheet>");
            out.closeEntry();
        }
    }

    private static void appendParagraph(StringBuilder doc, String text, boolean heading) {
        doc.append("<w:p><w:r>");
        if (heading) doc.append("<w:rPr><w:b/><w:sz w:val=\"32\"/><w:szCs w:val=\"32\"/></w:rPr>");
        String[] field = text.split("\t", -1);
        for (int i = 0; i < field.length; i++) {
            if (i > 0) doc.append("<w:tab/>");
            doc.append("<w:t xml:space=\"preserve\">").append(xml(field[i])).append("</w:t>");
        }
        doc.append("</w:r></w:p>");
    }

    private static String[] lines(String text) {
        return (text == null ? "" : text).split("\\r\\n|\\r|\\n", -1);
    }

    private static String column(int oneBased) {
        StringBuilder letters = new StringBuilder();
        for (int n = oneBased; n > 0; n = (n - 1) / 26) letters.append((char) ('A' + (n - 1) % 26));
        return letters.reverse().toString();
    }

    private static String xml(String value) {
        StringBuilder escaped = new StringBuilder();
        for (int i = 0; i < value.length();) {
            int c = value.codePointAt(i);
            i += Character.charCount(c);
            if (c == '&') escaped.append("&amp;");
            else if (c == '<') escaped.append("&lt;");
            else if (c == '>') escaped.append("&gt;");
            else if (c == 9 || c == 10 || c == 13 || c >= 0x20 && c <= 0xD7FF
                    || c >= 0xE000 && c <= 0xFFFD || c >= 0x10000 && c <= 0x10FFFF) escaped.appendCodePoint(c);
        }
        return escaped.toString();
    }

    private static String relationships(String type, String target) {
        return XML + "<Relationships xmlns=\"" + PKG_REL + "\"><Relationship Id=\"rId1\" Type=\""
                + REL + type + "\" Target=\"" + target + "\"/></Relationships>";
    }

    private static String types(String content) {
        return XML + "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">"
                + "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>"
                + "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" + content + "</Types>";
    }

    private static String override(String part, String suffix) {
        return "<Override PartName=\"" + part + "\" ContentType=\"application/vnd.openxmlformats-officedocument."
                + suffix + "+xml\"/>";
    }

    private static void entry(ZipOutputStream out, String path, String content) throws IOException {
        out.putNextEntry(new ZipEntry(path));
        write(out, content);
        out.closeEntry();
    }

    private static void write(ZipOutputStream out, String content) throws IOException {
        out.write(content.getBytes(StandardCharsets.UTF_8));
    }
}
