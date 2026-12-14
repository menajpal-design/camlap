package com.camlab.studio;

import java.io.File;
import java.io.IOException;
import java.io.RandomAccessFile;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;

/** Writes scanned JPEGs with an independent, non-printing Unicode OCR text layer. */
final class SearchableScanPdf implements AutoCloseable {
    static final class Line {
        final String text;
        final float left, top, right, bottom;
        Line(String text, float left, float top, float right, float bottom) {
            this.text = text;
            this.left = left;
            this.top = top;
            this.right = right;
            this.bottom = bottom;
        }
    }

    private static final String HEX = "0123456789ABCDEF";
    private final RandomAccessFile out;
    private final List<Long> offsets = new ArrayList<>();
    private final List<Integer> pages = new ArrayList<>();
    private final int width, height, glyph;
    private boolean finished;

    SearchableScanPdf(File file, int width, int height) throws IOException {
        if (width <= 0 || height <= 0) throw new IllegalArgumentException("Invalid sheet size");
        this.width = width;
        this.height = height;
        out = new RandomAccessFile(file, "rw");
        try {
            out.setLength(0);
            ascii("%PDF-1.4\n");
            out.write(new byte[]{37, (byte) 226, (byte) 227, (byte) 207, (byte) 211, 10});
            allocate(); // object 1: catalog
            allocate(); // object 2: page tree
            // A blank Type 3 glyph has an advance but no paint operations. It supplies
            // geometry for selection without a visible second copy or a bundled font.
            glyph = stream("", asciiBytes("500 0 0 -200 500 800 d1\n"));
        } catch (IOException | RuntimeException err) {
            out.close();
            throw err;
        }
    }

    void addPage(byte[] jpeg, int pixelWidth, int pixelHeight, List<Line> lines) throws IOException {
        if (finished) throw new IllegalStateException("PDF already finished");
        if (pixelWidth <= 0 || pixelHeight <= 0 || jpeg.length < 4
                || (jpeg[0] & 255) != 255 || (jpeg[1] & 255) != 216)
            throw new IllegalArgumentException("Expected a valid RGB JPEG page");

        float scale = Math.min((float) width / pixelWidth, (float) height / pixelHeight);
        float drawWidth = pixelWidth * scale, drawHeight = pixelHeight * scale;
        float x = (width - drawWidth) * .5f, y = (height - drawHeight) * .5f;
        int image = stream("/Type /XObject /Subtype /Image /Width " + pixelWidth
                + " /Height " + pixelHeight + " /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode", jpeg);

        Map<Integer, Integer> codes = new LinkedHashMap<>();
        for (Line line : lines) {
            if (!usable(line)) continue;
            line.text.codePoints().filter(SearchableScanPdf::validCodepoint).forEach(cp -> {
                if (!codes.containsKey(cp)) codes.put(cp, codes.size());
            });
        }
        List<Integer> alphabet = new ArrayList<>(codes.keySet());
        StringBuilder resources = new StringBuilder("/XObject << /Scan ").append(image).append(" 0 R >>");
        if (!codes.isEmpty()) {
            resources.append(" /Font <<");
            for (int i = 0; i < alphabet.size(); i += 255) {
                int end = Math.min(i + 255, alphabet.size());
                resources.append(" /U").append(i / 255).append(' ')
                        .append(font(alphabet.subList(i, end))).append(" 0 R");
            }
            resources.append(" >>");
        }

        StringBuilder content = new StringBuilder();
        content.append("q ").append(num(drawWidth)).append(" 0 0 ").append(num(drawHeight)).append(' ')
                .append(num(x)).append(' ').append(num(y)).append(" cm /Scan Do Q\n");
        for (Line line : lines) {
            if (!usable(line)) continue;
            int[] points = line.text.codePoints().filter(SearchableScanPdf::validCodepoint).toArray();
            if (points.length == 0) continue;
            // Position the OCR baseline inside its original line's bounding box; stretch the
            // invisible glyph advances over the box width so selection remains near the image text.
            float h = Math.max(.25f, (line.bottom - line.top) * drawHeight);
            float w = Math.max(.25f, (line.right - line.left) * drawWidth);
            content.append("BT 3 Tr ").append(num(200f * w / (h * points.length))).append(" Tz 1 0 0 1 ")
                    .append(num(x + line.left * drawWidth)).append(' ')
                    .append(num(y + (1f - line.bottom) * drawHeight + .2f * h)).append(" Tm\n");
            int lastFont = -1;
            for (int point : points) {
                int index = codes.get(point);
                int fontIndex = index / 255;
                if (fontIndex != lastFont) {
                    if (lastFont >= 0) content.append("> Tj\n");
                    content.append("/U").append(fontIndex).append(' ').append(num(h)).append(" Tf <");
                    lastFont = fontIndex;
                }
                hexByte(content, index % 255 + 1);
            }
            content.append("> Tj ET\n");
        }
        int code = stream("", asciiBytes(content.toString()));
        int page = allocate();
        object(page, "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 " + width + ' ' + height
                + "] /Resources << " + resources + " >> /Contents " + code + " 0 R >>");
        pages.add(page);
    }

