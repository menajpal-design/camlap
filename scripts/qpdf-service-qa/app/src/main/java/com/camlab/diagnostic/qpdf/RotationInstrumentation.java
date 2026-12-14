package com.camlab.diagnostic.qpdf;

import android.app.Activity;
import android.app.Instrumentation;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.content.ServiceConnection;
import android.os.Bundle;
import android.os.Handler;
import android.os.HandlerThread;
import android.os.IBinder;
import android.os.Message;
import android.os.Messenger;
import android.os.ParcelFileDescriptor;
import android.os.Process;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.InputStream;
import java.security.MessageDigest;
import java.util.Arrays;
import java.util.concurrent.ArrayBlockingQueue;
import java.util.concurrent.TimeUnit;

public final class RotationInstrumentation extends Instrumentation {
    @Override public void onCreate(Bundle args) { super.onCreate(args); start(); }

    @Override public void onStart() {
        Bundle result = new Bundle();
        HandlerThread replies = new HandlerThread("diagnostic fixture replies");
        replies.start();
        Context context = getTargetContext();
        ArrayBlockingQueue<IBinder> bindings = new ArrayBlockingQueue<>(1);
        ServiceConnection connection = new ServiceConnection() {
            @Override public void onServiceConnected(ComponentName name, IBinder binder) { bindings.offer(binder); }
            @Override public void onServiceDisconnected(ComponentName name) {}
        };
        boolean bound = false;
        try {
            File workspace = new File(context.getFilesDir(), "smoke");
            if (!workspace.isDirectory() && !workspace.mkdirs()) throw new AssertionError("Missing fixture directory");
            bound = context.bindService(new Intent(context, RotationService.class), connection, Context.BIND_AUTO_CREATE);
            if (!bound) throw new AssertionError("Isolated service bind rejected");
            IBinder binder = bindings.poll(8, TimeUnit.SECONDS);
            if (binder == null) throw new AssertionError("Isolated service bind timeout");
            Messenger service = new Messenger(binder);
            ArrayBlockingQueue<Message> responses = new ArrayBlockingQueue<>(1);
            Messenger reply = new Messenger(new Handler(replies.getLooper(), msg -> {
                responses.offer(Message.obtain(msg));
                return true;
            }));
            fixture(context, workspace, "plain", "cw", 90, 0, service, reply, responses);
            fixture(context, workspace, "plain", "ccw", -90, 0, service, reply, responses);
            for (String blocked : new String[]{"encrypted", "encrypted-empty", "perm", "sig", "form",
                    "widget", "javascript", "malformed"}) {
                fixture(context, workspace, blocked, blocked, 90, 1, service, reply, responses);
            }
            result.putString("stream", "\nPASS: isolated service, 2 rotations, 8 refused, fixture hashes unchanged.\n");
            finish(Activity.RESULT_OK, result);
        } catch (Throwable error) {
            result.putString("stream", "\nFAIL: " + error + "\n");
            finish(Activity.RESULT_CANCELED, result);
        } finally {
            if (bound) context.unbindService(connection);
            replies.quitSafely();
        }
    }

    private static void fixture(Context context, File workspace, String id, String tag, int degrees,
                                int expected, Messenger server, Messenger reply,
                                ArrayBlockingQueue<Message> responses) throws Exception {
        File input = new File(workspace, id + ".input.pdf");
        File output = new File(workspace, tag + ".output.pdf");
        try (InputStream source = context.getAssets().open("fixtures/" + id + ".pdf");
             FileOutputStream target = new FileOutputStream(input)) {
            byte[] buf = new byte[32768];
            for (int n; (n = source.read(buf)) > 0; ) target.write(buf, 0, n);
        }
        byte[] before = digest(input);
        try (ParcelFileDescriptor in = ParcelFileDescriptor.open(input, ParcelFileDescriptor.MODE_READ_ONLY);
             ParcelFileDescriptor out = ParcelFileDescriptor.open(output,
                     ParcelFileDescriptor.MODE_CREATE | ParcelFileDescriptor.MODE_TRUNCATE | ParcelFileDescriptor.MODE_WRITE_ONLY)) {
            Message request = Message.obtain(null, 0);
            request.replyTo = reply;
            Bundle data = new Bundle();
            data.putParcelable("input", in);
            data.putParcelable("output", out);
            data.putString("fixture", id);
            data.putInt("page", 1);
            data.putInt("delta", degrees);
            request.setData(data);
            server.send(request);
            Message response = responses.poll(10, TimeUnit.SECONDS);
            if (response == null || response.arg1 == Process.myUid() || response.what != expected) {
                throw new AssertionError("Unexpected isolated result: " + tag +
                        (response == null ? " timeout" : " code=" + response.what + " uid=" + response.arg1));
            }
            response.recycle();
        }
        if (!Arrays.equals(before, digest(input)) || (expected == 0) != (output.length() > 0)) {
            throw new AssertionError("Original changed or unexpected destination data: " + tag);
        }
    }

    private static byte[] digest(File path) throws Exception {
        MessageDigest sha = MessageDigest.getInstance("SHA-256");
        try (InputStream in = new FileInputStream(path)) {
            byte[] buf = new byte[32768];
            for (int n; (n = in.read(buf)) > 0; ) sha.update(buf, 0, n);
        }
        return sha.digest();
    }
}
