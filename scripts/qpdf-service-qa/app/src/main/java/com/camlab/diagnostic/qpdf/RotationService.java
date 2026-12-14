package com.camlab.diagnostic.qpdf;

import android.app.Service;
import android.content.Intent;
import android.os.Bundle;
import android.os.Handler;
import android.os.IBinder;
import android.os.Looper;
import android.os.Message;
import android.os.Messenger;
import android.os.ParcelFileDescriptor;
import android.os.Process;
import android.os.RemoteException;
import java.io.InputStream;
import java.security.MessageDigest;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

public final class RotationService extends Service {
    private static final int CAP = 2 * 1024 * 1024;
    private final Handler main = new Handler(Looper.getMainLooper());
    private final ExecutorService worker = Executors.newSingleThreadExecutor();
    private boolean busy;

    @Override public IBinder onBind(Intent ignored) {
        return new Messenger(new Handler(Looper.getMainLooper(), request -> {
            Bundle data = request.getData();
            data.setClassLoader(ParcelFileDescriptor.class.getClassLoader());
            ParcelFileDescriptor in = data.getParcelable("input"), out = data.getParcelable("output");
            Messenger reply = request.replyTo;
            if (busy || reply == null || in == null || out == null) {
                close(in); close(out); respond(reply, 2);
                return true;
            }
            busy = true;
            Runnable watchdog = () -> Process.killProcess(Process.myPid());
            main.postDelayed(watchdog, 8000);
            worker.execute(() -> {
                int code = 2; // A harness failure is not a successful unsafe-input refusal.
                try (ParcelFileDescriptor input = in; ParcelFileDescriptor output = out) {
                    if (matchesTrustedAsset(data.getString("fixture"), input)) {
                        System.loadLibrary("camlab_qpdf_service_qa");
                        code = rotateFixture(input.getFd(), output.getFd(), data.getInt("page"), data.getInt("delta"));
                    }
                } catch (Exception | LinkageError failure) {
                    code = 2;
                }
                final int status = code;
                main.post(() -> {
                    main.removeCallbacks(watchdog);
                    busy = false;
                    respond(reply, status);
                });
            });
            return true;
        })).getBinder();
    }

    private boolean matchesTrustedAsset(String id, ParcelFileDescriptor input) throws Exception {
        if (id == null || !id.matches("[a-z-]{1,35}")) return false;
        try (InputStream fixture = getAssets().open("fixtures/" + id + ".pdf");
             InputStream offered = new ParcelFileDescriptor.AutoCloseInputStream(ParcelFileDescriptor.dup(input.getFileDescriptor()))) {
            return MessageDigest.isEqual(hash(fixture), hash(offered));
        }
    }

    private static byte[] hash(InputStream stream) throws Exception {
        MessageDigest sha = MessageDigest.getInstance("SHA-256");
        byte[] buf = new byte[32768];
        int total = 0;
        for (int n; (n = stream.read(buf)) != -1; ) {
            if (n <= 0 || n > CAP - total) throw new IllegalArgumentException("Fixture limit");
            total += n;
            sha.update(buf, 0, n);
        }
        return sha.digest();
    }

    private static void respond(Messenger reply, int status) {
        if (reply == null) return;
        try {
            Message result = Message.obtain(null, status);
            result.arg1 = Process.myUid();
            reply.send(result);
        } catch (RemoteException ignored) {}
    }

    private static void close(ParcelFileDescriptor fd) {
        if (fd != null) try { fd.close(); } catch (java.io.IOException ignored) {}
    }

    @Override public void onDestroy() {
        worker.shutdownNow();
        super.onDestroy();
    }

    private static native int rotateFixture(int input, int output, int page, int delta);
}
