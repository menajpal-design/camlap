package com.camlab.studio;

import java.io.InputStream;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.zip.ZipFile;
import javax.xml.parsers.DocumentBuilderFactory;
import org.w3c.dom.Document;

/** Round-trip the Android exporter using Java only. No Android runtime or Office installation needed. */
public class OfficeSmoke {
    public static void main(String[] args) throws Exception {
        Path dir = Path.of(args[0]);
        Files.createDirectories(dir);
        Path word = dir.resolve("camlab-ocr.docx"), excel = dir.resolve("camlab-ocr.xlsx");
        try (var out = Files.newOutputStream(word)) {
            NativeOfficeWriter.writeDocx(out, "বাংলা & English", "স্ক্যান\tফাইল\r\n<তারিখ>\nশেষ");
        }
        try (var out = Files.newOutputStream(excel)) {
            NativeOfficeWriter.writeXlsx(out, "পৃষ্ঠা\t\t=2+2\tশেষ\r\nবাংলা, English  12");
        }
        try (var docx = new ZipFile(word.toFile()); var xlsx = new ZipFile(excel.toFile())) {
            Document body = parse(docx, "word/document.xml");
            require(body.getDocumentElement().getTextContent().contains("বাংলা & English"));
            require(body.getDocumentElement().getTextContent().contains("<তারিখ>"));
            require(body.getElementsByTagName("w:tab").getLength() == 1);
            Document sheet = parse(xlsx, "xl/worksheets/sheet1.xml");
            require(sheet.getElementsByTagName("row").getLength() == 2);
            require(sheet.getElementsByTagName("t").item(2).getTextContent().equals("=2+2"));
            require(sheet.getElementsByTagName("f").getLength() == 0);
            require(sheet.getElementsByTagName("t").item(3).getTextContent().equals("শেষ"));
            require(sheet.getElementsByTagName("t").item(4).getTextContent().equals("বাংলা, English"));
            parse(docx, "[Content_Types].xml");
            parse(xlsx, "[Content_Types].xml");
        }
        System.out.println("DOCX and XLSX multipart XML, Bengali, columns and literal formula-like text passed.");
    }

    private static Document parse(ZipFile archive, String name) throws Exception {
        try (InputStream input = archive.getInputStream(archive.getEntry(name))) {
            return DocumentBuilderFactory.newInstance().newDocumentBuilder().parse(input);
        }
    }

    private static void require(boolean value) {
        if (!value) throw new AssertionError("Office round-trip check failed");
    }
}
