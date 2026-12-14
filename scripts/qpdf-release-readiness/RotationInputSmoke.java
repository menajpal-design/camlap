import java.io.ByteArrayInputStream;
import java.io.File;
import java.io.IOException;
import java.nio.file.Files;
import java.security.MessageDigest;
import java.util.Arrays;
import java.util.concurrent.atomic.AtomicInteger;

public final class RotationInputSmoke {
    private static byte[] body(int size) {
        byte[] bytes = new byte[size];
        byte[] header = {'%', 'P', 'D', 'F', '-', '1', '.', '4'};
        System.arraycopy(header, 0, bytes, 0, header.length);
        return bytes;
    }

    private static void require(boolean result) {
        if (!result) throw new AssertionError();
    }

    public static void main(String[] args) throws Exception {
        File dir = Files.createTempDirectory("rotation-staging-smoke").toFile();
        try {
            byte[] max = body(RotationInput.MAX_BYTES);
            try (RotationInput input = RotationInput.stage(dir, new ByteArrayInputStream(max), () -> true)) {
                require(input.length == max.length);
                require(Arrays.equals(input.sha256(), MessageDigest.getInstance("SHA-256").digest(max)));
                require(Arrays.equals(max, Files.readAllBytes(input.privateFile.toPath())));
                input.sha256()[0] ^= 1;
                require(Arrays.equals(input.sha256(), MessageDigest.getInstance("SHA-256").digest(max)));
            }
            require(dir.list().length == 0);
            for (byte[] refused : new byte[][]{new byte[8], body(RotationInput.MAX_BYTES + 1)}) {
                try (RotationInput ignored = RotationInput.stage(dir, new ByteArrayInputStream(refused), () -> true)) {
                    throw new AssertionError("Unexpected staged input");
                } catch (IOException expected) {
                    require(dir.list().length == 0);
                }
            }
            try (RotationInput ignored = RotationInput.stage(dir, new ByteArrayInputStream(body(12)) {
                @Override public void close() throws IOException { throw new IOException("provider close failed"); }
            }, () -> true)) {
                throw new AssertionError("Close failure exposed private copy");
            } catch (IOException expected) {
                require(dir.list().length == 0);
            }
            AtomicInteger ticks = new AtomicInteger();
            try (RotationInput ignored = RotationInput.stage(dir, new ByteArrayInputStream(max),
                    () -> ticks.incrementAndGet() < 4)) {
                throw new AssertionError("Canceled input survived");
            } catch (IOException expected) {
                require(dir.list().length == 0);
            }
            require(RotationInput.validRequest(0, 90) && RotationInput.validRequest(15, -90)
                    && !RotationInput.validRequest(16, 90) && !RotationInput.validRequest(0, 180)
                    && !RotationInput.validRequest(-1, -90));
            System.out.println("Staging accepted exact input cap, kept bytes/SHA, rejected oversize/header/canceled input and cleaned staging");
        } finally {
            require(dir.delete());
        }
    }
}