    private int font(List<Integer> alphabet) throws IOException {
        StringBuilder unicode = new StringBuilder("/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n"
                + "/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n"
                + "/CMapName /CamLabOCR def\n/CMapType 2 def\n1 begincodespacerange\n<01> <FF>\nendcodespacerange\n");
        StringBuilder names = new StringBuilder();
        StringBuilder widths = new StringBuilder();
        StringBuilder chars = new StringBuilder("/.notdef ").append(glyph).append(" 0 R");
        for (int i = 0; i < alphabet.size(); ++i) {
            int code = i + 1;
            String name = "/c" + code;
            names.append(' ').append(name);
            widths.append(" 500");
            chars.append(' ').append(name).append(' ').append(glyph).append(" 0 R");
            if (i % 100 == 0) unicode.append(Math.min(100, alphabet.size() - i)).append(" beginbfchar\n");
            unicode.append('<');
            hexByte(unicode, code);
            unicode.append("> <");
            for (char c : Character.toChars(alphabet.get(i))) {
                hexByte(unicode, c >>> 8);
                hexByte(unicode, c & 255);
            }
            unicode.append(">\n");
            if (code % 100 == 0 || code == alphabet.size()) unicode.append("endbfchar\n");
        }
        unicode.append("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n");
        int toUnicode = stream("", asciiBytes(unicode.toString()));
        int font = allocate();
        object(font, "<< /Type /Font /Subtype /Type3 /FontBBox [0 -200 500 800]"
                + " /FontMatrix [0.001 0 0 0.001 0 0] /CharProcs << " + chars + " >>"
                + " /Encoding << /Type /Encoding /Differences [1" + names + "] >>"
                + " /FirstChar 1 /LastChar " + alphabet.size() + " /Widths [" + widths + "]"
                + " /Resources << >> /ToUnicode " + toUnicode + " 0 R >>");
        return font;
    }

    void finish() throws IOException {
        if (finished) throw new IllegalStateException("PDF already finished");
        if (pages.isEmpty()) throw new IllegalStateException("No scan pages");
        object(1, "<< /Type /Catalog /Pages 2 0 R >>");
        StringBuilder kids = new StringBuilder();
        for (int page : pages) kids.append(page).append(" 0 R ");
        object(2, "<< /Type /Pages /Count " + pages.size() + " /Kids [" + kids + "] >>");
        long xref = out.getFilePointer();
        ascii("xref\n0 " + (offsets.size() + 1) + "\n0000000000 65535 f \n");
        for (long offset : offsets) {
            if (offset <= 0 || offset >= 10_000_000_000L) throw new IOException("PDF offset out of range");
            ascii(String.format(Locale.ROOT, "%010d 00000 n \n", offset));
        }
        ascii("trailer\n<< /Size " + (offsets.size() + 1) + " /Root 1 0 R >>\nstartxref\n"
                + xref + "\n%%EOF\n");
        finished = true;
    }

    private int allocate() {
        offsets.add(0L);
        return offsets.size();
    }

    private int stream(String dictionary, byte[] data) throws IOException {
        int id = allocate();
        start(id);
        ascii("<< " + dictionary + " /Length " + data.length + " >>\nstream\n");
        out.write(data);
        ascii("\nendstream\nendobj\n");
        return id;
    }

    private void object(int id, String value) throws IOException {
        start(id);
        ascii(value + "\nendobj\n");
    }

    private void start(int id) throws IOException {
        offsets.set(id - 1, out.getFilePointer());
        ascii(id + " 0 obj\n");
    }

    private static boolean usable(Line line) {
        return line != null && line.text != null && !line.text.trim().isEmpty()
                && line.left >= 0 && line.right <= 1 && line.top >= 0 && line.bottom <= 1
                && line.left < line.right && line.top < line.bottom;
    }

    private static boolean validCodepoint(int c) {
        return !Character.isISOControl(c) && c != 0xFFFE && c != 0xFFFF
                && (c < 0xD800 || c > 0xDFFF);
    }

    private static void hexByte(StringBuilder out, int b) {
        out.append(HEX.charAt(b >>> 4)).append(HEX.charAt(b & 15));
    }

    private static String num(float n) {
        return String.format(Locale.ROOT, "%.4f", n);
    }

    private static byte[] asciiBytes(String value) {
        return value.getBytes(StandardCharsets.US_ASCII);
    }

    private void ascii(String value) throws IOException {
        out.write(asciiBytes(value));
    }

    @Override public void close() throws IOException {
        out.close();
    }
}
