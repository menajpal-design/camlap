package com.camlab.studio;

import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.Paths;
import java.util.Arrays;
import java.util.Collections;
import java.util.List;
import java.util.stream.Collectors;

public final class StructuredScanDocxTest {
    public static void main(String[] args) throws Exception {
        Path output = Paths.get(args[0]);
        List<List<String>> first = Arrays.asList(
                Arrays.asList("বাংলা লেখা", "English details & <notes>"),
                Collections.singletonList("Second paragraph"));
        List<List<String>> last = Collections.singletonList(Collections.singletonList("পৃষ্ঠা তিন"));
        int empty = NativeOfficeWriter.writeStructuredDocx(Files.newOutputStream(output), 3, false,
                index -> index == 0 ? first : index == 2 ? last : Collections.emptyList());
        if (empty != 1) throw new AssertionError("Missing blank page warning count");
        fails(0, index -> first, "1–50");
        fails(51, index -> first, "1–50");
        fails(1, index -> Collections.emptyList(), "No text");
        fails(1, index -> null, "No OCR result");
        fails(2, index -> {
            if (index == 1) throw new IOException("broken page");
            return first;
        }, "broken page");
        Thread.currentThread().interrupt();
        try {
            fails(1, index -> first, "cancelled");
        } finally {
            Thread.interrupted();
        }
        if (args.length > 1) {
            Path work = output.getParent();
            NativeOfficeWriter.writeStructuredDocx(Files.newOutputStream(work.resolve("actual.docx")),
                    2, true, index -> Arrays.stream(new String(Files.readAllBytes(
                            work.resolve("ocr" + index + ".txt")), StandardCharsets.UTF_8).split("\\n\\n"))
                            .map(para -> Arrays.asList(para.split("\\n"))).collect(Collectors.toList()));
        }
    }

    private static void fails(int count, NativeOfficeWriter.PageReader reader, String expected) throws Exception {
        try {
            NativeOfficeWriter.writeStructuredDocx(new ByteArrayOutputStream(), count, false, reader);
            throw new AssertionError("Unexpected export success: " + expected);
        } catch (IOException error) {
            if (!error.getMessage().contains(expected)) throw error;
        }
    }
}
