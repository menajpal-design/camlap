import java.io.Closeable;
import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.security.MessageDigest;
import java.security.NoSuchAlgorithmException;
import java.util.Objects;
import java.util.function.BooleanSupplier;

/** Host-tested staging prototype only, deliberately outside Android's app source sets. */
final class RotationInput implements Closeable {
    static final int MAX_BYTES = 2 * 1024 * 1024;
    static final int MAX_OUTPUT_BYTES = 4 * 1024 * 1024;
    static final int MAX_PAGES = 16;
    static final long WORKER_TIMEOUT_MS = 8000;

    final File privateFile;
    final int length;
    private final byte[] digest;

    private RotationInput(File privateFile, int length, byte[] digest) {
        this.privateFile = privateFile;
        this.length = length;
        this.digest = digest;
    }

    static boolean validRequest(int pageIndex, int delta) {
        return pageIndex >= 0 && pageIndex < MAX_PAGES && (delta == 90 || delta == -90);
    }

    /**
     * Takes ownership of openedSource. Directory must be freshly created inside app-owned private
     * cache, not an external path. Reads occur on a cancelable IO worker; the live callback
     * cannot interrupt a provider's already-blocked read. Content is not parsed or trusted here.
     */
    static RotationInput stage(File privateJobDirectory, InputStream openedSource, BooleanSupplier live)
            throws IOException {
        Objects.requireNonNull(openedSource);
        File temp = null;
        try {
            MessageDigest sha = MessageDigest.getInstance("SHA-256");
            try (InputStream input = openedSource) {
                if (!privateJobDirectory.isDirectory()) throw new IOException("No private staging directory");
                if (!live.getAsBoolean()) throw new IOException("Canceled");
                temp = File.createTempFile("input", ".tmp", privateJobDirectory);
                int total = 0, headerIndex = 0;
                byte[] header = {'%', 'P', 'D', 'F', '-'};
                byte[] buf = new byte[32768];
                try (FileOutputStream out = new FileOutputStream(temp)) {
                    while (true) {
                        if (!live.getAsBoolean()) throw new IOException("Canceled");
                        int read = input.read(buf, 0, Math.min(buf.length, MAX_BYTES - total + 1));
                        if (read < 0) break;
                        if (read == 0 || read > MAX_BYTES - total) throw new IOException("Input limit or invalid read");
                        for (int i = 0; headerIndex < header.length && i < read; i++, headerIndex++)
                            if (buf[i] != header[headerIndex]) throw new IOException("Unsupported PDF header");
                        out.write(buf, 0, read);
                        sha.update(buf, 0, read);
                        total += read;
                    }
                    if (total < 8 || !live.getAsBoolean()) throw new IOException("Short input or canceled");
                    out.getFD().sync();
                }
                // The returned handle describes the private snapshot, not a provider URI.
            }
            if (!live.getAsBoolean() || temp == null) throw new IOException("Canceled");
            return new RotationInput(temp, (int) temp.length(), sha.digest());
        } catch (NoSuchAlgorithmException impossible) {
            try { openedSource.close(); } catch (IOException ignored) {}
            throw new IOException("SHA-256 unavailable", impossible);
        } catch (IOException | RuntimeException | Error failure) {
            if (temp != null && !temp.delete() && temp.exists()) {
                failure.addSuppressed(new IOException("Could not clean private staging file"));
            }
            throw failure;
        }
    }

    byte[] sha256() { return digest.clone(); }

    @Override public void close() throws IOException {
        if (!privateFile.delete() && privateFile.exists()) throw new IOException("Could not clean staged input");
    }
}
